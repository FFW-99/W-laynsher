using System;
using System.IO;
using System.Windows;

namespace WLauncher.App
{
    /// <summary>Показ ошибок: без консоли программа иначе молча закрывается при сбое.</summary>
    internal static class CrashReport
    {
        public static void Show(string title, string text)
        {
            string path = Path.Combine(Path.GetTempPath(), "w-launcher-error.log");
            try
            {
                File.AppendAllText(path, "[" + DateTime.Now.ToString("s") + "] " + title + ": " + text + Environment.NewLine + Environment.NewLine);
            }
            catch { }
            try
            {
                MessageBox.Show(text + "\n\nПодробности записаны в файл:\n" + path, title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }
    }
}
