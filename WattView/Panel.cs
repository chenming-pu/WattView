using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Shape = System.Windows.Shapes;
using Text = System.Windows.Controls.TextBlock;

namespace WattView
{
    internal sealed class Panel : IDisposable
    {
        internal readonly Window Win;
        readonly Settings cfg;
        readonly Ledger book;
        readonly Store store;
        readonly Sensors sensors = new Sensors();
        readonly DispatcherTimer clock = new DispatcherTimer(DispatcherPriority.Background);
        readonly List<Sample> points = new List<Sample>();
        readonly EventWaitHandle show;
        Forms.NotifyIcon tray;
        System.Drawing.Icon icon;
        Sample last;
        int ticks;
        bool dirty, disposed, movePending;
        string saveProblem = "";
        bool? nightTarget;
        DateTime nightDeadline;
        internal Action<string> NightCommand = LaunchNight;
        DateTime month;
        Point start;
        readonly string cpu;
        internal T Find<T>(string id) where T : class { return (T)Win.FindName(id); }
        Text Label(string name) { return Find<Text>(name); }
        Button Btn(string name) { return Find<Button>(name); }
        FrameworkElement El(string name) { return Find<FrameworkElement>(name); }
        void Show(string name, bool on) { El(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        static string Num(double n) { return n.ToString("0.0",CultureInfo.InvariantCulture); }
        static string W(double n) { return double.IsNaN(n) ? "—" : Num(n)+" W"; }
        static string Temp(int n) { return n < 0 ? "— °C" : n+" °C"; }
        static string GHz(double mhz) {
            return (mhz>0 && mhz<=10000 ? (mhz/1000).ToString("0.00",CultureInfo.InvariantCulture) : "—")+" GHz";
        }
        static string Span(double seconds) {
            if (seconds < 1) return "—";
            var ts = TimeSpan.FromSeconds(seconds);
            return seconds < 3600 ? ((int)ts.TotalMinutes)+" 分 "+ts.Seconds+" 秒" :
                ((int)ts.TotalHours)+" 小时 "+ts.Minutes+" 分";
        }
        string Energy(Totals t) {
            if (t.Seconds <= 0) return "—";
            double k = t.Kwh(cfg);
            return k < .1 ? (k * 1000).ToString("0.00")+" Wh" : k.ToString("0.000")+" kWh";
        }
        string Cost(Totals t) {
            if (!cfg.Rate.HasValue || t.Seconds <= 0) return "—";
            double amt = t.Kwh(cfg) * cfg.Rate.Value;
            return amt > 0 && amt < 0.01 ? "< $0.01" : "$"+amt.ToString("0.00");
        }

        internal Panel(Store store, EventWaitHandle show, bool startup)
        {
            this.store = store; this.show = show;
            cfg = store.Load<Settings>("settings.json");
            book = store.Load<Ledger>("usage.json");
            if (!cfg.Valid() || book.Days == null) throw new InvalidDataException("配置或用电记录无效。");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
                Win = (Window)XamlReader.Load(stream);
            try {
                cpu = ((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                         "ProcessorNameString", "Processor") ?? "Processor").Trim().Replace("AMD ", "").Replace(" 8-Core Processor", "");
            } catch (System.Security.SecurityException) { cpu = "Package"; }
              catch (UnauthorizedAccessException) { cpu = "Package"; }
            Label("CpuName").Text = "CPU   "+cpu.Replace("Ryzen 7 ","");
            Label("CpuName").ToolTip = cpu+"  ·  Windows Energy Meter / RAPL Package";
            Label("GpuName").ToolTip = "NVIDIA NVML  ·  显卡整板功率";
            Win.Topmost = cfg.Top;
            SetPin();
            Win.Opacity = cfg.Opacity/100;
            Btn("Pin").Click += delegate {
                cfg.Top = !cfg.Top; Win.Topmost = cfg.Top; SetPin();
                Find<CheckBox>("Top").IsChecked = cfg.Top;
                SaveSettings();
            };
            Btn("Gear").Click += delegate { if (OptionsOpen) Page("Live"); else Edit(); };
            Btn("NightToggle").Click += delegate { ToggleNight(); };
            Btn("MiniNight").Click += delegate { ToggleNight(); };
            El("OtherInfo").MouseLeftButtonUp += delegate { Edit(); };
            Find<CheckBox>("AutoOther").Click += delegate { OtherFields(); };
            Btn("Price").Click += delegate { Edit(); Find<TextBox>("Rate").Focus(); };
            Btn("Shrink").Click += delegate { Page("Compact"); };
            Btn("Hide").Click += delegate { Win.Hide(); };
            Btn("Quit").Click += delegate { Win.Close(); };
            Btn("HistoryButton").Click += delegate { History(FirstDay(DateTime.Today)); };
            Btn("Prev").Click += delegate { History(month.AddMonths(-1)); };
            Btn("Next").Click += delegate { History(month.AddMonths(1)); };
            Btn("Back").Click += delegate { Page("Live"); };
            Btn("Export").Click += delegate { Export(); };
            Btn("Cancel").Click += delegate { Page("Live"); };
            Btn("Save").Click += delegate { Apply(); };
            Find<Slider>("OpacitySlider").ValueChanged += delegate {
                double value = Find<Slider>("OpacitySlider").Value;
                Label("OpacityValue").Text = value+"%"; Win.Opacity = value/100;
            };
            Win.PreviewKeyDown += (s,e) => {
                if (e.Key==Key.Escape) { Page("Live"); e.Handled=true; }
                if (e.Key==Key.Enter && OptionsOpen) { Apply(); e.Handled=true; }
            };
            El("Header").MouseLeftButtonDown += (s,e) => {
                if (Btn("NightToggle").IsMouseOver) return;
                if (e.ClickCount==2) Page("Compact"); else Move();
            };
            foreach (var region in new[]{"Compact","Headline"}) {
                var el=El(region);
                el.MouseLeftButtonDown += (s,e) => {
                    if (region=="Compact" && Btn("MiniNight").IsMouseOver) return;
                    start=e.GetPosition(Win); movePending=true; el.CaptureMouse();
                };
                el.MouseMove += (s,e) => {
                    if (!movePending || !el.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed ||
                        (e.GetPosition(Win)-start).Length < 5) return;
                    movePending=false; el.ReleaseMouseCapture(); Move();
                };
                el.MouseLeftButtonUp += (s,e) => {
                    if (!movePending || !el.IsMouseCaptured) return;
                    movePending=false; el.ReleaseMouseCapture();
                    Page(region=="Compact" ? "Live" : "Compact");
                };
                el.LostMouseCapture += delegate { movePending=false; };
            }
            var menu = new ContextMenu();
            AddMenu(menu,"实时功耗",()=>Bring("Live"));
            AddMenu(menu,"极简模式",()=>Bring("Compact"));
            AddMenu(menu,"用电统计",()=>History(FirstDay(DateTime.Today)));
            AddMenu(menu,"假睡眠设置",()=>NightExtra("--settings"));
            AddMenu(menu,"重新点亮风扇灯",()=>NightExtra("--relight"));
            AddMenu(menu,"设置",Edit);
            AddMenu(menu,"隐藏到托盘",Win.Hide);
            AddMenu(menu,"退出",Win.Close);
            Win.ContextMenu = menu;
            Win.Loaded += delegate {
                StartTray();
                Place(cfg.Right ?? SystemParameters.WorkArea.Right-24, cfg.Y ?? SystemParameters.WorkArea.Top+54);
                clock.Interval=TimeSpan.FromSeconds(1);
                clock.Tick += delegate { Tick(); };
                Tick(); clock.Start();
            };
            Win.Closing += delegate { Dispose(); };
            Page((startup || cfg.Mini) ? "Compact" : "Live");
        }
        static void AddMenu(ContextMenu menu, string text, Action action) {
            var item = new MenuItem { Header=text };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
        }
        void StartTray() {
            icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示实时功耗",null,(s,e)=>Bring("Live"));
            menu.Items.Add("极简模式",null,(s,e)=>Bring("Compact"));
            menu.Items.Add("用电统计",null,(s,e)=>{ Bring("Live"); History(FirstDay(DateTime.Today)); });
            menu.Items.Add("假睡眠设置",null,(s,e)=>NightExtra("--settings"));
            menu.Items.Add("重新点亮风扇灯",null,(s,e)=>NightExtra("--relight"));
            menu.Items.Add("设置",null,(s,e)=>{ Bring("Live"); Edit(); });
            menu.Items.Add("退出",null,(s,e)=>Win.Close());
            tray = new Forms.NotifyIcon { Icon=icon, Text="功耗监测", ContextMenuStrip=menu, Visible=true };
            tray.MouseClick += (s,e)=> { if(e.Button == Forms.MouseButtons.Left) Bring("Live"); };
        }
        static void LaunchNight(string command) {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string exe=Path.Combine(root,"夜间模式","假睡眠.exe");
            if (!File.Exists(exe)) exe=Path.Combine(root,"假睡眠.exe");
            if (!File.Exists(exe) || System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileMinorPart<2)
                throw new InvalidOperationException("请把新版假睡眠程序和组件放回功耗监测目录。");
            var info=new System.Diagnostics.ProcessStartInfo(exe,command) {
                WorkingDirectory=Path.GetDirectoryName(exe), UseShellExecute=false, CreateNoWindow=true
            };
            using(var process=System.Diagnostics.Process.Start(info)) {
                if(process==null) throw new InvalidOperationException("未能启动假睡眠程序。");
            }
        }
        void NightNotice(string message) {
            if(tray!=null) tray.ShowBalloonTip(4000,"功耗监测 · 假睡眠",message,Forms.ToolTipIcon.Warning);
        }
        void NightExtra(string command) {
            if(nightTarget.HasValue || Sensors.NightStatus()!=false) {
                NightNotice("请先点月亮恢复日常模式，再使用这个菜单。"); return;
            }
            try { NightCommand(command); } catch(Exception ex) { NightNotice(ex.Message); }
        }
        void ToggleNight() {
            if(nightTarget.HasValue || last==null) return;
            // An unreadable journal can only request recovery, never a new blackout.
            nightTarget=last.Night==false;
            nightDeadline=DateTime.UtcNow.AddSeconds(18);
            try { NightCommand(nightTarget.Value ? "--start" : "--restore"); }
            catch(Exception ex) { nightTarget=null; NightNotice(ex.Message); }
            RefreshNight(last.Night);
        }
        void RefreshNight(bool? active) {
            if (nightTarget.HasValue && active==nightTarget) nightTarget=null;
            if (nightTarget.HasValue && DateTime.UtcNow>=nightDeadline) {
                nightTarget=null; NightNotice("切换尚未确认。请查看假睡眠窗口和运行日志。");
            }
            bool busy=nightTarget.HasValue;
            string title=busy ? (nightTarget.Value ? "开启中" : "恢复中") :
                         active==null ? "重试" : active==true ? "恢复" : "假睡眠";
            string tip=busy ? "正在切换，请稍候" : active==true ? "恢复日常模式和灯光  ·  Ctrl + Alt + F10" :
                       active==null ? "上次恢复未确认，点击重试恢复" :
                       "进入假睡眠，电脑保持运行  ·  右键可打开设置";
            Label("Mode").Text=title;
            foreach(var id in new[]{"NightToggle","MiniNight"}) {
                var btn=Btn(id);
                btn.IsEnabled=!busy;
                btn.ToolTip=tip;
                System.Windows.Automation.AutomationProperties.SetName(btn,title);
                btn.Foreground=active==null ? Brushes.Orange : (Brush)Win.Resources[active==true ? "Mint" : "Purple"];
            }
        }
        void SetPin() {
            Btn("Pin").Foreground=(Brush)Win.Resources[cfg.Top?"Mint":"Dim"];
            Btn("Pin").ToolTip=cfg.Top ? "取消置顶" : "置顶";
        }
        void Move() {
            if (Mouse.LeftButton != MouseButtonState.Pressed) return;
            Win.DragMove();
            Place(Win.Left+Win.ActualWidth, Win.Top);
            cfg.Right=Win.Left+Win.ActualWidth; cfg.Y=Win.Top;
            SaveSettings();
        }
        void Place(double right, double top) {
            Win.UpdateLayout();
            var source = PresentationSource.FromVisual(Win);
            if (source==null) return;
            var m = source.CompositionTarget.TransformToDevice;
            var bounds = Forms.Screen.FromPoint(new System.Drawing.Point((int)((right-10)*m.M11),(int)((top+10)*m.M22))).WorkingArea;
            double x = Math.Max(bounds.Left/m.M11, Math.Min(right,bounds.Right/m.M11)-Win.ActualWidth);
            double y = Math.Max(bounds.Top/m.M22, Math.Min(top,bounds.Bottom/m.M22-Win.ActualHeight));
            Win.Left=x; Win.Top=y;
        }
        void Bring(string page) {
            if (!Win.IsVisible) Win.Show();
            Page(page); Win.Activate();
        }
        bool OptionsOpen { get { return El("Options").Visibility == Visibility.Visible; } }
        internal void Page(string name) {
            double right = Win.Left + Win.ActualWidth;
            Win.Opacity = cfg.Opacity/100;
            bool mini = name=="Compact";
            bool changed = cfg.Mini != mini;
            cfg.Mini=mini;
            Show("Compact", mini); Show("Full", !mini);
            foreach (var id in new[]{"Live","Options","History"}) Show(id,id==name);
            Label("TitleText").Text = name=="Options" ? "设置" : name=="History" ? "用电统计" : "功耗监测";
            if (last!=null) Refresh(last);
            if (Win.IsLoaded) {
                Place(right,Win.Top);
                if (changed) SaveSettings();
            }
        }
        void Tick() {
            if(show!=null && show.WaitOne(0)) Bring("Live");
            Observe(sensors.Read());
        }
        internal void Observe(Sample s) {
            if (book.Append(last,s)) dirty=true;
            last=s;
            points.Add(s);
            points.RemoveAll(p=> (s.Time-p.Time).TotalSeconds>60 || p.Time>s.Time);
            if (points.Count>90) points.RemoveAt(0);
            if (++ticks%30==0) Flush();
            if (tray!=null) tray.Text = "功耗监测  ·  CPU + GPU  "+W(s.Sum)+(s.Night==true?"  ·  假睡眠":"");
            if (Win.IsVisible || !Win.IsLoaded) Refresh(s);
        }
        void Refresh(Sample s) {
            RefreshNight(s.Night);
            if (cfg.Mini) {
                Label("SmallValue").Text = s.Valid ? Math.Round(s.Sum)+" W" : "—";
                Label("SmallLabel").Text = !s.Valid ? "等待传感器" : s.Night==true ? "假睡眠 · 合计" : "CPU + GPU";
                Label("SmallCpu").Text = "CPU   "+W(s.Cpu);
                Label("SmallGpu").Text = "GPU   "+W(s.Gpu);
                Label("MiniClock").Text = GHz(s.CpuMHz);
                Label("MiniCpuTemp").Text = Temp(s.CpuTemp);
                Label("MiniGpuTemp").Text = Temp(s.GpuTemp);
                El("Compact").ToolTip = "CPU + GPU  "+W(s.Sum)+"    整机估算  "+W(cfg.Estimate(s))+
                    "\n"+Breakdown(s)+"\n单击展开，右键菜单";
                return;
            }
            string warning = saveProblem;
            if (warning=="" && !s.Valid && ticks>2) warning = "功率数据不完整，已暂停累计，正在重新连接。";
            Label("Warning").Text=warning;
            Show("Warning",warning.Length>0);
            if (OptionsOpen) {
                Label("DiskStatus").Text = double.IsNaN(s.DiskWatts) ? "SSD 数据暂缺，备用合计 "+cfg.OtherWatts+" W"
                    : "SSD 动态估算  ≈ "+W(s.DiskWatts)+"   ·   悬停查看各盘";
                Label("DiskStatus").ToolTip = "按忙闲时间与读写比例估算，每盘空闲假设 0.5 W。"+s.DiskInfo;
                return;
            }
            if (El("History").Visibility==Visibility.Visible) { UpdateHistory(); return; }
            Label("Watts").Text = s.Valid ? Num(s.Sum) : "—";
            Label("Estimate").Text = s.Valid ? "≈ "+Math.Round(cfg.Estimate(s))+" W" : "—";
            El("EstimateBlock").ToolTip = "（合计 + "+W(cfg.Other(s.DiskWatts))+"）÷ "+cfg.Efficiency+"%  ·  未接插座功率计";
            Label("OtherText").Text = !cfg.Automatic() ? "其他硬件  ·  固定估算" : double.IsNaN(s.DiskWatts) ?
                "其他硬件  ·  SSD 数据暂缺" : "其他硬件  ·  含 SSD "+W(s.DiskWatts);
            Label("OtherValue").Text = "≈ "+W(cfg.Other(s.DiskWatts))+"   ›";
            El("OtherInfo").ToolTip = Breakdown(s);
            Label("CpuPower").Text = W(s.Cpu);
            Label("CpuClock").Text = GHz(s.CpuMHz);
            Label("GpuPower").Text = W(s.Gpu);
            Label("GpuName").Text = "GPU   "+sensors.GpuName;
            Label("CpuTemp").Text = Temp(s.CpuTemp);
            Label("GpuTemp").Text = Temp(s.GpuTemp);
            El("CpuBar").Width = s.Valid ? 314*s.Cpu/s.Sum : 0;
            El("GpuBar").Width = s.Valid ? 314*s.Gpu/s.Sum : 0;
            Plot(s);
            var today = book.Day(s.Time.Date);
            Label("Energy").Text = Energy(today);
            Label("Duration").Text = "已记录  "+Span(today.Seconds);
            Btn("Price").Content = cfg.Rate.HasValue ? "电费  "+Cost(today) : "设置电价  ›";
            Label("Stamp").Text = s.Valid ? s.Time.ToString("HH:mm:ss")+"   ·   每秒更新" : "正在连接传感器";
        }
        void Plot(Sample now) {
            var valid=points.Where(p=>p.Valid).ToList();
            double low=0,high=0,avg=0;
            if (valid.Count>0) {
                low=valid.Min(p=>p.Sum); high=valid.Max(p=>p.Sum); avg=valid.Average(p=>p.Sum);
            }
            Label("Min").Text="最低  "+(valid.Count==0?"—":Math.Round(low)+" W");
            Label("Avg").Text="平均  "+(valid.Count==0?"—":Math.Round(avg)+" W");
            Label("Max").Text="最高  "+(valid.Count==0?"—":Math.Round(high)+" W");
            double floor=Math.Max(0, Math.Min(low-3,avg-15)), range=Math.Max(30,high+3-floor);
            var trace = new StreamGeometry();
            var fill = new StreamGeometry();
            var dot=El("Point");
            dot.Visibility=now.Valid?Visibility.Visible:Visibility.Hidden;
            using(var line=trace.Open())
            using(var shade=fill.Open()) {
                Sample prev=null;
                double lastX=0;
                foreach(var p in points) {
                    if (!p.Valid || (prev!=null && (p.Time-prev.Time).TotalSeconds>2.5)) {
                        if(prev!=null) shade.LineTo(new Point(lastX,82),false,false);
                        prev=null;
                        if(!p.Valid) continue;
                    }
                    double x=4+310*(1-(now.Time-p.Time).TotalSeconds/60);
                    var pt=new Point(x,76-70*(p.Sum-floor)/range);
                    if(prev==null) {
                        line.BeginFigure(pt,false,false);
                        shade.BeginFigure(new Point(x,82),true,true);
                    } else line.LineTo(pt,true,false);
                    shade.LineTo(pt,false,false);
                    if(p==now) { Canvas.SetLeft(dot,pt.X-3.5); Canvas.SetTop(dot,pt.Y-3.5); }
                    prev=p; lastX=x;
                }
                if(prev!=null) shade.LineTo(new Point(lastX,82),false,false);
            }
            trace.Freeze(); fill.Freeze();
            Find<Shape.Path>("Trace").Data = trace;
            Find<Shape.Path>("Area").Data = fill;
        }

        static DateTime FirstDay(DateTime date) { return new DateTime(date.Year,date.Month,1); }
        internal void History(DateTime date) {
            month=date;
            Page("History");
        }
        static string Average(double joules,double seconds) { return seconds > 0 ? W(joules/seconds) : "—"; }
        string lastRows="";
        void UpdateHistory() {
            Label("MonthTitle").Text=month.ToString("yyyy 年 M 月");
            Btn("Next").IsEnabled=month<FirstDay(DateTime.Today);
            Btn("Prev").IsEnabled=book.Days.Count>0 && string.CompareOrdinal(book.Days.Keys.First(),month.ToString("yyyy-MM-dd"))<0;
            var t=book.Month(month);
            Label("MonthHours").Text="监测  "+Span(t.Seconds);
            Label("MonthEnergy").Text=Energy(t);
            Label("MonthPrice").Text=cfg.Rate.HasValue ? Cost(t) : "未设电价";
            Label("NightTime").Text=Span(t.NightSeconds);
            Label("NormalTime").Text=Span(t.NormalSeconds);
            Label("NightW").Text=Average(t.NightJoules,t.NightSeconds);
            Label("NormalW").Text=Average(t.NormalJoules,t.NormalSeconds);
            Label("Diff").Text = (t.NightSeconds<=0 || t.NormalSeconds<=0) ?
                "等两种模式都有记录后显示差值。" :
                "假睡眠减正常  "+(t.NightJoules/t.NightSeconds-t.NormalJoules/t.NormalSeconds).ToString("+0.0;-0.0;0.0")+" W   ·   差异也受负载影响";
            var lines = new List<string[]>();
            for (int i=DateTime.DaysInMonth(month.Year,month.Month);i>0;i--) {
                DateTime d=month.AddDays(i-1);
                var row=book.Day(d);
                if (row.Seconds<=0) continue;
                lines.Add(new[]{d.ToString("MM/dd"),Num(row.Joules/row.Seconds)+" W",row.Kwh(cfg).ToString("0.0000"),Cost(row),
                    "合计最低 "+W(row.Low)+"   最高 "+W(row.High)+"   监测 "+Span(row.Seconds)});
            }
            string key=month.ToString("yyyyMM")+string.Join(",",lines.SelectMany(v=>v.Take(4)));
            if (key==lastRows) return;
            lastRows=key;
            var rows=Find<StackPanel>("Rows");
            rows.Children.Clear();
            if (lines.Count==0) rows.Children.Add(new Text{ Text="这个月还没有有效采样。", Margin=new Thickness(0,12,0,0) });
            foreach(var line in lines) {
                var row=new Grid{ Height=26, Width=302, ToolTip=line[4], Background=Brushes.Transparent,
                                  HorizontalAlignment=HorizontalAlignment.Left };
                for(int i=0;i<4;i++) row.Children.Add(new Text{
                    Text=line[i], FontSize=12, HorizontalAlignment=i==3 ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Margin=new Thickness((new int[]{0,70,155,0})[i],0,0,0) });
                rows.Children.Add(row);
            }
        }
        void Export() {
            var dlg=new SaveFileDialog{FileName="WattView-"+DateTime.Now.ToString("yyyyMMdd")+".csv",
                                       Filter="CSV 表格|*.csv", Title="导出全部每日记录"};
            if(dlg.ShowDialog(Win)!=true) return;
            try { book.Export(dlg.FileName,cfg); }
            catch(Exception e) { MessageBox.Show(Win,e.Message,"导出失败"); }
        }

        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName="WattView";
        static string RunCommand { get { return "\""+Forms.Application.ExecutablePath+"\" --startup"; } }
        static string StartupEntry() {
            return Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,RunName,null) as string;
        }
        string Breakdown(Sample s) {
            if (!cfg.Automatic()) return "其他硬件固定合计  "+W(cfg.OtherWatts);
            if (double.IsNaN(s.DiskWatts)) return "SSD 数据暂缺，使用备用合计  "+W(cfg.OtherWatts);
            return "主板、散热和 USB 等  "+W(cfg.BoardWatts)+"    内存  "+W(cfg.MemoryWatts)+
                "\nSSD 估算  "+W(s.DiskWatts)+"   ·   各盘明细"+s.DiskInfo;
        }
        void OtherFields() {
            bool on = Find<CheckBox>("AutoOther").IsChecked==true;
            Show("AutoPanel",on);
            Show("ManualRow",!on);
            if (Win.IsLoaded) Place(Win.Left+Win.ActualWidth,Win.Top);
        }
        internal void Edit() {
            Page("Options");
            Find<CheckBox>("AutoOther").IsChecked=cfg.Automatic();
            Find<TextBox>("Board").Text=cfg.BoardWatts.ToString(CultureInfo.InvariantCulture);
            Find<TextBox>("Memory").Text=cfg.MemoryWatts.ToString(CultureInfo.InvariantCulture);
            OtherFields();
            Find<TextBox>("Other").Text=cfg.OtherWatts.ToString(CultureInfo.InvariantCulture);
            Find<TextBox>("Efficiency").Text=cfg.Efficiency.ToString(CultureInfo.InvariantCulture);
            Find<TextBox>("Rate").Text=cfg.Rate.HasValue?cfg.Rate.Value.ToString(CultureInfo.InvariantCulture):"";
            Find<Slider>("OpacitySlider").Value=cfg.Opacity;
            Label("OpacityValue").Text=cfg.Opacity+"%";
            Find<CheckBox>("Top").IsChecked=cfg.Top;
            string entry;
            try { entry=StartupEntry(); }
            catch (System.Security.SecurityException) { entry=""; }
            catch (UnauthorizedAccessException) { entry=""; }
            Find<CheckBox>("Startup").IsChecked=entry==RunCommand;
            Find<CheckBox>("Startup").IsEnabled=entry==null || entry==RunCommand;
            Label("Invalid").Text=Find<CheckBox>("Startup").IsEnabled ? "" : "启动项不可用或已被占用，其他设置仍可保存。";
        }
        bool Number(string field, double min, double max, out double value) {
            return double.TryParse(Find<TextBox>(field).Text.Trim(), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out value) && value>=min && value<=max;
        }
        void Apply() {
            double other=cfg.OtherWatts,eff,rate=0,board=cfg.BoardWatts,ram=cfg.MemoryWatts;
            bool price=Find<TextBox>("Rate").Text.Trim()!="";
            bool auto=Find<CheckBox>("AutoOther").IsChecked==true;
            if(auto && !Number("Board",0,500,out board)) { Label("Invalid").Text="主板及外设功率范围为 0–500 W。"; return; }
            if(auto && !Number("Memory",0,100,out ram)) { Label("Invalid").Text="内存合计功率范围为 0–100 W。"; return; }
            if(!auto && !Number("Other",0,500,out other)) { Label("Invalid").Text="其他硬件功率范围为 0–500 W。"; return; }
            if(!Number("Efficiency",50,100,out eff)) { Label("Invalid").Text="电源效率范围为 50–100%。"; return; }
            if(price && !Number("Rate",0,100,out rate)) { Label("Invalid").Text="电价可留空，或填 0–100 的数字，例如 0.15。"; return; }
            try {
                bool wanted=Find<CheckBox>("Startup").IsChecked==true;
                string entry=Find<CheckBox>("Startup").IsEnabled ? StartupEntry() : null;
                if(Find<CheckBox>("Startup").IsEnabled && (entry==null || entry==RunCommand) && (entry==RunCommand)!=wanted) {
                    using(var k=Registry.CurrentUser.CreateSubKey(RunKey)) {
                        if(wanted) k.SetValue(RunName,RunCommand); else k.DeleteValue(RunName,false);
                    }
                }
                cfg.Top=Find<CheckBox>("Top").IsChecked==true;
                cfg.Opacity=Find<Slider>("OpacitySlider").Value;
                cfg.AutoOther=auto; cfg.BoardWatts=board; cfg.MemoryWatts=ram;
                cfg.OtherWatts=other; cfg.Efficiency=eff; cfg.Rate=price?(double?)rate:null;
                store.Save("settings.json",cfg);
                Win.Topmost=cfg.Top; SetPin(); Page("Live");
            } catch(Exception e) { Label("Invalid").Text="保存失败："+e.Message; }
        }
        void SaveSettings() {
            try { store.Save("settings.json",cfg); }
            catch(Exception) { saveProblem="无法保存设置，请检查本地存储。"; }
        }
        void Flush() {
            if(!dirty) return;
            try { store.Save("usage.json",book); dirty=false; saveProblem=""; }
            catch(Exception) { saveProblem="无法保存用电统计，正在重试。"; }
        }
        public void Dispose() {
            if(disposed) return;
            disposed=true;
            clock.Stop();
            Flush();
            if(tray!=null) { tray.Visible=false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); }
            if(icon!=null) icon.Dispose();
            sensors.Dispose();
        }
    }
}
