using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.Installers;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.NeoForge;
using CmlLib.Core.Installer.NeoForge.Installers;
using WLauncher.Core.Data;
using WLauncher.Core.Nick;

namespace WLauncher.Core.Game
{
    public sealed class VersionEntry
    {
        public string Name;
        public string Type;
        public bool IsRelease { get { return string.Equals(Type, "release", StringComparison.OrdinalIgnoreCase); } }
    }

    /// <summary>Загрузка и запуск Minecraft с официальных серверов Mojang (через CmlLib.Core).</summary>
    public sealed class GameService
    {
        public readonly DownloadStats Stats = new DownloadStats();

        static GameService()
        {
            // По умолчанию .NET Framework держит только 2 соединения к одному серверу — отсюда медленные загрузки и «зависания».
            System.Net.ServicePointManager.DefaultConnectionLimit = 32;
        }

        private readonly List<HttpClient> _clients = new List<HttpClient>();

        /// <summary>
        /// Launcher для установки: умеренная параллельность (Mojang отвечает 429 при слишком частых запросах)
        /// и свой HttpClient, который закрывается после попытки, чтобы оборванные загрузки не держали файлы.
        /// </summary>
        private MinecraftLauncher NewInstallLauncher(MinecraftPath path)
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("W-Launcher");
            lock (_clients) _clients.Add(http);
            var p = MinecraftLauncherParameters.CreateDefault(path, http);
            p.GameInstaller = new ParallelGameInstaller(2, 4, 2048, http);
            return new MinecraftLauncher(p);
        }

        private void DisposeClients()
        {
            lock (_clients)
            {
                foreach (HttpClient c in _clients) { try { c.Dispose(); } catch { } }
                _clients.Clear();
            }
        }

        public async Task<List<VersionEntry>> GetVersionsAsync()
        {
            // Отдельная папка: список версий не должен конфликтовать с установкой за файл version_manifest_v2.json.
            string tmp = Path.Combine(Path.GetTempPath(), "w-launcher-manifest");
            Directory.CreateDirectory(tmp);
            var launcher = new MinecraftLauncher(new MinecraftPath(tmp));
            var all = await launcher.GetAllVersionsAsync();
            var list = new List<VersionEntry>();
            foreach (var v in all)
                list.Add(new VersionEntry { Name = v.Name, Type = Convert.ToString(v.Type) });
            return list;
        }

        private static MinecraftPath SharedPath()
        {
            Directory.CreateDirectory(Paths.Shared);
            return new MinecraftPath(Paths.Shared);
        }

        /// <summary>
        /// Путь сборки: папка игры (миры, моды, настройки) у каждой сборки своя,
        /// а библиотеки, ресурсы, версии и Java общие, поэтому одинаковые версии не скачиваются повторно.
        /// </summary>
        private static MinecraftPath InstancePath(Instance inst)
        {
            string dir = Paths.InstanceDir(inst.Id);
            Directory.CreateDirectory(dir);
            var p = new MinecraftPath(dir);
            SetDir(p, new[] { "Library", "Libraries" }, Path.Combine(Paths.Shared, "libraries"));
            SetDir(p, new[] { "Versions" }, Path.Combine(Paths.Shared, "versions"));
            SetDir(p, new[] { "Assets" }, Path.Combine(Paths.Shared, "assets"));
            SetDir(p, new[] { "Runtime" }, Path.Combine(Paths.Shared, "runtime"));
            return p;
        }

        private static void SetDir(MinecraftPath p, string[] names, string value)
        {
            foreach (string n in names)
            {
                PropertyInfo pi = typeof(MinecraftPath).GetProperty(n, BindingFlags.Public | BindingFlags.Instance);
                if (pi != null && pi.CanWrite && pi.PropertyType == typeof(string))
                {
                    Directory.CreateDirectory(value);
                    pi.SetValue(p, value, null);
                    return;
                }
            }
        }

        /// <summary>Id версии, которую надо запускать (для загрузчиков это профиль загрузчика).</summary>
        private async Task<string> ResolveVersionAsync(Instance inst, Action<string, int> progress, CancellationToken ct)
        {
            string loader = inst.Loader;
            if (string.IsNullOrEmpty(loader) || loader == "Vanilla")
            {
                inst.ResolvedVersion = inst.Version;
                return inst.Version;
            }
            if (loader == "Fabric" || loader == "Quilt")
            {
                if (string.IsNullOrEmpty(inst.LoaderVersion))
                {
                    Stats.SetStage("Поиск версии " + loader);
                    progress("Ищу версию " + loader + "…", 0);
                    inst.LoaderVersion = await LoaderService.LatestLoaderAsync(loader, inst.Version, ct);
                }
                Stats.SetStage("Установка " + loader);
                progress("Устанавливаю " + loader + " " + inst.LoaderVersion + "…", 0);
                inst.ResolvedVersion = await LoaderService.InstallProfileAsync(loader, inst.Version, inst.LoaderVersion, ct);
                return inst.ResolvedVersion;
            }

            // Forge и NeoForge: сначала ванильная игра (заодно скачается Java), потом официальный установщик загрузчика.
            if (inst.LoaderDone && !string.IsNullOrEmpty(inst.ResolvedVersion)
                && File.Exists(Path.Combine(Paths.Shared, "versions", inst.ResolvedVersion, inst.ResolvedVersion + ".json")))
                return inst.ResolvedVersion;

            var launcher = NewInstallLauncher(InstancePath(inst));
            Hook(launcher, progress);
            Stats.SetStage("Скачивание Minecraft " + inst.Version);
            await launcher.InstallAsync(inst.Version, ct);

            Stats.SetStage("Установка " + loader);
            progress("Устанавливаю " + loader + " (это может занять несколько минут)…", -1);
            var fileProg = new Prog<InstallerProgressChangedEventArgs>(e => Stats.SetFiles(e.Name, e.ProgressedTasks, e.TotalTasks));
            var byteProg = new Prog<ByteProgress>(b => Stats.SetBytes(b.ProgressedBytes, b.TotalBytes));
            var outProg = new Prog<string>(t => { if (!string.IsNullOrWhiteSpace(t)) progress(loader + ": " + t, -1); });
            string name;
            if (loader == "Forge")
            {
                var fi = new ForgeInstaller(launcher);
                name = await fi.Install(inst.Version, new ForgeInstallOptions { FileProgress = fileProg, ByteProgress = byteProg, InstallerOutput = outProg });
                int k = name.IndexOf("forge-", StringComparison.OrdinalIgnoreCase);
                inst.LoaderVersion = k >= 0 ? name.Substring(k + 6) : name;
            }
            else if (loader == "NeoForge")
            {
                if (string.IsNullOrEmpty(inst.LoaderVersion))
                    inst.LoaderVersion = await LoaderService.LatestNeoForgeAsync(inst.Version);
                var ni = new NeoForgeInstaller(launcher);
                name = await ni.Install(inst.Version, inst.LoaderVersion, new NeoForgeInstallOptions { FileProgress = fileProg, ByteProgress = byteProg, InstallerOutput = outProg });
            }
            else throw new InvalidOperationException("Загрузчик пока не поддерживается: " + loader);
            inst.ResolvedVersion = name;
            inst.LoaderDone = true;
            return name;
        }

        /// <summary>
        /// Скачивает всё нужное для игры. При обрыве связи повторяет попытки, уже скачанные файлы не качаются заново.
        /// </summary>
        private long _lastProgress = Stopwatch.GetTimestamp();

        private void Touch()
        {
            System.Threading.Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
        }

        public async Task InstallAsync(Instance inst, Action<string, int> progress, CancellationToken ct)
        {
            int attempt = 0;
            Stats.Reset();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                DisposeClients();
                try
                {
                    Touch();
                    string id = await ResolveVersionAsync(inst, progress, ct);
                    var launcher = NewInstallLauncher(InstancePath(inst));
                    Hook(launcher, progress);
                    progress("Проверяю уже скачанные файлы…", -1);
                    Touch();
                    // Если 30 секунд нет ни байта, считаем загрузку зависшей и пробуем заново (уже скачанное не качается повторно).
                    using (var stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        Task watchdog = Task.Run(async () =>
                        {
                            try
                            {
                                while (!stall.IsCancellationRequested)
                                {
                                    await Task.Delay(5000, stall.Token);
                                    double idle = (Stopwatch.GetTimestamp() - System.Threading.Interlocked.Read(ref _lastProgress)) / (double)Stopwatch.Frequency;
                                    if (idle > 30) { stall.Cancel(); return; }
                                }
                            }
                            catch (OperationCanceledException) { }
                        });
                        try { await launcher.InstallAsync(id, stall.Token); }
                        finally { stall.Cancel(); }
                    }
                    DisposeClients();
                    inst.Installed = true;
                    return;
                }
                catch (Exception ex)
                {
                    DisposeClients(); // закрываем соединения, чтобы оборванные загрузки отпустили файлы
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    attempt++;
                    Log.Write("Установка «" + inst.Name + "» (" + inst.Version + " " + inst.Loader + "), попытка " + attempt + ": " + ex);
                    if (attempt > 40) throw;
                    int wait = Math.Min(60, 3 * attempt);
                    string why = ex is OperationCanceledException ? "загрузка зависла" : Short(ex);
                    for (int s = wait; s > 0; s--)
                    {
                        progress("Проблема со связью (" + why + "). Повтор через " + s + " с (попытка " + attempt + ")…", -1);
                        await Task.Delay(1000, ct);
                    }
                }
            }
        }

        private static string Short(Exception ex)
        {
            string m = ex.Message ?? "ошибка";
            return m.Length > 80 ? m.Substring(0, 80) + "…" : m;
        }

        private void Hook(MinecraftLauncher launcher, Action<string, int> progress, bool track = true)
        {
            var clock = Stopwatch.StartNew();
            long last = -1000;
            Stats.SetStage("Скачивание файлов игры");
            launcher.ByteProgressChanged += (sender, e) =>
            {
                Touch();
                if (track) Stats.SetBytes(e.ProgressedBytes, e.TotalBytes);
            };
            launcher.FileProgressChanged += (sender, e) =>
            {
                Touch();
                if (track) Stats.SetFiles(e.Name, e.ProgressedTasks, e.TotalTasks);
                long now = clock.ElapsedMilliseconds;
                if (now - last < 150 && e.ProgressedTasks < e.TotalTasks) return;
                last = now;
                int pct = e.TotalTasks > 0 ? (int)(e.ProgressedTasks * 100L / e.TotalTasks) : 0;
                if (track)
                {
                    string cur, stage; long d, t; int df, tf;
                    Stats.Snapshot(out stage, out cur, out d, out t, out df, out tf, out pct);
                }
                progress("Загрузка: " + e.Name, pct);
            };
        }

        private static HttpClient _probe;

        /// <summary>Быстрая проверка интернета: без неё игру собираем из локальных файлов.</summary>
        private static async Task<bool> IsOnlineAsync()
        {
            try
            {
                if (_probe == null) _probe = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
                using (var r = await _probe.GetAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json", HttpCompletionOption.ResponseHeadersRead))
                    return r.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        /// <summary>Готовит процесс запуска установленной сборки; без интернета работает из уже скачанных файлов.</summary>
        public async Task<Process> PrepareAsync(Instance inst, LauncherSettings settings, Action<string, int> progress, CancellationToken ct)
        {
            string id = !string.IsNullOrEmpty(inst.ResolvedVersion) ? inst.ResolvedVersion : await ResolveVersionAsync(inst, progress, ct);
            SkinService.Apply(inst, settings);
            var launcher = new MinecraftLauncher(InstancePath(inst));
            Hook(launcher, progress, false);
            var option = new MLaunchOption
            {
                Session = MSession.CreateOfflineSession(NickFormat.Strip(settings.Nickname)),
                MaximumRamMb = settings.MaxRamMb
            };
            if (!inst.Installed || inst.NeedRepair)
            {
                // Файлы повреждены (например, обрыв при загрузке Java): полная проверка и докачка недостающего.
                progress("Проверяю и восстанавливаю файлы игры…", -1);
                Process rp = await launcher.InstallAndBuildProcessAsync(id, option);
                inst.NeedRepair = false;
                return rp;
            }

            // Игра уже установлена: проверять хеши тысяч файлов при каждом запуске долго, поэтому собираем запуск сразу.
            try
            {
                Process p = await launcher.BuildProcessAsync(id, option);
                Log.Write("Запуск без проверки файлов: " + id);
                return p;
            }
            catch (Exception ex)
            {
                Log.Write("Быстрый запуск не удался (" + ex.Message + "), проверяю файлы.");
                if (!await IsOnlineAsync()) throw;
                return await launcher.InstallAndBuildProcessAsync(id, option);
            }
        }
    }
}
