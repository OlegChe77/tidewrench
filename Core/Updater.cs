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

    /// <summary>Самообновление: сверка с GitHub releases/latest, замена файлов, перезапуск.</summary>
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
                        string json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                        var ser = new JavaScriptSerializer();
                        var obj = ser.Deserialize<Dictionary<string, object>>(json);
                        string tag = Convert.ToString(obj["tag_name"]);
                        Version v;
                        if (!Version.TryParse(tag.TrimStart('v', 'V'), out v)) return null;
                        if (v <= Current) return null;
                        var found = new List<KeyValuePair<string, string>>();
                        var assets = obj.ContainsKey("assets") ? obj["assets"] as System.Collections.IEnumerable : null;
                        if (assets != null)
                            foreach (var a in assets)
                            {
                                var d = a as Dictionary<string, object>;
                                if (d == null) continue;
                                found.Add(new KeyValuePair<string, string>(Convert.ToString(d["name"]), Convert.ToString(d["browser_download_url"])));
                            }
                        string url = PickAsset(found, Native.IsBeforeWin10);
                        return new UpdateInfo
                        {
                            Version = v, Tag = tag, Url = url,
                            Notes = obj.ContainsKey("body") ? Convert.ToString(obj["body"]) : "",
                            PageUrl = obj.ContainsKey("html_url") ? Convert.ToString(obj["html_url"]) : "https://github.com/" + Repo + "/releases"
                        };
                    }
                }
                catch { return null; }
            });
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

        /// <summary>
        /// Какой архив релиза качать: до Windows 10 — сборку «Tidewrench-win7-…zip», если она есть; иначе — первый .zip без «-win7».
        /// Имя начинается с «Tidewrench-win7-»: GitHub отдаёт файлы по алфавиту, а версии 1.0–1.1 берут первый .zip — им нужен основной.
        /// Пары: имя файла → ссылка. Если подходящего нет — любой .zip, если и его нет — null.
        /// </summary>
        public static string PickAsset(IList<KeyValuePair<string, string>> assets, bool legacy)
        {
            Func<string, bool> zip = n => n != null && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            Func<string, bool> win7 = n => n.IndexOf("-win7", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var a in assets) if (zip(a.Key) && win7(a.Key) == legacy) return a.Value;
            foreach (var a in assets) if (zip(a.Key)) return a.Value;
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
