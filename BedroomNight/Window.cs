using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Bedtime {
internal sealed class PanelWindow : Form {
    private Options options=new Options();
    private Engine engine;
    private Reading gauges;
    private System.Windows.Forms.Timer ticker=new System.Windows.Forms.Timer{Interval=250};
    private NotifyIcon tray;
    private ContextMenuStrip menu;
    private EventWaitHandle signal;
    readonly EventWaitHandle enter=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.StartSignal);
    readonly EventWaitHandle leave=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.EndSignal);
    readonly EventWaitHandle relight=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.FanSignal);
    readonly EventWaitHandle settings=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.SettingsSignal);
    private bool quick;
    private readonly Guid sessionDisplay=new Guid("2b84c20e-ad23-4ddf-93db-05ffbd7efca5"),consoleDisplay=new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
    private IntPtr reg,con;
    private string keyName="Ctrl + Alt + F10",note="";
    private float scale=1;
    private int hover=-1,focus=-1,ticks=0;
    private bool registered,hidden,closing,busy,reading,finishing;
    private bool Live{get{return engine!=null;}}
    internal PanelWindow(EventWaitHandle s,bool direct){
        quick=direct;
        if(quick){ShowInTaskbar=false;Opacity=0;}
        signal=s;Text="假睡眠";BackColor=Face.Bg;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;DoubleBuffered=true;KeyPreview=true;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        using(var g=Graphics.FromHwnd(IntPtr.Zero)){
            scale=Math.Max(0.7f,Math.Min(g.DpiX/96f,(Screen.PrimaryScreen.WorkingArea.Height-60f)/Face.H));
        }
        ClientSize=new Size((int)(Face.W*scale),(int)(Face.H*scale));
        Data.Run("options",delegate{
            if(File.Exists(Entry.Settings)){var o=Data.Load<Options>(Entry.Settings);if(o.Valid)options=o;}
        });
        menu=new ContextMenuStrip();
        menu.Items.Add("查看状态",null,(sender,e)=>Reveal());
        menu.Items.Add("恢复并退出",null,(sender,e)=>Close());
        tray=new NotifyIcon{Icon=Icon,Text=Text,ContextMenuStrip=menu};
        tray.MouseClick+=(sender,e)=>{if(e.Button==MouseButtons.Left)Reveal();};
        ticker.Tick+=(sender,e)=>UpdateState();
    }
    protected override void OnShown(EventArgs e){
        base.OnShown(e);ticker.Start();Poll();
        if(quick)BeginInvoke((Action)delegate{Hide();Start(false);});
    }
    private void Reveal(){
        if(closing)return;if(Opacity==0)Opacity=1;hidden=Live;Show();WindowState=FormWindowState.Normal;Activate();Invalidate();
    }
    private void Start(bool preview,bool testFans=false){
        if(Live||busy)return;
        if(testFans&&!Lights.Installed){note="未安装可选的 OpenRGB 灯控组件。";Invalidate();return;}
        busy=true;note="";focus=-1;hover=-1;hidden=false;Cursor=Cursors.Default;
        try{
            registered=Power.RegisterHotKey(Handle,36,0x4003,0x79);
            if(!registered)throw new Exception("Ctrl + Alt + F10 已被占用，本次未启动。请先释放这个快捷键。");
            Guid g=sessionDisplay,h=consoleDisplay;
            reg=Power.RegisterPowerSettingNotification(Handle,ref g,0);
            con=Power.RegisterPowerSettingNotification(Handle,ref h,0);
            if(reg==IntPtr.Zero&&con==IntPtr.Zero)Data.Log("no display notifications");
            if(!testFans && !quick)Data.Save(Entry.Settings,options);
            engine=new Engine();
            tray.Visible=true;tray.Text="假睡眠 · Ctrl + Alt + F10 恢复";
            Refresh();engine.Begin(options,preview,testFans);
            if(quick && engine.Partial)Reveal();
        }catch(Exception ex){Fault(ex);}
        finally{busy=false;Invalidate();}
    }
    private void Unregister(){
        if(registered){Power.UnregisterHotKey(Handle,36);registered=false;}
        if(reg!=IntPtr.Zero){Power.UnregisterPowerSettingNotification(reg);reg=IntPtr.Zero;}
        if(con!=IntPtr.Zero){Power.UnregisterPowerSettingNotification(con);con=IntPtr.Zero;}
    }
    private void Finish(bool fault=false){
        if(finishing)return;finishing=true;
        try{
            Unregister();
            bool ok=false;
            if(Live){
                Engine e=engine;engine=null;
                try{e.Dispose();ok=!e.Partial;note=e.Partial?e.Warning+"  ·  详见运行日志":e.FanPreview?"风扇灯测试结束，已发送日常灯光指令。":"已恢复日常模式";}
                catch(Exception ex){Data.Log(ex.ToString());note="恢复遇到问题，请重新打开工具重试。";}
            }
            tray.Visible=false;
            if(!closing && quick && ok && !fault) {closing=true;BeginInvoke((Action)Close);}
            else if(!closing)Reveal();
        }finally{finishing=false;}
    }
    internal void Fault(Exception ex){
        Data.Log(ex.ToString());Finish(true);note=ex.Message;Invalidate();
    }
    private void Poll(){
        if(reading||closing)return;reading=true;
        Task.Run(()=>Reading.Read()).ContinueWith(task=>{
            if(IsDisposed||!IsHandleCreated||closing)return;
            try{BeginInvoke((Action)delegate{
                reading=false;
                if(task.Status==TaskStatus.RanToCompletion){
                    gauges=task.Result;
                    if(Live)Data.Log(gauges.GpuText+" FC="+gauges.FC+" CPU="+(gauges.Cpu<0?"n/a":gauges.Cpu.ToString()));
                    if(Visible)Invalidate();
                }
            });}catch(InvalidOperationException){}
        });
    }
    private void UpdateState(){
        if(busy||finishing||closing)return;
        if(leave.WaitOne(0)){
            if(Live)Finish();
            else if(File.Exists(Data.Journal)){
                note=Session.Recover()?"已恢复日常模式":"仍有设置待恢复，请查看日志。";Reveal();
            }
            return;
        }
        if(enter.WaitOne(0)){if(!Live)Start(false);return;}
        if(settings.WaitOne(0)){Reveal();return;}
        if(relight.WaitOne(0)){if(!Live){Lights.BoardOn();note="已发送开灯指令";Invalidate();}return;}
        if(signal.WaitOne(0)){if(Live)Finish();else Reveal();return;}
        ticks++;
        if(ticks%(Live?120:28)==0)Poll();
        if(!Live)return;
        if(engine.Tick(Handle)){Finish();return;}
        if(engine.Armed && !hidden && !engine.Partial && engine.Ms>=engine.OffAt-400){
            hidden=true;Hide();
        }
        if(Visible && ticks%2==0)Invalidate();
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312 && m.WParam.ToInt32()==36 && Live){
            if(!busy && !finishing)BeginInvoke((Action)delegate{Finish();});
            return;
        }
        if(m.Msg==0x218 && m.WParam.ToInt64()==0x8013 && m.LParam!=IntPtr.Zero && Live){
            Guid id=(Guid)Marshal.PtrToStructure(m.LParam,typeof(Guid));
            if((id==sessionDisplay||id==consoleDisplay)&&Marshal.ReadInt32(m.LParam,16)==4){
                int state=Marshal.ReadInt32(m.LParam,20);
                Data.Log("display "+(id==sessionDisplay?"session":"console")+"="+state);
                if(id==sessionDisplay||reg==IntPtr.Zero)engine.Policy.Notify(state,engine.Ms);
            }
        }
        base.WndProc(ref m);
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        closing=true;ticker.Stop();Finish();base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing){
        if(disposing){closing=true;ticker.Dispose();enter.Dispose();leave.Dispose();relight.Dispose();settings.Dispose();if(Live)Finish();if(tray!=null)tray.Dispose();if(menu!=null)menu.Dispose();}
        base.Dispose(disposing);
    }
    private string Info(){
        if(!Live){
            if(!string.IsNullOrEmpty(note))return note;
            if(!Lights.Installed)return "未安装可选灯控。假睡眠仍可关屏并保持系统唤醒。";
            if(hover==11||focus==11)return "仅测试主板灯光，蓝色 6 秒、熄灯 16 秒，随后恢复日常灯光。";
            if(options.Mode==2)return "保持系统唤醒。退出后风扇灯和显卡灯切回白光。";
            return "沿用风扇曲线，暂停 CPU 加速。退出后风扇灯和显卡灯切回白光。";
        }
        if(engine.FanPreview)return engine.LightInfo.Length==0?"正在连接主板灯控，屏幕保持开启…":engine.LightInfo;
        if(busy||!engine.Armed)return "正在应用灯光设置，请稍候…";
        if(engine.Partial)return engine.Warning;
        string s=engine.Preview?"将在 "+Math.Max(0,20-(engine.Ms-engine.ArmedAt)/1000)+" 秒后恢复":
            (options.AutoEnd?"将在 "+options.TimeText+" 恢复":"已开启，请使用快捷键恢复");
        return s+"   ·   "+engine.LightInfo;
    }
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.ScaleTransform(scale,scale);
        string title=Live?"恢复日常模式":options.Mode==2?"开始关灯":"进入假睡眠";
        if(Live&&engine.Armed&&options.DarkScreen&&engine.Ms<engine.OffAt)
            title="取消   ·   "+((engine.OffAt-engine.Ms)/1000+1)+" 秒后息屏";
        bool testFans=Live&&engine.FanPreview;
        Face.Draw(e.Graphics,options,gauges,hover,focus,Live,Info(),testFans?"结束测试":title,keyName,testFans);
    }
    private int Hit(Point client){
        return Face.Hit(new Point((int)(client.X/scale),(int)(client.Y/scale)),options,Live);
    }
    protected override void OnMouseMove(MouseEventArgs e){
        int i=Hit(e.Location);if(i!=hover){hover=i;Cursor=i<0?Cursors.Default:Cursors.Hand;Invalidate();}
    }
    protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();}
    protected override void OnMouseClick(MouseEventArgs e){
        if(e.Button==MouseButtons.Left)Perform(Hit(e.Location));
    }
    private void Perform(int i){
        if(busy||finishing||!Face.Allow(i,options,Live))return;
        note="";
        if(i<3)options.Mode=i;
        else if(i==3)options.DarkScreen=!options.DarkScreen;
        else if(i==4)options.Mute=!options.Mute;
        else if(i==5)options.Limit=!options.Limit;
        else if(i==6)options.AutoEnd=!options.AutoEnd;
        else if(i==7||i==8){
            int x=(1440+options.Hour*60+options.Minute+(i==7?-15:15))%1440;
            options.Hour=x/60;options.Minute=x%60;
        }else if(i==9)Start(true);
        else if(i==10){if(Live)Finish();else Start(false);}
        else if(i==11)Start(false,true);
        if(i>=0 && i<=8)Data.Save(Entry.Settings,options);
        Invalidate();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(keyData==Keys.Escape){if(Live)Finish();else Close();return true;}
        if(keyData==Keys.Tab||keyData==(Keys.Tab|Keys.Shift)){
            int step=keyData==Keys.Tab?1:-1;
            do{focus=(focus+step+12)%12;}while(!Face.Allow(focus,options,Live));
            Invalidate();return true;
        }
        if((keyData==Keys.Enter||keyData==Keys.Space)&&focus>=0){Perform(focus);return true;}
        return base.ProcessCmdKey(ref msg,keyData);
    }
}
}
