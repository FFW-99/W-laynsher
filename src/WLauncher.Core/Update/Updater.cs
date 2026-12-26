using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WLauncher.Core.Update
{
    /// <summary>Найденное обновление: тег релиза и ссылка на ZIP.</summary>
    public sealed class UpdateInfo
    {
        public string Tag;
        public string Url;
    }

    /// <summary>Автообновление через GitHub Releases.</summary>
    public static class Updater
    {
        public const string Repo = "FFW-99/W-laynsher";
        public const string AssetName = "w-launcher-windows.zip";
        public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

        /// <summary>Через сколько повторить проверку после неудачи: первый повтор сразу, потом 1, 2, 4... минут, не больше часа.</summary>
        public static TimeSpan RetryDelay(int failures)
        {
            if (failures <= 1) return TimeSpan.FromSeconds(3);
            double seconds = Math.Min(3600, 60 * Math.Pow(2, Math.Min(6, failures - 2)));
            return TimeSpan.FromSeconds(seconds);
        }

        private static Version Norm(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }

        /// <summary>Новее ли версия из тега (например, v0.2.1) текущей.</summary>
        public static bool IsNewer(string remoteTag, Version local)
        {
            string t = (remoteTag ?? "").Trim().TrimStart('v', 'V');
            Version r;
            if (!Version.TryParse(t, out r)) return false;
            return Norm(r) > Norm(local);
        }

        private static void PrepareNetwork()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
        }

        private static WebClient NewClient()
        {
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "w-Launcher";
            wc.Encoding = Encoding.UTF8;
            return wc;
        }

        /// <summary>Спрашивает GitHub о последнем релизе. Вернёт null, если новой версии нет.</summary>
        public static async Task<UpdateInfo> CheckAsync(Version current)
        {
            try { return await CheckApiAsync(current); }
            catch (Exception ex)
            {
                // API GitHub без входа ограничено по числу запросов; запасной путь — обычная ссылка на последний релиз.
                Log.Write("Проверка обновления через API не удалась (" + ex.Message + "), пробую запасной путь.");
                return await CheckRedirectAsync(current);
            }
        }

        private static async Task<UpdateInfo> CheckRedirectAsync(Version current)
        {
            PrepareNetwork();
            var req = (HttpWebRequest)WebRequest.Create("https://github.com/" + Repo + "/releases/latest");
            req.AllowAutoRedirect = false;
            req.UserAgent = "w-Launcher";
            req.Method = "GET";
            using (var resp = (HttpWebResponse)await req.GetResponseAsync())
            {
                string loc = resp.Headers[HttpResponseHeader.Location];
                if (string.IsNullOrEmpty(loc)) throw new InvalidOperationException("GitHub не вернул адрес последнего релиза.");
                string tag = loc.Substring(loc.LastIndexOf('/') + 1);
                if (!IsNewer(tag, current)) return null;
                return new UpdateInfo { Tag = tag, Url = "https://github.com/" + Repo + "/releases/download/" + tag + "/" + AssetName };
            }
        }

        private static async Task<UpdateInfo> CheckApiAsync(Version current)
        {
            PrepareNetwork();
            string json;
            using (WebClient wc = NewClient())
            {
                json = await wc.DownloadStringTaskAsync("https://api.github.com/repos/" + Repo + "/releases/latest");
            }
            var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            object tagObj;
            if (!release.TryGetValue("tag_name", out tagObj)) return null;
            string tag = tagObj as string;
            if (tag == null || !IsNewer(tag, current)) return null;

            object assetsObj;
            if (!release.TryGetValue("assets", out assetsObj)) return null;
            var assets = assetsObj as IEnumerable;
            if (assets == null) return null;
            foreach (object item in assets)
            {
                var asset = item as Dictionary<string, object>;
                if (asset == null) continue;
                object name, url;
                if (asset.TryGetValue("name", out name) && (name as string) == AssetName
                    && asset.TryGetValue("browser_download_url", out url))
                {
                    return new UpdateInfo { Tag = tag, Url = url as string };
                }
            }
            return null;
        }

        /// <summary>
        /// Скачивает архив и распаковывает поверх программы. Если данные перестают идти больше 15 секунд,
        /// соединение открывается заново и загрузка продолжается с того же места. Запущенные файлы переименовываются в .old.
        /// </summary>
        public static async Task ApplyAsync(UpdateInfo info, string installDir, Action<long, long> progress = null, Action<string> status = null, System.Threading.CancellationToken ct = default(System.Threading.CancellationToken))
        {
            PrepareNetwork();
            string zip = Path.Combine(Path.GetTempPath(), "w-launcher-update.zip");
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
            long have = 0, total = 0;
            int attempt = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                attempt++;
                try
                {
                    using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(30) })
                    {
                        http.DefaultRequestHeaders.UserAgent.ParseAdd("w-Launcher");
                        var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, info.Url);
                        if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                        using (var linked = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            linked.CancelAfter(TimeSpan.FromSeconds(30)); // на получение заголовков
                            using (var resp = await http.SendAsync(req, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, linked.Token))
                            {
                                resp.EnsureSuccessStatusCode();
                                bool partial = resp.StatusCode == HttpStatusCode.PartialContent;
                                if (!partial) have = 0;
                                long len = resp.Content.Headers.ContentLength ?? 0;
                                total = len > 0 ? len + have : total;
                                using (var src = await resp.Content.ReadAsStreamAsync())
                                using (var dst = new FileStream(zip, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write))
                                {
                                    var buf = new byte[81920];
                                    while (true)
                                    {
                                        using (var rd = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(ct))
                                        {
                                            rd.CancelAfter(TimeSpan.FromSeconds(15)); // нет данных 15 секунд — зависание
                                            int n = await src.ReadAsync(buf, 0, buf.Length, rd.Token);
                                            if (n <= 0) break;
                                            await dst.WriteAsync(buf, 0, n, rd.Token);
                                            have += n;
                                            if (progress != null) progress(have, total);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    if (total > 0 && have < total) throw new IOException("Загрузка оборвалась на " + have + " из " + total + " байт.");
                    break;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    Log.Write("Загрузка обновления, попытка " + attempt + " (скачано " + have + "): " + ex.Message);
                    if (attempt >= 8) throw new IOException("Не удаётся скачать обновление. Проверьте интернет и повторите. (" + ex.Message + ")");
                    if (status != null) status("Нет данных, подключаюсь заново (попытка " + (attempt + 1) + ")…");
                    await Task.Delay(1500, ct);
                }
            }
            await Task.Run(() => Extract(zip, installDir));
            try { File.Delete(zip); } catch { }
        }

        private static void Extract(string zip, string dir)
        {
            string root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(dir, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Небезопасный путь в архиве обновления: " + entry.FullName);
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target))
                    {
                        string old = target + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(target, old);
                    }
                    entry.ExtractToFile(target, true);
                }
            }
        }

        /// <summary>Удаляет файлы .old, оставшиеся после прошлого обновления.</summary>
        public static void CleanupOld(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.old", SearchOption.AllDirectories))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            catch { }
        }
    }
}
