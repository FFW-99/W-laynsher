using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WLauncher.App
{
    /// <summary>Шаг 1: пустое окно, чтобы проверить, что программа запускается.</summary>
    internal sealed class MainWindow : Window
    {
        public MainWindow()
        {
            Title = "w-Launcher";
            Width = 1100;
            Height = 680;
            MinWidth = 900;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e));

            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Text = "w-Launcher",
                FontSize = 44,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = "Версия " + v.Major + "." + v.Minor + "." + v.Build,
                FontSize = 18,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8c, 0xd1, 0x5a)),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = "Если ты видишь это окно, программа запускается нормально.",
                FontSize = 14,
                Foreground = Brushes.Gainsboro,
                Margin = new Thickness(0, 24, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            Content = new Grid { Children = { panel } };
        }
    }
}
