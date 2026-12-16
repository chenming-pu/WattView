using System;
using System.Threading;

namespace WattView
{
    internal static class Probe
    {
        public static int Main(string[] args)
        {
            using (var sensors = new Sensors())
            using (var requested = new PdhQuery()) {
                var handle = requested.Add(@"\Processor Information(_Total)\Processor Frequency");
                requested.Collect();
                sensors.Read();
                int good = 0;
                int count=args.Length>0 && args[0]=="--long" ? 40 : 6;
                for (int i=0; i<count; i++) {
                    Thread.Sleep(1000);
                    Sample s = sensors.Read();
                    double target = requested.Collect() ? requested.Value(handle) : double.NaN;
                    Console.WriteLine("CPU actual {0:F2} MHz, requested {1:F2} MHz",s.CpuMHz,target);
                    Console.WriteLine("{0:HH:mm:ss.fff} Package {1:N2} W, {2} {3:N2} W, sum {4:N2} W, GPU {5} C, CPU {6}, night {7}",
                        s.Time, s.Cpu, sensors.GpuName, s.Gpu, s.Sum, s.GpuTemp, s.CpuTemp < 0 ? "n/a" : s.CpuTemp.ToString(), s.Night);
                    Console.WriteLine("SSD: {0:F4} W {1}",s.DiskWatts,s.DiskInfo);
                    if (s.Valid && s.CpuMHz>0 && (i<3 || !double.IsNaN(s.DiskWatts))) good++;
                }
                Console.WriteLine("Valid {0}/{1} including disk warmup",good,count);
                return good == count ? 0 : 1;
            }
        }
    }
}
