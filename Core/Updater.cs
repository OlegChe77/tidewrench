using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Tidewrench.Core
{
    public sealed class UpdateInfo
    {
        public Version Version;
        public string Tag, Url, Notes, PageUrl;
    }

    /// <summary>Самообновление: сверка с GitHub (releases/latest или, на Windows 7 / 8.1, свои релизы «win7-…»), замена файлов, перезапуск.</summary>
    public static class Updater
    {
        public const string Repo = "OlegChe77/tidewrench";
        public const string HelpUrl = "https://dalink.to/olegche";
        public const string ContactUrl = "https://t.me/PravDoruB";

        public static Version Current
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        static void Init()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768 | (SecurityProtocolType)192; } catch { }
        }

        /// <summary>Префикс тегов отдельной сборки для Windows 7 SP1 / 8.1: «win7-1.2.0». Такие релизы не помечаются Latest.</summary>
        public const string Win7TagPrefix = "win7-";

        /// <summary>
        /// Есть ли новая версия. На Windows 10/11 — releases/latest (основной релиз).
        /// На Windows 7 SP1 / 8.1 — только свои релизы с тегом «win7-…»: основные релизы для неё не смотрим.
        /// </summary>
        public static Task<UpdateInfo> CheckAsync()
        {
            return Task.Run<UpdateInfo>(() =>
            {
                try
                {
                    Init();
                    using (var wc = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "Tidewrench-Updater";
                        wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        string api = "https://api.github.com/repos/" + Repo + "/releases";
                        Dictionary<string, object> rel;
                        if (Native.IsBeforeWin10)
                        {
                            var list = ser.Deserialize<List<Dictionary<string, object>>>(wc.DownloadString(api + "?per_page=100"));
                            rel = PickWin7Release(list);
                        }
                        else rel = ser.Deserialize<Dictionary<string, object>>(wc.DownloadString(api + "/latest"));
                        return ToUpdate(rel, Current);
                    }
                }
                catch { return null; }
            });
        }

        /// <summary>Версия из тега: «v1.2.0» или «1.2.0» — основной релиз, «win7-1.2.0» — Win7-сборка.</summary>
        public static Version TagVersion(string tag, bool win7)
        {
            if (tag == null) return null;
            if (win7)
            {
                if (!tag.StartsWith(Win7TagPrefix, StringComparison.OrdinalIgnoreCase)) return null;
                tag = tag.Substring(Win7TagPrefix.Length);
            }
            Version v;
            return Version.TryParse(tag.TrimStart('v', 'V'), out v) ? v : null;
        }

        /// <summary>Самый новый опубликованный (не черновик) релиз с тегом «win7-…»; если таких нет — null.</summary>
        public static Dictionary<string, object> PickWin7Release(IEnumerable<Dictionary<string, object>> releases)
        {
            Dictionary<string, object> best = null; Version bestV = null;
            if (releases == null) return null;
            foreach (var r in releases)
            {
                if (r == null || (r.ContainsKey("draft") && Convert.ToBoolean(r["draft"]))) continue;
                var v = TagVersion(r.ContainsKey("tag_name") ? Convert.ToString(r["tag_name"]) : null, true);
                if (v != null && (bestV == null || v > bestV)) { best = r; bestV = v; }
            }
            return best;
        }

        /// <summary>Релиз GitHub → обновление, если его версия новее текущей; иначе null.</summary>
        public static UpdateInfo ToUpdate(Dictionary<string, object> rel, Version current)
        {
            if (rel == null || !rel.ContainsKey("tag_name")) return null;
            string tag = Convert.ToString(rel["tag_name"]);
            bool win7 = tag.StartsWith(Win7TagPrefix, StringComparison.OrdinalIgnoreCase);
            Version v = TagVersion(tag, win7);
            if (v == null || v <= current) return null;
            var found = new List<KeyValuePair<string, string>>();
            var assets = rel.ContainsKey("assets") ? rel["assets"] as System.Collections.IEnumerable : null;
            if (assets != null)
                foreach (var a in assets)
                {
                    var d = a as Dictionary<string, object>;
                    if (d == null) continue;
                    found.Add(new KeyValuePair<string, string>(Convert.ToString(d["name"]), Convert.ToString(d["browser_download_url"])));
                }
            return new UpdateInfo
            {
                Version = v, Tag = tag, Url = PickAsset(found),
                Notes = rel.ContainsKey("body") ? Convert.ToString(rel["body"]) : "",
                PageUrl = rel.ContainsKey("html_url") ? Convert.ToString(rel["html_url"]) : "https://github.com/" + Repo + "/releases"
            };
        }

        /// <summary>Скачивает релиз, подменяет файлы и перезапускает программу. Возвращает текст ошибки или null.</summary>
        public static async Task<string> ApplyAsync(UpdateInfo info, Action<int> progress)
        {
            if (info == null || string.IsNullOrEmpty(info.Url)) return Loc.L("upd.nozip");
            try
            {
                Init();
                string work = Path.Combine(Path.GetTempPath(), "Tidewrench-update");
                if (Directory.Exists(work)) Directory.Delete(work, true);
                Directory.CreateDirectory(work);
                string zip = Path.Combine(work, "update.zip");
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "Tidewrench-Updater";
                    if (progress != null) wc.DownloadProgressChanged += (s, e) => progress(e.ProgressPercentage);
                    await wc.DownloadFileTaskAsync(new Uri(info.Url), zip);
                }
                string ex = Path.Combine(work, "files");
                ZipFile.ExtractToDirectory(zip, ex);
                // если внутри один корневой каталог — спускаемся в него
                var dirs = Directory.GetDirectories(ex); var files = Directory.GetFiles(ex);
                if (files.Length == 0 && dirs.Length == 1) ex = dirs[0];

                string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                int pid = Process.GetCurrentProcess().Id;
                string bat = Path.Combine(work, "apply.cmd");
                var sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul");
                sb.AppendLine("if not errorlevel 1 (timeout /t 1 /nobreak >nul & goto wait)");
                sb.AppendLine("xcopy \"" + ex + "\\*\" \"" + appDir + "\\\" /E /Y /I /Q >nul");
                sb.AppendLine("start \"\" \"" + exe + "\"");
                sb.AppendLine("rmdir /S /Q \"" + work + "\" >nul 2>&1");
                File.WriteAllText(bat, sb.ToString(), new UTF8Encoding(false));
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return null;
            }
            catch (Exception e) { return Loc.L("upd.fail", e.Message); }
        }

        /// <summary>Какой архив релиза качать: первый .zip (пары: имя файла → ссылка). Если .zip нет — null.</summary>
        public static string PickAsset(IList<KeyValuePair<string, string>> assets)
        {
            foreach (var a in assets) if (a.Key != null && a.Key.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return a.Value;
            return null;
        }

        public static void Open(string url)
        {
            try
            {
                // страниц ms-settings до Windows 10 нет: Центр обновления открываем через панель управления
                if (Native.IsBeforeWin10 && url.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo("control.exe", "/name Microsoft.WindowsUpdate") { UseShellExecute = true });
                    return;
                }
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
