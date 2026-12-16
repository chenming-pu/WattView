using System;
using System.Threading;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;

namespace Bedtime {
internal static class Lights {
    static readonly string Folder=Path.Combine(Application.StartupPath,"组件");
    static readonly string Exe=Path.Combine(Folder,@"OpenRGB\OpenRGB.exe");
    internal static bool Installed {get{return File.Exists(Exe);}}
    const string Model="Gigabyte GeForce RTX 5080 Aero OC";
    static string Hash(string file){
        using(var s=File.OpenRead(file))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
    }
    const string Board="ASUS TUF GAMING B650E-E WIFI";
    internal static void Card(bool off){RunRGB(false,off?"Static --color 000000 --brightness 0":"Static --color FFFFFF --brightness 100");}
    internal static void BoardOff(){RunRGB(true,"Off");}
    internal static void BoardOn(){RunRGB(true,"Static --color FFFFFF");}
    internal static void BoardBlue(){RunRGB(true,"Static --color 002060");}
    static void RunRGB(bool board,string mode){
        if(!Installed)throw new InvalidOperationException("灯控组件未安装。可用 OpenRGB 便携包重新构建。");
        string exe=Exe,config=Path.Combine(Folder,board?"board-only.json":"gpu-only.json");
        string model=board?Board:Model;
        if(Hash(exe)!="E26AE71162795A8ABCFB90C05C1572A00BA06CA63B886ACA57392A0138963B1E" ||
           Hash(config)!=(board?"65769FFE4C1FC542C73806B52CB12CA7AC57E5696F33D087E3111D5645DA0FD4":"3486E02A359170425F5FDD9191B8F9AB6025148DB605788D7122E442A35BCCAB"))
            throw new Exception("灯光组件或设备清单已更改。");
        string dir=Path.Combine(Data.Root,board?"Board":"Card");
        Directory.CreateDirectory(dir);
        File.Copy(config,Path.Combine(dir,"OpenRGB.json"),true);
        string logdir=Path.Combine(dir,"logs");
        if(Directory.Exists(logdir))
            foreach(string f in Directory.GetFiles(logdir,"OpenRGB_*.log"))File.Delete(f);
        // Create the three header sizes locally. OpenRGB stores machine-specific
        // USB paths and serial numbers in Configuration.json. Never ship that file.
        string select=" --device "+Data.Q(model);
        string setup=board && !File.Exists(Path.Combine(dir,"Configuration.json"))
            ? select+" --zone 0 --size 120 --zone 1 --size 120 --zone 2 --size 120" : "";
        string args="--noautoconnect --config "+Data.Q(dir)+setup+select+" --mode "+mode;
        var psi=new ProcessStartInfo(exe,args){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        using(Process p=Process.Start(psi)){
            if(!p.WaitForExit(4500)){p.Kill();throw new Exception("灯光程序超时");}
            if(p.ExitCode!=0) throw new Exception("OpenRGB "+p.ExitCode);
        }
        string[] found=Directory.GetFiles(logdir,"OpenRGB_*.log").SelectMany(File.ReadAllLines).Where(x=>x.Contains("Registering RGB controller")).ToArray();
        if(found.Length!=1||!found[0].Contains(model))throw new Exception("未能单独识别 "+model);
        Data.Log("OpenRGB single device exit=0 "+model+" "+mode);
    }
}

[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]internal class AudioEnum{}
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioList{
    void EnumAudioEndpoints(int f,uint m,out IntPtr p);
    void GetDefaultAudioEndpoint(int f,int role,out IDevice d);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice dev);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevice{
    void Activate(ref Guid iid,uint ctx,IntPtr par,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
    void OpenPropertyStore(uint m,out IntPtr p);
    void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
}
[ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVolume{
    void RegisterControlChangeNotify(IntPtr p);void UnregisterControlChangeNotify(IntPtr p);
    void GetChannelCount(out uint n);void SetMasterVolumeLevel(float v,IntPtr ctx);
    void SetMasterVolumeLevelScalar(float v,IntPtr ctx);void GetMasterVolumeLevel(out float v);
    void GetMasterVolumeLevelScalar(out float v);void SetChannelVolumeLevel(uint i,float v,IntPtr ctx);
    void SetChannelVolumeLevelScalar(uint i,float v,IntPtr ctx);void GetChannelVolumeLevel(uint i,out float v);
    void GetChannelVolumeLevelScalar(uint i,out float v);void SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,IntPtr ctx);
    void GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
}
internal static class Sound {
    static IVolume Volume(IDevice d){Guid iid=typeof(IVolume).GUID;object o;d.Activate(ref iid,23,IntPtr.Zero,out o);return (IVolume)o;}
    internal static void Mute(Session s){
        IDevice dev;((IAudioList)new AudioEnum()).GetDefaultAudioEndpoint(0,1,out dev);
        bool muted;var v=Volume(dev);v.GetMute(out muted);Data.Log("initial muted="+muted);
        if(muted)return;
        string id;dev.GetId(out id);s.AudioId=id;s.Save();
        v.SetMute(true,IntPtr.Zero);v.GetMute(out muted);if(!muted)throw new Exception("无法启用静音");Data.Log("muted");
    }
    internal static void Restore(string id){
        IDevice dev;((IAudioList)new AudioEnum()).GetDevice(id,out dev);
        var v=Volume(dev);bool muted;v.GetMute(out muted);if(muted)v.SetMute(false,IntPtr.Zero);
        v.GetMute(out muted);if(muted)throw new Exception("无法取消静音");Data.Log("audio restored");
    }
}
}
