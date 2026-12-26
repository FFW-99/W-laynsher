using System;
using System.IO;
using System.Windows.Media.Imaging;
using WLauncher.Core.Data;

namespace WLauncher.App
{
    /// <summary>Свои иконки сборок: картинка приводится к PNG 128x128 и хранится в папке данных лаунчера.</summary>
    internal static class IconStore
    {
        /// <summary>Рисует значок сборки в .ico (для ярлыка), чтобы он совпадал с выбранным в лаунчере.</summary>
        public static string MakeIco(WLauncher.Core.Data.Instance inst)
        {
            string dir = Path.Combine(Paths.Root, "icons");
            Directory.CreateDirectory(dir);
            var el = LoaderIcon.ForInstance(inst, 256);
            el.Measure(new System.Windows.Size(256, 256));
            el.Arrange(new System.Windows.Rect(0, 0, 256, 256));
            el.UpdateLayout();
            var rtb = new RenderTargetBitmap(256, 256, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            byte[] png;
            using (var ms = new MemoryStream()) { enc.Save(ms); png = ms.ToArray(); }
            foreach (string old in Directory.GetFiles(dir, "shortcut-" + inst.Id + "-*.ico")) { try { File.Delete(old); } catch { } }
            string dest = Path.Combine(dir, "shortcut-" + inst.Id + "-" + DateTime.Now.Ticks + ".ico");
            using (var fs = File.Create(dest))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((short)0); bw.Write((short)1); bw.Write((short)1);
                bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((short)1); bw.Write((short)32);
                bw.Write(png.Length); bw.Write(22);
                bw.Write(png);
            }
            return dest;
        }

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
