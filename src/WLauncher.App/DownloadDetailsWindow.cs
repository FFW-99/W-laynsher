using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WLauncher.Core.Game;

namespace WLauncher.App
{
    /// <summary>Подробности загрузки: скорость, объём, файлы, оставшееся время.</summary>
    internal sealed class DownloadDetailsWindow : Window
    {
        private readonly DownloadStats _stats;
        private readonly TextBlock _stage = Theme.Label("", 15, Theme.Accent, true);
        private readonly TextBlock _percent = Theme.Label("", 34, Theme.Text, true);
        private readonly TextBlock _speed = Theme.Label("", 15);
        private readonly TextBlock _size = Theme.Label("", 15);
        private readonly TextBlock _files = Theme.Label("", 15);
        private readonly TextBlock _eta = Theme.Label("", 15);
        private readonly TextBlock _current = Theme.Label("", 12, Theme.TextDim);
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        public DownloadDetailsWindow(Window owner, DownloadStats stats)
        {
            _stats = stats;
            Owner = owner;
            Title = "Подробности загрузки";
            Width = 460;
            Height = 330;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.Background;
            var root = new StackPanel { Margin = new Thickness(22) };
            root.Children.Add(_stage);
            _percent.Margin = new Thickness(0, 4, 0, 12);
            root.Children.Add(_percent);
            root.Children.Add(_speed);
            root.Children.Add(_size);
            root.Children.Add(_files);
            root.Children.Add(_eta);
            _current.Margin = new Thickness(0, 12, 0, 0);
            _current.TextTrimming = TextTrimming.CharacterEllipsis;
            _current.TextWrapping = TextWrapping.NoWrap;
            root.Children.Add(_current);
            Content = root;
            _timer.Tick += (s, e) => Update();
            Loaded += (s, e) => { Update(); _timer.Start(); };
            Closed += (s, e) => _timer.Stop();
        }

        private void Update()
        {
            string stage, current; long done, total; int df, tf, pct;
            _stats.Snapshot(out stage, out current, out done, out total, out df, out tf, out pct);
            double bps = _stats.BytesPerSecond();
            _stage.Text = string.IsNullOrEmpty(stage) ? "Загрузка" : stage;
            _percent.Text = pct + "%";
            _speed.Text = "Скорость загрузки: " + Mb(bps) + "/с  (запись на диск идёт с той же скоростью)";
            _size.Text = "Скачано: " + Mb(done) + (total > 0 ? " из " + Mb(total) : "");
            _files.Text = "Файлов: " + df + (tf > 0 ? " из " + tf : "");
            if (bps > 1024 && total > done)
            {
                int sec = (int)((total - done) / bps);
                _eta.Text = "Осталось примерно: " + (sec >= 60 ? sec / 60 + " мин " + sec % 60 + " с" : sec + " с");
            }
            else _eta.Text = "Осталось примерно: считаю…";
            _current.Text = current;
        }

        private static string Mb(double bytes)
        {
            if (bytes >= 1024 * 1024) return (bytes / 1048576.0).ToString("0.0") + " МБ";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " КБ";
            return ((long)bytes) + " Б";
        }
    }
}
