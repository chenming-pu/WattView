using System;
using System.Runtime.InteropServices;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Windows.Forms;
[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly:System.Reflection.AssemblyTitle("假睡眠")]
[assembly:System.Reflection.AssemblyVersion("1.2.0.0")]
namespace Bedtime {
internal sealed class Reading {
    internal bool FC;
    internal int Temp=-1,Fan=-1,Watts=-1,Cpu=-1,Rpm=-1;
    internal string GpuText {get {return Temp<0?"显卡温度暂不可用":"GPU   "+Temp+" °C"+(Watts<0?"":"    "+Watts+" W")+(Fan<0?"":"    风扇 "+Fan+"%");}}
    internal string CpuText {get{return Cpu<0?"沿用 FanControl 温控":"CPU   "+Cpu+" °C"+(Rpm<0?"":"    "+Rpm+" RPM");}}
    internal static Reading Read(){
        var r=new Reading();
        foreach(var p in Process.GetProcessesByName("FanControl")){r.FC=true;p.Dispose();}
        try{
            using(var m=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read))
            using(var v=m.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                long start=v.ReadUInt32(32),stride=v.ReadUInt32(36),count=v.ReadUInt32(40);
                double age=(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds-v.ReadInt64(12);
                if(v.ReadUInt32(0)==0x53695748 && Math.Abs(age)<20 && stride>=316 && count<=4096 && start+count*stride<=v.Capacity){
                    byte[] b=new byte[128];
                    for(long i=0;i<count;i++){
                        long offset=start+i*stride;
                        v.ReadArray(offset+12,b,0,b.Length);
                        string name=Encoding.ASCII.GetString(b).Split('\0')[0];
                        double x=v.ReadDouble(offset+284);
                        if(name=="CPU (Tctl/Tdie)" && x>0 && x<130)r.Cpu=(int)Math.Round(x);
                        if((name=="CPU Fan"||name=="CPU")&&v.ReadUInt32(offset)==3 && x>=0 && x<10000)r.Rpm=(int)x;
                    }
                }
            }
        }catch{}
        try{NV.Read(r);}catch{}
        return r;
    }
}
internal static class NV {
    const string lib="nvml.dll";
    [DllImport(lib)] static extern int nvmlInit_v2();
    [DllImport(lib)] static extern int nvmlShutdown();
    [DllImport(lib)] static extern int nvmlDeviceGetHandleByIndex_v2(uint n,out IntPtr p);
    [DllImport(lib)] static extern int nvmlDeviceGetName(IntPtr p,StringBuilder name,uint len);
    [DllImport(lib)] static extern int nvmlDeviceGetTemperature(IntPtr p,uint sensor,out uint value);
    [DllImport(lib)] static extern int nvmlDeviceGetFanSpeed(IntPtr p,out uint value);
    [DllImport(lib)] static extern int nvmlDeviceGetPowerUsage(IntPtr p,out uint value);
    [DllImport(lib)] static extern int nvmlDeviceGetPowerManagementLimit(IntPtr p,out uint value);
    [DllImport(lib)] static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr p,out uint min,out uint max);
    [DllImport(lib)] static extern int nvmlDeviceSetPowerManagementLimit(IntPtr p,uint value);
    static void Ok(int n){if(n!=0)throw new Exception("NVML "+n);}
    static IntPtr Gpu(){
        IntPtr d;Ok(nvmlDeviceGetHandleByIndex_v2(0,out d));
        StringBuilder b=new StringBuilder(128);Ok(nvmlDeviceGetName(d,b,128));
        if(!b.ToString().Contains("RTX 5080"))throw new Exception("未找到预期的显卡。");
        return d;
    }
    internal static void Read(Reading r){
        Ok(nvmlInit_v2());
        try{
            var d=Gpu();uint x;
            if(nvmlDeviceGetTemperature(d,0,out x)==0)r.Temp=(int)x;
            if(nvmlDeviceGetFanSpeed(d,out x)==0)r.Fan=(int)x;
            if(nvmlDeviceGetPowerUsage(d,out x)==0)r.Watts=(int)Math.Round(x/1000.0);
        }finally{nvmlShutdown();}
    }
    internal static string EventName(string token,string type){return @"Local\BedroomNight.Limit."+token+"."+type;}
    // This process does not read settings or execute any external software.
    internal static int Limit(int pid,string token,bool compute){
        using(var host=Process.GetProcessById(pid))
        using(var ready=EventWaitHandle.OpenExisting(EventName(token,"ready")))
        using(var stop=EventWaitHandle.OpenExisting(EventName(token,"stop"))){
            if(host.HasExited || host.MainModule.FileName!=Application.ExecutablePath)return 2;
            Ok(nvmlInit_v2());
            uint old=0,target=compute?300000u:250000u,now,lo,hi;
            IntPtr d=IntPtr.Zero;bool changed=false;
            try{
                d=Gpu();
                Ok(nvmlDeviceGetPowerManagementLimit(d,out old));
                Ok(nvmlDeviceGetPowerManagementLimitConstraints(d,out lo,out hi));
                if(old<lo || old>hi || target<lo || target>hi)return 3;
                if(stop.WaitOne(0)||host.HasExited)return 4;
                if(old>target){
                    Ok(nvmlDeviceSetPowerManagementLimit(d,target));changed=true;
                    Ok(nvmlDeviceGetPowerManagementLimit(d,out now));
                    if(now!=target)return 5;
                }
                ready.Set();
                while(!stop.WaitOne(900)&& !host.HasExited){}
            }finally{
                try{
                    if(changed){
                        Ok(nvmlDeviceGetPowerManagementLimit(d,out now));
                        if(now==target){
                            Ok(nvmlDeviceSetPowerManagementLimit(d,old));
                            Ok(nvmlDeviceGetPowerManagementLimit(d,out now));
                            if(now!=old)throw new Exception("未恢复显卡功耗设置。");
                        }
                    }
                }finally{nvmlShutdown();}
            }
        }
        return 0;
    }
}
}
