using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using WLauncher.Core.Data;
using WLauncher.Core.Game;

namespace WLauncher.App
{
    /// <summary>Окно «Новая сборка»: название и версия Minecraft из официального списка Mojang.</summary>
    internal sealed class NewInstanceDialog : Window
    {
        private readonly Task<List<VersionEntry>> _versionsTask;
        private readonly TextBox _name = Theme.Input();
        private readonly TextBox _filter = Theme.Input();
        private readonly CheckBox _snapshots = new CheckBox();
        private readonly ListBox _versions = Theme.List();
        private readonly TextBlock _message = Theme.Label("Загружаю список версий…", 13, Theme.TextDim);
        private readonly Button _create = Theme.Button("Создать", Theme.Green, Theme.GreenHover);
        private readonly ComboBox _loader = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        private List<VersionEntry> _all = new List<VersionEntry>();

        public Instance Result { get; private set; }

        public NewInstanceDialog(Window owner, Task<List<VersionEntry>> versionsTask)
        {
            _versionsTask = versionsTask;
            Owner = owner;
            Title = "Новая сборка";
            Width = 460;
            Height = 620;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.Background;

            var root = new StackPanel { Margin = new Thickness(18) };
            root.Children.Add(Theme.Label("Название", 13, Theme.TextDim));
            _name.Margin = new Thickness(0, 4, 0, 12);
            root.Children.Add(_name);

            root.Children.Add(Theme.Label("Загрузчик модов (Forge и NeoForge появятся позже)", 13, Theme.TextDim));
            foreach (string l in LoaderService.Available) _loader.Items.Add(l);
            _loader.SelectedIndex = 0;
            root.Children.Add(_loader);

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

            _versions.Height = 250;
            _versions.SelectionChanged += (s, e) =>
            {
                var v = _versions.SelectedItem as ListBoxItem;
                if (v != null && string.IsNullOrWhiteSpace(_name.Text)) _name.Text = (string)v.Tag;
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
            Content = root;

            Loaded += async (s, e) => await LoadAsync();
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
        }

        private void Fill()
        {
            _versions.Items.Clear();
            string f = (_filter.Text ?? "").Trim();
            bool all = _snapshots.IsChecked == true;
            int shown = 0;
            foreach (VersionEntry v in _all)
            {
                if (!all && !v.IsRelease) continue;
                if (f.Length > 0 && v.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var item = new ListBoxItem
                {
                    Content = v.Name + (v.IsRelease ? "" : "   (" + v.Type + ")"),
                    Tag = v.Name,
                    Foreground = Theme.Text,
                    Padding = new Thickness(6, 3, 6, 3)
                };
                _versions.Items.Add(item);
                if (++shown >= 500) break;
            }
        }

        private void Create()
        {
            var sel = _versions.SelectedItem as ListBoxItem;
            if (sel == null)
            {
                _message.Text = "Выберите версию из списка.";
                return;
            }
            string version = (string)sel.Tag;
            string name = (_name.Text ?? "").Trim();
            if (name.Length == 0) name = version;
            Result = new Instance
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name,
                Version = version,
                Loader = (string)_loader.SelectedItem ?? "Vanilla"
            };
            DialogResult = true;
        }
    }
}
