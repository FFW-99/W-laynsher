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
            // Голова Стива 8x8 пикселей.
            string[] rows =
            {
                "HHHHHHHH",
                "HHHHHHHH",
                "HSSSSSSH",
                "SSSSSSSS",
                "SWBSSBWS",
                "SSSNNSSS",
                "SSBBBBSS",
                "SSBSSBSS"
            };
            var c = new Canvas { Width = 8, Height = 8 };
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    string col;
                    switch (rows[y][x])
                    {
                        case 'H': col = "#4a3220"; break;
                        case 'W': col = "#ffffff"; break;
                        case 'B': col = y == 4 ? "#3b3b9c" : "#6b4630"; break;
                        case 'N': col = "#9a6a4c"; break;
                        default: col = "#b88a68"; break;
                    }
                    Px(c, col, x, y, 1, 1);
                }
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
