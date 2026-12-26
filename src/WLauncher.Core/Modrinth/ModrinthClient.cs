using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using WLauncher.Core.Data;

namespace WLauncher.Core.Modrinth
{
    public sealed class ModHit
    {
        public string ProjectId;
        public string Title;
        public string Description;
        public long Downloads;
        public string Author;
    }

    /// <summary>Поиск и установка модов из Modrinth (официальный API) вместе с обязательными зависимостями.</summary>
    public static class ModrinthClient
    {
        private static HttpClient _http;

        private static HttpClient Http
        {
            get
            {
                if (_http == null)
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                    _http.DefaultRequestHeaders.UserAgent.ParseAdd("FFW-99/W-laynsher (W-Launcher)");
                }
                return _http;
            }
        }

        public static string[] LoaderFilter(string loader)
        {
            switch (loader)
            {
                case "Fabric": return new[] { "fabric" };
                case "Quilt": return new[] { "quilt", "fabric" };
                case "Forge": return new[] { "forge" };
                case "NeoForge": return new[] { "neoforge" };
                default: return new string[0];
            }
        }

        private static string Q(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        public static async Task<List<ModHit>> SearchAsync(string query, Instance inst)
        {
            var loaders = new List<string>();
            foreach (string l in LoaderFilter(inst.Loader)) loaders.Add("\"categories:" + l + "\"");
            string facets = "[[\"project_type:mod\"],[\"versions:" + inst.Version + "\"],[" + string.Join(",", loaders) + "]]";
            string url = "https://api.modrinth.com/v2/search?limit=25&query=" + Uri.EscapeDataString(query ?? "") + "&facets=" + Uri.EscapeDataString(facets);
            string json = await Http.GetStringAsync(url);
            var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as IDictionary;
            var hits = d == null ? null : d["hits"] as object[];
            var res = new List<ModHit>();
            if (hits == null) return res;
            foreach (object o in hits)
            {
                var h = o as IDictionary;
                if (h == null) continue;
                res.Add(new ModHit
                {
                    ProjectId = Convert.ToString(h["project_id"]),
                    Title = Convert.ToString(h["title"]),
                    Description = Convert.ToString(h["description"]),
                    Downloads = h["downloads"] == null ? 0 : Convert.ToInt64(h["downloads"]),
                    Author = h.Contains("author") ? Convert.ToString(h["author"]) : ""
                });
            }
            return res;
        }

        /// <summary>Ставит мод и его обязательные зависимости в папку mods сборки. Возвращает названия установленного.</summary>
        public static async Task<List<string>> InstallAsync(Instance inst, string projectId, string title, Action<string> status, CancellationToken ct)
        {
            var done = new List<string>();
            await InstallOneAsync(inst, projectId, title, status, ct, done, 0);
            return done;
        }

        private static async Task InstallOneAsync(Instance inst, string projectId, string title, Action<string> status, CancellationToken ct, List<string> done, int depth)
        {
            if (depth > 8) return;
            foreach (ModEntry m in inst.Mods) if (m.ProjectId == projectId) return;
            if (string.IsNullOrEmpty(title)) title = await GetTitleAsync(projectId);

            string loaders = "[" + string.Join(",", Array.ConvertAll(LoaderFilter(inst.Loader), Q)) + "]";
            string url = "https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(projectId) + "/version?game_versions="
                + Uri.EscapeDataString("[" + Q(inst.Version) + "]") + "&loaders=" + Uri.EscapeDataString(loaders);
            string json = await Http.GetStringAsync(url);
            var arr = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as object[];
            if (arr == null || arr.Length == 0)
                throw new InvalidOperationException("Для «" + title + "» нет версии под Minecraft " + inst.Version + " и " + inst.Loader + ".");

            IDictionary ver = null;
            foreach (object o in arr)
            {
                var v = o as IDictionary;
                if (v != null && Convert.ToString(v["version_type"]) == "release") { ver = v; break; }
            }
            if (ver == null) ver = (IDictionary)arr[0];

            var files = ver["files"] as object[];
            IDictionary file = null;
            if (files != null)
            {
                foreach (object o in files)
                {
                    var f = o as IDictionary;
                    if (f != null && f.Contains("primary") && f["primary"] is bool && (bool)f["primary"]) { file = f; break; }
                }
                if (file == null && files.Length > 0) file = files[0] as IDictionary;
            }
            if (file == null) throw new InvalidOperationException("У «" + title + "» нет файла для скачивания.");

            string fileName = Path.GetFileName(Convert.ToString(file["filename"]));
            string fileUrl = Convert.ToString(file["url"]);
            string sha1 = null;
            var hashes = file["hashes"] as IDictionary;
            if (hashes != null && hashes.Contains("sha1")) sha1 = Convert.ToString(hashes["sha1"]);

            // Сначала зависимости, потом сам мод.
            var deps = ver["dependencies"] as object[];
            if (deps != null)
            {
                foreach (object o in deps)
                {
                    var dep = o as IDictionary;
                    if (dep == null || Convert.ToString(dep["dependency_type"]) != "required") continue;
                    string pid = dep["project_id"] == null ? null : Convert.ToString(dep["project_id"]);
                    if (string.IsNullOrEmpty(pid)) continue;
                    await InstallOneAsync(inst, pid, null, status, ct, done, depth + 1);
                }
            }

            status("Скачиваю: " + title);
            string modsDir = Path.Combine(Paths.InstanceDir(inst.Id), "mods");
            Directory.CreateDirectory(modsDir);
            string target = Path.Combine(modsDir, fileName);
            string tmp = target + ".part";
            // Общий кэш модов: файл, который уже скачивали для другой сборки, не качается повторно.
            string cacheDir = Path.Combine(Paths.Root, "cache", "mods");
            string cached = string.IsNullOrEmpty(sha1) ? null : Path.Combine(cacheDir, sha1.ToLowerInvariant() + ".jar");
            if (cached != null && File.Exists(cached))
            {
                File.Copy(cached, tmp, true);
            }
            else
            {
                using (HttpResponseMessage resp = await Http.GetAsync(fileUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    using (Stream src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = File.Create(tmp))
                        await src.CopyToAsync(dst, 81920, ct);
                }
            }
            if (!string.IsNullOrEmpty(sha1))
            {
                string actual;
                using (var sha = SHA1.Create())
                using (var fs = File.OpenRead(tmp))
                {
                    var bytes = sha.ComputeHash(fs);
                    var sb = new StringBuilder();
                    foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                    actual = sb.ToString();
                }
                if (!string.Equals(actual, sha1, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tmp);
                    throw new InvalidOperationException("Файл «" + title + "» скачался с ошибкой (не совпала контрольная сумма). Попробуйте ещё раз.");
                }
            }
            try
            {
                if (cached != null && !File.Exists(cached)) { Directory.CreateDirectory(cacheDir); File.Copy(tmp, cached, true); }
            }
            catch { }
            if (File.Exists(target)) File.Delete(target);
            File.Move(tmp, target);
            inst.Mods.Add(new ModEntry { ProjectId = projectId, VersionId = Convert.ToString(ver["id"]), Title = title, File = fileName, Sha1 = sha1 });
            done.Add(title);
        }

        /// <summary>Для сборок Fabric/Quilt ставит Fabric API (его можно потом удалить, повторно он не вернётся).</summary>
        public static async Task EnsureFabricApiAsync(Instance inst, Action<string> status, CancellationToken ct)
        {
            if (inst.FabricApiDone) return;
            if (inst.Loader != "Fabric" && inst.Loader != "Quilt") return;
            string project = inst.Loader == "Fabric" ? "P7dR8mSH" : "qvIfYCYJ";
            try
            {
                status("Устанавливаю " + (inst.Loader == "Fabric" ? "Fabric API" : "Quilted Fabric API") + "…");
                await InstallOneAsync(inst, project, inst.Loader == "Fabric" ? "Fabric API" : "Quilted Fabric API", status, ct, new List<string>(), 0);
                inst.FabricApiDone = true;
            }
            catch (InvalidOperationException ex)
            {
                // Для этой версии игры такого мода нет, больше не пытаемся.
                Log.Write("Fabric API: " + ex.Message);
                inst.FabricApiDone = true;
            }
            catch (Exception ex)
            {
                Log.Write("Fabric API не установлен (попробуем позже): " + ex.Message);
            }
        }

        private static async Task<string> GetTitleAsync(string projectId)
        {
            try
            {
                string json = await Http.GetStringAsync("https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(projectId));
                var d = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
                if (d != null && d.Contains("title")) return Convert.ToString(d["title"]);
            }
            catch { }
            return projectId;
        }

        public static void Remove(Instance inst, ModEntry mod)
        {
            try
            {
                string f = Path.Combine(Paths.InstanceDir(inst.Id), "mods", mod.File);
                if (File.Exists(f)) File.Delete(f);
            }
            catch { }
            inst.Mods.Remove(mod);
        }
    }
}
