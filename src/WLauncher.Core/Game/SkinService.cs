using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using WLauncher.Core.Data;

namespace WLauncher.Core.Game
{
    /// <summary>
    /// Скин в офлайн-режиме: лаунчер кладёт в сборку пакет ресурсов, который подменяет стандартные скины игрока.
    /// Работает в любой версии Minecraft без модов.
    /// </summary>
    public static class SkinService
    {
        private const string PackName = "WLauncherSkin.zip";

        private static readonly string[] Names = { "steve", "alex", "ari", "efe", "kai", "makena", "noor", "sunny", "zuri" };

        public static string SkinsDir { get { return Path.Combine(Paths.Root, "skins"); } }

        public static void Apply(Instance inst, LauncherSettings settings)
        {
            string skin = !string.IsNullOrEmpty(inst.SkinFile) ? inst.SkinFile : settings.SkinFile;
            string gameDir = Paths.InstanceDir(inst.Id);
            string packDir = Path.Combine(gameDir, "resourcepacks");
            string pack = Path.Combine(packDir, PackName);
            if (string.IsNullOrEmpty(skin) || !File.Exists(skin))
            {
                if (File.Exists(pack)) { try { File.Delete(pack); } catch { } }
                SetOption(gameDir, false);
                return;
            }
            Directory.CreateDirectory(packDir);
            byte[] png = File.ReadAllBytes(skin);
            if (File.Exists(pack)) File.Delete(pack);
            using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            {
                Add(zip, "pack.mcmeta", Encoding.UTF8.GetBytes("{\"pack\":{\"pack_format\":15,\"description\":\"W-Launcher: скин\"}}"));
                Add(zip, "assets/minecraft/textures/entity/steve.png", png);
                Add(zip, "assets/minecraft/textures/entity/alex.png", png);
                Add(zip, "assets/minecraft/textures/mob/char.png", png);
                foreach (string n in Names)
                {
                    Add(zip, "assets/minecraft/textures/entity/player/wide/" + n + ".png", png);
                    Add(zip, "assets/minecraft/textures/entity/player/slim/" + n + ".png", png);
                }
            }
            SetOption(gameDir, true);
        }

        private static void Add(ZipArchive zip, string name, byte[] data)
        {
            ZipArchiveEntry e = zip.CreateEntry(name);
            using (Stream s = e.Open()) s.Write(data, 0, data.Length);
        }

        /// <summary>Включает или выключает пакет в options.txt, не трогая остальные настройки игры.</summary>
        private static void SetOption(string gameDir, bool on)
        {
            try
            {
                string file = Path.Combine(gameDir, "options.txt");
                string[] lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8) : new string[0];
                string entry = "file/" + PackName;
                bool found = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].StartsWith("resourcePacks:", StringComparison.Ordinal)) continue;
                    found = true;
                    string list = lines[i].Substring("resourcePacks:".Length);
                    bool has = list.IndexOf(PackName, StringComparison.Ordinal) >= 0;
                    if (on && !has)
                    {
                        int end = list.LastIndexOf(']');
                        if (end < 0) list = "[\"vanilla\"]";
                        end = list.LastIndexOf(']');
                        string head = list.Substring(0, end).TrimEnd();
                        string sep = head.EndsWith("[") ? "" : ",";
                        list = head + sep + "\"" + entry + "\"]";
                    }
                    else if (!on && has)
                    {
                        list = Regex.Replace(list, ",?\\s*\"(file/)?" + Regex.Escape(PackName) + "\"", "");
                        list = list.Replace("[,", "[");
                    }
                    lines[i] = "resourcePacks:" + list;
                }
                if (!found && on)
                {
                    var l = new System.Collections.Generic.List<string>(lines);
                    l.Add("resourcePacks:[\"vanilla\",\"" + entry + "\"]");
                    lines = l.ToArray();
                }
                if (found || on) File.WriteAllLines(file, lines, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
