using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using WLauncher.Core.Data;
using WLauncher.Core.Game;

namespace WLauncher.App
{
    /// <summary>Окно «Новая сборка»: название, значок, загрузчик модов (иконками) и версия Minecraft из списка Mojang.</summary>
    internal sealed class NewInstanceDialog : Window
    {
        private readonly Task<List<VersionEntry>> _versionsTask;
        private readonly Task<LoaderService.Support> _supportTask;
        private readonly TextBox _name = Theme.Input();
        private readonly TextBox _filter = Theme.Input();
        private readonly CheckBox _snapshots = new CheckBox();
        private readonly ListBox _versions = Theme.List();
        private readonly TextBlock _message = Theme.Label("Загружаю список версий…", 13, Theme.TextDim);
        private readonly Button _create = Theme.Button("Создать", Theme.Green, Theme.GreenHover);
        private readonly Button _iconButton = GlowButton.Create(null);
        private string _customIconSource;
        private readonly Dictionary<string, Button> _loaderButtons = new Dictionary<string, Button>();
        private List<VersionEntry> _all = new List<VersionEntry>();
        private LoaderService.Support _support;
        private string _loader = "Vanilla";
        private int _iconIndex = -1;

        public Instance Result { get; private set; }

        public NewInstanceDialog(Window owner, Task<List<VersionEntry>> versionsTask, Task<LoaderService.Support> supportTask)
        {
            _versionsTask = versionsTask;
            _supportTask = supportTask;
            Owner = owner;
            Title = "Новая сборка";
            Width = 500;
            Height = Math.Min(720, SystemParameters.WorkArea.Height - 30);
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.Background;

            _iconButton.Width = 56;
            _iconButton.Height = 56;
            _iconButton.Margin = new Thickness(0, 0, 10, 0);
            _iconButton.ToolTip = "Выбрать иконку сборки";
            var root = new StackPanel();
            root.Children.Add(Theme.Label("Название и иконка", 13, Theme.TextDim));
            var nameRow = new DockPanel { Margin = new Thickness(0, 4, 0, 12), LastChildFill = true };
            _iconButton.Click += (s, e) =>
            {
                var picker = new IconPickerWindow(this);
                if (picker.ShowDialog() != true) return;
                if (picker.Selected == -3) { _customIconSource = picker.CustomPath; _iconIndex = -1; }
                else if (picker.Selected >= -1) { _customIconSource = null; _iconIndex = picker.Selected; }
                RefreshIcon();
            };
            DockPanel.SetDock(_iconButton, Dock.Left);
            nameRow.Children.Add(_iconButton);
            _name.VerticalAlignment = VerticalAlignment.Center;
            nameRow.Children.Add(_name);
            root.Children.Add(nameRow);

            root.Children.Add(Theme.Label("Загрузчик модов (издание игры)", 13, Theme.TextDim));
            var loaderRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 12) };
            foreach (string l in LoaderService.Available)
            {
                string loader = l;
                var content = new StackPanel { Width = 72 };
                var ico = LoaderIcon.Create(loader, 34);
                ico.HorizontalAlignment = HorizontalAlignment.Center;
                content.Children.Add(ico);
                var label = Theme.Label(loader, 11, Theme.Text);
                label.TextAlignment = TextAlignment.Center;
                label.Margin = new Thickness(0, 4, 0, 0);
                content.Children.Add(label);
                var b = GlowButton.Create(content);
                b.Margin = new Thickness(0, 0, 8, 0);
                b.Click += (s, e) => { _loader = loader; RefreshLoaders(); };
                _loaderButtons[loader] = b;
                loaderRow.Children.Add(b);
            }
            root.Children.Add(loaderRow);

            root.Children.Add(Theme.Label("Версия Minecraft", 13, Theme.TextDim));
            _filter.Margin = new Thickness(0, 4, 0, 6);
            _filter.TextChanged += (s, e) => Fill();
            root.Children.Add(_filter);

            _snapshots.Content = "Показать снапшоты и старые версии";
            _snapshots.Foreground = Theme.Text;
            _snapshots.Margin = new Thickness(0, 0, 0, 8);
            _snapshots.Checked += (s, e) => Fill();
            _snapshots.Unchecked += (s, e) => Fill();
            root.Children.Add(_snapshots);

            _versions.Height = Math.Max(120, Height - 470);
            _versions.SelectionChanged += (s, e) =>
            {
                var v = _versions.SelectedItem as ListBoxItem;
                if (v != null && string.IsNullOrWhiteSpace(_name.Text)) _name.Text = (string)v.Tag;
                RefreshLoaders();
            };
            root.Children.Add(_versions);

            _message.Margin = new Thickness(0, 8, 0, 0);
            root.Children.Add(_message);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = Theme.Button("Отмена", Theme.Gray, Theme.GrayHover);
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += (s, e) => DialogResult = false;
            _create.Click += (s, e) => Create();
            buttons.Children.Add(cancel);
            buttons.Children.Add(_create);
            root.Children.Add(buttons);
            Content = new ScrollViewer { Content = new Border { Padding = new Thickness(18), Child = root }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            RefreshIcon();
            RefreshLoaders();
            Loaded += async (s, e) => await LoadAsync();
        }

        private void RefreshIcon()
        {
            if (_customIconSource != null)
            {
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(_customIconSource);
                    bmp.DecodePixelWidth = 96;
                    bmp.EndInit();
                    _iconButton.Content = new Image { Source = bmp, Width = 40, Height = 40 };
                    return;
                }
                catch { _customIconSource = null; }
            }
            _iconButton.Content = _iconIndex >= 0 ? LoaderIcon.Block(_iconIndex, 40) : LoaderIcon.Create(_loader, 40);
        }

        private string SelectedVersion()
        {
            var sel = _versions.SelectedItem as ListBoxItem;
            return sel == null ? null : (string)sel.Tag;
        }

        /// <summary>Серым показываем издания, которых нет для выбранной версии.</summary>
        private void RefreshLoaders()
        {
            string ver = SelectedVersion();
            if (ver != null && _support != null && !_support.Supports(_loader, ver)) _loader = "Vanilla";
            foreach (KeyValuePair<string, Button> kv in _loaderButtons)
            {
                bool ok = ver == null || _support == null || _support.Supports(kv.Key, ver);
                kv.Value.IsEnabled = ok;
                kv.Value.Opacity = ok ? 1.0 : 0.35;
                kv.Value.ToolTip = ok ? null : "Это издание (" + kv.Key + ") не поддерживается для версии " + ver;
                ToolTipService.SetShowOnDisabled(kv.Value, true);
                kv.Value.BorderBrush = kv.Key == _loader ? Theme.Brush(Theme.Green) : Theme.Border;
            }
            if (_iconIndex < 0 && _customIconSource == null) RefreshIcon();
        }

        private async Task LoadAsync()
        {
            try
            {
                _all = await _versionsTask;
                _message.Text = "Версий: " + _all.Count + ". Выберите нужную.";
                Fill();
            }
            catch (Exception ex)
            {
                _message.Text = "Не удалось получить список версий: " + ex.Message;
            }
            try
            {
                _support = await _supportTask;
                RefreshLoaders();
            }
            catch { }
        }

        private void Fill()
        {
            string keep = SelectedVersion();
            _versions.Items.Clear();
            string f = (_filter.Text ?? "").Trim();
            bool all = _snapshots.IsChecked == true;

            if (f.Length == 0)
            {
                VersionEntry rel = null, snap = null;
                foreach (VersionEntry v in _all)
                {
                    if (rel == null && v.IsRelease) rel = v;
                    if (snap == null && string.Equals(v.Type, "snapshot", StringComparison.OrdinalIgnoreCase)) snap = v;
                }
                if (rel != null) _versions.Items.Add(Special("grass", "Последняя версия", rel.Name));
                if (snap != null) _versions.Items.Add(Special("dirt", "Последний снапшот", snap.Name));
            }

            foreach (VersionEntry v in _all)
            {
                if (!all && !v.IsRelease) continue;
                if (f.Length > 0 && v.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _versions.Items.Add(new ListBoxItem
                {
                    Content = v.Name + (v.IsRelease ? "" : "   (" + v.Type + ")"),
                    Tag = v.Name,
                    Foreground = Theme.Text,
                    Padding = new Thickness(6, 3, 6, 3)
                });
            }
        }

        private static ListBoxItem Special(string icon, string title, string version)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(LoaderIcon.Special(icon, 26));
            var t = Theme.Label(title + "  (" + version + ")", 14, Theme.Text, true);
            t.Margin = new Thickness(8, 0, 0, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t);
            return new ListBoxItem { Content = row, Tag = version, Padding = new Thickness(6, 3, 6, 3) };
        }

        private void Create()
        {
            string version = SelectedVersion();
            if (version == null)
            {
                _message.Text = "Выберите версию из списка.";
                return;
            }
            string name = (_name.Text ?? "").Trim();
            if (name.Length == 0) name = version;
            Result = new Instance
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name,
                Version = version,
                Loader = _loader,
                IconIndex = _iconIndex
            };
            if (_customIconSource != null)
            {
                try { Result.CustomIcon = IconStore.Save(Result.Id, _customIconSource); } catch { }
            }
            DialogResult = true;
        }
    }
}
