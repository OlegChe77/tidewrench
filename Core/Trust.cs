using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace Tidewrench.Core
{
    /// <summary>Белый список адресов для поиска и скачивания драйверов. Всё, что связано с сетью в этой части программы, идёт только через этот класс:
    /// только HTTPS, только перечисленные домены, без логина в адресе и нестандартного порта; каждый переход (редирект) проверяется заново.</summary>
    public static class Trusted
    {
        /// <summary>Официальные страницы, которые можно открыть в браузере (сам домен и его поддомены).</summary>
        public static readonly string[] PageDomains =
        {
            "microsoft.com",                                                                       // Центр обновления, каталог драйверов Microsoft
            "nvidia.com", "intel.com", "amd.com", "realtek.com", "qualcomm.com", "broadcom.com",   // производители чипов
            "tp-link.com",
            "asus.com", "msi.com", "gigabyte.com", "asrock.com",                                   // платы
            "dell.com", "hp.com", "lenovo.com", "acer.com",                                        // ноутбуки и готовые ПК
            "samsung.com"                                                                          // накопители
        };

        /// <summary>Службы, у которых программа только спрашивает номер свежей версии (точные имена хостов).</summary>
        public static readonly string[] ApiHosts = { "www.nvidia.com", "gfwsl.geforce.com" };

        /// <summary>Откуда программа может скачивать установщики сама (домен и поддомены). Узкий список: адрес скачивания приходит от службы производителя и всё равно проверяется.</summary>
        public static readonly string[] DownloadDomains = { "download.nvidia.com" };

        static bool Match(Uri u, string[] list, bool subdomains)
        {
            try
            {
                if (u == null || !u.IsAbsoluteUri || u.Scheme != Uri.UriSchemeHttps) return false;
                if (!string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort) return false;
                string h = u.IdnHost.TrimEnd('.').ToLowerInvariant();
                if (h.Length == 0 || h.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-'))) return false;     // IP-адреса со скобками, пробелы и прочее
                System.Net.IPAddress ip; if (System.Net.IPAddress.TryParse(h, out ip)) return false;
                return list.Any(d => h == d || (subdomains && h.EndsWith("." + d, StringComparison.Ordinal)));
            }
            catch { return false; }
        }

        static Uri Parse(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) ? u : null; }

        public static bool IsPage(string url) { return Match(Parse(url), PageDomains, true); }
        public static bool IsApi(string url) { return Match(Parse(url), ApiHosts, false); }
        public static bool IsDownload(string url) { return Match(Parse(url), DownloadDomains, true); }

        /// <summary>Открывает в браузере официальную страницу; чужие адреса не открывает. Возвращает false, если адрес не из белого списка.</summary>
        public static bool OpenPage(string url)
        {
            if (!IsPage(url)) return false;
            Updater.Open(url);
            return true;
        }

        enum Tier { Api, Download }

        static void Init()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768 | (SecurityProtocolType)192; } catch { }
        }

        static HttpWebResponse Request(string url, Tier tier, int timeoutMs)
        {
            Init();
            Uri u = Parse(url);
            for (int hop = 0; hop < 6; hop++)
            {
                bool ok = tier == Tier.Api ? IsApi(u.AbsoluteUri) : IsDownload(u.AbsoluteUri);
                if (!ok) throw new SecurityException("untrusted host: " + (u == null ? "?" : u.Host));
                var rq = (HttpWebRequest)WebRequest.Create(u);
                rq.AllowAutoRedirect = false;
                rq.UserAgent = "Tidewrench";
                rq.Timeout = timeoutMs; rq.ReadWriteTimeout = timeoutMs;
                var rs = (HttpWebResponse)rq.GetResponse();
                int code = (int)rs.StatusCode;
                if (code >= 300 && code < 400 && !string.IsNullOrEmpty(rs.Headers["Location"]))
                {
                    var next = new Uri(u, rs.Headers["Location"]); rs.Close(); u = next; continue;
                }
                return rs;
            }
            throw new WebException("too many redirects");
        }

        /// <summary>Читает ответ службы производителя (только хосты из ApiHosts).</summary>
        public static string GetString(string url)
        {
            using (var rs = Request(url, Tier.Api, 20000))
            using (var sr = new StreamReader(rs.GetResponseStream(), System.Text.Encoding.UTF8))
                return sr.ReadToEnd();
        }

        /// <summary>Скачивает файл (только хосты из DownloadDomains) во временный файл. progress получает процент 0–100.</summary>
        public static void Download(string url, string file, Action<int> progress, long minBytes, CancellationToken ct)
        {
            using (var rs = Request(url, Tier.Download, 30000))
            {
                long total = rs.ContentLength;
                if (total >= 0 && total < minBytes) throw new InvalidDataException("file is too small");
                using (var src = rs.GetResponseStream())
                using (var dst = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buf = new byte[256 * 1024]; long done = 0; int last = -1; int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        dst.Write(buf, 0, n); done += n;
                        if (progress != null && total > 0) { int p = (int)(done * 100 / total); if (p != last) { last = p; progress(p); } }
                    }
                    if (total > 0 && done != total) throw new InvalidDataException("incomplete download");
                    if (done < minBytes) throw new InvalidDataException("file is too small");
                }
            }
        }

        public static string Sha256(string file)
        {
            using (var f = File.OpenRead(file))
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
    }

    /// <summary>Проверка цифровой подписи (Authenticode) файла средствами Windows и имени того, кто подписал.</summary>
    public static class Authenticode
    {
        /// <summary>Возвращает «Subject» сертификата, если подпись верна, иначе null.</summary>
        public static string Signer(string path)
        {
            try
            {
                int r = Trust(path, 1);                                         // сначала с проверкой отзыва сертификатов
                uint u = (uint)r;
                if (r != 0 && (u == 0x80092012 || u == 0x80092013)) r = Trust(path, 0);       // отзыв проверить нечем (нет связи со службой отзыва) — подпись проверяем без него
                if (r != 0) return null;
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path))) return cert.Subject;
            }
            catch { return null; }
        }

        /// <summary>Подпись верна и в имени подписавшего (CN или O) есть одна из строк.</summary>
        public static bool SignedBy(string path, params string[] names)
        {
            string s = Signer(path);
            return s != null && SubjectHas(s, names);
        }

        public static bool SubjectHas(string subject, params string[] names)
        {
            if (subject == null) return false;
            foreach (var part in subject.Split(','))
            {
                string p = part.Trim();
                if (!(p.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) || p.StartsWith("O=", StringComparison.OrdinalIgnoreCase))) continue;
                string v = p.Substring(p.IndexOf('=') + 1).Trim('"', ' ');
                if (names.Any(n => v.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            }
            return false;
        }

        static int Trust(string path, int revocation)
        {
            var fi = new WINTRUST_FILE_INFO { cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = path };
            IntPtr pf = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            try
            {
                Marshal.StructureToPtr(fi, pf, false);
                var data = new WINTRUST_DATA { cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA)), dwUIChoice = 2, fdwRevocationChecks = revocation, dwUnionChoice = 1, pFile = pf, dwStateAction = 0 };
                var action = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");
                return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            }
            finally { Marshal.FreeHGlobal(pf); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO { public int cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public int cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData;
            public int dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public int dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference;
            public int dwProvFlags, dwUIContext;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
    }
}
