using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using WLauncher.Core.Data;
using WLauncher.Core.Modrinth;

namespace WLauncher.App
{
    /// <summary>Экран модов сборки: поиск в Modrinth, установка с зависимостями, список установленных.</summary>
    internal sealed class ModsView : StackPanel
    {
        private readonly Func<Instance> _current;
        private readonly Action _save;
        private readonly TextBlock _title = Theme.Label("", 22, Theme.Text, true);
        private readonly TextBox _query = Theme.Input();
        private readonly Button _search = Theme.Button("Найти", Theme.Green, Theme.GreenHover, 13);
        private readonly ListBox _results = Theme.List();
        private readonly Button _install = Theme.Button("Установить выбранный мод", Theme.Green, Theme.GreenHover, 13);
        private readonly ListBox _installed = Theme.List();
        private readonly Button _remove = Theme.Button("Удалить выбранный мод", Theme.Red, Theme.RedHover, 12, false);
        private readonly TextBlock _msg = Theme.Label("", 13, Theme.TextDim);
        private bool _busy;

        public ModsView(Func<Instance> current, Action save)
        {
            _current = current;
            _save = save;
            Margin = new Thickness(28, 10, 28, 10);
            Children.Add(_title);

            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 8), LastChildFill = true };
            DockPanel.SetDock(_search, Dock.Right);
            _search.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(_search);
            row.Children.Add(_query);
            Children.Add(row);
            _search.Click += async (s, e) => await SearchAsync();
            _query.KeyDown += async (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) await SearchAsync(); };

            _results.Height = 170;
            Children.Add(_results);
            _install.Margin = new Thickness(0, 8, 0, 8);
            _install.HorizontalAlignment = HorizontalAlignment.Left;
            _install.Click += async (s, e) => await InstallAsync();
            Children.Add(_install);

            Children.Add(Theme.Label("Установленные моды", 13, Theme.TextDim));
            _installed.Height = 110;
            _installed.Margin = new Thickness(0, 4, 0, 6);
            Children.Add(_installed);
            _remove.HorizontalAlignment = HorizontalAlignment.Left;
            _remove.Click += (s, e) => Remove();
            Children.Add(_remove);
            var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var openMods = Theme.Button("Открыть папку модов", Theme.Gray, Theme.GrayHover, 12, false);
            var site = Theme.Button("Сайт Modrinth (modrinth.com)", Theme.Gray, Theme.GrayHover, 12, false);
            site.Margin = new Thickness(8, 0, 0, 0);
            openMods.Click += (s, e) =>
            {
                Instance i = _current();
                if (i == null) return;
                try { ShellUtil.OpenFolder(ModsDir(i)); }
                catch (Exception ex) { _msg.Text = "Не удалось открыть папку: " + ex.Message; }
            };
            site.Click += (s, e) =>
            {
                try { ShellUtil.OpenUrl("https://modrinth.com/mods"); }
                catch (Exception ex) { _msg.Text = "Не удалось открыть сайт: " + ex.Message; }
            };
            links.Children.Add(openMods);
            links.Children.Add(site);
            Children.Add(links);
            Children.Add(Theme.Label("Свои моды: положите .jar в папку модов или перетащите файл в это окно.", 12, Theme.TextDim));
            _msg.Margin = new Thickness(0, 8, 0, 0);
            Children.Add(_msg);
            AllowDrop = true;
            Drop += (s, e) => OnDrop(e);
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        }

        private static string ModsDir(Instance i)
        {
            return System.IO.Path.Combine(Paths.InstanceDir(i.Id), "mods");
        }

        private void OnDrop(DragEventArgs e)
        {
            Instance inst = _current();
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (inst == null || files == null) return;
            int n = 0;
            try
            {
                System.IO.Directory.CreateDirectory(ModsDir(inst));
                foreach (string f in files)
                {
                    if (!f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
                    System.IO.File.Copy(f, System.IO.Path.Combine(ModsDir(inst), System.IO.Path.GetFileName(f)), true);
                    n++;
                }
                _msg.Text = n > 0 ? "Добавлено своих модов: " + n + "." : "Нужны файлы .jar.";
            }
            catch (Exception ex) { _msg.Text = "Не удалось добавить мод: " + ex.Message; }
            e.Handled = true;
            Refresh2();
        }

        private void FillInstalled(Instance inst)
        {
            _installed.Items.Clear();
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry m in inst.Mods)
            {
                known.Add(m.File);
                _installed.Items.Add(new ListBoxItem { Content = m.Title + "   (" + m.File + ")", Tag = m, Foreground = Theme.Text });
            }
            try
            {
                if (System.IO.Directory.Exists(ModsDir(inst)))
                    foreach (string f in System.IO.Directory.GetFiles(ModsDir(inst), "*.jar"))
                    {
                        string name = System.IO.Path.GetFileName(f);
                        if (known.Contains(name)) continue;
                        _installed.Items.Add(new ListBoxItem { Content = name + "   (свой мод)", Tag = f, Foreground = Theme.Text });
                    }
            }
            catch { }
        }

        public void Refresh()
        {
            Instance inst = _current();
            _results.Items.Clear();
            _installed.Items.Clear();
            if (inst == null) { _title.Text = "Моды"; return; }
            _title.Text = "Моды: " + inst.Name;
            if (inst.Loader == "Vanilla" || string.IsNullOrEmpty(inst.Loader))
            {
                _msg.Text = "У этой сборки нет загрузчика. Создайте сборку с Fabric, Quilt, Forge или NeoForge, и сюда можно будет ставить моды.";
                SetEnabled(false);
            }
            else
            {
                _msg.Text = "Моды берутся из Modrinth под Minecraft " + inst.Version + " и " + inst.Loader + ". Обязательные зависимости ставятся сами.";
                SetEnabled(true);
                if (!_busy) { var ignored = SearchAsync(); }
            }
            FillInstalled(inst);
        }

        private void SetEnabled(bool on)
        {
            _query.IsEnabled = on;
            _search.IsEnabled = on && !_busy;
            _install.IsEnabled = on && !_busy;
            _remove.IsEnabled = on && !_busy;
        }

        private async System.Threading.Tasks.Task SearchAsync()
        {
            Instance inst = _current();
            if (inst == null || _busy) return;
            _busy = true;
            SetEnabled(true);
            _msg.Text = "Загружаю список модов с Modrinth…";
            try
            {
                List<ModHit> hits = await ModrinthClient.SearchAsync(_query.Text, inst);
                _results.Items.Clear();
                foreach (ModHit h in hits)
                {
                    var p = new StackPanel();
                    p.Children.Add(Theme.Label(h.Title + (string.IsNullOrEmpty(h.Author) ? "" : "  —  " + h.Author), 14, Theme.Text, true));
                    var d = Theme.Label(h.Description, 12, Theme.TextDim);
                    d.TextTrimming = TextTrimming.CharacterEllipsis;
                    d.TextWrapping = TextWrapping.NoWrap;
                    p.Children.Add(d);
                    p.Children.Add(Theme.Label("Скачиваний: " + h.Downloads.ToString("N0"), 11, Theme.TextDim));
                    _results.Items.Add(new ListBoxItem { Content = p, Tag = h, Padding = new Thickness(6, 4, 6, 4) });
                }
                _msg.Text = hits.Count == 0 ? "Не найдено модов для Minecraft " + inst.Version + " и " + inst.Loader + "." : "Найдено: " + hits.Count + ". Выберите мод и нажмите «Установить».";
            }
            catch (Exception ex)
            {
                _msg.Text = "Не удалось выполнить поиск: " + ex.Message;
            }
            finally
            {
                _busy = false;
                SetEnabled(true);
            }
        }

        private async System.Threading.Tasks.Task InstallAsync()
        {
            Instance inst = _current();
            var sel = _results.SelectedItem as ListBoxItem;
            if (inst == null || _busy) return;
            if (sel == null) { _msg.Text = "Сначала выберите мод в списке."; return; }
            var hit = (ModHit)sel.Tag;
            _busy = true;
            SetEnabled(true);
            try
            {
                List<string> done = await ModrinthClient.InstallAsync(inst, hit.ProjectId, hit.Title, t => _msg.Dispatcher.BeginInvoke(new Action(() => _msg.Text = t)), CancellationToken.None);
                _save();
                _msg.Text = done.Count == 0 ? "«" + hit.Title + "» уже установлен." : "Установлено: " + string.Join(", ", done) + ".";
            }
            catch (Exception ex)
            {
                _save();
                _msg.Text = "Не удалось установить: " + ex.Message;
            }
            finally
            {
                _busy = false;
                Refresh2();
            }
        }

        private void Refresh2()
        {
            Instance inst = _current();
            if (inst != null) FillInstalled(inst);
            SetEnabled(inst != null && inst.Loader != "Vanilla" && !string.IsNullOrEmpty(inst.Loader));
        }

        private void Remove()
        {
            Instance inst = _current();
            var sel = _installed.SelectedItem as ListBoxItem;
            if (inst == null || sel == null) { _msg.Text = "Выберите мод в списке установленных."; return; }
            var own = sel.Tag as string;
            if (own != null)
            {
                try { System.IO.File.Delete(own); _msg.Text = "Удалён файл: " + System.IO.Path.GetFileName(own); }
                catch (Exception ex) { _msg.Text = "Не удалось удалить: " + ex.Message; }
                Refresh2();
                return;
            }
            var m = (ModEntry)sel.Tag;
            ModrinthClient.Remove(inst, m);
            _save();
            _msg.Text = "Удалено: " + m.Title + ". Если от него зависели другие моды, их можно удалить вручную.";
            Refresh2();
        }
    }
}
