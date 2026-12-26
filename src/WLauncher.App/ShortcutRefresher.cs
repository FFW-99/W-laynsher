using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace WLauncher.App
{
    /// <summary>
    /// После обновления через лаунчер ярлыки остаются старыми. Здесь они перезаписываются:
    /// новое имя «W-Launcher» и новая иконка. Старые ярлыки «w-Launcher» удаляются.
    /// </summary>
    internal static class ShortcutRefresher
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

        public static void Refresh(string exe)
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "w-Launcher");
                bool changed = false;
                changed |= Fix(Path.Combine(desktop, "w-Launcher.lnk"), Path.Combine(desktop, "W-Launcher.lnk"), exe);
                changed |= Fix(Path.Combine(desktop, "W-Launcher.lnk"), Path.Combine(desktop, "W-Launcher.lnk"), exe);
                changed |= Fix(Path.Combine(menu, "w-Launcher.lnk"), Path.Combine(menu, "W-Launcher.lnk"), exe);
                changed |= Fix(Path.Combine(menu, "W-Launcher.lnk"), Path.Combine(menu, "W-Launcher.lnk"), exe);
                changed |= Fix(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "w-Launcher.lnk"),
                               Path.Combine(menu, "W-Launcher.lnk"), exe);
                if (changed) SHChangeNotify(0x00002000, 0x1000, IntPtr.Zero, IntPtr.Zero); // SHCNE_UPDATEDIR-free: только мягкое обновление
            }
            catch { }
        }

        /// <summary>Создаёт ярлык (на рабочем столе или в меню «Пуск») с аргументами запуска.</summary>
        public static void Create(string lnkPath, string exe, string args, string description, string iconPath = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe));
            link.SetIconLocation(iconPath ?? exe, 0);
            link.SetDescription(description);
            if (!string.IsNullOrEmpty(args)) link.SetArguments(args);
            ((IPersistFile)link).Save(lnkPath, false);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        private static bool Fix(string oldPath, string newPath, string exe)
        {
            if (!File.Exists(oldPath)) return false;
            // Ярлык с правильным именем не трогаем: перезапись сбрасывает положение значков на рабочем столе.
            if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase) && File.Exists(newPath))
            {
                try
                {
                    var existing = (IShellLinkW)new ShellLink();
                    ((IPersistFile)existing).Load(newPath, 0);
                    var sb = new StringBuilder(520);
                    existing.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                    if (string.Equals(sb.ToString(), exe, StringComparison.OrdinalIgnoreCase)) return false;
                }
                catch { }
            }
            try
            {
                string dir = Path.GetDirectoryName(newPath);
                Directory.CreateDirectory(dir);
                if (!string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
                    File.Delete(oldPath);
                var link = (IShellLinkW)new ShellLink();
                link.SetPath(exe);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe));
                link.SetIconLocation(exe, 0);
                link.SetDescription("W-Launcher");
                ((IPersistFile)link).Save(newPath, false);
                return true;
            }
            catch { return false; }
        }
    }
}
