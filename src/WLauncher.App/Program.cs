using System;
using System.Windows;

namespace WLauncher.App
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                CrashReport.Show("w-Launcher: ошибка", e.ExceptionObject == null ? "неизвестная ошибка" : e.ExceptionObject.ToString());
            try
            {
                var app = new Application();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    CrashReport.Show("w-Launcher: ошибка", e.Exception.ToString());
                    e.Handled = true;
                };
                app.Run(new MainWindow());
            }
            catch (Exception ex)
            {
                CrashReport.Show("w-Launcher не запустился", ex.ToString());
            }
        }
    }
}
