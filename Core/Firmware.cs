using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Сведения о BIOS/UEFI, плате и компьютере (только чтение, через WMI). Серийные номера и идентификаторы пользователя не читаются и никуда не отправляются.</summary>
    public sealed class FirmwareInfo
    {
        public string BoardVendor, BoardModel, SystemVendor, SystemModel;
        public string BiosVendor, BiosVersion, Smbios;
        public DateTime? BiosDate;
        public bool Uefi, Laptop;
        public string SecureBoot;                       // "on" | "off" | null
        public Vendor Maker;                            // производитель платы или ноутбука (если узнан)

        /// <summary>Название модели так, как его искать на сайте производителя.</summary>
        public string Model
        {
            get
            {
                string sys = (SystemVendor + " " + SystemModel).Trim(), brd = (BoardVendor + " " + BoardModel).Trim();
                if (Laptop || (Maker != null && (Maker == Vendors.Dell || Maker == Vendors.Hp || Maker == Vendors.Lenovo || Maker == Vendors.Acer))) return SystemModel.Length > 0 ? sys : brd;
                return BoardModel.Length > 0 ? brd : sys;
            }
        }
        /// <summary>Только модель без производителя (для копирования в поиск на сайте).</summary>
        public string ModelOnly
        {
            get
            {
                bool sysFirst = Laptop || (Maker != null && (Maker == Vendors.Dell || Maker == Vendors.Hp || Maker == Vendors.Lenovo || Maker == Vendors.Acer));
                string m = sysFirst && SystemModel.Length > 0 ? SystemModel : BoardModel.Length > 0 ? BoardModel : SystemModel;
                return m;
            }
        }
        public int AgeYears { get { return BiosDate.HasValue ? (int)((DateTime.Now - BiosDate.Value).TotalDays / 365.25) : -1; } }
        public bool Old { get { return AgeYears >= 3; } }
        public string SupportUrl { get { return Maker != null ? Maker.Url : null; } }

        static readonly Regex Placeholder = new Regex(@"System Product|System manufacturer|System Version|To Be Filled|Default string|O\.E\.M|Not Applicable|Unknown", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static string Clean(string s) { s = (s ?? "").Trim(); return Placeholder.IsMatch(s) ? "" : s; }

        public static FirmwareInfo Read()
        {
            var f = new FirmwareInfo();
            var b = HardwareInfo.Query("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").FirstOrDefault();
            var bios = HardwareInfo.Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SMBIOSMajorVersion, SMBIOSMinorVersion FROM Win32_BIOS").FirstOrDefault();
            var cs = HardwareInfo.Query("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
            if (b != null) { f.BoardVendor = Clean(HardwareInfo.S(b, "Manufacturer")); f.BoardModel = Clean(HardwareInfo.S(b, "Product")); }
            if (cs != null) { f.SystemVendor = Clean(HardwareInfo.S(cs, "Manufacturer")); f.SystemModel = Clean(HardwareInfo.S(cs, "Model")); }
            if (bios != null)
            {
                f.BiosVendor = HardwareInfo.S(bios, "Manufacturer"); f.BiosVersion = HardwareInfo.S(bios, "SMBIOSBIOSVersion"); f.BiosDate = HardwareInfo.Dt(bios, "ReleaseDate");
                long ma = HardwareInfo.LN(bios, "SMBIOSMajorVersion"), mi = HardwareInfo.LN(bios, "SMBIOSMinorVersion");
                if (ma > 0) f.Smbios = ma + "." + mi;
            }
            f.BoardVendor = f.BoardVendor ?? ""; f.BoardModel = f.BoardModel ?? ""; f.SystemVendor = f.SystemVendor ?? ""; f.SystemModel = f.SystemModel ?? "";
            try
            {
                // ноутбук — по типу корпуса (8 портативный, 9 ноутбук, 10 «тетрадь», 14 субноутбук, 30 планшет, 31 трансформер, 32 моноблок-планшет)
                foreach (var e in HardwareInfo.Query("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
                {
                    var t = e.ContainsKey("ChassisTypes") ? e["ChassisTypes"] as ushort[] : null;
                    if (t != null && t.Any(x => x == 8 || x == 9 || x == 10 || x == 14 || x == 30 || x == 31 || x == 32)) f.Laptop = true;
                }
            }
            catch { }
            try
            {
                uint fw; f.Uefi = HardwareInfo.GetFirmwareType(out fw) && fw == 2;
                if (f.Uefi)
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                    {
                        object v = k == null ? null : k.GetValue("UEFISecureBootEnabled");
                        if (v != null) f.SecureBoot = Convert.ToInt32(v) == 1 ? "on" : "off";
                    }
            }
            catch { }
            f.Maker = Vendors.OfBoard(f.SystemVendor) ?? Vendors.OfBoard(f.BoardVendor);
            return f;
        }

        public string VersionLine { get { return string.IsNullOrEmpty(BiosVersion) ? "—" : BiosVersion + (BiosDate.HasValue ? "  •  " + Fmt.Date(BiosDate.Value) : ""); } }
    }
}
