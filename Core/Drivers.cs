using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Устройство с установленным драйвером (или строка «Платформа»: процессор, плата, BIOS/UEFI).</summary>
    public sealed class DriverRow
    {
        public string Device { get; set; }
        public string Class { get; set; }          // DISPLAY | NET | MEDIA … (служебное значение, не текст); CPU | BOARD | BIOS — строки платформы
        public string Provider { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public bool Signed { get; set; }
        public bool Important { get; set; }        // видеокарта, сеть, звук, Bluetooth, камера — их возраст важен
        public bool Windows { get; set; }          // драйвер из набора самой Windows (поставщик Microsoft)
        public List<string> HardwareIds = new List<string>();
        public Vendor Vendor;                      // производитель чипа
        public string PageUrl { get; set; }        // официальная страница загрузки (из белого списка) или null
        public string PageName { get; set; }       // чья это страница (для подписи кнопки)
        public string Status { get; set; }         // "" | update | current | check  (результат поиска)
        public string StatusNote { get; set; }     // готовый текст о результате поиска
        public bool HasPage { get { return !string.IsNullOrEmpty(PageUrl); } }
        public string PageText { get { return L("drv.site", PageName); } }
        public string PageTip { get { return L("drv.site.tip", PageName, PageUrl); } }
        public Level Level
        {
            get
            {
                if (Status == "update" || Status == "check") return Level.Warn;
                if (Status == "current") return Level.Ok;
                if (!Signed) return Level.Warn;
                if (Important && !Windows && Date.HasValue && (DateTime.Now - Date.Value).TotalDays > 365 * 2) return Level.Warn;
                return Level.Ok;
            }
        }
        public string ClassText { get { return Class == "DISPLAY" ? L("drv.c.display") : Class == "NET" ? L("drv.c.net") : Class == "MEDIA" ? L("drv.c.media") : Class == "BLUETOOTH" ? L("drv.c.bt") : Class == "CAMERA" || Class == "IMAGE" ? L("drv.c.cam") : Class == "USB" ? "USB" : Class == "HDC" || Class == "SCSIADAPTER" || Class == "DISKDRIVE" || Class == "STORAGEVOLUME" ? L("drv.c.storage") : Class == "SYSTEM" ? L("drv.c.system") : Class == "FIRMWARE" ? L("drv.c.fw") : Class == "PROCESSOR" || Class == "CPU" ? L("drv.c.cpu") : Class == "MONITOR" ? L("drv.c.mon") : Class == "BOARD" ? L("drv.c.board") : Class == "BIOS" ? L("drv.c.bios") : Class == "HIDCLASS" || Class == "KEYBOARD" || Class == "MOUSE" ? L("drv.c.input") : Class == "BATTERY" ? L("drv.c.battery") : Pretty(Class); } }
        static string Pretty(string c) { return string.IsNullOrEmpty(c) ? "" : c.Substring(0, 1) + c.Substring(1).ToLowerInvariant(); }
        public string DateText { get { return Date.HasValue ? Fmt.Date(Date.Value) : "—"; } }
        public string AgeText
        {
            get
            {
                if (!string.IsNullOrEmpty(StatusNote)) return StatusNote;
                if (!Signed) return L("drv.unsigned");
                if (Windows) return L("drv.st.win");
                return Date.HasValue ? Fmt.Age(Date.Value) : "";
            }
        }
        public string Line { get { return string.IsNullOrEmpty(Version) ? (Date.HasValue ? DateText : "") : L("drv.line", Version, DateText); } }
    }

    /// <summary>Новый драйвер, найденный в одном из проверенных источников: Центр обновления Windows или служба производителя.</summary>
    public sealed class DriverUpdate
    {
        public string Source;                      // "wu" — Центр обновления Windows; "nvidia" — служба NVIDIA
        public string Id;                          // wu: идентификатор обновления; nvidia: номер загрузки
        public string Title { get; set; }
        public string Manufacturer { get; set; }
        public string Class { get; set; }
        public string Model { get; set; }
        public DateTime? Date { get; set; }
        public long Size { get; set; }
        public string Device { get; set; }         // устройство, для которого найден драйвер (если сопоставилось)
        public string CurrentVersion, NewVersion;
        public string DownloadUrl;                 // только vendor: адрес установщика (проверяется по белому списку)
        public string PageUrl;                     // страница драйвера у производителя
        public string Sha256;                      // ожидаемая контрольная сумма, если производитель её публикует
        public string Signer;                      // кто должен быть подписантом установщика
        public bool IsFirmware;                    // прошивка (BIOS/UEFI и т. п.): только сообщаем, сами не ставим
        public bool EulaPending;                   // у обновления есть лицензионное соглашение — принять его должен пользователь в Windows
        public string[] HardwareIds = new string[0];

        public bool IsWu { get { return Source == "wu"; } }
        public bool HasPage { get { return Trusted.IsPage(PageUrl); } }
        public bool CanInstall
        {
            get
            {
                if (IsFirmware || EulaPending) return false;
                if (IsWu) return !string.IsNullOrEmpty(Id);
                return Source == "nvidia" && Trusted.IsDownload(DownloadUrl);
            }
        }
        public string SourceText { get { return IsWu ? L("drv.src.wu") : Source == "nvidia" ? L("drv.src.nvidia") : ""; } }
        public string ActionText { get { return CanInstall ? (IsWu ? L("drv.btn.install") : L("drv.btn.dlinstall")) : IsFirmware || EulaPending ? L("drv.btn.openwu") : L("drv.btn.page"); } }
        public string Note { get { return IsFirmware ? L("drv.note.fw") : EulaPending ? L("drv.note.eula") : ""; } }
        public bool HasNote { get { return Note.Length > 0; } }
        public string Line
        {
            get
            {
                var p = new List<string>();
                p.Add(SourceText);
                if (!string.IsNullOrEmpty(CurrentVersion) && !string.IsNullOrEmpty(NewVersion)) p.Add(L("drv.upd.ver", CurrentVersion, NewVersion));
                else if (!string.IsNullOrEmpty(NewVersion)) p.Add(L("drv.upd.newver", NewVersion));
                if (!string.IsNullOrEmpty(Manufacturer) && IsWu) p.Add(Manufacturer);
                if (!string.IsNullOrEmpty(Class) && IsWu) p.Add(Class);
                if (Date.HasValue) p.Add(Fmt.Date(Date.Value));
                if (Size > 0) p.Add(Fmt.Size(Size));
                return string.Join("  •  ", p.Where(x => !string.IsNullOrEmpty(x)));
            }
        }
    }

    public sealed class DriverSearch
    {
        public List<DriverUpdate> Found = new List<DriverUpdate>();
        public string Error;                     // Windows Update: понятный текст ошибки или null
        public string NvidiaError;               // служба NVIDIA: ошибка или null (если видеокарты NVIDIA нет — тоже null)
        public bool Nvidia;                      // видеокарта NVIDIA была проверена
        public bool Ok { get { return Error == null; } }
    }

    public static partial class Drivers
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

        /// <summary>Установленные драйверы устройств, кроме драйверов самой Windows: самые давние — первыми.</summary>
        public static List<DriverRow> Installed() { return Enumerate(false); }

        /// <summary>Всё подключённое оборудование с драйвером (SetupAPI: версия, дата и поставщик каждого устройства). Через SetupAPI, а не WMI: класса Win32_PnPSignedDriver на части систем (например, LTSC) нет.
        /// includeWindows — добавить и драйверы самой Windows (поставщик Microsoft); они помечены <see cref="DriverRow.Windows"/>.</summary>
        public static List<DriverRow> Enumerate(bool includeWindows)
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
                    if (string.IsNullOrEmpty(prov) || string.IsNullOrEmpty(ver)) continue;
                    bool win = prov.Trim().Equals("Microsoft", StringComparison.OrdinalIgnoreCase);
                    if (win && !includeWindows) continue;
                    string name = Str(set, ref d, NameKey);
                    if (string.IsNullOrEmpty(name)) name = Str(set, ref d, DescKey);
                    if (string.IsNullOrEmpty(name)) continue;
                    string cls = (Str(set, ref d, ClassKey) ?? "").ToUpperInvariant();
                    if (Hidden.Contains(cls)) continue;
                    DateTime? dt = null;
                    var raw = Raw(set, ref d, Date);
                    if (raw != null && raw.Length >= 8) { long ft = BitConverter.ToInt64(raw, 0); if (ft > 0) { try { var v = DateTime.FromFileTimeUtc(ft).ToLocalTime(); if (v.Year >= 1995) dt = v; } catch { } } }
                    var row = new DriverRow { Device = name.Trim(), Class = cls, Provider = prov.Trim(), Version = ver.Trim(), Date = dt, Signed = true, Windows = win, Important = Important.Contains(cls) };
                    row.HardwareIds = HardwareIdsOf(set, ref d);
                    row.Vendor = Vendors.OfDevice(row.HardwareIds, row.Provider);
                    list.Add(row);
                }
            }
            catch { }
            finally { if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set); }
            return list.GroupBy(d => d.Device + "|" + d.Version).Select(g => g.First())
                       .OrderBy(d => d.Windows).ThenByDescending(d => d.Level).ThenBy(d => d.Date ?? DateTime.MaxValue).ToList();
        }

        /// <summary>Коды оборудования устройства (PCI\VEN_…&DEV_…): по ним сопоставляем найденные обновления и определяем производителя чипа.</summary>
        static List<string> HardwareIdsOf(IntPtr set, ref SP_DEVINFO_DATA d)
        {
            var res = new List<string>();
            try
            {
                var buf = new byte[4096]; uint type, req;
                if (!SetupDiGetDeviceRegistryProperty(set, ref d, 1, out type, buf, (uint)buf.Length, out req)) return res;      // SPDRP_HARDWAREID — список строк через ноль
                string all = System.Text.Encoding.Unicode.GetString(buf, 0, (int)Math.Min(req, (uint)buf.Length));
                foreach (var x in all.Split('\0')) if (x.Length > 0) res.Add(x);
            }
            catch { }
            return res;
        }

        /// <summary>Строки «Платформа»: процессор, материнская плата и BIOS/UEFI — у них нет драйвера в обычном смысле, но обновляются они так же важно.</summary>
        public static List<DriverRow> Platform(FirmwareInfo fw)
        {
            var rows = new List<DriverRow>();
            try
            {
                var cpu = HardwareInfo.Query("SELECT Name, Manufacturer FROM Win32_Processor").FirstOrDefault();
                if (cpu != null) rows.Add(new DriverRow { Device = HardwareInfo.S(cpu, "Name"), Class = "CPU", Provider = HardwareInfo.S(cpu, "Manufacturer").Replace("GenuineIntel", "Intel").Replace("AuthenticAMD", "AMD"), Signed = true, Version = "", Vendor = Vendors.OfDevice(null, HardwareInfo.S(cpu, "Manufacturer").Replace("GenuineIntel", "Intel").Replace("AuthenticAMD", "AMD")) });
            }
            catch { }
            if (fw != null)
            {
                if (fw.Model.Length > 0) rows.Add(new DriverRow { Device = fw.Model, Class = "BOARD", Provider = fw.BoardVendor.Length > 0 ? fw.BoardVendor : fw.SystemVendor, Signed = true, Version = "", Vendor = fw.Maker });
                rows.Add(new DriverRow { Device = L(fw.Uefi ? "drv.bios.uefi" : "drv.bios.bios"), Class = "BIOS", Provider = fw.BiosVendor, Version = fw.BiosVersion, Date = fw.BiosDate, Signed = true, Vendor = fw.Maker });
            }
            return rows;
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
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SP_DEVINFO_DATA data, uint property, out uint type, byte[] buf, uint size, out uint req);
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

        static readonly System.Text.RegularExpressions.Regex FwWords = new System.Text.RegularExpressions.Regex(@"\b(BIOS|UEFI|System Firmware|Firmware)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        const string WuQuery = "IsInstalled=0 and Type='Driver' and IsHidden=0";

        /// <summary>Спрашивает у Центра обновления Windows, нет ли новых драйверов для установленного оборудования. Долгий вызов (десятки секунд) — только из фонового потока. Ничего не устанавливает.</summary>
        public static DriverSearch SearchWindowsUpdate()
        {
            var r = new DriverSearch();
            try
            {
                dynamic session = NewSession(); if (session == null) { r.Error = L("drv.err.noapi"); return r; }
                dynamic res = WuSearch(session);
                int n = (int)res.Updates.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic u = res.Updates[i];
                    var d = new DriverUpdate { Source = "wu" };
                    try { d.Id = (string)u.Identity.UpdateID; } catch { }
                    try { d.Title = System.Text.RegularExpressions.Regex.Replace((string)u.Title, @"\s-\s\d{1,2}/\d{1,2}/\d{4}\s\d{1,2}:\d{2}:\d{2}\s[AP]M", ""); } catch { }
                    try { d.Manufacturer = (string)u.DriverManufacturer; } catch { }
                    try { d.Class = (string)u.DriverClass; if (string.Equals(d.Class, "OtherHardware", StringComparison.OrdinalIgnoreCase)) d.Class = ""; } catch { }
                    try { d.Model = (string)u.DriverModel; } catch { }
                    try { d.Date = (DateTime)u.DriverVerDate; } catch { }
                    try { d.Size = (long)Convert.ToDecimal(u.MaxDownloadSize); } catch { }
                    try { d.HardwareIds = new[] { (string)u.DriverHardwareID }.Where(x => !string.IsNullOrEmpty(x)).ToArray(); } catch { }
                    try { d.EulaPending = !(bool)u.EulaAccepted; } catch { }
                    var m = System.Text.RegularExpressions.Regex.Matches(d.Title ?? "", @"\d+(?:\.\d+){2,}");
                    if (m.Count > 0) d.NewVersion = m[m.Count - 1].Value;
                    d.IsFirmware = string.Equals(d.Class, "Firmware", StringComparison.OrdinalIgnoreCase) || (FwWords.IsMatch(d.Title ?? "") && string.Equals(d.Class, "System", StringComparison.OrdinalIgnoreCase));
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

        static dynamic NewSession()
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (t == null) return null;
            dynamic s = Activator.CreateInstance(t);
            try { s.ClientApplicationID = "Tidewrench"; } catch { }
            return s;
        }

        static dynamic WuSearch(dynamic session)
        {
            dynamic searcher = session.CreateUpdateSearcher();
            try { searcher.ServerSelection = 2; return searcher.Search(WuQuery); }          // ssWindowsUpdate
            catch { searcher = session.CreateUpdateSearcher(); return searcher.Search(WuQuery); }
        }

        /// <summary>Скачивает и устанавливает выбранные драйверы из Центра обновления Windows. Нужны права администратора. Возвращает итог на языке пользователя.</summary>
        public static InstallOutcome InstallWindowsUpdate(IList<string> ids, Action<string> status)
        {
            var o = new InstallOutcome();
            try
            {
                dynamic session = NewSession(); if (session == null) { o.Message = L("drv.err.noapi"); return o; }
                if (status != null) status(L("drv.run.find"));
                dynamic res = WuSearch(session);
                dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                var titles = new List<string>();
                int n = (int)res.Updates.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic u = res.Updates[i];
                    string id = null; try { id = (string)u.Identity.UpdateID; } catch { }
                    if (id == null || !ids.Contains(id)) continue;
                    string cls = null; try { cls = (string)u.DriverClass; } catch { }
                    if (string.Equals(cls, "Firmware", StringComparison.OrdinalIgnoreCase)) continue;                // прошивки сами не ставим
                    bool eula = true; try { eula = (bool)u.EulaAccepted; } catch { }
                    if (!eula) continue;                                                                               // соглашение должен принять человек в самой Windows
                    coll.Add(u); try { titles.Add((string)u.Title); } catch { }
                }
                if ((int)coll.Count == 0) { o.Message = L("drv.run.gone"); return o; }
                if (status != null) status(L("drv.run.dl"));
                dynamic dl = session.CreateUpdateDownloader(); dl.Updates = coll;
                dynamic dres = dl.Download();
                if ((int)dres.ResultCode != 2 && (int)dres.ResultCode != 3) { o.Message = L("drv.run.dlfail"); return o; }
                if (status != null) status(L("drv.run.inst"));
                dynamic inst = session.CreateUpdateInstaller(); inst.Updates = coll;
                try { inst.AllowSourcePrompts = false; } catch { }
                dynamic ires = inst.Install();
                int ok = 0, total = (int)coll.Count;
                for (int i = 0; i < total; i++) { try { if ((int)ires.GetUpdateResult(i).ResultCode == 2) ok++; } catch { } }
                o.Installed = ok; o.Total = total; o.Reboot = (bool)ires.RebootRequired; o.Ok = ok > 0;
                o.Message = ok == total ? L("drv.run.ok", Fmt.Plural(ok, "p.driver")) : ok > 0 ? L("drv.run.part", ok, total) : L("drv.run.fail");
            }
            catch (COMException e)
            {
                uint hr = (uint)e.ErrorCode;
                o.Message = hr == 0x80070005 ? L("drv.run.admin") : hr == 0x80240044 ? L("drv.run.admin") : L("drv.err.other", "0x" + hr.ToString("X8"));
            }
            catch (Exception e) { o.Message = L("drv.err.other", e.GetType().Name); }
            return o;
        }
    }

    public sealed class InstallOutcome
    {
        public bool Ok, Reboot;
        public int Installed, Total;
        public string Message;
    }
}
