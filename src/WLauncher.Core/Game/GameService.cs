using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

        public async Task<List<VersionEntry>> GetVersionsAsync()
        {
            var launcher = new MinecraftLauncher(SharedPath());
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

            var launcher = new MinecraftLauncher(InstancePath(inst));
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
        public async Task InstallAsync(Instance inst, Action<string, int> progress, CancellationToken ct)
        {
            int attempt = 0;
            Stats.Reset();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string id = await ResolveVersionAsync(inst, progress, ct);
                    var launcher = new MinecraftLauncher(InstancePath(inst));
                    Hook(launcher, progress);
                    await launcher.InstallAsync(id, ct);
                    inst.Installed = true;
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException();
                    attempt++;
                    if (attempt > 40) throw;
                    int wait = Math.Min(60, 3 * attempt);
                    for (int s = wait; s > 0; s--)
                    {
                        progress("Проблема со связью (" + Short(ex) + "). Повтор через " + s + " с (попытка " + attempt + ")…", -1);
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

        private void Hook(MinecraftLauncher launcher, Action<string, int> progress)
        {
            var clock = Stopwatch.StartNew();
            long last = -1000;
            Stats.SetStage("Скачивание файлов игры");
            launcher.ByteProgressChanged += (sender, e) =>
            {
                Stats.SetBytes(e.ProgressedBytes, e.TotalBytes);
            };
            launcher.FileProgressChanged += (sender, e) =>
            {
                Stats.SetFiles(e.Name, e.ProgressedTasks, e.TotalTasks);
                long now = clock.ElapsedMilliseconds;
                if (now - last < 150 && e.ProgressedTasks < e.TotalTasks) return;
                last = now;
                string cur, stage; long d, t; int df, tf, pct;
                Stats.Snapshot(out stage, out cur, out d, out t, out df, out tf, out pct);
                progress("Загрузка: " + pct + "%  —  " + e.Name, pct);
            };
        }

        /// <summary>Готовит процесс запуска уже установленной сборки.</summary>
        public async Task<Process> PrepareAsync(Instance inst, LauncherSettings settings, Action<string, int> progress, CancellationToken ct)
        {
            string id = !string.IsNullOrEmpty(inst.ResolvedVersion) ? inst.ResolvedVersion : await ResolveVersionAsync(inst, progress, ct);
            SkinService.Apply(inst, settings);
            var launcher = new MinecraftLauncher(InstancePath(inst));
            Hook(launcher, progress);
            var option = new MLaunchOption
            {
                Session = MSession.CreateOfflineSession(NickFormat.Strip(settings.Nickname)),
                MaximumRamMb = settings.MaxRamMb
            };
            return await launcher.InstallAndBuildProcessAsync(id, option);
        }
    }
}
