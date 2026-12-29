using System;
using System.Collections.Generic;
using System.IO;

namespace WLauncher.Core.Data
{
    /// <summary>Одна сборка (профиль игры): версия Minecraft, загрузчик, статистика.</summary>
    public sealed class Instance
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Loader { get; set; } = "Vanilla";
        public string LoaderVersion { get; set; }
        public bool Installed { get; set; }
        public string SkinFile { get; set; }
        public long PlaySeconds { get; set; }
        public int Launches { get; set; }
        public long LastPlayedUnix { get; set; }
        public string ResolvedVersion { get; set; }
        public int IconIndex { get; set; } = -1;
        public string CustomIcon { get; set; }
        public bool FabricApiDone { get; set; }
        public bool NeedRepair { get; set; }
        public bool LoaderDone { get; set; }
        public List<ModEntry> Mods { get; set; } = new List<ModEntry>();
    }

    /// <summary>Мод, установленный из Modrinth.</summary>
    public sealed class ModEntry
    {
        public string ProjectId { get; set; }
        public string VersionId { get; set; }
        public string Title { get; set; }
        public string File { get; set; }
        public string Sha1 { get; set; }
    }

    /// <summary>Версия игры, которая когда-либо ставилась (общие файлы, не зависят от сборок).</summary>
    public sealed class GameVersion
    {
        public string Mc { get; set; }
        public string Loader { get; set; } = "Vanilla";
        public string LoaderVersion { get; set; }
        public string ResolvedVersion { get; set; }
        public bool Complete { get; set; }

        public bool Same(string mc, string loader, string loaderVersion)
        {
            if (!string.Equals(Mc, mc, StringComparison.Ordinal)) return false;
            if (!string.Equals(Loader ?? "Vanilla", string.IsNullOrEmpty(loader) ? "Vanilla" : loader, StringComparison.Ordinal)) return false;
            if (string.IsNullOrEmpty(LoaderVersion) || string.IsNullOrEmpty(loaderVersion)) return true;
            return string.Equals(LoaderVersion, loaderVersion, StringComparison.Ordinal);
        }
    }

    public sealed class LauncherSettings
    {
        public string Nickname { get; set; } = "Player";
        public int MaxRamMb { get; set; } = 4096;
        public string SelectedId { get; set; }
        public string SkinFile { get; set; }
        public bool AutostartInitialized { get; set; }
    }

    public sealed class LauncherData
    {
        public LauncherSettings Settings { get; set; } = new LauncherSettings();
        public List<Instance> Instances { get; set; } = new List<Instance>();
        public List<GameVersion> GameVersions { get; set; } = new List<GameVersion>();
    }

    /// <summary>Пути данных лаунчера: %APPDATA%\w-Launcher.</summary>
    public static class Paths
    {
        public static string Root
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "w-Launcher"); }
        }

        public static string DataFile { get { return Path.Combine(Root, "launcher.json"); } }

        public static string Shared { get { return Path.Combine(Root, "minecraft"); } }

        public static string InstanceDir(string id)
        {
            return Path.Combine(Root, "instances", id);
        }
    }
}
