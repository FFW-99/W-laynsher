using System;
using System.Diagnostics;
using System.IO;

namespace WLauncher.App
{
    internal static class ShellUtil
    {
        public static void OpenFolder(string dir)
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = false });
        }

        public static void OpenUrl(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}
