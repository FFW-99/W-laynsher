using System;
using System.IO;
using System.Windows.Media.Imaging;
using WLauncher.Core.Data;

namespace WLauncher.App
{
    /// <summary>Свои иконки сборок: картинка приводится к PNG 128x128 и хранится в папке данных лаунчера.</summary>
    internal static class IconStore
    {
        public static string Save(string instanceId, string sourceFile)
        {
            string dir = Path.Combine(Paths.Root, "icons");
            Directory.CreateDirectory(dir);
            var src = new BitmapImage();
            src.BeginInit();
            src.CacheOption = BitmapCacheOption.OnLoad;
            src.UriSource = new Uri(sourceFile);
            src.DecodePixelWidth = 128;
            src.EndInit();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            string dest = Path.Combine(dir, instanceId + "-" + DateTime.Now.Ticks + ".png");
            using (FileStream fs = File.Create(dest)) enc.Save(fs);
            return dest;
        }
    }
}
