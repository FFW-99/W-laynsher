using System;
using System.Collections.Generic;
using System.IO;
using WLauncher.Core.Data;

namespace WLauncher.Core.Game
{
    /// <summary>Удаление файлов версии игры. Библиотеки, ресурсы и Java общие, их не трогаем.</summary>
    public static class VersionService
    {
        public static void DeleteFiles(GameVersion rec, IEnumerable<GameVersion> others)
        {
            string versions = Path.Combine(Paths.Shared, "versions");
            string id = string.IsNullOrEmpty(rec.ResolvedVersion) ? rec.Mc : rec.ResolvedVersion;
            TryDelete(Path.Combine(versions, id));
            if (id != rec.Mc)
            {
                bool mcUsed = false;
                foreach (GameVersion o in others)
                    if (!ReferenceEquals(o, rec) && o.Mc == rec.Mc) { mcUsed = true; break; }
                if (!mcUsed) TryDelete(Path.Combine(versions, rec.Mc));
            }
        }

        private static void TryDelete(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
