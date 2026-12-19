using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Установленный драйвер устройства (не из набора Windows).</summary>
    public sealed class DriverRow
    {
        public string Device { get; set; }
        public string Class { get; set; }          // DISPLAY | NET | MEDIA … (служебное значение, не текст)
        public string Provider { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public bool Signed { get; set; }
        public bool Important { get; set; }        // видеокарта, сеть, звук, Bluetooth, камера — их возраст важен
        public Level Level
        {
            get
            {
                if (!Signed) return Level.Warn;
                if (Important && Date.HasValue && (DateTime.Now - Date.Value).TotalDays > 365 * 2) return Level.Warn;
                return Level.Ok;
            }
        }
        public string ClassText { get { return Class == "DISPLAY" ? L("drv.c.display") : Class == "NET" ? L("drv.c.net") : Class == "MEDIA" ? L("drv.c.media") : Class == "BLUETOOTH" ? L("drv.c.bt") : Class == "CAMERA" || Class == "IMAGE" ? L("drv.c.cam") : Class == "USB" ? "USB" : Class == "HDC" || Class == "SCSIADAPTER" ? L("drv.c.storage") : Class == "SYSTEM" ? L("drv.c.system") : Class == "FIRMWARE" ? L("drv.c.fw") : Class == "PROCESSOR" ? L("drv.c.cpu") : Class == "MONITOR" ? L("drv.c.mon") : Class == "HIDCLASS" || Class == "KEYBOARD" || Class == "MOUSE" ? L("drv.c.input") : Pretty(Class); } }
        static string Pretty(string c) { return string.IsNullOrEmpty(c) ? "" : c.Substring(0, 1) + c.Substring(1).ToLowerInvariant(); }
        public string DateText { get { return Date.HasValue ? Fmt.Date(Date.Value) : "—"; } }
        public string AgeText { get { return !Signed ? L("drv.unsigned") : Date.HasValue ? Fmt.Age(Date.Value) : ""; } }
        public string Line { get { return L("drv.line", Version, DateText); } }
    }

    /// <summary>Новый драйвер, который предлагает Центр обновления Windows для оборудования этого компьютера.</summary>
    public sealed class DriverUpdate
    {
        public string Title { get; set; }
        public string Manufacturer { get; set; }
        public string Class { get; set; }
        public string Model { get; set; }
        public DateTime? Date { get; set; }
        public long Size { get; set; }
        public string Line
        {
            get
            {
                var p = new List<string>();
                if (!string.IsNullOrEmpty(Manufacturer)) p.Add(Manufacturer);
                if (!string.IsNullOrEmpty(Class)) p.Add(Class);
                if (Date.HasValue) p.Add(Fmt.Date(Date.Value));
                if (Size > 0) p.Add(Fmt.Size(Size));
                return string.Join("  •  ", p);
            }
        }
    }

    public sealed class DriverSearch
    {
        public List<DriverUpdate> Found = new List<DriverUpdate>();
        public string Error;                     // понятный текст ошибки или null
        public bool Ok { get { return Error == null; } }
    }

    public static class Drivers
    {
        // Ссылки на официальные страницы поиска драйверов видеокарт
        public static string VendorUrl(string gpuName)
        {
            string n = (gpuName ?? "").ToUpperInvariant();
            if (n.Contains("NVIDIA") || n.Contains("GEFORCE") || n.Contains("RTX") || n.Contains("GTX")) return "https://www.nvidia.com/Download/index.aspx";
            if (n.Contains("AMD") || n.Contains("RADEON")) return "https://www.amd.com/en/support/download/drivers.html";
            if (n.Contains("INTEL")) return "https://www.intel.com/content/www/us/en/download-center/home.html";
            return null;
        }

        static readonly string[] Hidden = { "SOFTWARECOMPONENT", "SOFTWAREDEVICE", "EXTENSION" };      // служебные записи без настоящего драйвера оборудования
        static readonly string[] Important = { "DISPLAY", "NET", "MEDIA", "BLUETOOTH", "CAMERA", "IMAGE" };

        /// <summary>Установленные драйверы устройств (SetupAPI: версия, дата и поставщик каждого подключённого устройства): самые давние — первыми. Драйверы самой Windows (Microsoft) не показываем.
        /// Через SetupAPI, а не WMI: класса Win32_PnPSignedDriver на части систем (например, LTSC) нет.</summary>
        public static List<DriverRow> Installed()
        {
            var list = new List<DriverRow>();
            IntPtr set = IntPtr.Zero;
            try
            {
                set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 2 | 4);        // DIGCF_PRESENT | DIGCF_ALLCLASSES
                if (set == IntPtr.Zero || set == new IntPtr(-1)) return list;
                for (uint i = 0; ; i++)
                {
                    var d = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                    if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                    string prov = Str(set, ref d, Prov);
                    string ver = Str(set, ref d, Ver);
                    if (string.IsNullOrEmpty(prov) || string.IsNullOrEmpty(ver) || prov.Equals("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Str(set, ref d, NameKey);
                    if (string.IsNullOrEmpty(name)) name = Str(set, ref d, DescKey);
                    if (string.IsNullOrEmpty(name)) continue;
                    string cls = (Str(set, ref d, ClassKey) ?? "").ToUpperInvariant();
                    if (Hidden.Contains(cls)) continue;
                    DateTime? dt = null;
                    var raw = Raw(set, ref d, Date);
                    if (raw != null && raw.Length >= 8) { long ft = BitConverter.ToInt64(raw, 0); if (ft > 0) { try { var v = DateTime.FromFileTimeUtc(ft).ToLocalTime(); if (v.Year >= 1995) dt = v; } catch { } } }
                    list.Add(new DriverRow { Device = name.Trim(), Class = cls, Provider = prov.Trim(), Version = ver.Trim(), Date = dt, Signed = true, Important = Important.Contains(cls) });
                }
            }
            catch { }
            finally { if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set); }
            return list.GroupBy(d => d.Device + "|" + d.Version).Select(g => g.First())
                       .OrderByDescending(d => d.Level).ThenBy(d => d.Date ?? DateTime.MaxValue).ToList();
        }

        // ---- SetupAPI ----
        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public UIntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct DEVPROPKEY { public Guid fmtid; public uint pid; public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; } }

        static readonly DEVPROPKEY Date = new DEVPROPKEY("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 2);
        static readonly DEVPROPKEY Ver = new DEVPROPKEY("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 3);
        static readonly DEVPROPKEY Prov = new DEVPROPKEY("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 9);
        static readonly DEVPROPKEY NameKey = new DEVPROPKEY("b725f130-47ef-101a-a5f1-02608c9ebc26", 10);
        static readonly DEVPROPKEY DescKey = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 2);
        static readonly DEVPROPKEY ClassKey = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 9);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwnd, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buf, uint size, out uint req, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        static byte[] Raw(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key)
        {
            var buf = new byte[1024]; uint type, req;
            return SetupDiGetDeviceProperty(set, ref d, ref key, out type, buf, (uint)buf.Length, out req, 0) ? buf : null;
        }

        static string Str(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key)
        {
            var b = Raw(set, ref d, key);
            if (b == null) return null;
            string s = System.Text.Encoding.Unicode.GetString(b);
            int z = s.IndexOf((char)0);                       // после нуля в буфере бывает хвост нераскрытой строки из INF
            return z >= 0 ? s.Substring(0, z) : s;
        }

        /// <summary>Спрашивает у Центра обновления Windows, нет ли новых драйверов для установленного оборудования. Долгий вызов (десятки секунд) — только из фонового потока. Ничего не устанавливает.</summary>
        public static DriverSearch SearchWindowsUpdate()
        {
            var r = new DriverSearch();
            try
            {
                var t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (t == null) { r.Error = L("drv.err.noapi"); return r; }
                dynamic session = Activator.CreateInstance(t);
                dynamic searcher = session.CreateUpdateSearcher();
                dynamic res = null;
                try { searcher.ServerSelection = 2; res = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0"); }       // ssWindowsUpdate
                catch { searcher = session.CreateUpdateSearcher(); res = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0"); }
                int n = (int)res.Updates.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic u = res.Updates[i];
                    var d = new DriverUpdate();
                    try { d.Title = (string)u.Title; } catch { }
                    try { d.Manufacturer = (string)u.DriverManufacturer; } catch { }
                    try { d.Class = (string)u.DriverClass; } catch { }
                    try { d.Model = (string)u.DriverModel; } catch { }
                    try { d.Date = (DateTime)u.DriverVerDate; } catch { }
                    try { d.Size = (long)Convert.ToDecimal(u.MaxDownloadSize); } catch { }
                    r.Found.Add(d);
                }
                r.Found = r.Found.OrderBy(x => x.Class).ThenBy(x => x.Title).ToList();
            }
            catch (COMException e)
            {
                uint hr = (uint)e.ErrorCode;
                r.Error = hr == 0x80072EE2 || hr == 0x80072EE7 || hr == 0x80072EFD || hr == 0x80072EFE || hr == 0x8024402C || hr == 0x80240438 ? L("drv.err.net")
                        : hr == 0x80070005 ? L("drv.err.access")
                        : L("drv.err.other", "0x" + hr.ToString("X8"));
            }
            catch (Exception e) { r.Error = L("drv.err.other", e.GetType().Name); }
            return r;
        }
    }
}
