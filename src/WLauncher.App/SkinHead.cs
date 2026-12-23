using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace WLauncher.App
{
    /// <summary>Голова скина (лицо + второй слой) в пиксельном виде; без скина рисуется простая голова по умолчанию.</summary>
    internal static class SkinHead
    {
        public static FrameworkElement Create(string skinFile, double size)
        {
            if (!string.IsNullOrEmpty(skinFile) && File.Exists(skinFile))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(skinFile);
                    bmp.EndInit();
                    var grid = new Grid { Width = size, Height = size };
                    grid.Children.Add(Part(bmp, 8, 8, size));
                    if (bmp.PixelHeight >= 64) grid.Children.Add(Part(bmp, 40, 8, size * 1.0));
                    return grid;
                }
                catch { }
            }
            return Default(size);
        }

        private static Image Part(BitmapSource src, int x, int y, double size)
        {
            var img = new Image
            {
                Source = new CroppedBitmap(src, new Int32Rect(x, y, 8, 8)),
                Width = size,
                Height = size,
                Stretch = Stretch.Fill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            return img;
        }

        private static FrameworkElement Default(double size)
        {
            var c = new Canvas { Width = 8, Height = 8 };
            Px(c, "#c69a77", 0, 0, 8, 8);
            Px(c, "#3b2a1a", 0, 0, 8, 2);
            Px(c, "#3b2a1a", 0, 2, 1, 1);
            Px(c, "#3b2a1a", 7, 2, 1, 1);
            Px(c, "#ffffff", 1, 4, 2, 1);
            Px(c, "#ffffff", 5, 4, 2, 1);
            Px(c, "#3a3a8c", 2, 4, 1, 1);
            Px(c, "#3a3a8c", 5, 4, 1, 1);
            Px(c, "#8a5a3c", 3, 5, 2, 1);
            Px(c, "#7a4a30", 2, 6, 4, 1);
            return new Viewbox { Width = size, Height = size, Child = c };
        }

        private static void Px(Canvas c, string color, double x, double y, double w, double h)
        {
            var r = new Rectangle { Width = w, Height = h, Fill = Theme.Brush(color) };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            c.Children.Add(r);
        }
    }
}
