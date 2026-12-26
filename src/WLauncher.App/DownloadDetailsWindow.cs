using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        private const int Points = 90; // 90 отсчётов по 0,5 с = 45 секунд
        private readonly List<double> _net = new List<double>();
        private readonly List<double> _disk = new List<double>();
        private readonly Canvas _chart = new Canvas { Height = 130, Background = Theme.Panel, ClipToBounds = true };
        private readonly Polygon _netFill = new Polygon { Fill = new SolidColorBrush(Color.FromArgb(90, 0x3a, 0x8e, 0xe6)) };
        private readonly Polyline _netLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0x3a, 0x8e, 0xe6)), StrokeThickness = 2 };
        private readonly Polyline _diskLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0x55, 0xc2, 0x4a)), StrokeThickness = 2 };
        private readonly TextBlock _legend = Theme.Label("", 12);
        private ulong _lastWrite;
        private long _lastTick;

        private static ulong WrittenBytes()
        {
            IoCounters c;
            return GetProcessIoCounters(System.Diagnostics.Process.GetCurrentProcess().Handle, out c) ? c.WriteBytes : 0;
        }

        public DownloadDetailsWindow(Window owner, DownloadStats stats)
        {
            _stats = stats;
            Owner = owner;
            Title = "Подробности загрузки";
            Width = 460;
            Height = 540;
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
            _chart.Margin = new Thickness(0, 14, 0, 4);
            _chart.Children.Add(_netFill);
            _chart.Children.Add(_netLine);
            _chart.Children.Add(_diskLine);
            root.Children.Add(_chart);
            root.Children.Add(_legend);
            _lastWrite = WrittenBytes();
            _lastTick = Environment.TickCount;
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
            Sample(bps);
        }

        private void Sample(double netBps)
        {
            ulong w = WrittenBytes();
            long now = Environment.TickCount;
            double dt = Math.Max(0.1, (now - _lastTick) / 1000.0);
            double disk = w >= _lastWrite ? (w - _lastWrite) / dt : 0;
            _lastWrite = w;
            _lastTick = now;
            _net.Add(netBps);
            _disk.Add(disk);
            if (_net.Count > Points) { _net.RemoveAt(0); _disk.RemoveAt(0); }
            DrawChart();
            _legend.Inlines.Clear();
            _legend.Inlines.Add(new System.Windows.Documents.Run("■ Загрузка из сети: " + Mb(netBps) + "/с     ") { Foreground = _netLine.Stroke });
            _legend.Inlines.Add(new System.Windows.Documents.Run("■ Запись на диск: " + Mb(disk) + "/с") { Foreground = _diskLine.Stroke });
        }

        private void DrawChart()
        {
            double w = _chart.ActualWidth > 10 ? _chart.ActualWidth : 410, h = _chart.Height;
            double max = 1024 * 1024;
            foreach (double v in _net) if (v > max) max = v;
            foreach (double v in _disk) if (v > max) max = v;
            var net = new PointCollection();
            var disk = new PointCollection();
            var fill = new PointCollection();
            fill.Add(new Point(w, h));
            double step = w / (Points - 1);
            double x0 = w - (_net.Count - 1) * step;
            fill.Add(new Point(x0, h));
            for (int i = 0; i < _net.Count; i++)
            {
                double x = x0 + i * step;
                net.Add(new Point(x, h - 4 - _net[i] / max * (h - 12)));
                disk.Add(new Point(x, h - 4 - _disk[i] / max * (h - 12)));
            }
            foreach (Point p in net) fill.Add(p);
            _netLine.Points = net;
            _diskLine.Points = disk;
            _netFill.Points = fill;
        }

        private static string Mb(double bytes)
        {
            if (bytes >= 1024 * 1024) return (bytes / 1048576.0).ToString("0.0") + " МБ";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " КБ";
            return ((long)bytes) + " Б";
        }
    }
}
