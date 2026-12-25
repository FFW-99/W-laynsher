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
            try
            {
                if (File.Exists(Paths.DataFile))
                {
                    string json = File.ReadAllText(Paths.DataFile, Encoding.UTF8);
                    var loaded = new JavaScriptSerializer().Deserialize<LauncherData>(json);
                    if (loaded != null)
                    {
                        if (loaded.Settings == null) loaded.Settings = new LauncherSettings();
                        if (loaded.Instances == null) loaded.Instances = new System.Collections.Generic.List<Instance>();
                        if (loaded.GameVersions == null) loaded.GameVersions = new System.Collections.Generic.List<GameVersion>();
                        foreach (Instance i in loaded.Instances) if (i.Mods == null) i.Mods = new System.Collections.Generic.List<ModEntry>();
                        Data = loaded;
                    }
                }
            }
            catch
            {
                // Повреждённый файл не должен мешать запуску: сохраняем копию и начинаем с чистого листа.
                try { File.Copy(Paths.DataFile, Paths.DataFile + ".broken", true); } catch { }
                Data = new LauncherData();
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(Paths.Root);
            string json = new JavaScriptSerializer().Serialize(Data);
            string tmp = Paths.DataFile + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(Paths.DataFile)) File.Delete(Paths.DataFile);
            File.Move(tmp, Paths.DataFile);
        }
    }
}
