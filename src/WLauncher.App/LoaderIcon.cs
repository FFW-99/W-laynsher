using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WLauncher.App
{
    /// <summary>Простые значки загрузчиков, нарисованные вручную (не копии официальных логотипов).</summary>
    internal static class LoaderIcon
    {
        public const int BlockCount = 76;

        private static FrameworkElement Img(string path, double size)
        {
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage(new System.Uri("pack://application:,,,/" + path, System.UriKind.Absolute));
                var img = new Image { Source = bmp, Width = size, Height = size, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
            catch { return null; }
        }

        /// <summary>Значок блока для выбора иконки сборки (0..75).</summary>
        public static FrameworkElement Block(int index, double size)
        {
            return Img("blocks/b" + index.ToString("00") + ".png", size) ?? new Border { Width = size, Height = size };
        }

        public static FrameworkElement Special(string name, double size)
        {
            return Img("icons/" + name + ".png", size) ?? new Border { Width = size, Height = size };
        }

        /// <summary>Значок сборки: выбранный блок или значок загрузчика.</summary>
        public static FrameworkElement ForInstance(WLauncher.Core.Data.Instance inst, double size)
        {
            if (!string.IsNullOrEmpty(inst.CustomIcon) && System.IO.File.Exists(inst.CustomIcon))
            {
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.UriSource = new System.Uri(inst.CustomIcon);
                    bmp.EndInit();
                    var img = new Image { Source = bmp, Width = size, Height = size, Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    return img;
                }
                catch { }
            }
            if (inst.IconIndex >= 0 && inst.IconIndex < BlockCount) return Block(inst.IconIndex, size);
            return Create(inst.Loader, size);
        }

        public static FrameworkElement Create(string loader, double size)
        {
            string file = null;
            if (loader == "Fabric") file = "fabric";
            else if (loader == "Forge") file = "forge";
            else if (loader == "NeoForge") file = "neoforge";
            else if (loader != "Quilt") file = "grass";
            if (file != null)
            {
                FrameworkElement el = Img("icons/" + file + ".png", size);
                if (el != null) return el;
            }
            var canvas = new Canvas { Width = 32, Height = 32 };
            switch (loader)
            {
                case "Fabric":
                    // сложенная ткань со стежками
                    Poly(canvas, "#dbd0b4", 4, 8, 28, 4, 28, 24, 4, 28);
                    Poly(canvas, "#b9ad8c", 4, 8, 28, 4, 28, 10, 4, 14);
                    Line(canvas, "#6b6248", 8, 18, 24, 15);
                    Line(canvas, "#6b6248", 8, 23, 24, 20);
                    break;
                case "Quilt":
                    Rect(canvas, "#8a6bd1", 3, 3, 12, 12);
                    Rect(canvas, "#d16b9e", 17, 3, 12, 12);
                    Rect(canvas, "#6bb0d1", 3, 17, 12, 12);
                    Rect(canvas, "#d1c46b", 17, 17, 12, 12);
                    break;
                case "Forge":
                    // наковальня
                    Poly(canvas, "#8c8c8c", 3, 8, 29, 8, 24, 15, 19, 15, 19, 21, 25, 26, 25, 29, 7, 29, 7, 26, 13, 21, 13, 15, 8, 15);
                    Rect(canvas, "#d9792b", 3, 6, 26, 3);
                    break;
                case "NeoForge":
                    // лиса
                    Poly(canvas, "#e8772e", 3, 3, 12, 10, 20, 10, 29, 3, 28, 20, 16, 29, 4, 20);
                    Poly(canvas, "#ffffff", 9, 18, 16, 22, 23, 18, 16, 28);
                    Rect(canvas, "#222222", 10, 14, 3, 3);
                    Rect(canvas, "#222222", 19, 14, 3, 3);
                    break;
                default:
                    // Vanilla: блок травы
                    Rect(canvas, "#7a5230", 3, 3, 26, 26);
                    Rect(canvas, "#5fae3a", 3, 3, 26, 9);
                    Rect(canvas, "#4a8c2d", 6, 12, 4, 3);
                    Rect(canvas, "#4a8c2d", 17, 12, 5, 4);
                    break;
            }
            return new Viewbox { Width = size, Height = size, Child = canvas };
        }

        private static void Rect(Canvas c, string color, double x, double y, double w, double h)
        {
            var r = new Rectangle { Width = w, Height = h, Fill = Theme.Brush(color) };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            c.Children.Add(r);
        }

        private static void Poly(Canvas c, string color, params double[] pts)
        {
            var p = new Polygon { Fill = Theme.Brush(color) };
            for (int i = 0; i + 1 < pts.Length; i += 2) p.Points.Add(new Point(pts[i], pts[i + 1]));
            c.Children.Add(p);
        }

        private static void Line(Canvas c, string color, double x1, double y1, double x2, double y2)
        {
            c.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = Theme.Brush(color), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 2, 2 } });
        }
    }
}
