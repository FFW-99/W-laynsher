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

        /// <summary>Id версии, которую надо запускать (для Fabric/Quilt это профиль загрузчика).</summary>
        private static async Task<string> ResolveVersionAsync(Instance inst, Action<string, int> progress, CancellationToken ct)
        {
            if (inst.Loader == "Vanilla" || string.IsNullOrEmpty(inst.Loader)) return inst.Version;
            if (string.IsNullOrEmpty(inst.LoaderVersion))
            {
                progress("Ищу версию " + inst.Loader + "…", 0);
                inst.LoaderVersion = await LoaderService.LatestLoaderAsync(inst.Loader, inst.Version, ct);
            }
            progress("Устанавливаю " + inst.Loader + " " + inst.LoaderVersion + "…", 0);
            return await LoaderService.InstallProfileAsync(inst.Loader, inst.Version, inst.LoaderVersion, ct);
        }

        /// <summary>
        /// Скачивает всё нужное для игры. При обрыве связи повторяет попытки, уже скачанные файлы не качаются заново.
        /// </summary>
        public async Task InstallAsync(Instance inst, Action<string, int> progress, CancellationToken ct)
        {
            int attempt = 0;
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

        private static void Hook(MinecraftLauncher launcher, Action<string, int> progress)
        {
            var clock = Stopwatch.StartNew();
            long last = -1000;
            launcher.FileProgressChanged += (sender, e) =>
            {
                long now = clock.ElapsedMilliseconds;
                if (now - last < 120 && e.ProgressedTasks < e.TotalTasks) return;
                last = now;
                int pct = e.TotalTasks > 0 ? (int)(e.ProgressedTasks * 100L / e.TotalTasks) : 0;
                progress("Загрузка файлов: " + e.Name + " (" + e.ProgressedTasks + " из " + e.TotalTasks + ")", pct);
            };
        }

        /// <summary>Готовит процесс запуска уже установленной сборки.</summary>
        public async Task<Process> PrepareAsync(Instance inst, LauncherSettings settings, Action<string, int> progress, CancellationToken ct)
        {
            string id = await ResolveVersionAsync(inst, progress, ct);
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
