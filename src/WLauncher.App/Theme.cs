using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace WLauncher.App
{
    /// <summary>Тёмная блочная тема в духе официального лаунчера Minecraft.</summary>
    internal static class Theme
    {
        public static readonly Brush Background = Brush("#1b1b1b");
        public static readonly Brush Panel = Brush("#262626");
        public static readonly Brush PanelLight = Brush("#333333");
        public static readonly Brush Border = Brush("#0d0d0d");
        public static readonly Brush Text = Brush("#f2f2f2");
        public static readonly Brush TextDim = Brush("#a8a8a8");
        public static readonly Brush Accent = Brush("#8cd15a");
        public const string Green = "#3c8527";
        public const string GreenHover = "#4ca435";
        public const string Gray = "#4a4a4a";
        public const string GrayHover = "#5e5e5e";
        public const string Red = "#8a2f2f";
        public const string RedHover = "#a94040";

        public static SolidColorBrush Brush(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        /// <summary>Плоская «блочная» кнопка с тёмной рамкой и подсветкой при наведении.</summary>
        public static Button Button(string text, string bg, string hover, double fontSize = 14, bool bold = true)
        {
            var b = new Button
            {
                Content = text,
                Foreground = Brushes.White,
                FontSize = fontSize,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Cursor = Cursors.Hand,
                Background = Brush(bg),
                BorderBrush = Border,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(14, 6, 14, 6)
            };

            var bd = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            bd.Name = "bd";
            bd.SetBinding(System.Windows.Controls.Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            bd.SetBinding(System.Windows.Controls.Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            bd.SetBinding(System.Windows.Controls.Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            bd.SetBinding(System.Windows.Controls.Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            var t = new ControlTemplate(typeof(Button)) { VisualTree = bd };
            var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, Brush(hover), "bd"));
            t.Triggers.Add(over);
            var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            off.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            t.Triggers.Add(off);
            b.Template = t;
            return b;
        }

        public static TextBlock Label(string text, double size = 14, Brush color = null, bool bold = false)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = color ?? Text,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap
            };
        }

        public static TextBox Input()
        {
            return new TextBox
            {
                Background = Panel,
                Foreground = Text,
                CaretBrush = Brushes.White,
                BorderBrush = Brush("#555555"),
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 14
            };
        }

        /// <summary>Тёмный список: выбранный пункт подсвечивается зелёным.</summary>
        public static ListBox List()
        {
            var lb = new ListBox
            {
                Background = Panel,
                Foreground = Text,
                BorderBrush = Border,
                BorderThickness = new Thickness(1)
            };
            var sel = Brush("#2f5a22");
            lb.Resources[SystemColors.HighlightBrushKey] = sel;
            lb.Resources[SystemColors.ControlBrushKey] = sel;
            lb.Resources[SystemColors.HighlightTextBrushKey] = Brushes.White;
            lb.Resources[SystemColors.ControlTextBrushKey] = Brushes.White;
            return lb;
        }
    }
}
