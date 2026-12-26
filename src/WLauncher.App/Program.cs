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
            string playId = null;
            foreach (string a in args)
            {
                if (a.StartsWith("--wait-pid=", StringComparison.Ordinal))
                {
                    // После обновления дожидаемся закрытия старой версии, а если она зависла — закрываем принудительно.
                    int pid;
                    if (int.TryParse(a.Substring(11), out pid))
                    {
                        try
                        {
                            var old = System.Diagnostics.Process.GetProcessById(pid);
                            if (!old.WaitForExit(8000)) { old.Kill(); old.WaitForExit(5000); }
                        }
                        catch { }
                    }
                }
                else if (a.StartsWith("--play=", StringComparison.Ordinal)) playId = a.Substring(7);
            }
            var mutex = new Mutex(false, "Local\\WLauncher-FFW-Main");
            bool owned;
            try { owned = mutex.WaitOne(restarted ? 20000 : 0); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                if (playId != null)
                {
                    try { System.IO.File.WriteAllText(System.IO.Path.Combine(WLauncher.Core.Data.Paths.Root, "play.request"), playId); } catch { }
                }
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
                var window = new MainWindow(background, playId);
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
