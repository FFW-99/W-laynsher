using System;
using System.IO;
using WLauncher.Core.Data;

namespace WLauncher.Core
{
    /// <summary>Простой журнал в папке данных: помогает понять, что произошло при сбое загрузки или запуска.</summary>
    public static class Log
    {
        private static readonly object Lock = new object();

        public static string Dir { get { return Path.Combine(Paths.Root, "logs"); } }

        public static void Write(string message)
        {
            try
            {
                lock (Lock)
                {
                    Directory.CreateDirectory(Dir);
                    string file = Path.Combine(Dir, "launcher.log");
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 1024 * 1024)
                    {
                        string old = file + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(file, old);
                    }
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
