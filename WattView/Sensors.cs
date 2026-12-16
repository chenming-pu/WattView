using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: System.Reflection.AssemblyTitle("功耗监测 · WattView")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]

namespace WattView
{
    internal sealed class Sample
    {
        public DateTimeOffset Time = DateTimeOffset.Now;
        public double Cpu = double.NaN, Gpu = double.NaN;
        public double CpuMHz = double.NaN;
        public double DiskWatts = double.NaN;
        public string DiskInfo = "";
        public int CpuTemp = -1, GpuTemp = -1;
        public bool? Night = false;
        public double Sum { get { return Cpu + Gpu; } }
        public bool Valid { get { return Cpu > 0 && Cpu <= 500 && Gpu > 0 && Gpu <= 1000; } }
    }

    internal sealed class PdhQuery : IDisposable
    {
        [StructLayout(LayoutKind.Explicit, Size=16)]
        struct Result {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }
        [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr c, uint format, IntPtr kind, out Result result);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
        IntPtr query;
        public IntPtr Add(string path) {
            if(query==IntPtr.Zero && PdhOpenQuery(null,IntPtr.Zero,out query)!=0) return IntPtr.Zero;
            IntPtr handle;
            return PdhAddEnglishCounter(query,path,IntPtr.Zero,out handle)==0 ? handle : IntPtr.Zero;
        }
        public bool Collect() { return query != IntPtr.Zero && PdhCollectQueryData(query)==0; }
        public double Value(IntPtr counter) {
            Result r;
            return counter!=IntPtr.Zero && PdhGetFormattedCounterValue(counter,0x200 | 0x8000,IntPtr.Zero,out r)==0 &&
                   r.Status<=1 ? r.Value : double.NaN;
        }
        public void Dispose() {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = IntPtr.Zero;
        }
    }

    // Keep independent query state so an unavailable clock cannot interrupt power logging.
    internal sealed class RateMeter : IDisposable
    {
        readonly string path;
        readonly double maximum;
        readonly PdhQuery query=new PdhQuery();
        IntPtr counter;
        DateTime retry;
        public RateMeter(string path, double maximum) {
            this.path=path;
            this.maximum=maximum;
        }
        public double Read()
        {
            if (counter == IntPtr.Zero) {
                if (DateTime.UtcNow < retry) return double.NaN;
                counter=query.Add(path);
                if (counter==IntPtr.Zero || !query.Collect()) Reset();
                return double.NaN; // prime the rate counter
            }
            double value=query.Collect()?query.Value(counter):double.NaN;
            if(value>0 && value<=maximum) return value;
            Reset();
            return double.NaN;
        }
        void Reset() { Dispose(); retry = DateTime.UtcNow.AddSeconds(5); }
        public void Dispose() {
            query.Dispose();
            counter = IntPtr.Zero;
        }
    }

    // Keep the existing driver connection open. No subprocess or polling command.
    internal sealed class Nvidia : IDisposable
    {
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint c);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
        IntPtr gpu;
        bool opened;
        DateTime retry;
        public string Name = "NVIDIA";
        public void Read(Sample s)
        {
            if (DateTime.UtcNow < retry) return;
            try {
                if (!opened) {
                    opened = nvmlInit_v2() == 0;
                    if (!opened || nvmlDeviceGetHandleByIndex_v2(0, out gpu) != 0) { Reset(); return; }
                    var text = new StringBuilder(128);
                    if (nvmlDeviceGetName(gpu, text, 128) == 0) Name = text.ToString().Replace("NVIDIA GeForce ", "");
                }
                uint mw, temp;
                if (nvmlDeviceGetTemperature(gpu, 0, out temp) == 0 && temp < 130) s.GpuTemp = (int)temp;
                if (nvmlDeviceGetPowerUsage(gpu, out mw) == 0 && mw > 0 && mw <= 1000000)
                    s.Gpu = mw / 1000.0;
                else Reset();
            } catch (DllNotFoundException) { Reset(); }
              catch (EntryPointNotFoundException) { Reset(); }
        }
        void Reset() { Dispose(); retry = DateTime.UtcNow.AddSeconds(10); }
        public void Dispose() { if (opened) nvmlShutdown(); opened = false; }
    }

    internal sealed class Sensors : IDisposable
    {
        // The package already covers the cores. Only this channel contributes to CPU watts.
        readonly RateMeter package = new RateMeter(@"\Energy Meter(RAPL_Package0_PKG)\Power",500000);
        readonly RateMeter clock = new RateMeter(@"\Processor Information(_Total)\Actual Frequency",10000);
        readonly Nvidia nvidia = new Nvidia();
        readonly DiskMeter disks = new DiskMeter();
        DateTime nextCheck;
        public string GpuName { get { return nvidia.Name; } }
        public Sample Read()
        {
            var s = new Sample();
            s.Cpu = package.Read()/1000;
            s.CpuMHz = clock.Read();
            nvidia.Read(s);
            disks.Read(s);
            s.Night = NightStatus();
            if (DateTime.UtcNow >= nextCheck) {
                s.CpuTemp = CpuTemperature();
                if (s.CpuTemp < 0) nextCheck = DateTime.UtcNow.AddSeconds(15);
            }
            s.Time = DateTimeOffset.Now;
            return s;
        }
        // Use only the published, recent CPU package temperature. Never start HWiNFO.
        static int CpuTemperature()
        {
            try {
                using (var file = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read))
                using (var data = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read)) {
                    if (data.Capacity < 44 || data.ReadUInt32(0) != 0x53695748) return -1;
                    long pos = data.ReadUInt32(32), step = data.ReadUInt32(36), count = data.ReadUInt32(40);
                    long stamp = data.ReadInt64(12);
                    if (Math.Abs((DateTime.UtcNow - new DateTime(1970,1,1)).TotalSeconds - stamp) > 12 ||
                        step < 316 || count > 4096 || pos + step * count > data.Capacity) return -1;
                    var name = new byte[128];
                    for (int i = 0; i < count; i++, pos += step) {
                        if (data.ReadUInt32(pos) != 1) continue;
                        data.ReadArray(pos + 12, name, 0, name.Length);
                        if (Encoding.ASCII.GetString(name).Split('\0')[0] != "CPU (Tctl/Tdie)") continue;
                        double t = data.ReadDouble(pos + 284);
                        if (t > 0 && t < 130 && stamp == data.ReadInt64(12)) return (int)Math.Round(t);
                    }
                }
            } catch (IOException) {} catch (UnauthorizedAccessException) {} catch (ArgumentException) {}
            return -1;
        }

        public sealed class Journal { public string Token { get; set; } }
        static readonly string journal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                     "BedroomNight", "restore.json");
        // A stale recovery file alone does not mean the night program is active.
        internal static bool? NightStatus()
        {
            if (!File.Exists(journal)) return false;
            try {
                if (new FileInfo(journal).Length > 65536) return null;
                var state = new JavaScriptSerializer().Deserialize<Journal>(File.ReadAllText(journal));
                Guid id;
                if (state == null || !Guid.TryParseExact(state.Token, "N", out id)) return null;
                using (var watch = EventWaitHandle.OpenExisting(@"Local\BedroomNight.Watch." + state.Token,
                                                                EventWaitHandleRights.Synchronize))
                    return !watch.WaitOne(0);
            } catch (Exception) { return null; }
        }
        public void Dispose() { package.Dispose(); clock.Dispose(); nvidia.Dispose(); disks.Dispose(); }
    }
}
