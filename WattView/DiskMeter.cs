using System;
using System.Collections.Generic;
using System.Management;
using System.Text;
using System.Threading.Tasks;

namespace WattView
{
    // Rated active watts are drive-specific. Idle watts and the interpolation
    // are model assumptions, not values reported by a power sensor.
    internal sealed class DiskMeter : IDisposable
    {
        internal sealed class Profile
        {
            public readonly string Name;
            public readonly double ReadW, WriteW;
            public Profile(string name, double read, double write) {
                Name=name; ReadW=read; WriteW=write;
            }
            public double Estimate(double idlePct, double read, double write) {
                if (double.IsNaN(idlePct) || idlePct<0 || idlePct>110 ||
                    !(read>=0 && write>=0) || double.IsInfinity(read+write)) return double.NaN;
                double active=read+write>0 ? (read*ReadW+write*WriteW)/(read+write) : (ReadW+WriteW)/2;
                return IdleW + (active-IdleW)*Math.Max(0,1-idlePct/100);
            }
        }
        internal const double IdleW=0.5;
        internal static readonly Profile[] Drives={
            new Profile("9100 PRO",7.6,7.2),
            new Profile("980 PRO",6.2,5.7),
            new Profile("SN530",3.5,2.9)
        };
        internal static int Match(string model) {
            string m=model.ToUpperInvariant();
            if(m.Contains("SAMSUNG") && m.Contains("1TB")) {
                if(m.Contains("9100 PRO")) return 0;
                if(m.Contains("980 PRO")) return 1;
            }
            return m.Contains("SN530") && m.Contains("1T00") ? 2 : -1;
        }
        // Correlate the Windows physical disk index with each counter instance.
        // Never assume the same drive letters or ordering after a restart.
        static string[] Discover() {
            try {
                var ids=new Dictionary<int,int>();
                var instances=new string[Drives.Length];
                using(var search=new ManagementObjectSearcher("SELECT Index, Model FROM Win32_DiskDrive"))
                using(var rows=search.Get()) {
                    foreach(ManagementObject row in rows) using(row) {
                        int i=Match(Convert.ToString(row["Model"]));
                        if(i<0) continue;
                        if(ids.ContainsValue(i)) return null;
                        ids[Convert.ToInt32(row["Index"])]=i;
                    }
                }
                if(ids.Count!=Drives.Length) return null;
                using(var search=new ManagementObjectSearcher("SELECT Name FROM Win32_PerfRawData_PerfDisk_PhysicalDisk"))
                using(var rows=search.Get()) {
                    foreach(ManagementObject row in rows) using(row) {
                        string name=Convert.ToString(row["Name"]);
                        int n,i;
                        if(int.TryParse(name.Split(' ')[0],out n) && ids.TryGetValue(n,out i))
                            instances[i]=name;
                    }
                }
                return Array.IndexOf(instances,null)<0 ? instances : null;
            } catch(Exception) { return null; }
        }
        readonly PdhQuery counters=new PdhQuery();
        readonly IntPtr[,] handles=new IntPtr[Drives.Length,3];
        Task<string[]> pending;
        bool active;
        int misses;
        DateTime retry;
        static readonly string[] names={"% Idle Time","Disk Read Bytes/sec","Disk Write Bytes/sec"};
        void Retry() { Dispose(); retry=DateTime.UtcNow.AddMinutes(1); }
        // A single anomalous interval should only lose that sample. Re-enumerate
        // after repeated counter errors. Back off if the physical disks are absent.
        void Miss(Sample sample,string reason) {
            sample.DiskInfo=reason;
            if (++misses>=3) { Dispose(); misses=0; retry=DateTime.UtcNow.AddSeconds(2); }
        }
        public void Read(Sample sample) {
            if (!active) {
                if (DateTime.UtcNow < retry) return;
                if (pending==null) { pending=Task.Run(new Func<string[]>(Discover)); return; }
                if (!pending.IsCompleted) return;
                var instances=pending.Result;
                pending=null;
                if(instances==null) { Retry(); return; }
                for(int i=0;i<Drives.Length;i++) for(int j=0;j<3;j++) {
                    handles[i,j]=counters.Add(@"\PhysicalDisk("+instances[i]+@")\"+names[j]);
                    if(handles[i,j]==IntPtr.Zero) { Retry(); return; }
                }
                if(!counters.Collect()) { Retry(); return; }
                active=true;
                return;
            }
            if(!counters.Collect()) { Miss(sample,"PDH collection failed"); return; }
            double total=0;
            var info=new StringBuilder();
            for(int i=0;i<Drives.Length;i++) {
                double idle=counters.Value(handles[i,0]);
                double read=counters.Value(handles[i,1]), write=counters.Value(handles[i,2]);
                double w=Drives[i].Estimate(idle,read,write);
                if(double.IsNaN(w)) { Miss(sample,Drives[i].Name+" idle="+idle+" read="+read+" write="+write); return; }
                total+=w;
                info.AppendFormat("\n{0}   忙碌 {1:0.#}%   ≈ {2:0.00} W",Drives[i].Name,Math.Max(0,100-idle),w);
            }
            misses=0;
            sample.DiskWatts=total;
            sample.DiskInfo=info.ToString();
        }
        public void Dispose() { active=false; counters.Dispose(); }
    }
}
