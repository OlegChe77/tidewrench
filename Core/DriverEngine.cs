using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Поиск обновлений драйверов в проверенных источниках и привязка официальных страниц к устройствам.
    ///
    /// Что автоматизировано (а что нет):
    ///  • Центр обновления Windows — поиск и установка из программы (COM-интерфейс Windows Update Agent);
    ///  • NVIDIA — у компании есть открытая служба поиска драйверов (та же, что на странице загрузки): узнаём свежую версию для конкретной видеокарты, скачиваем установщик с download.nvidia.com;
    ///  • Intel, AMD, Realtek, Qualcomm, MediaTek, Broadcom, производители плат и ноутбуков (ASUS, MSI, GIGABYTE, ASRock, Dell, HP, Lenovo, Acer) — открытых служб проверки версий нет:
    ///    показываем ссылку на официальную страницу загрузки и точную модель (адрес конкретной модели «по шаблону» собрать без ошибок нельзя, выдумывать его не будем).</summary>
    public static class DriverFinder
    {
        // ---------- Официальные страницы для устройств ----------
        /// <summary>Каждому устройству — официальная страница загрузки: для драйверов, которые производитель платы/ноутбука подгоняет под свою модель (сеть, звук, чипсет, Bluetooth), — сайт этого производителя; иначе сайт производителя самого устройства.</summary>
        public static void AttachPages(IEnumerable<DriverRow> rows, FirmwareInfo fw)
        {
            foreach (var r in rows)
            {
                r.PageUrl = null; r.PageName = null;
                if (r.Windows && r.Class != "BIOS" && r.Class != "BOARD") continue;
                if (r.Class == "CPU") { SetPage(r, r.Vendor); continue; }
                if (r.Class == "BIOS" || r.Class == "BOARD") { SetPage(r, fw != null ? fw.Maker : null); continue; }
                var v = r.Vendor;
                bool platform = r.Class == "SYSTEM" || r.Class == "HDC" || r.Class == "SCSIADAPTER" || r.Class == "USB" || r.Class == "BLUETOOTH";
                var oem = fw != null ? fw.Maker : null;
                // производитель неизвестен: сайт платы — только для её собственных устройств, а не для чужих (USB-камера Logitech, звуковая карта Yamaha…)
                if (v == null) { if ((r.Important || platform) && FromBoardMaker(r, oem)) SetPage(r, oem); continue; }
                if ((v.OemFirst || platform) && oem != null) { SetPage(r, oem); continue; }
                if (v.Url != null) SetPage(r, v); else SetPage(r, oem);
            }
        }

        static readonly Regex OnBoardId = new Regex(@"^(PCI|ACPI|HDAUDIO)\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Устройство неизвестного производителя — часть самой платы или ноутбука: драйвер выпустил производитель платы (или поставщик не указан),
        /// либо устройство встроено (PCI, ACPI, звук HD Audio), а не подключено по USB и не программное (ROOT, SWD).
        /// </summary>
        public static bool FromBoardMaker(DriverRow r, Vendor oem)
        {
            if (oem == null) return false;
            if (string.IsNullOrWhiteSpace(r.Provider) || Vendors.OfBoard(r.Provider) == oem) return true;
            return r.HardwareIds.Count > 0 && r.HardwareIds.All(id => id != null && OnBoardId.IsMatch(id));
        }

        static void SetPage(DriverRow r, Vendor v)
        {
            if (v == null || string.IsNullOrEmpty(v.Url) || !Trusted.IsPage(v.Url)) return;
            r.PageUrl = v.Url; r.PageName = v.Name;
        }

        // ---------- Общий поиск ----------
        /// <summary>Ищет новые драйверы в Центре обновления Windows и (для видеокарты NVIDIA) в службе NVIDIA; отмечает найденное в строках списка. Долго — из фонового потока. Ничего не ставит.</summary>
        public static DriverSearch SearchAll(List<DriverRow> rows)
        {
            var nv = Task.Run(() => Nvidia(rows));
            var res = Drivers.SearchWindowsUpdate();
            var o = nv.Result;
            res.Nvidia = o.Checked; res.NvidiaError = o.Error;
            if (o.Offer != null) res.Found.Insert(0, o.Offer);
            foreach (var r in rows) { r.Status = ""; r.StatusNote = null; }
            if (o.Row != null)
            {
                if (o.Offer != null) { o.Row.Status = "update"; o.Row.StatusNote = L("drv.st.nvidia", o.Offer.NewVersion); }
                else if (o.Error == null) { o.Row.Status = "current"; o.Row.StatusNote = L("drv.st.cur.nv"); }
                else { o.Row.Status = "check"; o.Row.StatusNote = L("drv.st.check"); }
            }
            if (res.Ok)
                foreach (var u in res.Found.Where(x => x.IsWu))
                {
                    var hit = rows.FirstOrDefault(r => MatchIds(r, u));
                    if (hit != null)
                    {
                        u.Device = hit.Device; u.CurrentVersion = hit.Version;
                        if (hit.Status != "update") { hit.Status = "update"; hit.StatusNote = L("drv.st.wu"); }
                    }
                }
            return res;
        }

        static bool MatchIds(DriverRow r, DriverUpdate u)
        {
            if (u.HardwareIds == null || r.HardwareIds == null) return false;
            return u.HardwareIds.Any(h => r.HardwareIds.Any(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase)));
        }

        // ---------- NVIDIA ----------
        sealed class NvOutcome { public bool Checked; public string Error; public DriverUpdate Offer; public DriverRow Row; }

        static readonly Dictionary<string, int[]> NvProducts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        const string NvApi = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID={0}&ParentID={1}";
        const string NvLookup = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID={2}&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&qnf=0&sort1=0&numberOfResults=1";

        /// <summary>«GeForce RTX 3070» из «NVIDIA GeForce RTX 3070»: так называются продукты в каталоге NVIDIA.</summary>
        public static string NvName(string device)
        {
            string n = Regex.Replace(device ?? "", @"^\s*NVIDIA\s+", "", RegexOptions.IgnoreCase);
            return Regex.Replace(n, @"\s+", " ").Trim();
        }

        /// <summary>Версия драйвера NVIDIA в привычном виде («536.23») из версии Windows («31.0.15.3623»).</summary>
        public static string NvVersion(string winVersion)
        {
            var p = (winVersion ?? "").Split('.');
            if (p.Length != 4) return null;
            string dg = p[2] + p[3];
            return dg.Length >= 5 ? dg.Substring(dg.Length - 5, 3) + "." + dg.Substring(dg.Length - 2) : null;
        }

        static NvOutcome Nvidia(List<DriverRow> rows)
        {
            var o = new NvOutcome();
            var gpu = rows.FirstOrDefault(r => r.Class == "DISPLAY" && r.Vendor == Vendors.Nvidia && !r.Windows)
                   ?? rows.FirstOrDefault(r => r.Class == "DISPLAY" && r.Vendor == Vendors.Nvidia);
            if (gpu == null) return o;
            o.Row = gpu; o.Checked = true;
            try
            {
                string name = NvName(gpu.Device);
                string installed = NvVersion(gpu.Version);
                if (!Regex.IsMatch(name, @"^GeForce|^TITAN", RegexOptions.IgnoreCase) || installed == null) { o.Error = L("drv.nv.unsupported"); return o; }
                int[] ids = NvFindProduct(name);
                if (ids == null) { o.Error = L("drv.nv.notfound"); return o; }
                int osId = Environment.OSVersion.Version.Build >= 22000 ? 135 : 57;
                string json = Trusted.GetString(string.Format(CultureInfo.InvariantCulture, NvLookup, ids[0], ids[1], osId));
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
                var arr = root.ContainsKey("IDS") ? root["IDS"] as IList : null;
                var di = arr != null && arr.Count > 0 ? (arr[0] as Dictionary<string, object>) : null;
                var info = di != null && di.ContainsKey("downloadInfo") ? di["downloadInfo"] as Dictionary<string, object> : null;
                if (info == null) { o.Error = L("drv.nv.notfound"); return o; }
                string ver = Str(info, "Version"), url = Str(info, "DownloadURL"), page = Str(info, "DetailsURL");
                double nv, cur;
                if (!double.TryParse(ver, NumberStyles.Float, CultureInfo.InvariantCulture, out nv) || !double.TryParse(installed, NumberStyles.Float, CultureInfo.InvariantCulture, out cur)) { o.Error = L("drv.nv.notfound"); return o; }
                if (nv <= cur) return o;                                          // установленный не старше — предлагать нечего
                var u = new DriverUpdate
                {
                    Source = "nvidia", Id = Str(info, "ID"), Manufacturer = "NVIDIA", Class = L("drv.c.display"), Device = gpu.Device,
                    Title = "NVIDIA " + Uri.UnescapeDataString(Str(info, "Name") ?? "GeForce Game Ready Driver") + " " + ver,
                    CurrentVersion = installed, NewVersion = ver, DownloadUrl = url, PageUrl = Trusted.IsPage(page) ? page : Vendors.Nvidia.Url,
                    Size = ParseSize(Str(info, "DownloadURLFileSize")), Signer = "NVIDIA"
                };
                DateTime d; if (DateTime.TryParseExact(Str(info, "ReleaseDateTime"), "ddd MMM dd, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) u.Date = d;
                if (!Trusted.IsDownload(url)) { u.DownloadUrl = null; }            // адрес не из белого списка — не скачиваем, только страница
                o.Offer = u;
            }
            catch (Exception) { o.Error = L("drv.nv.net"); }
            return o;
        }

        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }

        static long ParseSize(string s)
        {
            var m = Regex.Match(s ?? "", @"([\d.,]+)\s*(KB|MB|GB)", RegexOptions.IgnoreCase);
            double v; if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0;
            string u = m.Groups[2].Value.ToUpperInvariant();
            return (long)(v * (u == "GB" ? 1073741824.0 : u == "MB" ? 1048576.0 : 1024.0));
        }

        /// <summary>Код серии и продукта в каталоге NVIDIA (по точному названию). Каталог открытый: в запросе только номера категорий.</summary>
        static int[] NvFindProduct(string name)
        {
            lock (NvProducts) { int[] c; if (NvProducts.TryGetValue(name, out c)) return c; }
            bool laptop = Regex.IsMatch(name, @"Laptop|Notebook|Max-Q", RegexOptions.IgnoreCase);
            var series = NvList(string.Format(NvApi, 2, 1)).Where(s => (s.Item1.IndexOf("Notebook", StringComparison.OrdinalIgnoreCase) >= 0) == laptop).ToList();
            string want = Regex.Replace(name, @"\s+", " ").ToLowerInvariant();
            int[] found = null;
            Parallel.ForEach(series, new ParallelOptions { MaxDegreeOfParallelism = 6 }, (s, st) =>
            {
                if (found != null) { st.Stop(); return; }
                try
                {
                    var prod = NvList(string.Format(NvApi, 3, s.Item2)).FirstOrDefault(p => Regex.Replace(p.Item1, @"\s+", " ").ToLowerInvariant() == want);
                    if (prod != null) found = new[] { s.Item2, prod.Item2 };
                }
                catch { }
            });
            if (found != null) lock (NvProducts) NvProducts[name] = found;
            return found;
        }

        static List<Tuple<string, int>> NvList(string url)
        {
            var res = new List<Tuple<string, int>>();
            string xml = Trusted.GetString(url);
            foreach (Match m in Regex.Matches(xml, @"<Name>([^<]*)</Name>\s*<Value>(\d+)</Value>"))
                res.Add(Tuple.Create(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
            return res;
        }

        // ---------- Скачивание и проверка установщика производителя ----------
        public sealed class Downloaded { public string File, Error; }

        /// <summary>Скачивает установщик (только с адреса из белого списка), проверяет подпись Windows и подписанта, при известной контрольной сумме — и её.
        /// Файл проверяется до запуска; если что-то не так, он удаляется.</summary>
        public static Downloaded DownloadInstaller(DriverUpdate u, Action<int> progress, CancellationToken ct)
        {
            var r = new Downloaded();
            string file = null;
            try
            {
                if (!u.CanInstall || u.IsWu) { r.Error = L("drv.dl.nourl"); return r; }
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tidewrench", "drivers");
                Directory.CreateDirectory(dir);
                foreach (var old in Directory.GetFiles(dir)) { try { File.Delete(old); } catch { } }
                string ext = Path.GetExtension(new Uri(u.DownloadUrl).AbsolutePath).ToLowerInvariant();
                if (ext != ".exe" && ext != ".msi") { r.Error = L("drv.dl.nourl"); return r; }
                file = Path.Combine(dir, "driver-" + u.Source + "-" + Regex.Replace(u.NewVersion ?? "x", @"[^\w.]", "_") + ext);
                Trusted.Download(u.DownloadUrl, file, progress, 5L * 1024 * 1024, ct);
                if (!string.IsNullOrEmpty(u.Sha256) && !string.Equals(Trusted.Sha256(file), u.Sha256, StringComparison.OrdinalIgnoreCase)) { Kill(file); r.Error = L("drv.dl.hash"); return r; }
                string signer = Authenticode.Signer(file);
                if (signer == null) { Kill(file); r.Error = L("drv.dl.sig"); return r; }
                if (!string.IsNullOrEmpty(u.Signer) && !Authenticode.SubjectHas(signer, u.Signer)) { Kill(file); r.Error = L("drv.dl.signer", u.Signer); return r; }
                r.File = file;
            }
            catch (OperationCanceledException) { Kill(file); r.Error = L("drv.dl.cancel"); }
            catch (System.Security.SecurityException) { Kill(file); r.Error = L("drv.dl.untrusted"); }
            catch (Exception e) { Kill(file); r.Error = L("drv.dl.fail", e.Message); }
            return r;
        }

        static void Kill(string f) { try { if (f != null && File.Exists(f)) File.Delete(f); } catch { } }

        /// <summary>Запускает скачанный и проверенный установщик в его обычном окне (никаких «тихих» ключей). Возвращает false, если пользователь отказал Windows в разрешении.</summary>
        public static bool LaunchInstaller(string file)
        {
            try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file) }); return true; }
            catch { return false; }
        }
    }

    /// <summary>Точка восстановления системы перед установкой драйверов.</summary>
    public static class RestorePoint
    {
        public enum Result { Created, Recent, Failed }

        /// <summary>Создаёт точку восстановления. Windows по умолчанию не создаёт точки чаще раза в сутки — тогда, если свежая точка уже есть (за последние 24 часа), считаем, что защита есть.</summary>
        public static Result Create(string description)
        {
            try
            {
                var before = Latest();
                var t0 = DateTime.Now.AddSeconds(-5);
                var mc = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
                var p = mc.GetMethodParameters("CreateRestorePoint");
                p["Description"] = description; p["RestorePointType"] = 10; p["EventType"] = 100;      // DEVICE_DRIVER_INSTALL, BEGIN_SYSTEM_CHANGE
                try { mc.InvokeMethod("CreateRestorePoint", p, null); } catch { }
                var after = Latest();
                if (after.HasValue && after.Value >= t0) return Result.Created;
                if (after.HasValue && (DateTime.Now - after.Value).TotalHours < 24) return Result.Recent;
            }
            catch { }
            return Result.Failed;
        }

        public static DateTime? Latest()
        {
            DateTime? best = null;
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\default", "SELECT CreationTime FROM SystemRestore"))
                using (var col = s.Get())
                    foreach (ManagementBaseObject o in col)
                        using (o)
                        {
                            try { var t = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["CreationTime"])); if (!best.HasValue || t > best.Value) best = t; } catch { }
                        }
            }
            catch { }
            return best;
        }
    }
}
