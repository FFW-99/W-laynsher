using System.Windows;
using System.Windows.Controls;

namespace WLauncher.App
{
    /// <summary>Выбор иконки сборки из набора блоков.</summary>
    internal sealed class IconPickerWindow : Window
    {
        public int Selected { get; private set; } = -2;
        public string CustomPath { get; private set; }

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
            var custom = Theme.Button("Своя картинка…", Theme.Green, Theme.GreenHover, 13, false);
            custom.Margin = new Thickness(8, 0, 0, 10);
            custom.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Картинки (*.png;*.jpg;*.jpeg;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.ico", Title = "Выберите картинку для иконки" };
                if (dlg.ShowDialog(this) == true) { CustomPath = dlg.FileName; Selected = -3; DialogResult = true; }
            };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(reset);
            top.Children.Add(custom);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var wrap = new WrapPanel();
            for (int i = 0; i < LoaderIcon.BlockCount; i++)
            {
                int idx = i;
                var b = GlowButton.Create(LoaderIcon.Block(i, 52));
                b.Width = 62;
                b.Height = 62;
                b.Margin = new Thickness(3);
                b.Padding = new Thickness(2);
                b.Click += (s, e) => { Selected = idx; DialogResult = true; };
                wrap.Children.Add(b);
            }
            root.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;
        }
    }
}
