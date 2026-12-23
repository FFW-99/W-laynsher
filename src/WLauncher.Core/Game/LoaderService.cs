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
        public static readonly string[] Available = { "Vanilla", "Fabric", "Quilt" };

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
    }
}
