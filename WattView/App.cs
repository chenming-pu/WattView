using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace WattView
{
    internal static class App
    {
        [STAThread]
        static int Main(string[] args)
        {
            const string name=@"Local\WattView.PowerMonitor.1";
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WattView");
            try {
                bool first;
                using (var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name,out first)) {
                    if(!first) { signal.Set(); return 0; }
                    var store=new Store(root);
                    var app=new Application();
                    using(var ui=new Panel(store,signal,args.Length==1 && args[0]=="--startup")) {
                        app.SessionEnding += delegate { ui.Dispose(); };
                        return app.Run(ui.Win);
                    }
                }
            } catch(Exception ex) {
                try { File.WriteAllText(Path.Combine(root,"error.txt"),ex.ToString()); } catch(IOException) {}
                MessageBox.Show("功耗监测无法继续运行。\n"+ex.Message+"\n\n数据位置："+root,"WattView",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }
    }
}
