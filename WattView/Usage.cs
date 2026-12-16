using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace WattView
{
    public sealed class Settings
    {
        public double OtherWatts { get; set; }
        public bool? AutoOther { get; set; }
        public double BoardWatts { get; set; }
        public double MemoryWatts { get; set; }
        public double Efficiency { get; set; }
        public double? Rate { get; set; }
        public bool Top { get; set; }
        public bool Mini { get; set; }
        public double Opacity { get; set; }
        public double? Right { get; set; }
        public double? Y { get; set; }
        public Settings() { OtherWatts = 35; BoardWatts = 24; MemoryWatts = 6; Efficiency = 90; Opacity = 96; Top = true; }
        // A customized v1.0 allowance takes precedence on migration.
        public bool Automatic() { return AutoOther ?? OtherWatts==35; }
        public double Other(double diskWatts) {
            return Automatic() && !double.IsNaN(diskWatts) ? BoardWatts+MemoryWatts+diskWatts : OtherWatts;
        }
        internal double Estimate(Sample s) { return (s.Sum + Other(s.DiskWatts)) * 100 / Efficiency; }
        public bool Valid() {
            return OtherWatts >= 0 && OtherWatts <= 500 && Efficiency >= 50 && Efficiency <= 100 &&
                   BoardWatts>=0 && BoardWatts<=500 && MemoryWatts>=0 && MemoryWatts<=100 &&
                   (Rate == null || (Rate >= 0 && Rate <= 100)) && Opacity >= 50 && Opacity <= 100;
        }
    }

    public sealed class Totals
    {
        public double Seconds { get; set; }
        public double Joules { get; set; }
        public double Low { get; set; }
        public double High { get; set; }
        public double NightSeconds { get; set; }
        public double NightJoules { get; set; }
        public double NormalSeconds { get; set; }
        public double NormalJoules { get; set; }
        public double DiskSeconds { get; set; }
        public double DiskJoules { get; set; }
        // Legacy rows have zero DiskSeconds. Do not invent historical disk activity.
        public double OtherJoules(Settings cfg) {
            if(!cfg.Automatic()) return cfg.OtherWatts*Seconds;
            return cfg.OtherWatts*Math.Max(0,Seconds-DiskSeconds)
                 + (cfg.BoardWatts+cfg.MemoryWatts)*DiskSeconds + DiskJoules;
        }
        public double Kwh(Settings cfg) { return (Joules + OtherJoules(cfg)) * 100 / cfg.Efficiency / 3600000; }
        public void Record(double watts, double seconds, bool? night, double disks=double.NaN)
        {
            if (seconds <= 0) return;
            if (Seconds == 0 || watts < Low) Low = watts;
            High = Math.Max(High, watts);
            Seconds += seconds;
            Joules += watts * seconds;
            if(disks>=0 && disks<100) { DiskSeconds+=seconds; DiskJoules+=disks*seconds; }
            if (night == true) { NightSeconds += seconds; NightJoules += watts * seconds; }
            if (night == false) { NormalSeconds += seconds; NormalJoules += watts * seconds; }
        }
        public void Include(Totals other)
        {
            if (other.Seconds <= 0) return;
            if (Seconds == 0 || other.Low < Low) Low = other.Low;
            High = Math.Max(High, other.High);
            Seconds += other.Seconds; Joules += other.Joules;
            DiskSeconds += other.DiskSeconds; DiskJoules += other.DiskJoules;
            NightSeconds += other.NightSeconds; NightJoules += other.NightJoules;
            NormalSeconds += other.NormalSeconds; NormalJoules += other.NormalJoules;
        }
    }

    public sealed class Ledger
    {
        public SortedDictionary<string, Totals> Days { get; set; }
        public Ledger() { Days = new SortedDictionary<string, Totals>(); }
        static string Key(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        public Totals Day(DateTime date) {
            Totals value;
            return Days.TryGetValue(Key(date), out value) ? value : new Totals();
        }
        public Totals Month(DateTime date) {
            var total = new Totals();
            string month = Key(date).Substring(0,7);
            foreach (var day in Days) if (day.Key.StartsWith(month, StringComparison.Ordinal)) total.Include(day.Value);
            return total;
        }
        void Add(DateTime day, Sample sample, double seconds, bool? night) {
            if (seconds <= 0) return;
            var total = Day(day);
            total.Record(sample.Sum, seconds, night, sample.DiskWatts);
            Days[Key(day)] = total;
        }
        // Both meters already report averages for the interval ending at the sample.
        // Use elapsed UTC seconds, splitting at the local day boundary. Skip gaps.
        internal bool Append(Sample previous, Sample current) {
            if (previous == null || !previous.Valid || !current.Valid) return false;
            double seconds = (current.Time - previous.Time).TotalSeconds;
            if (seconds <= 0 || seconds > 3) return false;
            bool? night = current.Night == previous.Night ? current.Night : null;
            if (current.Time.Date != previous.Time.Date) {
                double after = Math.Min(seconds, current.Time.TimeOfDay.TotalSeconds);
                Add(previous.Time.Date, current, seconds - after, night);
                seconds = after;
            }
            Add(current.Time.Date, current, seconds, night);
            return true;
        }
        public void Export(string filename, Settings cfg) {
            using (var w = new StreamWriter(filename, false, new UTF8Encoding(true))) {
                w.WriteLine("日期,监测秒数,合计最低W,合计平均W,合计最高W,CPU和GPU合计kWh,整机估算kWh,估算电费USD,正常秒数,正常合计均值W,假睡眠秒数,假睡眠合计均值W,其他硬件估算均值W,效率百分比,每度USD,SSD有效秒数,SSD估算均值W,启用动态估算,主板散热及USB估值W,内存估值W,固定备用W");
                foreach (var row in Days) {
                    var t = row.Value;
                    if (t.Seconds <= 0) continue;
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0},{1:F2},{2:F2},{3:F2},{4:F2},{5:F7},{6:F7},{7:F5},{8:F2},{9:F2},{10:F2},{11:F2},{12:F3},{13},{14},{15:F2},{16:F3},{17},{18},{19},{20}",
                        row.Key,t.Seconds,t.Low,t.Joules/t.Seconds,t.High,t.Joules/3600000,t.Kwh(cfg),t.Kwh(cfg)*cfg.Rate,
                        t.NormalSeconds,t.NormalSeconds>0 ? (double?)(t.NormalJoules/t.NormalSeconds) : null,
                        t.NightSeconds,t.NightSeconds>0 ? (double?)(t.NightJoules/t.NightSeconds) : null,
                        t.OtherJoules(cfg)/t.Seconds,cfg.Efficiency,cfg.Rate,t.DiskSeconds,
                        t.DiskSeconds>0 ? (double?)(t.DiskJoules/t.DiskSeconds) : null,
                        cfg.Automatic()?"是":"否",cfg.BoardWatts,cfg.MemoryWatts,cfg.OtherWatts));
                }
            }
        }
    }

    internal sealed class Store
    {
        readonly string folder;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public Store(string folder) { this.folder = folder; Directory.CreateDirectory(folder); }
        public T Load<T>(string file) where T : class, new() {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path)) return new T();
            var value = json.Deserialize<T>(File.ReadAllText(path));
            if (value == null) throw new InvalidDataException(path);
            return value;
        }
        public void Save(string file, object value) {
            string path = Path.Combine(folder, file), tmp = path + ".tmp";
            File.WriteAllText(tmp, json.Serialize(value), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }
    }
}
