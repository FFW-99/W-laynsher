using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WLauncher.Core.Data;
using WLauncher.Core.Game;
using WLauncher.Core.Nick;
using WLauncher.Core.Update;

namespace WLauncher.App
{
    internal sealed class MainWindow : Window
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;

        private readonly Version _current = Assembly.GetExecutingAssembly().GetName().Version;
        private readonly DataStore _store = new DataStore();
        private readonly GameService _game = new GameService();
        private Task<List<VersionEntry>> _versionsTask;

        // Автообновление
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly Border _banner = new Border();
        private readonly TextBlock _bannerText = Theme.Label("", 14);
        private readonly Button _bannerButton = Theme.Button("Обновить", Theme.Green, Theme.GreenHover, 13);
        private readonly TextBlock _updateStatus = Theme.Label("", 12, Theme.TextDim);
        private readonly Button _checkButton = Theme.Button("Проверить обновление", Theme.Gray, Theme.GrayHover, 12, false);
        private UpdateInfo _update;
        private string _readyTag;
        private int _failures;
        private bool _updateBusy;

        // Интерфейс
        private readonly ListBox _list = Theme.List();
        private readonly Button _newButton = Theme.Button("+ Новая сборка", Theme.Green, Theme.GreenHover, 14);
        private readonly Button _tabPlay = Theme.Button("Игра", Theme.Green, Theme.GreenHover, 14);
        private readonly Button _tabSettings = Theme.Button("Настройки", Theme.Gray, Theme.GrayHover, 14);
        private readonly StackPanel _playPanel = new StackPanel { Margin = new Thickness(28) };
        private readonly StackPanel _settingsPanel = new StackPanel { Margin = new Thickness(28), Visibility = Visibility.Collapsed };
        private readonly TextBlock _instName = Theme.Label("", 30, Theme.Text, true);
        private readonly TextBlock _instInfo = Theme.Label("", 14, Theme.TextDim);
        private readonly TextBlock _stats = Theme.Label("", 15);
        private readonly TextBlock _empty = Theme.Label("Сборок пока нет. Нажмите «+ Новая сборка» слева, выберите версию Minecraft, и она скачается с серверов Mojang.", 16, Theme.TextDim);
        private readonly Button _deleteButton = Theme.Button("Удалить сборку", Theme.Red, Theme.RedHover, 12, false);
        private readonly TextBox _nick = Theme.Input();
        private readonly Slider _ram = new Slider { Minimum = 1024, Maximum = 16384, TickFrequency = 512, IsSnapToTickEnabled = true, SmallChange = 512, LargeChange = 1024 };
        private readonly TextBlock _ramLabel = Theme.Label("", 14);
        private readonly TextBlock _nickHint = Theme.Label("", 12, Theme.TextDim);
        private readonly TextBlock _status = Theme.Label("Готово.", 13, Theme.TextDim);
        private readonly ProgressBar _progress = new ProgressBar { Height = 10, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        private readonly Button _playButton = Theme.Button("ИГРАТЬ", Theme.Green, Theme.GreenHover, 26);
        private readonly TextBlock _nickPreview = Theme.Label("", 18, Theme.Text, true);
        private readonly TextBlock _headNick = Theme.Label("", 13, Theme.Text);
        private bool _loading = true;
        private enum Mode { None, Installing, Running }
        private Mode _mode = Mode.None;
        private string _busyId;
        private CancellationTokenSource _cts;
        private System.Windows.Forms.NotifyIcon _tray;
        private bool _exiting;

        private string VersionText { get { return _current.Major + "." + _current.Minor + "." + _current.Build; } }

        private Instance Selected
        {
            get
            {
                string id = _store.Data.Settings.SelectedId;
                foreach (Instance i in _store.Data.Instances)
                    if (i.Id == id) return i;
                return null;
            }
        }

        public MainWindow()
        {
            Title = "w-Launcher";
            Width = 1100;
            Height = 680;
            MinWidth = 960;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.Background;
            try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/icon.png", UriKind.Absolute)); } catch { }
            Closing += OnClosing;

            _store.Load();
            BuildUi();
            RebuildList();
            _loading = false;
            ShowSelected();

            _timer.Tick += async (s, e) =>
            {
                _timer.Stop();
                await CheckAsync(false);
            };
            Loaded += async (s, e) =>
            {
                Updater.CleanupOld(BaseDir);
                _versionsTask = _game.GetVersionsAsync();
                // При каждом запуске сразу проверяем обновления, не дожидаясь суток.
                await CheckAsync(false);
            };
        }

        // ---------- Построение интерфейса ----------

        private void BuildUi()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Плашка об обновлении.
            _banner.Background = Theme.Brush("#2b4a24");
            _banner.Padding = new Thickness(12, 8, 12, 8);
            _banner.Visibility = Visibility.Collapsed;
            var bannerRow = new StackPanel { Orientation = Orientation.Horizontal };
            _bannerText.VerticalAlignment = VerticalAlignment.Center;
            _bannerButton.Margin = new Thickness(12, 0, 0, 0);
            _bannerButton.Padding = new Thickness(14, 3, 14, 3);
            _bannerButton.Click += async (s, e) => await OnBannerClick();
            bannerRow.Children.Add(_bannerText);
            bannerRow.Children.Add(_bannerButton);
            _banner.Child = bannerRow;
            Grid.SetRow(_banner, 0);
            Grid.SetColumnSpan(_banner, 2);
            root.Children.Add(_banner);

            // Левая панель: библиотека сборок.
            var side = new DockPanel { Background = Theme.Panel };
            var head = new StackPanel { Margin = new Thickness(16, 14, 16, 12) };
            head.Children.Add(Theme.Label("w-Launcher", 24, Theme.Accent, true));
            head.Children.Add(Theme.Label("Версия " + VersionText, 12, Theme.TextDim));
            _headNick.Margin = new Thickness(0, 6, 0, 0);
            head.Children.Add(_headNick);
            DockPanel.SetDock(head, Dock.Top);
            side.Children.Add(head);

            var bottomSide = new StackPanel { Margin = new Thickness(12) };
            _newButton.Margin = new Thickness(0, 0, 0, 10);
            _newButton.Click += (s, e) => NewInstance();
            bottomSide.Children.Add(_newButton);
            _updateStatus.Margin = new Thickness(0, 0, 0, 6);
            bottomSide.Children.Add(_updateStatus);
            _checkButton.Padding = new Thickness(10, 4, 10, 4);
            _checkButton.Click += async (s, e) => await CheckAsync(true);
            bottomSide.Children.Add(_checkButton);
            DockPanel.SetDock(bottomSide, Dock.Bottom);
            side.Children.Add(bottomSide);

            _list.Margin = new Thickness(12, 0, 12, 8);
            _list.SelectionChanged += (s, e) => OnSelectionChanged();
            side.Children.Add(_list);
            Grid.SetRow(side, 1);
            Grid.SetColumn(side, 0);
            root.Children.Add(side);

            // Правая часть: вкладки.
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 16, 20, 0) };
            _tabPlay.Margin = new Thickness(0, 0, 8, 0);
            _tabPlay.Click += (s, e) => ShowTab(false);
            _tabSettings.Click += (s, e) => ShowTab(true);
            tabs.Children.Add(_tabPlay);
            tabs.Children.Add(_tabSettings);
            Grid.SetRow(tabs, 0);
            content.Children.Add(tabs);

            BuildPlayPanel();
            BuildSettingsPanel();
            var body = new Grid();
            body.Children.Add(_playPanel);
            body.Children.Add(_settingsPanel);
            Grid.SetRow(body, 1);
            content.Children.Add(body);
            Grid.SetRow(content, 1);
            Grid.SetColumn(content, 1);
            root.Children.Add(content);

            // Нижняя панель: большая кнопка «ИГРАТЬ» и прогресс.
            var bar = new Border { Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(0, 2, 0, 0), Padding = new Thickness(18, 12, 18, 12) };
            var barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            left.Children.Add(_status);
            _progress.Margin = new Thickness(0, 8, 0, 0);
            _progress.Foreground = Theme.Brush(Theme.Green);
            _progress.Background = Theme.Brush("#3a3a3a");
            _progress.BorderThickness = new Thickness(0);
            left.Children.Add(_progress);
            barGrid.Children.Add(left);
            _playButton.Width = 240;
            _playButton.Height = 60;
            _playButton.Click += async (s, e) => await ActionAsync();
            Grid.SetColumn(_playButton, 1);
            barGrid.Children.Add(_playButton);
            bar.Child = barGrid;
            Grid.SetRow(bar, 2);
            Grid.SetColumnSpan(bar, 2);
            root.Children.Add(bar);

            Content = root;
        }

        private void BuildPlayPanel()
        {
            _empty.Margin = new Thickness(0, 40, 0, 0);
            _instInfo.Margin = new Thickness(0, 4, 0, 18);
            _stats.Margin = new Thickness(0, 0, 0, 24);
            _deleteButton.HorizontalAlignment = HorizontalAlignment.Left;
            _deleteButton.Click += (s, e) => DeleteSelected();
            _playPanel.Children.Add(_instName);
            _playPanel.Children.Add(_instInfo);
            _playPanel.Children.Add(_stats);
            _playPanel.Children.Add(_deleteButton);
            _playPanel.Children.Add(_empty);
        }

        private void BuildSettingsPanel()
        {
            _settingsPanel.Children.Add(Theme.Label("Ник игрока (офлайн-режим)", 14, Theme.TextDim));
            _nick.Width = 280;
            _nick.HorizontalAlignment = HorizontalAlignment.Left;
            _nick.Margin = new Thickness(0, 4, 0, 4);
            _nick.Text = _store.Data.Settings.Nickname;
            _nick.LostFocus += (s, e) => SaveNick();
            _nick.TextChanged += (s, e) => FillColored(_nickPreview, _nick.Text);
            _settingsPanel.Children.Add(_nick);
            _nickPreview.Margin = new Thickness(0, 4, 0, 4);
            _settingsPanel.Children.Add(_nickPreview);
            _nickHint.Text = NickHintText;
            _settingsPanel.Children.Add(_nickHint);
            FillColored(_nickPreview, _nick.Text);
            FillColored(_headNick, _store.Data.Settings.Nickname);

            var ramTitle = Theme.Label("Оперативная память для игры", 14, Theme.TextDim);
            ramTitle.Margin = new Thickness(0, 24, 0, 4);
            _settingsPanel.Children.Add(ramTitle);
            _ram.Width = 360;
            _ram.HorizontalAlignment = HorizontalAlignment.Left;
            _ram.Value = _store.Data.Settings.MaxRamMb;
            _ramLabel.Text = _store.Data.Settings.MaxRamMb + " МБ";
            _ram.ValueChanged += (s, e) =>
            {
                _ramLabel.Text = (int)_ram.Value + " МБ";
                if (_loading) return;
                _store.Data.Settings.MaxRamMb = (int)_ram.Value;
                SaveData();
            };
            _settingsPanel.Children.Add(_ram);
            _settingsPanel.Children.Add(_ramLabel);
        }

        private void ShowTab(bool settings)
        {
            _playPanel.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
            _settingsPanel.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            _tabPlay.Background = Theme.Brush(settings ? Theme.Gray : Theme.Green);
            _tabSettings.Background = Theme.Brush(settings ? Theme.Green : Theme.Gray);
        }

        // ---------- Библиотека сборок ----------

        private void RebuildList()
        {
            _list.Items.Clear();
            string selectedId = _store.Data.Settings.SelectedId;
            ListBoxItem toSelect = null;
            foreach (Instance inst in _store.Data.Instances)
            {
                var text = new StackPanel();
                text.Children.Add(Theme.Label(inst.Name, 15, Theme.Text, true));
                text.Children.Add(Theme.Label(inst.Version + " • " + LoaderText(inst) + " • " + (inst.Installed ? FormatTime(inst.PlaySeconds) : "не установлена"), 12, Theme.TextDim));
                var item = new ListBoxItem { Content = text, Tag = inst.Id, Padding = new Thickness(8, 6, 8, 6) };
                _list.Items.Add(item);
                if (inst.Id == selectedId) toSelect = item;
            }
            if (toSelect == null && _list.Items.Count > 0) toSelect = (ListBoxItem)_list.Items[0];
            if (toSelect != null) _list.SelectedItem = toSelect;
        }

        private void OnSelectionChanged()
        {
            if (_loading) return;
            var item = _list.SelectedItem as ListBoxItem;
            _store.Data.Settings.SelectedId = item == null ? null : (string)item.Tag;
            SaveData();
            ShowSelected();
        }

        private void ShowSelected()
        {
            Instance inst = Selected;
            bool has = inst != null;
            _instName.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _instInfo.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _stats.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _deleteButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _empty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            if (has)
            {
                _instName.Text = inst.Name;
                _instInfo.Text = "Minecraft " + inst.Version + "   •   " + LoaderText(inst) + (inst.Installed ? "" : "   •   не установлена");
                string last = inst.LastPlayedUnix > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(inst.LastPlayedUnix).LocalDateTime.ToString("dd.MM.yyyy HH:mm")
                    : "ещё не запускалась";
                _stats.Text = "Наиграно: " + FormatTime(inst.PlaySeconds) + "\nЗапусков: " + inst.Launches + "\nПоследний запуск: " + last;
            }
            RefreshPlay();
        }

        private void NewInstance()
        {
            if (_versionsTask == null || _versionsTask.IsFaulted || _versionsTask.IsCanceled)
                _versionsTask = _game.GetVersionsAsync();
            var dlg = new NewInstanceDialog(this, _versionsTask);
            if (dlg.ShowDialog() == true && dlg.Result != null)
            {
                _store.Data.Instances.Add(dlg.Result);
                _store.Data.Settings.SelectedId = dlg.Result.Id;
                SaveData();
                _loading = true;
                RebuildList();
                _loading = false;
                ShowSelected();
                ShowTab(false);
            }
        }

        private void DeleteSelected()
        {
            Instance inst = Selected;
            if (inst == null || _busyId == inst.Id) return;
            MessageBoxResult r = MessageBox.Show(this,
                "Удалить сборку «" + inst.Name + "»?\n\nВместе с ней удалятся её файлы (миры, моды, настройки игры). Это нельзя отменить.",
                "Удаление сборки", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
            _store.Data.Instances.Remove(inst);
            _store.Data.Settings.SelectedId = null;
            SaveData();
            try
            {
                string dir = Paths.InstanceDir(inst.Id);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                _status.Text = "Сборка удалена из списка, но файлы удалить не удалось: " + ex.Message;
            }
            _loading = true;
            RebuildList();
            _loading = false;
            _store.Data.Settings.SelectedId = (_list.SelectedItem as ListBoxItem) == null ? null : (string)((ListBoxItem)_list.SelectedItem).Tag;
            SaveData();
            ShowSelected();
        }

        private const string NickHintText = "Видимая часть 3–16 символов: латиница, цифры и «_». Цвет: [red]Ник, [#ff8800]Ник; градиент — коды [#rrggbb] перед буквами; [] — сброс.";

        private void SaveNick()
        {
            string raw = (_nick.Text ?? "").Trim();
            string plain = NickFormat.Strip(raw);
            if (!NickFormat.IsValidPlain(plain))
            {
                _nickHint.Text = "Ник не подходит: видимый текст должен быть 3–16 символов (латиница, цифры, «_»). Оставлен прежний.";
                _nick.Text = _store.Data.Settings.Nickname;
                return;
            }
            _store.Data.Settings.Nickname = raw;
            _nickHint.Text = NickHintText;
            FillColored(_headNick, raw);
            SaveData();
        }

        private static void FillColored(TextBlock tb, string raw)
        {
            tb.Inlines.Clear();
            foreach (NickSegment seg in NickFormat.Parse(raw))
            {
                var run = new Run(seg.Text);
                if (seg.Color != null) run.Foreground = Theme.Brush(seg.Color);
                tb.Inlines.Add(run);
            }
        }

        private static string LoaderText(Instance inst)
        {
            if (string.IsNullOrEmpty(inst.Loader) || inst.Loader == "Vanilla") return "Vanilla";
            return inst.Loader + " " + (string.IsNullOrEmpty(inst.LoaderVersion) ? "(последняя версия)" : inst.LoaderVersion);
        }

        private void SaveData()
        {
            try { _store.Save(); }
            catch (Exception ex) { _status.Text = "Не удалось сохранить данные: " + ex.Message; }
        }

        private static string FormatTime(long seconds)
        {
            long h = seconds / 3600;
            long m = (seconds % 3600) / 60;
            if (h > 0) return h + " ч " + m + " мин";
            if (m > 0) return m + " мин";
            return seconds > 0 ? "меньше минуты" : "0 мин";
        }

        // ---------- Установка и запуск игры ----------

        private void RefreshPlay()
        {
            Instance inst = Selected;
            bool has = inst != null;
            _newButton.IsEnabled = true;
            _deleteButton.IsEnabled = has && _busyId != inst.Id;
            if (_mode == Mode.Installing && has && inst.Id == _busyId)
            {
                _playButton.Content = "ОСТАНОВИТЬ";
                _playButton.IsEnabled = true;
            }
            else if (_mode != Mode.None)
            {
                _playButton.Content = _mode == Mode.Running ? "ИГРА ЗАПУЩЕНА" : "ИДЁТ ЗАГРУЗКА…";
                _playButton.IsEnabled = false;
            }
            else
            {
                _playButton.Content = has && !inst.Installed ? "УСТАНОВИТЬ" : "ИГРАТЬ";
                _playButton.IsEnabled = has;
            }
        }

        private void Report(string text, int pct)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_mode != Mode.Installing && _mode != Mode.Running) return;
                _status.Text = text;
                _progress.IsIndeterminate = pct < 0;
                if (pct >= 0) _progress.Value = pct;
            }), DispatcherPriority.Background);
        }

        private async Task ActionAsync()
        {
            Instance inst = Selected;
            if (inst == null) return;
            if (_mode == Mode.Installing)
            {
                if (_cts != null) _cts.Cancel();
                return;
            }
            if (_mode != Mode.None) return;
            if (!inst.Installed) await InstallAsync(inst);
            else await PlayAsync(inst);
        }

        private async Task InstallAsync(Instance inst)
        {
            _busyId = inst.Id;
            _mode = Mode.Installing;
            _cts = new CancellationTokenSource();
            _progress.Value = 0;
            _progress.Visibility = Visibility.Visible;
            _status.Text = "Начинаю загрузку…";
            RefreshPlay();
            bool ok = false;
            try
            {
                CancellationToken ct = _cts.Token;
                await Task.Run(() => _game.InstallAsync(inst, Report, ct));
                ok = true;
                SaveData();
                _status.Text = "«" + inst.Name + "» установлена. Можно играть.";
            }
            catch (OperationCanceledException)
            {
                SaveData();
                _status.Text = "Загрузка остановлена. Нажмите «Установить» — продолжится с того же места.";
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось установить: " + ex.Message;
            }
            finally
            {
                _mode = Mode.None;
                _busyId = null;
                _cts.Dispose();
                _cts = null;
                _progress.IsIndeterminate = false;
                _progress.Visibility = Visibility.Collapsed;
                _loading = true;
                RebuildList();
                _loading = false;
                ShowSelected();
            }
            if (!IsVisible)
            {
                Notify(ok ? "Установка завершена: " + inst.Name : "Загрузка остановлена");
                ExitApp();
            }
        }

        private async Task PlayAsync(Instance inst)
        {
            SaveNick();
            if (!NickFormat.IsValidPlain(NickFormat.Strip(_store.Data.Settings.Nickname)))
            {
                _status.Text = "Задайте ник в «Настройках».";
                return;
            }
            _busyId = inst.Id;
            _mode = Mode.Running;
            _progress.Value = 0;
            _progress.Visibility = Visibility.Visible;
            _status.Text = "Подготовка…";
            RefreshPlay();
            try
            {
                CancellationToken ct = CancellationToken.None;
                Process proc = await Task.Run(() => _game.PrepareAsync(inst, _store.Data.Settings, Report, ct));
                DateTime started = DateTime.UtcNow;
                proc.EnableRaisingEvents = true;
                proc.Exited += (s, e) => Dispatcher.BeginInvoke(new Action(() => OnGameExited(inst, started, proc)));
                proc.Start();
                inst.Launches++;
                inst.LastPlayedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                SaveData();
                ShowSelected();
                _progress.Visibility = Visibility.Collapsed;
                _status.Text = "Игра запущена.";
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось запустить: " + ex.Message;
                FinishPlaying();
            }
        }

        private void OnGameExited(Instance inst, DateTime started, Process proc)
        {
            long played = (long)(DateTime.UtcNow - started).TotalSeconds;
            if (played > 0) inst.PlaySeconds += played;
            SaveData();
            int code = 0;
            try { code = proc.ExitCode; } catch { }
            _status.Text = code == 0
                ? "Игра закрыта. Сыграно: " + FormatTime(played) + "."
                : "Игра закрылась с кодом " + code + ". Сыграно: " + FormatTime(played) + ".";
            FinishPlaying();
            _loading = true;
            RebuildList();
            _loading = false;
            ShowSelected();
            if (!IsVisible) ExitApp();
        }

        private void FinishPlaying()
        {
            _mode = Mode.None;
            _busyId = null;
            _progress.Visibility = Visibility.Collapsed;
            RefreshPlay();
        }

        // ---------- Фон и значок в трее ----------

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_exiting || _mode == Mode.None)
            {
                DisposeTray();
                return;
            }
            // Идёт загрузка или игра: не закрываем, а прячем в трей, работа продолжается.
            e.Cancel = true;
            EnsureTray();
            Hide();
            Notify(_mode == Mode.Installing
                ? "Загрузка продолжается в фоне. Значок в трее — открыть или выйти."
                : "Лаунчер свёрнут в трей, пока идёт игра.");
        }

        private void EnsureTray()
        {
            if (_tray != null) return;
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Открыть w-Launcher", null, (s, e) => ShowFromTray());
            menu.Items.Add("Выйти", null, (s, e) => ExitApp());
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "w-Launcher",
                ContextMenuStrip = menu,
                Visible = true
            };
            try { _tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); }
            catch { _tray.Icon = System.Drawing.SystemIcons.Application; }
            _tray.DoubleClick += (s, e) => ShowFromTray();
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        private void Notify(string text)
        {
            EnsureTray();
            try { _tray.ShowBalloonTip(4000, "w-Launcher", text, System.Windows.Forms.ToolTipIcon.Info); } catch { }
        }

        private void DisposeTray()
        {
            if (_tray == null) return;
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }

        private void ExitApp()
        {
            _exiting = true;
            if (_cts != null) _cts.Cancel();
            DisposeTray();
            Application.Current.Shutdown();
        }

        // ---------- Автообновление ----------

        private async Task CheckAsync(bool manual)
        {
            if (_updateBusy) return;
            _updateBusy = true;
            if (manual) _updateStatus.Text = "Проверяю…";
            try
            {
                UpdateInfo info = await Updater.CheckAsync(_current);
                _failures = 0;
                _timer.Interval = Updater.Interval;
                _timer.Start();
                if (info == null)
                {
                    if (manual) _updateStatus.Text = "Установлена последняя версия (" + VersionText + ").";
                }
                else
                {
                    bool isNew = _update == null || _update.Tag != info.Tag;
                    _update = info;
                    _updateStatus.Text = "Доступна версия " + info.Tag + ".";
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
                _updateStatus.Text = "Не удалось проверить обновление (" + ex.Message + "). Повторю через " + FormatDelay(delay) + ".";
            }
            finally
            {
                _updateBusy = false;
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
            if (r == MessageBoxResult.Yes) Dispatcher.BeginInvoke(new Action(async () => await ApplyUpdateAsync()));
        }

        private async Task OnBannerClick()
        {
            if (_readyTag != null) Restart();
            else await ApplyUpdateAsync();
        }

        private async Task ApplyUpdateAsync()
        {
            if (_updateBusy || _update == null) return;
            _updateBusy = true;
            _bannerButton.IsEnabled = false;
            _checkButton.IsEnabled = false;
            _updateStatus.Text = "Скачиваю обновление…";
            try
            {
                await Updater.ApplyAsync(_update, BaseDir);
                _readyTag = _update.Tag;
                _update = null;
                _updateStatus.Text = "Обновлено до " + _readyTag + ". Перезапустите лаунчер.";
                ShowBanner("Лаунчер обновлён до " + _readyTag + ".", "Перезапустить сейчас");
            }
            catch (Exception ex)
            {
                _updateStatus.Text = "Не удалось обновить: " + ex.Message;
            }
            finally
            {
                _updateBusy = false;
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
                _updateStatus.Text = "Не удалось перезапустить: " + ex.Message + " Откройте w-launcher.exe вручную.";
                return;
            }
            _exiting = true;
            DisposeTray();
            Application.Current.Shutdown();
        }

        private static string FormatDelay(TimeSpan d)
        {
            if (d.TotalSeconds < 60) return (int)d.TotalSeconds + " сек.";
            return (int)Math.Round(d.TotalMinutes) + " мин.";
        }
    }
}
