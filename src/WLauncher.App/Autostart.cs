using Microsoft.Win32;

namespace WLauncher.App
{
    /// <summary>Автозапуск вместе с Windows через ключ реестра текущего пользователя (права администратора не нужны).</summary>
    internal static class Autostart
    {
        private const string KeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string ValueName = "W-Launcher";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                    return k != null && k.GetValue(ValueName) != null;
            }
            catch { return false; }
        }

        public static void Set(bool on, string exe)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                if (on) k.SetValue(ValueName, "\"" + exe + "\" --background");
                else k.DeleteValue(ValueName, false);
            }
        }
    }
}
