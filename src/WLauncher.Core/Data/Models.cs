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
    }

    public sealed class LauncherSettings
    {
        public string Nickname { get; set; } = "Player";
        public int MaxRamMb { get; set; } = 4096;
        public string SelectedId { get; set; }
        public string SkinFile { get; set; }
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
