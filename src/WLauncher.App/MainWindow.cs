using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WLauncher.Core;
using WLauncher.Core.Data;
using WLauncher.Core.Modrinth;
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
        private readonly Button _gear = Theme.Button("\u2699", Theme.Gray, Theme.GrayHover, 24, false);
        private readonly ContentControl _instIcon = new ContentControl { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _percentLabel = Theme.Label("", 20, Theme.Text, true);
        private readonly Image _skinPreview = new Image { Width = 128, Height = 128, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 6) };
        private readonly TextBlock _skinInfo = Theme.Label("", 12, Theme.TextDim);
        private readonly StackPanel _playPanel = new StackPanel { Margin = new Thickness(28) };
        private readonly StackPanel _settingsPanel = new StackPanel { Margin = new Thickness(28) };
        private readonly ScrollViewer _playScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly ScrollViewer _settingsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        private readonly ScrollViewer _modsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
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
        private readonly ContentControl _faceSide = new ContentControl { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly ContentControl _faceSettings = new ContentControl { Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _versionsList = new StackPanel();
        private readonly ScrollViewer _versionsPanel = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        private ModsView _modsView;
        private Task<LoaderService.Support> _supportTask;
        private readonly Dictionary<string, Process> _running = new Dictionary<string, Process>();
        private readonly HashSet<string> _launching = new HashSet<string>();
        private bool _stopping;
        private Task _pending;
        private readonly Button _versionsButton = Theme.Button("Установленные версии", Theme.Gray, Theme.GrayHover, 13, false);
        private readonly Button _modsButton = Theme.Button("Моды (Modrinth)", Theme.Gray, Theme.GrayHover, 12, false);
        private readonly CheckBox _autostart = new CheckBox { Content = "Автозапуск", Foreground = Theme.Text, FontSize = 14 };
        private enum View { Play, Settings, Versions, Mods }
        private View _view = View.Play;
        private readonly bool _background;
        private bool _loading = true;
        private readonly HashSet<string> _jvmCrash = new HashSet<string>();
        private readonly HashSet<string> _repairTried = new HashSet<string>();
        private bool _installing;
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

        private readonly string _playId;

        public MainWindow(bool background, string playId = null)
        {
            _background = background;
            _playId = playId;
            Title = "W-Launcher";
            Width = 1100;
            Height = 680;
            MinWidth = 960;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.Background;
            try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/icon.png", UriKind.Absolute)); } catch { }
            Closing += OnClosing;
            AllowDrop = true;
            PreviewDragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            PreviewDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                if (_view == View.Mods) return; // перетаскивание модов обрабатывает экран модов
                string f = files[0];
                if (f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { ShowView(View.Settings); ApplySkin(f); }
                else _status.Text = "Для скина нужен PNG-файл.";
                e.Handled = true;
            };

            _store.Load();
            SeedVersions();
            Reconcile();
            if (_background) { Opacity = 0; ShowInTaskbar = false; }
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
                if (_background) { Hide(); Opacity = 1; ShowInTaskbar = true; }
                Updater.CleanupOld(BaseDir);
                if (!string.IsNullOrEmpty(_playId)) Dispatcher.BeginInvoke(new Action(() => PlayById(_playId)));
                if (!_store.Data.Settings.AutostartInitialized)
                {
                    // Автозапуск по умолчанию включён; дальше решает галочка в настройках.
                    _store.Data.Settings.AutostartInitialized = true;
                    try { Autostart.Set(true, Path.Combine(BaseDir, "w-launcher.exe")); } catch { }
                    SaveData();
                    _autostart.IsChecked = Autostart.IsEnabled();
                }
                EnsureTray();
                StartShowListener();
                string exePath = Path.Combine(BaseDir, "w-launcher.exe");
                await Task.Run(() => ShortcutRefresher.Refresh(exePath));
                _versionsTask = _game.GetVersionsAsync();
                _supportTask = LoaderService.FetchSupportAsync();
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
            head.Children.Add(Theme.Label("W-Launcher", 24, Theme.Accent, true));
            head.Children.Add(Theme.Label("Версия " + VersionText, 12, Theme.TextDim));
            var nickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            nickRow.Children.Add(_faceSide);
            _headNick.VerticalAlignment = VerticalAlignment.Center;
            nickRow.Children.Add(_headNick);
            head.Children.Add(nickRow);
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
            // Одинарный клик только выбирает сборку, игра запускается двойным кликом.
            _list.MouseDoubleClick += async (s, e) =>
            {
                if (_list.SelectedItem != null && CanStartSelected() && e.OriginalSource is DependencyObject
                    && ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) != null)
                    await ActionAsync();
            };
            side.Children.Add(_list);
            Grid.SetRow(side, 1);
            Grid.SetColumn(side, 0);
            root.Children.Add(side);

            // Правая часть: вкладки.
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var topBar = new DockPanel { Margin = new Thickness(20, 12, 20, 0), LastChildFill = false };
            _gear.FontFamily = new FontFamily("Segoe UI Symbol");
            _gear.Padding = new Thickness(10, 0, 10, 2);
            _gear.ToolTip = "Настройки";
            _gear.Click += (s, e) => ShowView(_view == View.Settings ? View.Play : View.Settings);
            _versionsButton.Padding = new Thickness(12, 6, 12, 6);
            _versionsButton.Click += (s, e) => ShowView(_view == View.Versions ? View.Play : View.Versions);
            DockPanel.SetDock(_versionsButton, Dock.Left);
            topBar.Children.Add(_versionsButton);
            DockPanel.SetDock(_gear, Dock.Right);
            topBar.Children.Add(_gear);
            Grid.SetRow(topBar, 0);
            content.Children.Add(topBar);

            BuildPlayPanel();
            BuildSettingsPanel();
            var body = new Grid();
            _playScroll.Content = _playPanel;
            _settingsScroll.Content = _settingsPanel;
            body.Children.Add(_playScroll);
            body.Children.Add(_settingsScroll);
            BuildVersionsPanel();
            body.Children.Add(_versionsPanel);
            _modsView = new ModsView(() => Selected, SaveData);
            _modsScroll.Content = _modsView;
            body.Children.Add(_modsScroll);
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
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            left.Background = Brushes.Transparent;
            left.MouseLeftButtonUp += (s, e) => ShowDetails();
            left.Children.Add(_status);
            _progress.Margin = new Thickness(0, 8, 0, 0);
            _progress.Foreground = Theme.Brush(Theme.Green);
            _progress.Background = Theme.Brush("#3a3a3a");
            _progress.BorderThickness = new Thickness(0);
            left.Children.Add(_progress);
            barGrid.Children.Add(left);
            _percentLabel.VerticalAlignment = VerticalAlignment.Center;
            _percentLabel.Margin = new Thickness(0, 0, 18, 0);
            _percentLabel.HorizontalAlignment = HorizontalAlignment.Right;
            _percentLabel.MinWidth = 64;
            _percentLabel.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(_percentLabel, 1);
            _percentLabel.Visibility = Visibility.Collapsed;
            barGrid.Children.Add(_percentLabel);
            _playButton.Width = 240;
            _playButton.Height = 60;
            _playButton.Click += async (s, e) => await ActionAsync();
            Grid.SetColumn(_playButton, 2);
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
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            _instIcon.Cursor = System.Windows.Input.Cursors.Hand;
            _instIcon.ToolTip = "Сменить иконку сборки";
            _instIcon.MouseLeftButtonUp += (s, e) =>
            {
                Instance cur = Selected;
                if (cur == null) return;
                var picker = new IconPickerWindow(this);
                if (picker.ShowDialog() == true && picker.Selected >= -3)
                {
                    if (picker.Selected == -3)
                    {
                        try { cur.CustomIcon = IconStore.Save(cur.Id, picker.CustomPath); cur.IconIndex = -1; }
                        catch (Exception ex) { _status.Text = "Не удалось загрузить иконку: " + ex.Message; return; }
                    }
                    else
                    {
                        cur.CustomIcon = null;
                        cur.IconIndex = picker.Selected;
                    }
                    SaveData();
                    RefreshInstanceLink(cur);
                    _loading = true;
                    RebuildList();
                    _loading = false;
                    ShowSelected();
                }
            };
            title.Children.Add(_instIcon);
            title.Children.Add(_instName);
            _playPanel.Children.Add(title);
            _playPanel.Children.Add(_instInfo);
            _playPanel.Children.Add(_stats);
            _modsButton.HorizontalAlignment = HorizontalAlignment.Left;
            _modsButton.Margin = new Thickness(0, 0, 0, 14);
            _modsButton.Click += (s, e) => ShowView(View.Mods);
            _playPanel.Children.Add(_modsButton);
            var instLink = Theme.Button("Ярлык сборки на рабочий стол", Theme.Gray, Theme.GrayHover, 12, false);
            instLink.HorizontalAlignment = HorizontalAlignment.Left;
            instLink.Margin = new Thickness(0, 0, 0, 14);
            instLink.ToolTip = "Двойной клик по ярлыку сразу запустит эту сборку.";
            instLink.Click += (s, e) =>
            {
                Instance i = Selected;
                if (i == null) return;
                try
                {
                    WriteInstanceLink(i);
                    _status.Text = "Ярлык «" + i.Name + "» создан на рабочем столе.";
                }
                catch (Exception ex) { _status.Text = "Не удалось создать ярлык: " + ex.Message; }
            };
            _playPanel.Children.Add(instLink);
            var folderBtn = Theme.Button("Открыть папку сборки (миры, моды, настройки)", Theme.Gray, Theme.GrayHover, 12, false);
            folderBtn.HorizontalAlignment = HorizontalAlignment.Left;
            folderBtn.Margin = new Thickness(0, 0, 0, 14);
            folderBtn.Click += (s, e) =>
            {
                Instance i = Selected;
                if (i == null) return;
                try { ShellUtil.OpenFolder(Paths.InstanceDir(i.Id)); }
                catch (Exception ex) { _status.Text = "Не удалось открыть папку: " + ex.Message; }
            };
            _playPanel.Children.Add(folderBtn);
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
            var previewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            previewRow.Children.Add(_faceSettings);
            _nickPreview.VerticalAlignment = VerticalAlignment.Center;
            previewRow.Children.Add(_nickPreview);
            _settingsPanel.Children.Add(previewRow);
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

            _autostart.Margin = new Thickness(0, 24, 0, 0);
            _autostart.IsChecked = Autostart.IsEnabled();
            _autostart.Click += (s, e) =>
            {
                try { Autostart.Set(_autostart.IsChecked == true, Path.Combine(BaseDir, "w-launcher.exe")); }
                catch (Exception ex) { _status.Text = "Не удалось изменить автозапуск: " + ex.Message; _autostart.IsChecked = Autostart.IsEnabled(); }
            };
            _settingsPanel.Children.Add(_autostart);

            var linkTitle = Theme.Label("Ярлыки лаунчера", 14, Theme.TextDim);
            linkTitle.Margin = new Thickness(0, 24, 0, 4);
            _settingsPanel.Children.Add(linkTitle);
            var linkRow = new StackPanel { Orientation = Orientation.Horizontal };
            var deskBtn = Theme.Button("На рабочий стол", Theme.Gray, Theme.GrayHover, 12, false);
            var menuBtn = Theme.Button("В меню «Пуск»", Theme.Gray, Theme.GrayHover, 12, false);
            menuBtn.Margin = new Thickness(8, 0, 0, 0);
            deskBtn.Click += (s, e) => MakeLauncherLink(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "рабочем столе");
            menuBtn.Click += (s, e) => MakeLauncherLink(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "меню «Пуск»");
            linkRow.Children.Add(deskBtn);
            linkRow.Children.Add(menuBtn);
            _settingsPanel.Children.Add(linkRow);
            _settingsPanel.Children.Add(Theme.Label("Чтобы закрепить на панели задач: найдите W-Launcher в «Пуске», правая кнопка → «Закрепить на панели задач».", 12, Theme.TextDim));

            var openRoot = Theme.Button("Открыть папку с файлами Minecraft", Theme.Gray, Theme.GrayHover, 12, false);
            openRoot.HorizontalAlignment = HorizontalAlignment.Left;
            openRoot.Margin = new Thickness(0, 14, 0, 0);
            openRoot.Click += (s, e) =>
            {
                try { ShellUtil.OpenFolder(Paths.Root); }
                catch (Exception ex) { _status.Text = "Не удалось открыть папку: " + ex.Message; }
            };
            _settingsPanel.Children.Add(openRoot);

            var diskTitle = Theme.Label("Место на диске", 14, Theme.TextDim);
            diskTitle.Margin = new Thickness(0, 24, 0, 4);
            _settingsPanel.Children.Add(diskTitle);
            _settingsPanel.Children.Add(_diskInfo);
            var logBtn = Theme.Button("Открыть журнал (если что-то не работает)", Theme.Gray, Theme.GrayHover, 12, false);
            logBtn.HorizontalAlignment = HorizontalAlignment.Left;
            logBtn.Margin = new Thickness(0, 8, 0, 0);
            logBtn.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(Log.Dir);
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Log.Dir + "\"") { UseShellExecute = false });
                }
                catch (Exception ex) { _status.Text = "Не удалось открыть папку журнала: " + ex.Message; }
            };
            _settingsPanel.Children.Add(logBtn);

            var rustTitle = Theme.Label("Проверка Rust-версии", 14, Theme.TextDim);
            rustTitle.Margin = new Thickness(0, 24, 0, 4);
            _settingsPanel.Children.Add(rustTitle);
            var rustBtn = Theme.Button("Открыть Rust-версию (тест)", Theme.Gray, Theme.GrayHover, 12, false);
            rustBtn.HorizontalAlignment = HorizontalAlignment.Left;
            rustBtn.Click += (s, e) =>
            {
                string rust = Path.Combine(BaseDir, "w-launcher-rust.exe");
                if (!File.Exists(rust)) { MessageBox.Show(this, "Rust-версия не найдена рядом с лаунчером. Обновите лаунчер.", "Rust-версия", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                try
                {
                    Process.Start(new ProcessStartInfo(rust) { WorkingDirectory = BaseDir, UseShellExecute = false });
                    Log.Write("Запущена Rust-версия");
                    MessageBox.Show(this, "Rust-версия запускается. Windows может проверять новый файл до нескольких минут — окно появится само, ничего нажимать не нужно.", "Rust-версия", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { MessageBox.Show(this, "Rust-версия не запустилась: " + ex.Message, "Rust-версия", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            _settingsPanel.Children.Add(rustBtn);

            var skinTitle = Theme.Label("Скин (во всех сборках). Можно просто перетащить PNG-файл в это окно.", 14, Theme.TextDim);
            skinTitle.Margin = new Thickness(0, 24, 0, 4);
            _settingsPanel.Children.Add(skinTitle);
            var skinButtons = new StackPanel { Orientation = Orientation.Horizontal };
            var pick = Theme.Button("Выбрать PNG…", Theme.Gray, Theme.GrayHover, 12, false);
            pick.Click += (s, e) => PickSkin();
            var clear = Theme.Button("Убрать скин", Theme.Gray, Theme.GrayHover, 12, false);
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.Click += (s, e) => { _store.Data.Settings.SkinFile = null; SaveData(); ShowSkin(); };
            skinButtons.Children.Add(pick);
            skinButtons.Children.Add(clear);
            _settingsPanel.Children.Add(skinButtons);
            RenderOptions.SetBitmapScalingMode(_skinPreview, BitmapScalingMode.NearestNeighbor);
            _settingsPanel.Children.Add(_skinPreview);
            _settingsPanel.Children.Add(_skinInfo);
            ShowSkin();
        }

        private static string InstanceLinkPath(Instance i)
        {
            string name = i.Name.Trim();
            foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch.ToString(), "");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + " (W-Launcher).lnk");
        }

        private void WriteInstanceLink(Instance i)
        {
            string ico = IconStore.MakeIco(i);
            ShortcutRefresher.Create(InstanceLinkPath(i), Path.Combine(BaseDir, "w-launcher.exe"), "--play=" + i.Id, "Играть: " + i.Name, ico);
        }

        /// <summary>Если ярлык сборки уже есть на рабочем столе, обновляет его значок после смены иконки.</summary>
        private void RefreshInstanceLink(Instance i)
        {
            try { if (File.Exists(InstanceLinkPath(i))) WriteInstanceLink(i); } catch { }
        }

        private readonly TextBlock _diskInfo = Theme.Label("", 13, Theme.Text);

        private void MakeLauncherLink(string dir, string where)
        {
            try
            {
                ShortcutRefresher.Create(Path.Combine(dir, "W-Launcher.lnk"), Path.Combine(BaseDir, "w-launcher.exe"), null, "W-Launcher");
                _status.Text = "Ярлык создан на " + where + ".";
            }
            catch (Exception ex) { _status.Text = "Не удалось создать ярлык: " + ex.Message; }
        }

        private void RefreshDisk()
        {
            _diskInfo.Text = "Считаю…";
            Task.Run(() =>
            {
                long shared = SizeService.DirSize(Paths.Shared);
                long inst = SizeService.DirSize(Path.Combine(Paths.Root, "instances"));
                long cache = SizeService.DirSize(Path.Combine(Paths.Root, "cache"));
                return "Файлы игры (общие для всех сборок): " + SizeService.Format(shared)
                    + "\nСборки (миры, моды, настройки): " + SizeService.Format(inst)
                    + "\nКэш модов: " + SizeService.Format(cache)
                    + "\nВсего: " + SizeService.Format(shared + inst + cache);
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => _diskInfo.Text = t.Status == TaskStatus.RanToCompletion ? t.Result : "Не удалось посчитать.")));
        }

        private void PlayById(string id)
        {
            foreach (Instance i in _store.Data.Instances)
            {
                if (i.Id != id) continue;
                _store.Data.Settings.SelectedId = i.Id;
                _loading = true; RebuildList(); _loading = false; ShowSelected();
                if (i.Installed && CanStartSelected()) { var ignored = ActionAsync(); }
                return;
            }
        }

        private void ShowTab(bool settings)
        {
            ShowView(settings ? View.Settings : View.Play);
        }

        private void ShowView(View v)
        {
            _view = v;
            _playScroll.Visibility = v == View.Play ? Visibility.Visible : Visibility.Collapsed;
            _settingsScroll.Visibility = v == View.Settings ? Visibility.Visible : Visibility.Collapsed;
            _modsScroll.Visibility = v == View.Mods ? Visibility.Visible : Visibility.Collapsed;
            _versionsPanel.Visibility = v == View.Versions ? Visibility.Visible : Visibility.Collapsed;
            _gear.Background = Theme.Brush(v == View.Settings ? Theme.Green : Theme.Gray);
            _versionsButton.Background = Theme.Brush(v == View.Versions ? Theme.Green : Theme.Gray);
            if (v == View.Versions) RebuildVersions();
            if (v == View.Mods) _modsView.Refresh();
            if (v == View.Settings) RefreshDisk();
        }

        // ---------- Установленные версии ----------

        private void SeedVersions()
        {
            foreach (Instance i in _store.Data.Instances)
                if (i.Installed && FindVersion(i) == null) Track(i, true);
        }

        /// <summary>
        /// Сверяет записи с диском при каждом запуске: если файлы версии или моды удалили, отмечает это;
        /// если данные лаунчера потерялись, а файлы игры остались, находит версии по папкам.
        /// </summary>
        private void Reconcile()
        {
            bool changed = false;
            try
            {
                string versions = Path.Combine(Paths.Shared, "versions");
                foreach (GameVersion g in new List<GameVersion>(_store.Data.GameVersions))
                {
                    if (!g.Complete) continue;
                    string id = !string.IsNullOrEmpty(g.ResolvedVersion) ? g.ResolvedVersion : g.Mc;
                    bool vanilla = string.IsNullOrEmpty(g.Loader) || g.Loader == "Vanilla";
                    bool ok = File.Exists(Path.Combine(versions, id, id + ".json"))
                        && (!vanilla || File.Exists(Path.Combine(versions, id, id + ".jar")));
                    if (ok) continue;
                    g.Complete = false;
                    changed = true;
                    foreach (Instance o in _store.Data.Instances)
                        if (g.Same(o.Version, o.Loader, o.LoaderVersion)) { o.Installed = false; o.LoaderDone = false; }
                }

                if (Directory.Exists(versions))
                {
                    foreach (string dir in Directory.GetDirectories(versions))
                    {
                        string id = Path.GetFileName(dir);
                        if (!File.Exists(Path.Combine(dir, id + ".json"))) continue;
                        bool known = false;
                        foreach (GameVersion g in _store.Data.GameVersions)
                            if ((!string.IsNullOrEmpty(g.ResolvedVersion) ? g.ResolvedVersion : g.Mc) == id) { known = true; break; }
                        if (known) continue;

                        GameVersion rec = null;
                        if (id.StartsWith("fabric-loader-") || id.StartsWith("quilt-loader-"))
                        {
                            string loader = id.StartsWith("fabric") ? "Fabric" : "Quilt";
                            string rest = id.Substring(id.IndexOf("-loader-") + 8);
                            int cut = rest.LastIndexOf('-');
                            if (cut > 0)
                                rec = new GameVersion { Mc = rest.Substring(cut + 1), Loader = loader, LoaderVersion = rest.Substring(0, cut), ResolvedVersion = id, Complete = true };
                        }
                        else if (id.IndexOf("forge", StringComparison.OrdinalIgnoreCase) < 0 && File.Exists(Path.Combine(dir, id + ".jar")))
                        {
                            rec = new GameVersion { Mc = id, Loader = "Vanilla", ResolvedVersion = id, Complete = true };
                        }
                        if (rec != null) { _store.Data.GameVersions.Add(rec); changed = true; }
                    }
                }

                foreach (Instance inst in _store.Data.Instances)
                {
                    string modsDir = Path.Combine(Paths.InstanceDir(inst.Id), "mods");
                    foreach (ModEntry m in new List<ModEntry>(inst.Mods))
                        if (!File.Exists(Path.Combine(modsDir, m.File))) { inst.Mods.Remove(m); changed = true; }
                    GameVersion g = FindVersion(inst);
                    if (inst.Installed && g != null && !g.Complete) { inst.Installed = false; changed = true; }
                    if (!inst.Installed && g != null && g.Complete) { inst.Installed = true; changed = true; }
                }
            }
            catch { }
            if (changed) SaveData();
        }

        private GameVersion FindVersion(Instance i)
        {
            foreach (GameVersion g in _store.Data.GameVersions)
                if (g.Same(i.Version, i.Loader, i.LoaderVersion)) return g;
            return null;
        }

        /// <summary>Записывает версию игры в список установленных; complete=true — загрузка закончена.</summary>
        private void Track(Instance inst, bool complete)
        {
            GameVersion g = FindVersion(inst);
            if (g == null)
            {
                g = new GameVersion { Mc = inst.Version, Loader = string.IsNullOrEmpty(inst.Loader) ? "Vanilla" : inst.Loader };
                _store.Data.GameVersions.Add(g);
            }
            if (!string.IsNullOrEmpty(inst.LoaderVersion)) g.LoaderVersion = inst.LoaderVersion;
            if (!string.IsNullOrEmpty(inst.ResolvedVersion)) g.ResolvedVersion = inst.ResolvedVersion;
            if (complete)
            {
                g.Complete = true;
                foreach (Instance o in _store.Data.Instances)
                    if (g.Same(o.Version, o.Loader, o.LoaderVersion)) o.Installed = true;
            }
            else if (!g.Complete) g.Complete = false;
            SaveData();
        }

        private void BuildVersionsPanel()
        {
            _versionsList.Margin = new Thickness(28, 10, 28, 20);
            _versionsPanel.Content = _versionsList;
        }

        private void RebuildVersions()
        {
            _versionsList.Children.Clear();
            _versionsList.Children.Add(Theme.Label("Установленные версии", 22, Theme.Text, true));
            var hint = Theme.Label("Версии игры общие для всех сборок. Удаление сборки не удаляет версию. Библиотеки и ресурсы остаются, чтобы другие версии не качались заново.", 12, Theme.TextDim);
            hint.Margin = new Thickness(0, 4, 0, 14);
            _versionsList.Children.Add(hint);
            var total = Theme.Label("Считаю общий размер…", 13, Theme.Text);
            total.Margin = new Thickness(0, 0, 0, 14);
            _versionsList.Children.Add(total);
            Task.Run(() => SizeService.DirSize(Paths.Shared)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
                total.Text = t.Status == TaskStatus.RanToCompletion
                    ? "Всего занято файлами игры (версии, библиотеки, ресурсы, Java): " + SizeService.Format(t.Result)
                    : "Не удалось посчитать размер.")));
            if (_store.Data.GameVersions.Count == 0)
                _versionsList.Children.Add(Theme.Label("Пока ничего не устанавливалось.", 14, Theme.TextDim));
            foreach (GameVersion g in new List<GameVersion>(_store.Data.GameVersions))
                _versionsList.Children.Add(VersionRow(g));
        }

        private UIElement VersionRow(GameVersion g)
        {
            var border = new Border { Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8) };
            var dock = new DockPanel { LastChildFill = true };

            var trash = Theme.Button("\uD83D\uDDD1", Theme.Red, Theme.RedHover, 18, false);
            trash.FontFamily = new FontFamily("Segoe UI Emoji");
            trash.ToolTip = "Удалить версию";
            trash.Padding = new Thickness(10, 2, 10, 2);
            DockPanel.SetDock(trash, Dock.Right);
            dock.Children.Add(trash);

            var make = Theme.Button("Создать сборку", Theme.Gray, Theme.GrayHover, 12, false);
            make.Margin = new Thickness(0, 0, 10, 0);
            make.ToolTip = "Новая сборка на основе этой версии: файлы игры заново не скачиваются.";
            DockPanel.SetDock(make, Dock.Right);
            dock.Children.Add(make);
            make.Click += (s, e) => CreateFromVersion(g);

            Button resume = null;
            if (!g.Complete)
            {
                resume = Theme.Button("Возобновить", Theme.Green, Theme.GreenHover, 12);
                resume.Margin = new Thickness(0, 0, 10, 0);
                resume.IsEnabled = !_installing;
                DockPanel.SetDock(resume, Dock.Right);
                dock.Children.Add(resume);
            }

            var ico = LoaderIcon.Create(g.Loader, 34);
            ico.Margin = new Thickness(0, 0, 12, 0);
            ico.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(ico, Dock.Left);
            dock.Children.Add(ico);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string name = "Minecraft " + g.Mc + (g.Loader == "Vanilla" || string.IsNullOrEmpty(g.Loader) ? "" : "  •  " + g.Loader + (string.IsNullOrEmpty(g.LoaderVersion) ? "" : " " + g.LoaderVersion));
            var title = Theme.Label(name, 15, Theme.Text, true);
            var state = Theme.Label(g.Complete ? "Установлена" : "Не докачана", 12, g.Complete ? Theme.TextDim : Theme.Brush("#e0b040"));
            text.Children.Add(title);
            text.Children.Add(state);
            string vid = !string.IsNullOrEmpty(g.ResolvedVersion) ? g.ResolvedVersion : g.Mc;
            Task.Run(() => SizeService.VersionSize(Paths.Shared, vid)).ContinueWith(t =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result > 0) state.Text += "  •  " + SizeService.Format(t.Result) + " (без общих ресурсов и Java)";
                })));
            dock.Children.Add(text);
            border.Child = dock;

            trash.Click += async (s, e) =>
            {
                if (_installing)
                {
                    _status.Text = "Сначала дождитесь конца загрузки или остановите её.";
                    return;
                }
                MessageBoxResult r = MessageBox.Show(this,
                    "Удалить версию «" + name + "»?\n\nСборки останутся в списке, но их нужно будет установить заново. Миры и моды сборок не удаляются.",
                    "Удаление версии", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
                border.Background = Theme.Brush("#3b3b3b");
                title.Foreground = Theme.TextDim;
                state.Text = "Удаление…";
                trash.IsEnabled = false;
                if (resume != null) resume.IsEnabled = false;
                try
                {
                    await Task.Run(() => VersionService.DeleteFiles(g, _store.Data.GameVersions));
                    await Task.Delay(700);
                }
                catch (Exception ex)
                {
                    _status.Text = "Не удалось удалить версию: " + ex.Message;
                    RebuildVersions();
                    return;
                }
                _store.Data.GameVersions.Remove(g);
                foreach (Instance o in _store.Data.Instances)
                    if (g.Same(o.Version, o.Loader, o.LoaderVersion)) { o.Installed = false; o.LoaderDone = false; }
                SaveData();
                _loading = true;
                RebuildList();
                _loading = false;
                ShowSelected();
                RebuildVersions();
            };
            if (resume != null) resume.Click += async (s, e) => await ResumeVersionAsync(g);
            return border;
        }

        private void CreateFromVersion(GameVersion g)
        {
            bool vanilla = string.IsNullOrEmpty(g.Loader) || g.Loader == "Vanilla";
            string baseName = "Minecraft " + g.Mc + (vanilla ? "" : " " + g.Loader);
            string name = baseName;
            int n = 2;
            for (bool taken = true; taken; )
            {
                taken = false;
                foreach (Instance o in _store.Data.Instances) if (o.Name == name) { taken = true; name = baseName + " (" + n++ + ")"; break; }
            }
            var ni = new Instance
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name,
                Version = g.Mc,
                Loader = vanilla ? "Vanilla" : g.Loader,
                LoaderVersion = g.LoaderVersion,
                ResolvedVersion = g.ResolvedVersion,
                IconIndex = -1,
                Installed = g.Complete,
                LoaderDone = g.Complete
            };
            _store.Data.Instances.Add(ni);
            _store.Data.Settings.SelectedId = ni.Id;
            SaveData();
            _loading = true; RebuildList(); _loading = false;
            ShowView(View.Play);
            ShowSelected();
            _status.Text = g.Complete ? "Сборка «" + name + "» создана. Можно играть." : "Сборка «" + name + "» создана. Нажмите «Установить», чтобы докачать игру.";
        }

        private async Task ResumeVersionAsync(GameVersion g)
        {
            if (_installing) return;
            Instance inst = null;
            foreach (Instance i in _store.Data.Instances)
                if (g.Same(i.Version, i.Loader, i.LoaderVersion)) { inst = i; break; }
            if (inst == null)
                inst = new Instance { Id = "_resume", Name = "Версия " + g.Mc, Version = g.Mc, Loader = g.Loader, LoaderVersion = g.LoaderVersion, ResolvedVersion = g.ResolvedVersion };
            await InstallAsync(inst);
            if (_view == View.Versions) RebuildVersions();
        }

        // ---------- Библиотека сборок ----------

        private void RebuildList()
        {
            _list.Items.Clear();
            string selectedId = _store.Data.Settings.SelectedId;
            ListBoxItem toSelect = null;
            foreach (Instance inst in _store.Data.Instances)
            {
                var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
                text.Children.Add(Theme.Label(inst.Name, 15, Theme.Text, true));
                text.Children.Add(Theme.Label(inst.Version + " • " + LoaderText(inst) + " • " + (inst.Installed ? FormatTime(inst.PlaySeconds) : "не установлена"), 12, Theme.TextDim));
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var ico = LoaderIcon.ForInstance(inst, 30);
                ico.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(ico);
                row.Children.Add(text);
                var item = new ListBoxItem { Content = row, Tag = inst.Id, Padding = new Thickness(8, 6, 8, 6) };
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
            _instIcon.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _modsButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            bool modsOk = has && inst.Loader != "Vanilla" && !string.IsNullOrEmpty(inst.Loader);
            _modsButton.IsEnabled = modsOk;
            _modsButton.Opacity = modsOk ? 1.0 : 0.4;
            _modsButton.ToolTip = modsOk ? null : "Для этой сборки моды недоступны: выберите загрузчик (Fabric, Quilt, Forge или NeoForge).";
            _empty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            if (has)
            {
                _instName.Text = inst.Name;
                _instIcon.Content = LoaderIcon.ForInstance(inst, 44);
                _instInfo.Text = "Minecraft " + inst.Version + "   •   " + LoaderText(inst) + (inst.Installed ? "" : "   •   не установлена");
                string last = inst.LastPlayedUnix > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(inst.LastPlayedUnix).LocalDateTime.ToString("dd.MM.yyyy HH:mm")
                    : "ещё не запускалась";
                string sizeKey = inst.Id;
                Task.Run(() => SizeService.DirSize(Paths.InstanceDir(sizeKey))).ContinueWith(t =>
                {
                    long b = t.Status == TaskStatus.RanToCompletion ? t.Result : 0;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Instance cur = Selected;
                        if (cur != null && cur.Id == sizeKey && !_stats.Text.Contains("Размер"))
                            _stats.Text += "\nРазмер сборки (миры, моды, настройки): " + SizeService.Format(b);
                    }));
                });
                _stats.Text = "Наиграно: " + FormatTime(inst.PlaySeconds) + "\nЗапусков: " + inst.Launches + "\nПоследний запуск: " + last;
            }
            RefreshPlay();
            RefreshFaces();
        }

        private void NewInstance()
        {
            if (_versionsTask == null || _versionsTask.IsFaulted || _versionsTask.IsCanceled)
                _versionsTask = _game.GetVersionsAsync();
            if (_supportTask == null) _supportTask = LoaderService.FetchSupportAsync();
            var dlg = new NewInstanceDialog(this, _versionsTask, _supportTask);
            if (dlg.ShowDialog() == true && dlg.Result != null)
            {
                Instance ni = dlg.Result;
                GameVersion have = FindVersion(ni);
                if (have != null && have.Complete)
                {
                    ni.Installed = true;
                    ni.LoaderVersion = have.LoaderVersion;
                    ni.ResolvedVersion = have.ResolvedVersion;
                    ni.LoaderDone = true;
                }
                _store.Data.Instances.Add(ni);
                _store.Data.Settings.SelectedId = dlg.Result.Id;
                SaveData();
                _loading = true;
                RebuildList();
                _loading = false;
                ShowSelected();
                ShowTab(false);
                _status.Text = ni.Installed ? "Сборка создана. Нажмите «ИГРАТЬ» справа внизу." : "Сборка создана. Нажмите «УСТАНОВИТЬ» справа внизу, чтобы скачать игру.";
            }
        }

        private void DeleteSelected()
        {
            Instance inst = Selected;
            if (inst == null || _busyId == inst.Id || _running.ContainsKey(inst.Id) || _launching.Contains(inst.Id)) { _status.Text = "Сначала остановите игру или загрузку этой сборки."; return; }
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

        private const string NickHintText = "3–16 символов: латиница, цифры и «_». Вход через Microsoft появится позже.";

        private void SaveNick()
        {
            string raw = (_nick.Text ?? "").Trim();
            string plain = NickFormat.Strip(raw);
            if (!NickFormat.IsValidPlain(plain))
            {
                _nickHint.Text = "Ник не подходит: нужно 3–16 символов, латиница, цифры и «_». Оставлен прежний.";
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

        private string EffectiveSkin()
        {
            Instance i = Selected;
            return _store.Data.Settings.SkinFile;
        }

        private void RefreshFaces()
        {
            string skin = EffectiveSkin();
            _faceSide.Content = SkinHead.Create(skin, 32);
            _faceSettings.Content = SkinHead.Create(_store.Data.Settings.SkinFile, 40);
        }

        private void ShowSkin()
        {
            RefreshFaces();
            string f = _store.Data.Settings.SkinFile;
            if (!string.IsNullOrEmpty(f) && File.Exists(f))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(f);
                    bmp.EndInit();
                    _skinPreview.Source = bmp;
                    _skinInfo.Text = "Скин виден только вам. Игра подхватит его при следующем запуске.";
                    return;
                }
                catch { }
            }
            _skinPreview.Source = null;
            _skinInfo.Text = "Скин не выбран. Подойдёт PNG 64×64 (или 64×32).";
        }

        private void PickSkin()
        {
            var dlg = new OpenFileDialog { Filter = "Скин Minecraft (*.png)|*.png", Title = "Выберите файл скина" };
            if (dlg.ShowDialog(this) != true) return;
            ApplySkin(dlg.FileName);
        }

        private void ApplySkin(string file)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(file);
                bmp.EndInit();
                bool okSize = bmp.PixelWidth == 64 && (bmp.PixelHeight == 64 || bmp.PixelHeight == 32);
                if (!okSize)
                {
                    _status.Text = "Скин должен быть PNG размером 64×64 или 64×32 (у этого " + bmp.PixelWidth + "×" + bmp.PixelHeight + ").";
                    return;
                }
                Directory.CreateDirectory(SkinService.SkinsDir);
                string dest = Path.Combine(SkinService.SkinsDir, "all-" + DateTime.Now.Ticks + ".png");
                File.Copy(file, dest, true);
                _store.Data.Settings.SkinFile = dest;
                SaveData();
                ShowSkin();
                ShowSelected();
                _status.Text = "Скин выбран. Он появится в игре при следующем запуске.";
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось загрузить скин: " + ex.Message;
            }
        }

        private void ShowDetails()
        {
            if (!_installing) return;
            var w = new DownloadDetailsWindow(this, _game.Stats);
            w.ShowDialog();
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

        private bool IsRunning(Instance inst) { return inst != null && _running.ContainsKey(inst.Id); }

        private bool CanStartSelected()
        {
            Instance inst = Selected;
            if (inst == null) return false;
            if (_running.ContainsKey(inst.Id) || _launching.Contains(inst.Id)) return false;
            if (_installing) return inst.Installed && _busyId != inst.Id;
            return true;
        }

        private void RefreshPlay()
        {
            Instance inst = Selected;
            bool has = inst != null;
            _newButton.IsEnabled = true;
            _deleteButton.IsEnabled = has && _busyId != inst.Id && !IsRunning(inst) && !_launching.Contains(inst.Id);
            if (!has) { _playButton.Content = "ИГРАТЬ"; _playButton.IsEnabled = false; return; }
            if (_installing && _busyId == inst.Id)
            {
                _playButton.Content = _stopping ? "ОСТАНАВЛИВАЮ…" : "ОСТАНОВИТЬ";
                _playButton.IsEnabled = !_stopping;
            }
            else if (IsRunning(inst))
            {
                _playButton.Content = "ОСТАНОВИТЬ ИГРУ";
                _playButton.IsEnabled = true;
            }
            else if (_launching.Contains(inst.Id))
            {
                _playButton.Content = "ЗАПУСК…";
                _playButton.IsEnabled = false;
            }
            else if (!inst.Installed)
            {
                _playButton.Content = _installing ? "ИДЁТ ЗАГРУЗКА…" : "УСТАНОВИТЬ";
                _playButton.IsEnabled = !_installing;
            }
            else
            {
                _playButton.Content = "ИГРАТЬ";
                _playButton.IsEnabled = true;
            }
        }

        private void Report(string text, int pct)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_installing) return;
                _status.Text = text;
                _progress.IsIndeterminate = pct < 0;
                if (pct >= 0)
                {
                    _progress.Value = pct;
                    _percentLabel.Text = pct + "%";
                }
                _percentLabel.Visibility = pct >= 0 ? Visibility.Visible : Visibility.Collapsed;
            }), DispatcherPriority.Background);
        }

        private async Task ActionAsync()
        {
            Instance inst = Selected;
            if (inst == null) return;
            if (_installing && _busyId == inst.Id)
            {
                if (_cts != null && !_stopping)
                {
                    _stopping = true;
                    _status.Text = "Останавливаю…";
                    RefreshPlay();
                    _cts.Cancel();
                }
                return;
            }
            Process running;
            if (_running.TryGetValue(inst.Id, out running))
            {
                try { if (!running.HasExited) running.Kill(); }
                catch (Exception ex) { _status.Text = "Не удалось остановить игру: " + ex.Message; }
                return;
            }
            if (_launching.Contains(inst.Id)) return;
            if (!inst.Installed)
            {
                if (_installing) return;
                await InstallAsync(inst);
            }
            else await PlayAsync(inst);
        }

        /// <summary>Запускает работу в фоне; при нажатии «Остановить» не ждёт её дольше 3 секунд.</summary>
        private async Task<T> RunStoppable<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
        {
            if (_pending != null && !_pending.IsCompleted) await Task.WhenAny(_pending, Task.Delay(10000));
            Task<T> t = Task.Run(() => work(ct));
            _pending = t;
            Task stop = Task.Delay(Timeout.Infinite, ct);
            Task first = await Task.WhenAny(t, stop);
            if (first == t) return await t;
            await Task.WhenAny(t, Task.Delay(3000));
            if (!t.IsCompleted) t.ContinueWith(x => { var ignored = x.Exception; });
            throw new OperationCanceledException(ct);
        }

        private DispatcherTimer _pollTimer;

        private void PollProgress()
        {
            if (!_installing) return;
            string stage, cur; long d, t; int df, tf, pct;
            _game.Stats.Snapshot(out stage, out cur, out d, out t, out df, out tf, out pct);
            if (t > 0 || tf > 0)
            {
                _progress.IsIndeterminate = false;
                _progress.Value = pct;
                _percentLabel.Text = pct + "%";
                _percentLabel.Visibility = Visibility.Visible;
            }
        }

        private void BeginBusy(Instance inst, string status)
        {
            if (_pollTimer == null)
            {
                _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _pollTimer.Tick += (s, e) => PollProgress();
            }
            _pollTimer.Start();
            _busyId = inst.Id;
            _installing = true;
            _stopping = false;
            _cts = new CancellationTokenSource();
            _progress.IsIndeterminate = false;
            _progress.Value = 0;
            _progress.Visibility = Visibility.Visible;
            _status.Text = status;
            RefreshPlay();
        }

        private void EndBusy()
        {
            if (_pollTimer != null) _pollTimer.Stop();
            _stopping = false;
            _installing = false;
            _busyId = null;
            if (_cts != null) { _cts.Dispose(); _cts = null; }
            _progress.IsIndeterminate = false;
            _progress.Visibility = Visibility.Collapsed;
            _percentLabel.Visibility = Visibility.Collapsed;
            _loading = true;
            RebuildList();
            _loading = false;
            ShowSelected();
        }

        private async Task InstallAsync(Instance inst)
        {
            BeginBusy(inst, "Начинаю загрузку…");
            Track(inst, false);
            Log.Write("Установка: " + inst.Name + " (" + inst.Version + " " + inst.Loader + ")");
            try
            {
                CancellationToken ct = _cts.Token;
                await RunStoppable<bool>(async c => { await _game.InstallAsync(inst, Report, c); return true; }, ct);
                Track(inst, true);
                if (inst.Id != "_resume")
                {
                    await ModrinthClient.EnsureFabricApiAsync(inst, t => Dispatcher.BeginInvoke(new Action(() => { if (_installing) _status.Text = t; })), ct);
                    SaveData();
                }
                _status.Text = "«" + inst.Name + "» установлена. Можно играть.";
                Log.Write("Установлено: " + inst.Name);
            }
            catch (OperationCanceledException)
            {
                Track(inst, false);
                _status.Text = "Загрузка остановлена. Нажмите «Установить» — продолжится с того же места.";
            }
            catch (Exception ex)
            {
                Track(inst, false);
                Log.Write("Ошибка установки: " + ex);
                _status.Text = "Не удалось установить: " + ex.Message;
            }
            finally
            {
                EndBusy();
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
            _launching.Add(inst.Id);
            RefreshPlay();
            if (!_installing) _status.Text = "Подготовка…";
            bool launched = false;
            try
            {
                // Fabric API для старых сборок: быстро и без ошибок, если интернета нет.
                if (!inst.FabricApiDone && (inst.Loader == "Fabric" || inst.Loader == "Quilt"))
                {
                    Task fa = Task.Run(() => ModrinthClient.EnsureFabricApiAsync(inst, t => { }, CancellationToken.None));
                    await Task.WhenAny(fa, Task.Delay(8000));
                    SaveData();
                }
                Action<string, int> rep = (t, p) => Dispatcher.BeginInvoke(new Action(() => { if (!_installing && Selected == inst) _status.Text = t; }));
                Process proc = await Task.Run(() => _game.PrepareAsync(inst, _store.Data.Settings, rep, CancellationToken.None));
                DateTime started = DateTime.UtcNow;
                proc.EnableRaisingEvents = true;
                try
                {
                    // Вывод игры пишем в журнал: так видно, почему она закрылась сразу (например, не та версия Java).
                    proc.StartInfo.UseShellExecute = false;
                    proc.StartInfo.RedirectStandardOutput = true;
                    proc.StartInfo.RedirectStandardError = true;
                    int lines = 0;
                    DataReceivedEventHandler h = (so, ev) =>
                    {
                        if (ev.Data == null) return;
                        if (lines++ < 300) Log.Write("[игра] " + ev.Data);
                        if (ev.Data.Contains("jimage.dll") || ev.Data.Contains("EXCEPTION_ACCESS_VIOLATION"))
                            lock (_jvmCrash) _jvmCrash.Add(inst.Id);
                    };
                    proc.OutputDataReceived += h;
                    proc.ErrorDataReceived += h;
                }
                catch { }
                proc.Exited += (s, e) => Dispatcher.BeginInvoke(new Action(() => OnGameExited(inst, started, proc)));
                proc.Start();
                try
                {
                    if (proc.StartInfo.RedirectStandardOutput) { proc.BeginOutputReadLine(); proc.BeginErrorReadLine(); }
                }
                catch { }
                launched = true;
                _running[inst.Id] = proc;
                inst.Launches++;
                inst.LastPlayedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                SaveData();
                Log.Write("Игра запущена: " + inst.Name);
                if (!_installing) _status.Text = "Игра запущена.";
            }
            catch (Exception ex)
            {
                Log.Write("Ошибка запуска: " + ex);
                _status.Text = "Не удалось запустить: " + ex.Message;
            }
            finally
            {
                _launching.Remove(inst.Id);
                RefreshPlay();
                if (launched) ShowSelected();
            }
        }

        private void OnGameExited(Instance inst, DateTime started, Process proc)
        {
            long played = (long)(DateTime.UtcNow - started).TotalSeconds;
            if (played > 0) inst.PlaySeconds += played;
            _running.Remove(inst.Id);
            SaveData();
            int code = 0;
            try { code = proc.ExitCode; } catch { }
            if (!_installing)
                _status.Text = code == 0
                    ? "Игра закрыта. Сыграно: " + FormatTime(played) + "."
                    : "Игра закрылась с кодом " + code + ". Сыграно: " + FormatTime(played) + ". Подробности: Настройки → Открыть журнал.";
            Log.Write("Игра закрыта (" + inst.Name + "), код " + code);
            bool jvm;
            lock (_jvmCrash) jvm = _jvmCrash.Remove(inst.Id);
            if (jvm && code != 0)
            {
                // Падение внутри Java (jimage.dll) = файлы среды Java скачались не до конца. Восстанавливаем и пробуем ещё раз.
                inst.NeedRepair = true;
                SaveData();
                Log.Write("Файлы Java повреждены, запускаю восстановление.");
                _status.Text = "Файлы Java повреждены. Восстанавливаю и запускаю заново…";
                if (!_repairTried.Contains(inst.Id))
                {
                    _repairTried.Add(inst.Id);
                    Dispatcher.BeginInvoke(new Action(() => { var ignored = PlayAsync(inst); }));
                }
                else _status.Text = "Игра снова упала из-за Java. Нажмите «Играть» ещё раз — файлы будут проверены заново.";
            }
            else _repairTried.Remove(inst.Id);
            _loading = true;
            RebuildList();
            _loading = false;
            ShowSelected();
        }

        // ---------- Фон и значок в трее ----------

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_exiting)
            {
                DisposeTray();
                return;
            }
            // Лаунчер всегда остаётся работать в фоне (в трее); выйти можно из меню значка.
            e.Cancel = true;
            EnsureTray();
            Hide();
        }

        private void StartShowListener()
        {
            var t = new Thread(() =>
            {
                try
                {
                    var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
                    while (true)
                    {
                        ev.WaitOne();
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            string req = Path.Combine(Paths.Root, "play.request");
                            string id = null;
                            try { if (File.Exists(req)) { id = File.ReadAllText(req).Trim(); File.Delete(req); } } catch { }
                            if (!string.IsNullOrEmpty(id)) PlayById(id);
                            else ShowFromTray();
                        }));
                    }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void EnsureTray()
        {
            if (_tray != null) return;
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Открыть W-Launcher", null, (s, e) => ShowFromTray());
            menu.Items.Add("Выйти", null, (s, e) => ExitApp());
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "W-Launcher",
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
            var win = new UpdateWindow(this, _update.Tag);
            win.Show();
            bool restart = false;
            try
            {
                Log.Write("Обновление до " + _update.Tag);
                await Updater.ApplyAsync(_update, BaseDir, (d, t) => Dispatcher.BeginInvoke(new Action(() => win.SetProgress(d, t))), m => Dispatcher.BeginInvoke(new Action(() => win.SetText(m, true))), win.Token);
                _readyTag = _update.Tag;
                _update = null;
                win.SetText("Устанавливаю и перезапускаю…", true);
                _updateStatus.Text = "Обновлено до " + _readyTag + ".";
                restart = true;
            }
            catch (OperationCanceledException)
            {
                _updateStatus.Text = "Обновление отменено.";
                win.CloseNow();
            }
            catch (Exception ex)
            {
                Log.Write("Обновление не удалось: " + ex);
                _updateStatus.Text = "Не удалось обновить: " + ex.Message;
                win.CloseNow();
            }
            finally
            {
                _updateBusy = false;
                _bannerButton.IsEnabled = true;
                _checkButton.IsEnabled = true;
            }
            if (restart)
            {
                await Task.Delay(700);
                Restart();
                win.CloseNow();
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
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = BaseDir, UseShellExecute = false, Arguments = "--restarted --wait-pid=" + Process.GetCurrentProcess().Id });
            }
            catch (Exception ex)
            {
                _updateStatus.Text = "Не удалось перезапустить: " + ex.Message + " Откройте w-launcher.exe вручную.";
                return;
            }
            _exiting = true;
            SaveData();
            DisposeTray();
            Environment.Exit(0); // выходим сразу, чтобы новая версия не ждала закрытия старой
        }

        private static string FormatDelay(TimeSpan d)
        {
            if (d.TotalSeconds < 60) return (int)d.TotalSeconds + " сек.";
            return (int)Math.Round(d.TotalMinutes) + " мин.";
        }
    }
}
