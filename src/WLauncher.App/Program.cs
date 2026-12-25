using System;
using System.Threading;
using System.Windows;

namespace WLauncher.App
{
    internal static class Program
    {
        internal const string ShowEventName = "Local\\WLauncher-FFW-Show";

        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                CrashReport.Show("W-Launcher: ошибка", e.ExceptionObject == null ? "неизвестная ошибка" : e.ExceptionObject.ToString());

            // Лаунчер живёт в трее, поэтому второй экземпляр не запускаем, а показываем уже работающий.
            bool restarted = Array.IndexOf(args, "--restarted") >= 0;
            var mutex = new Mutex(false, "Local\\WLauncher-FFW-Main");
            bool owned;
            try { owned = mutex.WaitOne(restarted ? 20000 : 0); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                return;
            }

            try
            {
                bool background = Array.IndexOf(args, "--background") >= 0;
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    CrashReport.Show("W-Launcher: ошибка", e.Exception.ToString());
                    e.Handled = true;
                };
                var window = new MainWindow(background);
                window.Show();
                app.Run();
            }
            catch (Exception ex)
            {
                CrashReport.Show("W-Launcher не запустился", ex.ToString());
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }
    }
}
