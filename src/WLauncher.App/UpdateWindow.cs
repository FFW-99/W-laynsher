using System;
using System.Windows;
using System.Windows.Controls;

namespace WLauncher.App
{
    /// <summary>Окно обновления: показывает загрузку и перезапуск.</summary>
    internal sealed class UpdateWindow : Window
    {
        private readonly TextBlock _title = Theme.Label("Обновление лаунчера", 18, Theme.Text, true);
        private readonly TextBlock _text = Theme.Label("Подготовка…", 13, Theme.TextDim);
        private readonly ProgressBar _bar = new ProgressBar { Height = 12, Minimum = 0, Maximum = 100, IsIndeterminate = true, Margin = new Thickness(0, 14, 0, 8) };

        public UpdateWindow(Window owner, string tag)
        {
            Title = "W-Launcher: обновление";
            Width = 460;
            Height = 230;
            ResizeMode = ResizeMode.NoResize;
            Background = Theme.Background;
            WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            if (owner != null && owner.IsVisible) Owner = owner;
            Topmost = true;
            Closing += (s, e) => { if (!_allowClose) _cts.Cancel(); };

            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            _title.Text = "Обновление до " + tag;
            panel.Children.Add(_title);
            _text.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(_text);
            panel.Children.Add(_bar);
            var cancel = Theme.Button("Отмена", Theme.Gray, Theme.GrayHover, 12, false);
            cancel.HorizontalAlignment = HorizontalAlignment.Left;
            cancel.Margin = new Thickness(0, 6, 0, 0);
            cancel.Click += (s, e) => { _cts.Cancel(); CloseNow(); };
            panel.Children.Add(cancel);
            Content = panel;
        }

        private bool _allowClose;
        private readonly System.Threading.CancellationTokenSource _cts = new System.Threading.CancellationTokenSource();
        public System.Threading.CancellationToken Token { get { return _cts.Token; } }

        public void SetProgress(long done, long total)
        {
            if (_allowClose) return;
            if (total > 0)
            {
                _bar.IsIndeterminate = false;
                _bar.Value = done * 100.0 / total;
                _text.Text = "Скачиваю: " + (done / 1048576.0).ToString("0.0") + " из " + (total / 1048576.0).ToString("0.0") + " МБ";
            }
            else
            {
                _text.Text = "Скачиваю: " + (done / 1048576.0).ToString("0.0") + " МБ";
            }
        }

        public void SetText(string text, bool indeterminate)
        {
            _text.Text = text;
            _bar.IsIndeterminate = indeterminate;
        }

        public void CloseNow()
        {
            _allowClose = true;
            Close();
        }
    }
}
