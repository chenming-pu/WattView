using System;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Bedtime {
internal static class Data {
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BedroomNight");
    internal static readonly string Journal = Path.Combine(Root,"restore.json");
    internal static readonly string LogFile = Path.Combine(Root,"night.log");
    internal static void Log(string s) {
        try {lock (LogFile) {File.AppendAllText(LogFile,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+"  "+s+Environment.NewLine);}}catch{}
    }
    internal static void Save<T>(string path,T obj){
        string tmp=path+".tmp";
        using(var fs = new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)){
            byte[] b=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(obj));
            fs.Write(b,0,b.Length);fs.Flush(true);
        }
        if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
    }
    internal static T Load<T>(string path){return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path));}
    internal static string Q(string s){return "\""+s+"\"";}
    internal static Process Spawn(string args) {
        return Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Application.StartupPath});
    }
    internal static void Run(string label,Action action){try{action();}catch(Exception e){Log(label+" ERROR "+e.Message);}}
}
internal class Session {
    public string Token {get;set;}
    public Guid Original {get;set;}
    public Guid Copy {get;set;}
    public bool BoardLight {get;set;}
    public bool GpuLight {get;set;}
    public string AudioId {get;set;}
    public bool Monitor {get;set;}
    // The lights-only mode never owns a power scheme.
    public bool PowerDone {get;set;}
    public string Title {get{return "Bedroom Night "+Copy.ToString("D");}}
    public void Save(){Data.Save(Data.Journal,this);}
    public void Restore(){
        if(Monitor) Data.Run("wake",delegate{Power.Wake();Monitor=false;Save();});
        if(!PowerDone) Data.Run("plan restore",delegate {Power.Release(this);PowerDone=true;Save();});
        if(AudioId!=null)Data.Run("audio restore",delegate{Sound.Restore(AudioId); AudioId=null;Save();});
        if(BoardLight)Data.Run("board on",delegate{Lights.BoardOn();BoardLight=false;Save();});
        if(GpuLight)Data.Run("GPU white",delegate{Lights.Card(false);GpuLight=false;Save();});
        if(PowerDone && AudioId==null && !BoardLight && !GpuLight && !Monitor) {File.Delete(Data.Journal);Data.Log("restore complete");}
        else {Save();Data.Log("restore pending");}
    }
    internal static bool Recover(){
        if(!File.Exists(Data.Journal))return true;
        Data.Run("recover",delegate{
            var s=Data.Load<Session>(Data.Journal);
            if(s.Copy==Guid.Empty || s.Original==Guid.Empty || s.Copy==s.Original)throw new Exception("invalid snapshot");
            Data.Log("recovery "+s.Copy);s.Restore();
        });
        return !File.Exists(Data.Journal);
    }
}
internal static class Power {
    const string Lib="powrprof.dll";
    [DllImport(Lib)]static extern uint PowerGetActiveScheme(IntPtr k,out IntPtr p);
    [DllImport(Lib)]static extern uint PowerDuplicateScheme(IntPtr k,ref Guid origin,out IntPtr copy);
    [DllImport(Lib)]static extern uint PowerSetActiveScheme(IntPtr k,ref Guid g);
    [DllImport(Lib)]static extern uint PowerDeleteScheme(IntPtr k,ref Guid g);
    [DllImport(Lib)]static extern uint PowerWriteFriendlyName(IntPtr k,ref Guid g,IntPtr a,IntPtr b,byte[] buf,uint len);
    [DllImport(Lib)]static extern uint PowerReadFriendlyName(IntPtr k,ref Guid g,IntPtr a,IntPtr b,byte[] buf,ref uint len);
    [DllImport(Lib)]static extern uint PowerWriteACValueIndex(IntPtr key,ref Guid scheme,ref Guid sub,ref Guid set,uint value);
    [DllImport(Lib)]static extern uint PowerReadACValueIndex(IntPtr key,ref Guid scheme,ref Guid sub,ref Guid set,out uint value);
    [DllImport("kernel32")]static extern IntPtr LocalFree(IntPtr p);
    [DllImport("kernel32")]static extern uint SetThreadExecutionState(uint f);
    [DllImport("user32")]static extern IntPtr DefWindowProc(IntPtr w,uint m,IntPtr a,IntPtr b);
    [DllImport("user32")]internal static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
    [DllImport("user32")]internal static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32")]internal static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd,ref Guid guid,int flags);
    [DllImport("user32")]internal static extern bool UnregisterPowerSettingNotification(IntPtr p);
    [DllImport("user32")]static extern bool GetLastInputInfo(ref Input info);
    [StructLayout(LayoutKind.Sequential)]struct Input {internal uint size,time;}
    internal static uint IdleMs(){var s=new Input{size=8};return GetLastInputInfo(ref s)?unchecked((uint)Environment.TickCount-s.time):0;}
    internal static void Awake(bool on){
        uint prev=SetThreadExecutionState(on?0x80000001u:0x80000000u);
        if(prev==0)throw new Exception("系统未接受保持唤醒请求。");
        Data.Log("ES_SYSTEM_REQUIRED="+on);
    }
    internal static void ScreenOff(IntPtr h){Data.Log("display off request");DefWindowProc(h,0x112,(IntPtr)0xF170,(IntPtr)2);}
    internal static void Wake(){
        SetThreadExecutionState(3);
        using(var w=new NativeWindowTemp())DefWindowProc(w.Handle,0x112,(IntPtr)0xF170,(IntPtr)(-1));
        Data.Log("display on request");
    }
    sealed class NativeWindowTemp:NativeWindow, IDisposable {
        public NativeWindowTemp(){CreateHandle(new CreateParams());}
        public void Dispose(){DestroyHandle();}
    }
    static readonly Guid cpu=new Guid("54533251-82be-4824-96c1-47b60b740d00"),sleep=new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    static void OK(uint result){if(result!=0)throw new Win32Exception((int)result);}
    static Guid Take(IntPtr p){try{return (Guid)Marshal.PtrToStructure(p,typeof(Guid));}finally{LocalFree(p);}}
    internal static Guid Current(){IntPtr p; OK(PowerGetActiveScheme(IntPtr.Zero,out p));return Take(p);}
    static void Set(Guid g,Guid sub,string setting,uint value){
        Guid item=new Guid(setting);uint check;
        OK(PowerWriteACValueIndex(IntPtr.Zero,ref g,ref sub,ref item,value));
        OK(PowerReadACValueIndex(IntPtr.Zero,ref g,ref sub,ref item,out check));
        if(check!=value)throw new Exception("无法核实夜间电源设置。");
        Data.Log("AC verified "+item.ToString().Substring(0,8)+"="+check);
    }
    internal static Session Start(string token,bool compute){
        var s=new Session{Token=token,Original=Current()}; IntPtr p;
        Guid from=s.Original;OK(PowerDuplicateScheme(IntPtr.Zero,ref from,out p));
        s.Copy=Take(p);
        try{
            Guid g=s.Copy;
            byte[] buf=Encoding.Unicode.GetBytes(s.Title+"\0");
            OK(PowerWriteFriendlyName(IntPtr.Zero,ref g,IntPtr.Zero,IntPtr.Zero,buf,(uint)buf.Length));
            s.Save();
            Set(g,sleep,"29f6c1db-86da-48c5-9fdb-f2b67b1f44da",0);
            Set(g,sleep,"9d7815a6-7ee4-497e-8888-515a05f02364",0);
            Set(g,cpu,"893dee8e-2bef-41e0-89c6-b55d0929964c",5);
            Set(g,cpu,"bc5038f7-23e0-4960-96da-33abaf5935ec",compute?85u:55u);
            Set(g,cpu,"be337238-0d82-4146-a960-4f3749d470c7",0);
            OK(PowerSetActiveScheme(IntPtr.Zero,ref g));
            if(Current()!=g)throw new Exception("系统未切换到夜间计划。");
            Data.Log("Power "+s.Original+" => "+s.Copy);
            return s;
        }catch{
            if(File.Exists(Data.Journal)) Session.Recover();
            else {Guid g=s.Copy;PowerDeleteScheme(IntPtr.Zero,ref g);}
            throw;
        }
    }
    internal static void Release(Session s){
        Guid g=s.Copy,old=s.Original;
        byte[] buf=new byte[1024];uint len=(uint)buf.Length;
        uint r=PowerReadFriendlyName(IntPtr.Zero,ref g,IntPtr.Zero,IntPtr.Zero,buf,ref len);
        if(r==2 || r==1168)return;
        OK(r);
        if(Encoding.Unicode.GetString(buf,0,(int)len).TrimEnd('\0')!=s.Title) throw new Exception("计划名称不匹配，已保留。");
        if(Current()==g){OK(PowerSetActiveScheme(IntPtr.Zero,ref old));if(Current()!=old)throw new Exception("原计划恢复失败");}
        else Data.Log("current plan changed by user, preserving");
        OK(PowerDeleteScheme(IntPtr.Zero,ref g));
        Data.Log("deleted own copy "+g+"; active "+Current());
    }
}
}
