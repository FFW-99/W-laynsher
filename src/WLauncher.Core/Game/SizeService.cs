using System;
using System.IO;

namespace WLauncher.Core.Game
{
    public static class SizeService
    {
        public static long DirSize(string dir)
        {
            long total = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        /// <summary>Размер версии: её папка (jar, json) и библиотеки из json, включая родительскую версию (Fabric/Forge).</summary>
        public static long VersionSize(string sharedRoot, string versionId)
        {
            long total = 0;
            var seen = new System.Collections.Generic.HashSet<string>();
            string id = versionId;
            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(id); depth++)
            {
                string dir = Path.Combine(sharedRoot, "versions", id);
                total += DirSize(dir);
                string json = Path.Combine(dir, id + ".json");
                if (!File.Exists(json)) break;
                string parent = null;
                try
                {
                    var d = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                        .DeserializeObject(File.ReadAllText(json)) as System.Collections.IDictionary;
                    if (d == null) break;
                    var libs = d.Contains("libraries") ? d["libraries"] as object[] : null;
                    if (libs != null)
                    {
                        foreach (object o in libs)
                        {
                            var l = o as System.Collections.IDictionary;
                            if (l == null || !l.Contains("name")) continue;
                            string[] p = Convert.ToString(l["name"]).Split(':');
                            if (p.Length < 3) continue;
                            string rel = p[0].Replace('.', '/') + "/" + p[1] + "/" + p[2];
                            string dirLib = Path.Combine(sharedRoot, "libraries", rel.Replace('/', Path.DirectorySeparatorChar));
                            if (!seen.Add(dirLib) || !Directory.Exists(dirLib)) continue;
                            try { foreach (string f in Directory.GetFiles(dirLib)) total += new FileInfo(f).Length; } catch { }
                        }
                    }
                    parent = d.Contains("inheritsFrom") ? Convert.ToString(d["inheritsFrom"]) : null;
                }
                catch { break; }
                id = parent;
            }
            return total;
        }

        public static string Format(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1073741824.0).ToString("0.0") + " ГБ";
            if (bytes >= 1024 * 1024) return (bytes / 1048576.0).ToString("0") + " МБ";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " КБ";
            return bytes + " Б";
        }
    }
}
