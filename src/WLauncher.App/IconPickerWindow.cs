using System.Windows;
using System.Windows.Controls;

namespace WLauncher.App
{
    /// <summary>Выбор иконки сборки из набора блоков.</summary>
    internal sealed class IconPickerWindow : Window
    {
        public int Selected { get; private set; } = -2;

        public IconPickerWindow(Window owner)
        {
            Owner = owner;
            Title = "Иконка сборки";
            Width = 760;
            Height = 560;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.Background;

            var root = new DockPanel { Margin = new Thickness(14) };
            var reset = Theme.Button("Значок загрузчика (по умолчанию)", Theme.Gray, Theme.GrayHover, 13, false);
            reset.Margin = new Thickness(0, 0, 0, 10);
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Click += (s, e) => { Selected = -1; DialogResult = true; };
            DockPanel.SetDock(reset, Dock.Top);
            root.Children.Add(reset);

            var wrap = new WrapPanel();
            for (int i = 0; i < LoaderIcon.BlockCount; i++)
            {
                int idx = i;
                var b = new Button
                {
                    Content = LoaderIcon.Block(i, 52),
                    Width = 62,
                    Height = 62,
                    Margin = new Thickness(3),
                    Background = Theme.Panel,
                    BorderBrush = Theme.Border,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                b.Click += (s, e) => { Selected = idx; DialogResult = true; };
                wrap.Children.Add(b);
            }
            root.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;
        }
    }
}
