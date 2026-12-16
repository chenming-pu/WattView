using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;

namespace WattView
{
    internal static class Tests
    {
        static int count;
        static void Check(bool value,string message) {
            if(!value) throw new Exception("FAIL: "+message);
            Console.WriteLine("PASS "+message); count++;
        }
        static void Near(double a,double b,string message) { Check(Math.Abs(a-b)<.00001,message); }
        static Sample At(DateTimeOffset when, double cpu, bool? night) {
            return new Sample { Time=when,Cpu=cpu,Gpu=50,GpuTemp=54,Night=night };
        }
        static void Render(Panel p,string mode) {
            var root=(FrameworkElement)p.Win.Content;
            root.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            root.Arrange(new Rect(root.DesiredSize));
            root.UpdateLayout();
            int w=(int)Math.Ceiling(root.ActualWidth),h=(int)Math.Ceiling(root.ActualHeight);
            Check(w>=250 && w<=360 && h>=45 && h<570,mode+" size "+w+" x "+h);
            var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var fs=File.Create("out/"+mode+".png")) encoder.Save(fs);
        }
        [STAThread]
        public static int Main() {
            try {
                var a=new DateTimeOffset(2026,12,31,23,59,59,TimeSpan.FromHours(-5));
                var book=new Ledger();
                Sample prev=At(a,50,false);
                Check(!book.Append(null,prev),"no startup backfill");
                var cur=At(a.AddSeconds(2),50,false);
                Check(book.Append(prev,cur),"valid pair");
                Near(book.Month(a.Date).Joules,100,"midnight prior month");
                Near(book.Month(cur.Time.Date).Joules,100,"midnight new month");
                Check(!book.Append(prev,At(a.AddHours(3),50,false)),"sleep gap");
                Check(!book.Append(cur,prev),"backward clock");
                Check(!book.Append(prev,At(a.AddSeconds(1),double.NaN,false)),"lost sensor");
                Check(!book.Append(prev,At(a.AddSeconds(1),0,false)),"zero sensor");
                var next=At(a.AddSeconds(3),10,true);
                book.Append(cur,next);
                book.Append(next,At(a.AddSeconds(4),10,true));
                var t=book.Day(cur.Time.Date);
                Near(t.Seconds,3,"valid seconds");
                Near(t.Low,60,"low");
                Near(t.High,100,"high");
                Near(t.NormalSeconds,1,"exclude mode transition");
                Near(t.NightJoules,60,"night energy");
                var cfg=new Settings {Rate=.15};
                Near(cfg.Estimate(prev),150,"fallback wall model");
                var drives=DiskMeter.Drives;
                Near(drives[0].Estimate(100.03,0,0),.5,"clamp slightly high idle");
                Near(drives[0].Estimate(0,100,0),7.6,"9100 read");
                Near(drives[1].Estimate(0,0,100),5.7,"980 write");
                Near(drives[2].Estimate(50,50,50),1.85,"SN530 half busy mixed");
                Check(double.IsNaN(drives[0].Estimate(double.NaN,1,0)),"invalid counter fallback");
                Check(DiskMeter.Match("Samsung SSD 9100 PRO 1TB")==0 &&
                      DiskMeter.Match("Samsung SSD 980 PRO with Heatsink 1TB")==1 &&
                      DiskMeter.Match("WDC PC SN530 SDBPNPZ-1T00-1006")==2 &&
                      DiskMeter.Match("Samsung SSD 980 PRO 2TB")==-1,"drive identification");
                var dynamicSample=At(a.AddSeconds(2),50,false);
                dynamicSample.DiskWatts=1.5;
                Near(cfg.Estimate(dynamicSample),131.5/.90,"dynamic allowance without double counting");
                var combined=new Ledger();
                combined.Append(prev,dynamicSample);
                Near(combined.Day(a.Date).DiskJoules,1.5,"split disk energy across days");
                var day=combined.Day(cur.Time.Date);
                day.Record(100,1,false);
                Near(day.OtherJoules(cfg),66.5,"mixed legacy and new intervals");
                Near(combined.Month(cur.Time.Date).OtherJoules(cfg),66.5,"aggregate monthly extras");
                cfg.AutoOther=false;
                Near(day.OtherJoules(cfg),70,"manual mode");
                cfg.AutoOther=null;
                var js=new System.Web.Script.Serialization.JavaScriptSerializer();
                var legacy=js.Deserialize<Settings>("{\"OtherWatts\":38,\"Efficiency\":91,\"Opacity\":80,\"Rate\":0.162}");
                Check(!legacy.Automatic() && legacy.MemoryWatts==6 && legacy.Rate==.162 && legacy.Opacity==80,"migrate customized manual value");
                var stock=js.Deserialize<Settings>("{\"OtherWatts\":35,\"Efficiency\":90}");
                Check(stock.Automatic() && stock.BoardWatts==24 && stock.Other(double.NaN)==35,"enable dynamic on prior defaults");
                var hour=new Totals();
                hour.Record(100,3600,false);
                Near(hour.Kwh(cfg),.15,"watt hours");
                Near((hour.Kwh(cfg)*cfg.Rate).Value,.0225,"cost");
                var store=new Store("out/test-"+Guid.NewGuid().ToString("N"));
                store.Save("settings.json",cfg);
                store.Save("usage.json",book);
                store.Save("usage.json",book);
                var copy=store.Load<Ledger>("usage.json");
                Near(copy.Day(cur.Time.Date).Joules,220,"atomic file roundtrip");
                Near(store.Load<Settings>("settings.json").Rate.Value,.15,"preferences");
                book.Export("out/test.csv",new Settings());
                string[] lines=File.ReadAllLines("out/test.csv");
                Check(lines.Length==3 && lines[1].Split(',')[7]=="","CSV leaves unknown rate blank");

                new Application();
                using(var p=new Panel(store,null,false)) {
                    var now=DateTimeOffset.Now;
                    for(int i=0;i<=60;i++) {
                        var sample=At(now.AddSeconds(i-60),50+Math.Sin(i)*7+20*Math.Pow(Math.Cos(i*.2),10),i<20);
                        sample.CpuMHz=5121.2;
                        sample.DiskWatts=1.6;
                        p.Observe(sample);
                    }
                    Render(p,"Live");
                    var toggle=p.Find<Button>("NightToggle");
                    var mini=p.Find<Button>("MiniNight");
                    var header=p.Find<Grid>("Header");
                    Check(toggle.TransformToAncestor(header).Transform(new Point(toggle.ActualWidth,0)).X <
                          p.Find<Button>("Pin").TransformToAncestor(header).Transform(new Point(0,0)).X, "night button clears window controls");
                    string command="";
                    p.NightCommand=arg=>command+=arg;
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="--start" && !mini.IsEnabled && !toggle.IsEnabled,"start once even for double click");
                    var night=At(now.AddMilliseconds(100),50,true);
                    night.CpuMHz=5121.2;
                    p.Observe(night);
                    Check(mini.IsEnabled && p.Find<TextBlock>("Mode").Text=="恢复","active mode shows restore");
                    Render(p,"Active");
                    p.Page("Compact");
                    Render(p,"MiniActive");
                    mini.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="--start--restore" && !toggle.IsEnabled,"mini restores");
                    var normal=At(now.AddMilliseconds(200),50,false);
                    normal.CpuMHz=5121.2;
                    p.Observe(normal);
                    Check(toggle.IsEnabled && p.Find<TextBlock>("Mode").Text=="假睡眠","restore confirmed");
                    p.Page("Live");
                    Check(p.Find<TextBlock>("CpuClock").Text=="5.12 GHz","actual MHz to GHz");
                    p.Page("Compact");Render(p,"Mini");
                    Check(p.Find<TextBlock>("MiniClock").Text=="5.12 GHz","mini shows latest reading");
                    var change=At(now.AddSeconds(1),50,false);
                    change.CpuMHz=4798.9;
                    p.Observe(change);
                    Check(p.Find<TextBlock>("MiniClock").Text=="4.80 GHz","mini clock updates and rounds");
                    p.Observe(At(now.AddSeconds(2),50,false));
                    Check(p.Find<TextBlock>("MiniClock").Text=="— GHz" && p.Find<TextBlock>("SmallValue").Text=="100 W","mini clears stale clock without losing power");
                    p.Page("Live");
                    Check(p.Find<TextBlock>("CpuClock").Text=="— GHz" && p.Find<TextBlock>("Watts").Text=="100.0","missing clock keeps total");
                    var recovered=At(now.AddSeconds(3),50,false);
                    recovered.CpuMHz=5049;
                    p.Observe(recovered);
                    Check(p.Find<TextBlock>("CpuClock").Text=="5.05 GHz","clock recovers");
                    p.History(new DateTime(now.Year,now.Month,1));Render(p,"History");
                    p.Edit();Render(p,"Settings");
                    p.Page("Live");
                    p.Observe(At(now.AddSeconds(4),double.NaN,false));
                    Check(p.Find<TextBlock>("Watts").Text=="—" && p.Find<TextBlock>("Estimate").Text=="—","no partial total");
                    p.Observe(At(now.AddSeconds(5),50,null));
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="--start--restore--restore","unreadable status requests recovery only");
                }
                Console.WriteLine(count+" checks passed");
                return 0;
            } catch(Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
