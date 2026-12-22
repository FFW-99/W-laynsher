using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WLauncher.Installer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.ThreadException += (s, e) => Fail("Установщик: ошибка", e.Exception.ToString());
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Fail("Установщик: ошибка", e.ExceptionObject == null ? "неизвестная ошибка" : e.ExceptionObject.ToString());
            try
            {
                // Если лаунчер уже установлен, не ставим заново, а сразу открываем его (он сам обновится).
                // Принудительная переустановка: w-Launcher-Setup.exe --reinstall
                string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "w-Launcher", "w-launcher.exe");
                if (Array.IndexOf(args, "--reinstall") < 0 && File.Exists(installed))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(installed) { WorkingDirectory = Path.GetDirectoryName(installed), UseShellExecute = false });
                        return;
                    }
                    catch (Exception ex)
                    {
                        Fail("Не удалось открыть установленный лаунчер", Describe(ex));
                    }
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new InstallerForm());
            }
            catch (Exception ex)
            {
                Fail("Установщик не запустился", ex.ToString());
            }
        }

        /// <summary>Сообщение об ошибке с кодом Windows и типом: так видно, что именно отказало.</summary>
        internal static string Describe(Exception ex)
        {
            var w = ex as Win32Exception;
            return ex.Message + (w != null ? " (код Windows " + w.NativeErrorCode + ")" : "") + " [" + ex.GetType().Name + "]";
        }

        internal static void Fail(string title, string text)
        {
            string path = Path.Combine(Path.GetTempPath(), "w-launcher-error.log");
            try { File.AppendAllText(path, "[" + DateTime.Now.ToString("s") + "] " + title + ": " + text + Environment.NewLine + Environment.NewLine); }
            catch { }
            try { MessageBox.Show(text + "\n\nПодробности записаны в файл:\n" + path, title, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            catch { }
        }
    }

    internal sealed class InstallerForm : Form
    {
        private const string DefaultZip = "https://github.com/FFW-99/W-laynsher/releases/latest/download/w-launcher-windows.zip";

        private readonly TextBox _source = new TextBox();
        private readonly TextBox _dir = new TextBox();
        private readonly CheckBox _desktop = new CheckBox();
        private readonly CheckBox _menu = new CheckBox();
        private readonly CheckBox _run = new CheckBox();
        private readonly ProgressBar _progress = new ProgressBar();
        private readonly Label _status = new Label();
        private readonly Button _install = new Button();

        public InstallerForm()
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            Text = "Установка w-Launcher " + v.Major + "." + v.Minor + "." + v.Build;
            ClientSize = new Size(540, 330);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(0x1e, 0x1e, 0x1e);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.5f);

            AddLabel("Ссылка на ZIP-архив лаунчера или путь к файлу:", 16, 14);
            _source.SetBounds(16, 38, 508, 26);
            _source.Text = DefaultZip;
            Controls.Add(_source);

            AddLabel("Папка установки:", 16, 76);
            _dir.SetBounds(16, 100, 508, 26);
            _dir.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "w-Launcher");
            Controls.Add(_dir);

            SetupCheck(_desktop, "Создать ярлык на рабочем столе", 140, true);
            SetupCheck(_menu, "Создать ярлык в меню «Пуск»", 166, true);
            SetupCheck(_run, "Запустить после установки", 192, true);

            _progress.SetBounds(16, 232, 508, 18);
            Controls.Add(_progress);
            _status.SetBounds(16, 256, 508, 22);
            _status.Text = "Готов к установке.";
            Controls.Add(_status);

            _install.SetBounds(404, 288, 120, 32);
            _install.Text = "Установить";
            _install.FlatStyle = FlatStyle.Flat;
            _install.BackColor = Color.FromArgb(0x3c, 0x8a, 0x2e);
            _install.ForeColor = Color.White;
            _install.Click += async (s, e) => await InstallAsync();
            Controls.Add(_install);
        }

        private void AddLabel(string text, int x, int y)
        {
            var l = new Label { Text = text, AutoSize = true, Left = x, Top = y, ForeColor = Color.Gainsboro };
            Controls.Add(l);
        }

        private void SetupCheck(CheckBox c, string text, int y, bool on)
        {
            c.Text = text;
            c.Checked = on;
            c.AutoSize = true;
            c.Left = 16;
            c.Top = y;
            c.ForeColor = Color.White;
            Controls.Add(c);
        }

        private void Status(string text) { _status.Text = text; }

        private async Task InstallAsync()
        {
            string src = _source.Text.Trim();
            string dir = _dir.Text.Trim();
            if (src.Length == 0 || dir.Length == 0)
            {
                MessageBox.Show("Укажите ссылку (или файл) и папку установки.", "w-Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _install.Enabled = false;
            string zip = Path.Combine(Path.GetTempPath(), "w-launcher-install.zip");
            string step = "загрузка";
            var warnings = new System.Collections.Generic.List<string>();
            try
            {
                Status("Загрузка…");
                if (File.Exists(src))
                {
                    File.Copy(src, zip, true);
                }
                else
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "w-Launcher-Setup";
                        wc.DownloadProgressChanged += (s, e) => _progress.Value = Math.Min(100, e.ProgressPercentage);
                        await wc.DownloadFileTaskAsync(new Uri(src), zip);
                    }
                }

                step = "распаковка в папку " + dir;
                Status("Распаковка…");
                _progress.Value = 0;
                await Task.Run(() => Extract(zip, dir, (i, total) => BeginInvoke((Action)(() => _progress.Value = Math.Min(100, i * 100 / Math.Max(1, total))))));

                string exe = Path.Combine(dir, "w-launcher.exe");
                if (!File.Exists(exe)) throw new FileNotFoundException("В архиве нет w-launcher.exe", exe);
                try { File.Delete(zip); } catch { }
                _progress.Value = 100;

                // Ярлыки: если не вышло, установка всё равно считается удавшейся.
                step = "ярлыки";
                try
                {
                    if (_desktop.Checked)
                        ShortcutMaker.Create(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "w-Launcher.lnk"), exe, dir, "w-Launcher");
                    if (_menu.Checked)
                        ShortcutMaker.Create(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "w-Launcher.lnk"), exe, dir, "w-Launcher");
                }
                catch (Exception ex)
                {
                    warnings.Add("Не удалось создать ярлык: " + Program.Describe(ex));
                }

                Status("Готово.");
                if (_run.Checked)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false });
                    }
                    catch (Exception ex)
                    {
                        warnings.Add("Лаунчер установлен, но Windows не дала его запустить: " + Program.Describe(ex)
                            + "\nСкорее всего, файл заблокировал антивирус (Защитник Windows). Файл лежит здесь: " + exe);
                    }
                }
                string message = "w-Launcher установлен:\n" + dir;
                if (warnings.Count > 0) message += "\n\n" + string.Join("\n\n", warnings);
                MessageBox.Show(message, "w-Launcher", MessageBoxButtons.OK, warnings.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                Status("Ошибка установки.");
                Program.Fail("Не удалось установить (шаг: " + step + ")", Program.Describe(ex));
                _install.Enabled = true;
            }
        }

        private static void Extract(string zip, string dest, Action<int, int> progress)
        {
            Directory.CreateDirectory(dest);
            string root = Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                int total = archive.Entries.Count;
                int i = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    i++;
                    string target = Path.GetFullPath(Path.Combine(dest, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Небезопасный путь в архиве: " + entry.FullName);
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                    progress(i, total);
                }
            }
        }
    }
}
