using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace WLauncher.Core.Data
{
    /// <summary>Хранит сборки и настройки в launcher.json.</summary>
    public sealed class DataStore
    {
        public LauncherData Data { get; private set; } = new LauncherData();

        public void Load()
        {
            if (TryLoad(Paths.DataFile)) return;
            // Основной файл повреждён или пропал: пробуем резервную копию, которую делает каждое сохранение.
            if (File.Exists(Paths.DataFile)) { try { File.Copy(Paths.DataFile, Paths.DataFile + ".broken", true); } catch { } }
            if (TryLoad(Paths.DataFile + ".bak")) return;
            Data = new LauncherData();
        }

        private bool TryLoad(string file)
        {
            try
            {
                if (!File.Exists(file)) return false;
                string json = File.ReadAllText(file, Encoding.UTF8);
                var loaded = new JavaScriptSerializer().Deserialize<LauncherData>(json);
                if (loaded == null) return false;
                if (loaded.Settings == null) loaded.Settings = new LauncherSettings();
                if (loaded.Instances == null) loaded.Instances = new System.Collections.Generic.List<Instance>();
                if (loaded.GameVersions == null) loaded.GameVersions = new System.Collections.Generic.List<GameVersion>();
                foreach (Instance i in loaded.Instances) if (i.Mods == null) i.Mods = new System.Collections.Generic.List<ModEntry>();
                Data = loaded;
                return true;
            }
            catch { return false; }
        }

        public void Save()
        {
            Directory.CreateDirectory(Paths.Root);
            string json = new JavaScriptSerializer().Serialize(Data);
            string tmp = Paths.DataFile + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(Paths.DataFile))
                File.Replace(tmp, Paths.DataFile, Paths.DataFile + ".bak"); // атомарная замена + копия предыдущей версии
            else
                File.Move(tmp, Paths.DataFile);
        }
    }
}
