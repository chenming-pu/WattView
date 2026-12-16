using System;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Bedtime {
internal sealed class Options {
    public int Mode {get;set;}
    public bool DarkScreen {get;set;}
    public bool Mute {get;set;}
    public bool AutoEnd {get;set;}
    public bool Limit {get;set;}
    public int Hour {get;set;}
    public int Minute {get;set;}
    public Options(){DarkScreen=true;Hour=9;}
    public string TimeText {get{return Hour.ToString("00")+":"+Minute.ToString("00");}}
    internal bool Valid {get{return Mode>=0&&Mode<=2&&Hour>=0&&Hour<24&&Minute>=0&&Minute<60;}}
    internal DateTime EndTime(DateTime now){
        if(!AutoEnd)return DateTime.MaxValue;
        var end=now.Date.AddHours(Hour).AddMinutes(Minute);
        return end<=now?end.AddDays(1):end;
    }
    internal string StartName {get{return Mode==0?"安静运行":Mode==1?"后台计算":"只关灯";}}
    internal bool UseLimit {get{return Mode!=2 && Limit;}}
}
internal class ScreenPolicy {
    internal bool Enabled;
    internal int State=-1;
    internal long LastOff=-1,OnSince=-1;
    internal void Notify(int state,long time){
        if(state==0)OnSince=-1;
        else if(state!=State||OnSince<0)OnSince=time;
        State=state;
    }
    internal bool ShouldBlackout(long now,uint idle){
        if(!Enabled||State==0)return false;
        if(LastOff<0)return idle>=1500;
        return OnSince>=0 && idle>=12000 && now-OnSince>=12000 && now-LastOff>=12000;
    }
    internal void Sent(long time){LastOff=time;OnSince=-1;State=-1;}
}
internal sealed class Engine : IDisposable {
    public string Token=Guid.NewGuid().ToString("N");
    public Session Backup;
    public bool Preview,Active,Armed,Partial,Done,FanPreview;
    public string LightInfo="",Warning="";
    public DateTime End=DateTime.MaxValue;
    public long ArmedAt,OffAt;
    public readonly ScreenPolicy Policy=new ScreenPolicy();
    public readonly Stopwatch Watch=new Stopwatch();
    public long Ms {get{return Watch.ElapsedMilliseconds;}}
    private EventWaitHandle capStop,capReady,watchStop;
    private Process cap;
    private bool awake,started,fanOff;
    private int pid=Process.GetCurrentProcess().Id;
    private void Warn(string text){
        Warning+=(Warning.Length==0?"":"  ")+text;
        Data.Log("warning "+text);Partial=true;
    }
    private void StartCap(bool compute){
        capStop=new EventWaitHandle(false,EventResetMode.ManualReset,NV.EventName(Token,"stop"));
        capReady=new EventWaitHandle(false,EventResetMode.ManualReset,NV.EventName(Token,"ready"));
        var start=new ProcessStartInfo(Application.ExecutablePath,"--limit "+pid+" "+Token+" "+(compute?"300":"250")){
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        cap=Process.Start(start);
        for(int i=0;i<100 && !cap.HasExited;i++){
            if(capReady.WaitOne(75)){Data.Log("GPU cap verified <= "+(compute?"300 W":"250 W"));return;}
        }
        capStop.Set();throw new Exception("显卡未接受限功耗指令。");
    }
    internal void Begin(Options options,bool preview,bool testFans){
        if(started)throw new InvalidOperationException();
        started=true;Preview=preview;FanPreview=testFans;
        if(!Session.Recover())throw new Exception("上次恢复尚未完成，请先检查日志。");
        Data.Log("begin "+options.StartName+(preview?" preview":""));
        if(options.UseLimit && !preview && !testFans)StartCap(options.Mode==1);
        watchStop=new EventWaitHandle(false,EventResetMode.ManualReset,Entry.StopWatch+Token);
        using(var watchdog=Data.Spawn("--watch "+pid+" "+Token)){
            if(watchdog==null)throw new Exception("无法启动恢复助手。");
        }
        if(testFans){
            Backup=new Session{Token=Token,PowerDone=true,Original=Power.Current(),Copy=Guid.NewGuid(),BoardLight=true};
            Backup.Save();
            Lights.BoardBlue();
            LightInfo="已发蓝光指令，6 秒后关灯";
            Active=true;Watch.Start();return;
        }
        Power.Awake(true);awake=true;
        if(options.Mode!=2)Backup=Power.Start(Token,options.Mode==1);
        else {Backup=new Session{Token=Token,PowerDone=true,Original=Power.Current(),Copy=Guid.NewGuid()};Backup.Save();}
        if(options.Mute && options.Mode!=2) {
            try{Sound.Mute(Backup);}catch(Exception ex){Data.Log(ex.Message);Warn("静音失败");}
        }
        if(Lights.Installed){
            Backup.BoardLight=true;Backup.Save();
            try{Lights.BoardOff();}
            catch(Exception ex){Data.Log("Board light ERROR "+ex.Message);Warn("风扇灯待检查");}
            Backup.GpuLight=true;Backup.Save();
            try {Lights.Card(true);}
            catch(Exception ex){Data.Log("GPU light ERROR "+ex.Message);Warn("显卡灯待检查");}
            LightInfo="主板和显卡关灯指令已发送";
        }else LightInfo="未安装可选灯控，灯光保持原样";
        End=preview?DateTime.MaxValue:options.EndTime(DateTime.Now);
        Policy.Enabled=options.DarkScreen;
        Active=true;Watch.Start();
    }
    // Return true when it is time to exit. Time limits do not schedule wake timers.
    internal bool Tick(IntPtr h){
        if(!Active)return false;
        if(FanPreview){
            if(!fanOff && Ms>=6000){
                Lights.BoardOff();fanOff=true;LightInfo="已发熄灯指令，16 秒后恢复风扇灯";ArmedAt=Ms;
            }
            return fanOff&&Ms-ArmedAt>=16000;
        }
        if(DateTime.Now>=End)return true;
        if(!Armed){
            Armed=true;ArmedAt=Ms;OffAt=Ms+3500;
            Data.Log("armed "+(Partial?Warning:LightInfo));
        }
        if(Preview && Ms-ArmedAt>=20000)return true;
        if(Policy.Enabled && Ms>=OffAt && Policy.ShouldBlackout(Ms,Power.IdleMs())){
            if(!Backup.Monitor){Backup.Monitor=true;Backup.Save();}
            Policy.Sent(Ms);Power.ScreenOff(h);
        }
        return false;
    }
    public void Dispose(){
        if(Done)return;Done=true;Active=false;Policy.Enabled=false;
        if(awake){Data.Run("awake clear",()=>Power.Awake(false));awake=false;}
        if(capStop!=null)capStop.Set();
        if(Backup!=null)Data.Run("restore",Backup.Restore);
        if(cap!=null){
            if(!cap.WaitForExit(5000)||cap.ExitCode!=0)Warn("请核对显卡功耗上限");
            else Data.Log("GPU cap worker completed");cap.Dispose();
        }
        if(capStop!=null)capStop.Dispose();
        if(capReady!=null)capReady.Dispose();
        if(File.Exists(Data.Journal)) Warn("尚有设置待恢复");
        if(watchStop!=null){watchStop.Set();watchStop.Dispose();}
        Data.Log("end "+(Partial?Warning:"OK"));
    }
}
internal class Entry {
    internal const string Single=@"Local\BedroomNight.Window.V1";
    internal const string StartSignal=@"Local\BedroomNight.Start.V2";
    internal const string EndSignal=@"Local\BedroomNight.Restore.V2";
    internal const string FanSignal=@"Local\BedroomNight.Relight.V2";
    internal const string SettingsSignal=@"Local\BedroomNight.Settings.V2";
    internal const string Signal=@"Local\BedroomNight.Action.V1";
    internal const string StopWatch=@"Local\BedroomNight.Watch.";
    internal static readonly string Settings=Path.Combine(Data.Root,"settings.json");
    [DllImport("user32")]static extern bool SetProcessDPIAware();
    static int Watch(int id,string token){
        try {
            using(var parent=Process.GetProcessById(id))
            using(var stop=EventWaitHandle.OpenExisting(StopWatch+token)){
                while(!parent.HasExited)if(stop.WaitOne(1200))return 0;
            }
        }
        catch(WaitHandleCannotBeOpenedException){}
        catch(ArgumentException){}
        if(!File.Exists(Data.Journal))return 0;
        using(var mutex=new Mutex(false,Single)){
            try{if(!mutex.WaitOne(7000))return 0;}catch(AbandonedMutexException){}
            try{
                if(File.Exists(Data.Journal)&&Data.Load<Session>(Data.Journal).Token==token){
                    Data.Log("watchdog: owner exited");Session.Recover();
                }
            }finally{mutex.ReleaseMutex();}
        }
        return 0;
    }
    [STAThread]static int Main(string[] args){
        bool helper=args.Length>1;
        try{
            string op=args.Length==0?"":args[0];
            if(helper){
                Guid token;int pid;
                if(args.Length<3 || !int.TryParse(args[1],out pid)||!Guid.TryParseExact(args[2],"N",out token))return 10;
                if(op=="--limit" && args.Length==4 && (args[3]=="250"||args[3]=="300"))return NV.Limit(pid,args[2],args[3]=="300");
                if(op=="--watch")return Watch(pid,args[2]);
                return 10;
            }
            SetProcessDPIAware();
            Directory.CreateDirectory(Data.Root);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var mutex=new Mutex(false,Single)){
                bool got=false;
                try{got=mutex.WaitOne(0);}catch(AbandonedMutexException){got=true;}
                if(!got){
                    string cmd=op=="--start"?StartSignal:op=="--restore"?EndSignal:op=="--relight"?FanSignal:op=="--settings"?SettingsSignal:Signal;
                    using(var evt=EventWaitHandle.OpenExisting(cmd))evt.Set();
                    return 0;
                }
                try{
                    if(new FileInfo(Data.LogFile).Exists && new FileInfo(Data.LogFile).Length>1000000){File.Copy(Data.LogFile,Data.LogFile+".old",true);File.Delete(Data.LogFile);}
                    if(!Session.Recover())throw new Exception("部分设置未能恢复。请查看 "+Data.LogFile);
                    if(op=="--restore")return 0;
                    if(op=="--relight"){Lights.BoardOn();return 0;}
                    using(var evt=new EventWaitHandle(false,EventResetMode.AutoReset,Signal))
                    using(var w=new PanelWindow(evt,op=="--start")){
                        Application.ThreadException+=(s,e)=>w.Fault(e.Exception);
                        Application.Run(w);
                    }
                }finally{mutex.ReleaseMutex();}
            }
            return 0;
        }catch(Exception e){
            if(!helper){Data.Log(e.ToString()); MessageBox.Show(e.Message,"假睡眠",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            return 1;
        }
    }
}
}
