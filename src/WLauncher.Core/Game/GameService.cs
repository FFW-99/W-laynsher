using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using WLauncher.Core.Data;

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
            var launcher = new MinecraftLauncher(new MinecraftPath(Paths.Shared));
            var all = await launcher.GetAllVersionsAsync();
            var list = new List<VersionEntry>();
            foreach (var v in all)
                list.Add(new VersionEntry { Name = v.Name, Type = Convert.ToString(v.Type) });
            return list;
        }

        /// <summary>Докачивает недостающее (игра, библиотеки, ресурсы, Java) и готовит процесс запуска.</summary>
        public async Task<Process> PrepareAsync(Instance inst, LauncherSettings settings, Action<string, int> progress)
        {
            var path = new MinecraftPath(Paths.InstanceDir(inst.Id));
            var launcher = new MinecraftLauncher(path);
            launcher.FileProgressChanged += (sender, e) =>
            {
                int pct = e.TotalTasks > 0 ? (int)(e.ProgressedTasks * 100L / e.TotalTasks) : 0;
                progress("Загрузка файлов: " + e.Name, pct);
            };
            var option = new MLaunchOption
            {
                Session = MSession.CreateOfflineSession(settings.Nickname),
                MaximumRamMb = settings.MaxRamMb
            };
            return await launcher.InstallAndBuildProcessAsync(inst.Version, option);
        }
    }
}
