using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

[assembly: AssemblyTitle("快传 QuickDrop")]
[assembly: AssemblyDescription("局域网两台电脑高速文件互传桌面客户端")]
[assembly: AssemblyProduct("QuickDrop")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace QuickDrop
{
    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };

            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(
                    "程序遇到未预期错误：\n" + e.Exception.Message,
                    "QuickDrop 错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                e.Handled = true;
            };

            var win = new MainWindow();
            app.Run(win);
        }
    }
}
