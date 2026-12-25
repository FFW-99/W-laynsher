using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using WLauncher.Core.Data;

namespace WLauncher.Core.Game
{
    /// <summary>Установка загрузчиков модов из официальных каталогов (Fabric, Quilt).</summary>
    public static class LoaderService
    {
        public static readonly string[] Available = { "Vanilla", "Fabric", "Quilt", "Forge", "NeoForge" };

        private static HttpClient _http;

        private static HttpClient Http
        {
            get
            {
                if (_http == null)
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    _http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
                    _http.DefaultRequestHeaders.UserAgent.ParseAdd("w-Launcher/1.0 (FFW)");
                }
                return _http;
            }
        }

        private static string MetaBase(string loader)
        {
            if (loader == "Fabric") return "https://meta.fabricmc.net/v2/versions/loader/";
            if (loader == "Quilt") return "https://meta.quiltmc.org/v3/versions/loader/";
            throw new InvalidOperationException("Загрузчик пока не поддерживается: " + loader);
        }

        /// <summary>Последняя версия загрузчика для данной версии Minecraft (лучше стабильная).</summary>
        public static async Task<string> LatestLoaderAsync(string loader, string mc, CancellationToken ct)
        {
            string json = await Http.GetStringAsync(MetaBase(loader) + Uri.EscapeDataString(mc));
            var arr = new JavaScriptSerializer().DeserializeObject(json) as object[];
            if (arr == null || arr.Length == 0)
                throw new InvalidOperationException(loader + " не поддерживает Minecraft " + mc + ".");
            string first = null;
            foreach (object o in arr)
            {
                var d = o as IDictionary;
                var l = d == null ? null : d["loader"] as IDictionary;
                if (l == null) continue;
                string ver = Convert.ToString(l["version"]);
                if (first == null) first = ver;
                object stable = l.Contains("stable") ? l["stable"] : null;
                if (stable is bool && (bool)stable) return ver;
            }
            if (first == null) throw new InvalidOperationException("Не нашёл версию " + loader + " для " + mc + ".");
            return first;
        }

        /// <summary>Кладёт профиль версии загрузчика в общую папку versions и возвращает его id.</summary>
        public static async Task<string> InstallProfileAsync(string loader, string mc, string loaderVersion, CancellationToken ct)
        {
            string url = MetaBase(loader) + Uri.EscapeDataString(mc) + "/" + Uri.EscapeDataString(loaderVersion) + "/profile/json";
            string json = await Http.GetStringAsync(url);
            var d = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
            string id = d == null ? null : Convert.ToString(d["id"]);
            if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("Каталог вернул неожиданный ответ.");
            string dir = Path.Combine(Paths.Shared, "versions", id);
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, id + ".json");
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
            return id;
        }
    
        /// <summary>Подбирает версию NeoForge для Minecraft из официального maven NeoForged (лучше без beta).</summary>
        public static async Task<string> LatestNeoForgeAsync(string mc)
        {
            string json = await Http.GetStringAsync("https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge");
            var d = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
            var arr = d == null ? null : d["versions"] as object[];
            if (arr == null) throw new InvalidOperationException("Каталог NeoForge вернул неожиданный ответ.");
            string[] p = mc.Split('.');
            string prefix = p[0] == "1" && p.Length > 1 ? p[1] + "." + (p.Length > 2 ? p[2] : "0") + "." : mc + ".";
            var list = new System.Collections.Generic.List<string>();
            foreach (object o in arr)
            {
                string v = Convert.ToString(o);
                if (v.StartsWith(prefix, StringComparison.Ordinal)) list.Add(v);
            }
            if (list.Count == 0) throw new InvalidOperationException("NeoForge не поддерживает Minecraft " + mc + ".");
            list.Sort(CompareVersions);
            string best = null;
            foreach (string v in list) if (v.IndexOf('-') < 0) best = v;
            return best ?? list[list.Count - 1];
        }

        private static int CompareVersions(string a, string b)
        {
            string[] x = a.Split('.', '-'), y = b.Split('.', '-');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int xi, yi;
                bool hx = i < x.Length && int.TryParse(x[i], out xi);
                bool hy = i < y.Length && int.TryParse(y[i], out yi);
                xi = hx ? int.Parse(x[i]) : -1;
                yi = hy ? int.Parse(y[i]) : -1;
                if (xi != yi) return xi.CompareTo(yi);
            }
            return string.CompareOrdinal(a, b);
        }

        /// <summary>Какие версии Minecraft поддерживает каждый загрузчик (null — не удалось узнать, тогда не блокируем).</summary>
        public sealed class Support
        {
            public HashSet<string> Fabric, Quilt, Forge, NeoForge;

            public bool Supports(string loader, string mc)
            {
                HashSet<string> set = null;
                switch (loader)
                {
                    case "Fabric": set = Fabric; break;
                    case "Quilt": set = Quilt; break;
                    case "Forge": set = Forge; break;
                    case "NeoForge": set = NeoForge; break;
                    default: return true;
                }
                return set == null || set.Contains(mc);
            }
        }

        public static async Task<Support> FetchSupportAsync()
        {
            var sup = new Support();
            var fabric = Task.Run(async () => { try { sup.Fabric = await GameListAsync("https://meta.fabricmc.net/v2/versions/game"); } catch { } });
            var quilt = Task.Run(async () => { try { sup.Quilt = await GameListAsync("https://meta.quiltmc.org/v3/versions/game"); } catch { } });
            var forge = Task.Run(async () =>
            {
                try
                {
                    string json = await Http.GetStringAsync("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json");
                    var d = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
                    var promos = d == null ? null : d["promos"] as IDictionary;
                    if (promos == null) return;
                    var set = new HashSet<string>();
                    foreach (object k in promos.Keys)
                    {
                        string key = Convert.ToString(k);
                        int dash = key.IndexOf('-');
                        if (dash > 0) set.Add(key.Substring(0, dash));
                    }
                    sup.Forge = set;
                }
                catch { }
            });
            var neo = Task.Run(async () =>
            {
                try
                {
                    string json = await Http.GetStringAsync("https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge");
                    var d = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
                    var arr = d == null ? null : d["versions"] as object[];
                    if (arr == null) return;
                    var set = new HashSet<string>();
                    foreach (object o in arr)
                    {
                        string[] p = Convert.ToString(o).Split('.', '-');
                        int major, minor;
                        if (p.Length < 2 || !int.TryParse(p[0], out major) || !int.TryParse(p[1], out minor)) continue;
                        set.Add(major <= 25 ? (minor == 0 ? "1." + major : "1." + major + "." + minor) : major + "." + minor);
                    }
                    sup.NeoForge = set;
                }
                catch { }
            });
            await Task.WhenAll(fabric, quilt, forge, neo);
            return sup;
        }

        private static async Task<HashSet<string>> GameListAsync(string url)
        {
            string json = await Http.GetStringAsync(url);
            var arr = new JavaScriptSerializer().DeserializeObject(json) as object[];
            if (arr == null) return null;
            var set = new HashSet<string>();
            foreach (object o in arr)
            {
                var d = o as IDictionary;
                if (d != null && d.Contains("version")) set.Add(Convert.ToString(d["version"]));
            }
            return set;
        }
}
}
