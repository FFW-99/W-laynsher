using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WLauncher.Core.Update;

namespace WLauncher.App
{
    /// <summary>Шаг 1 + автообновление. Основной интерфейс появится на следующих шагах.</summary>
    internal sealed class MainWindow : Window
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;

        private readonly Version _current = Assembly.GetExecutingAssembly().GetName().Version;
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly Border _banner = new Border();
        private readonly TextBlock _bannerText = new TextBlock();
        private readonly Button _bannerButton = new Button();
        private readonly TextBlock _status = new TextBlock();
        private readonly Button _checkButton = new Button();

        private UpdateInfo _update;
        private string _readyTag;
        private int _failures;
        private bool _busy;

        private string VersionText { get { return _current.Major + "." + _current.Minor + "." + _current.Build; } }

        public MainWindow()
        {
            Title = "w-Launcher";
            Width = 1100;
            Height = 680;
            MinWidth = 900;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e));

            var root = new DockPanel();

            // Плашка об обновлении сверху.
            _banner.Background = new SolidColorBrush(Color.FromRgb(0x2b, 0x4a, 0x24));
            _banner.Padding = new Thickness(12, 8, 12, 8);
            _banner.Visibility = Visibility.Collapsed;
            var bannerRow = new StackPanel { Orientation = Orientation.Horizontal };
            _bannerText.Foreground = Brushes.White;
            _bannerText.VerticalAlignment = VerticalAlignment.Center;
            _bannerButton.Margin = new Thickness(12, 0, 0, 0);
            _bannerButton.Padding = new Thickness(14, 3, 14, 3);
            _bannerButton.Click += async (s, e) => await OnBannerClick();
            bannerRow.Children.Add(_bannerText);
            bannerRow.Children.Add(_bannerButton);
            _banner.Child = bannerRow;
            DockPanel.SetDock(_banner, Dock.Top);
            root.Children.Add(_banner);

            // Нижняя панель: статус и кнопка проверки.
            var bottom = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
            _checkButton.Content = "Проверить обновление";
            _checkButton.Padding = new Thickness(14, 4, 14, 4);
            _checkButton.Click += async (s, e) => await CheckAsync(true);
            DockPanel.SetDock(_checkButton, Dock.Right);
            bottom.Children.Add(_checkButton);
            _status.Foreground = Brushes.Gainsboro;
            _status.VerticalAlignment = VerticalAlignment.Center;
            _status.Text = "Версия " + VersionText;
            bottom.Children.Add(_status);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            // Центр.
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
                Text = "Версия " + VersionText,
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
            root.Children.Add(panel);
            Content = root;

            _timer.Tick += async (s, e) =>
            {
                _timer.Stop();
                await CheckAsync(false);
            };
            Loaded += async (s, e) =>
            {
                Updater.CleanupOld(BaseDir);
                // При каждом запуске сразу проверяем обновления, не дожидаясь суток.
                await CheckAsync(false);
            };
        }

        private async Task CheckAsync(bool manual)
        {
            if (_busy) return;
            _busy = true;
            if (manual) _status.Text = "Проверяю…";
            try
            {
                UpdateInfo info = await Updater.CheckAsync(_current);
                _failures = 0;
                _timer.Interval = Updater.Interval;
                _timer.Start();
                if (info == null)
                {
                    if (manual) _status.Text = "Установлена последняя версия (" + VersionText + ").";
                }
                else
                {
                    bool isNew = _update == null || _update.Tag != info.Tag;
                    _update = info;
                    _status.Text = "Доступна версия " + info.Tag + ".";
                    ShowBanner("Доступна новая версия лаунчера: " + info.Tag, "Обновить");
                    if (isNew) AskToUpdate(info);
                }
            }
            catch (Exception ex)
            {
                _failures++;
                TimeSpan delay = Updater.RetryDelay(_failures);
                _timer.Interval = delay;
                _timer.Start();
                _status.Text = "Не удалось проверить обновление (" + ex.Message + "). Повторю через " + FormatDelay(delay) + ".";
            }
            finally
            {
                _busy = false;
            }
        }

        private void AskToUpdate(UpdateInfo info)
        {
            // Окно «Вышло обновление»: «Да» обновляет сразу, «Нет» оставляет плашку сверху.
            MessageBoxResult r = MessageBox.Show(
                this,
                "Вышла новая версия лаунчера: " + info.Tag + " (у вас " + VersionText + ").\n\nОбновить сейчас?",
                "Вышло обновление",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (r == MessageBoxResult.Yes) Dispatcher.BeginInvoke(new Action(async () => await ApplyAsync()));
        }

        private async Task OnBannerClick()
        {
            if (_readyTag != null) Restart();
            else await ApplyAsync();
        }

        private async Task ApplyAsync()
        {
            if (_busy || _update == null) return;
            _busy = true;
            _bannerButton.IsEnabled = false;
            _checkButton.IsEnabled = false;
            _status.Text = "Скачиваю обновление…";
            try
            {
                await Updater.ApplyAsync(_update, BaseDir);
                _readyTag = _update.Tag;
                _update = null;
                _status.Text = "Обновлено до " + _readyTag + ". Перезапустите лаунчер.";
                ShowBanner("Лаунчер обновлён до " + _readyTag + ".", "Перезапустить сейчас");
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось обновить: " + ex.Message;
            }
            finally
            {
                _busy = false;
                _bannerButton.IsEnabled = true;
                _checkButton.IsEnabled = true;
            }
        }

        private void ShowBanner(string text, string button)
        {
            _bannerText.Text = text;
            _bannerButton.Content = button;
            _banner.Visibility = Visibility.Visible;
        }

        private void Restart()
        {
            // После обновления новый файл лежит под прежним именем, старый переименован в .old.
            string exe = Path.Combine(BaseDir, "w-launcher.exe");
            try
            {
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = BaseDir, UseShellExecute = false });
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось перезапустить: " + ex.Message + " Откройте w-launcher.exe вручную.";
                return;
            }
            Application.Current.Shutdown();
        }

        private static string FormatDelay(TimeSpan d)
        {
            if (d.TotalSeconds < 60) return (int)d.TotalSeconds + " сек.";
            return (int)Math.Round(d.TotalMinutes) + " мин.";
        }
    }
}
