using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tidewrench.Core
{
    /// <summary>Производитель оборудования или платы/ноутбука и официальная страница, где он выкладывает драйверы.
    /// Адреса — только общие официальные страницы загрузки (все из белого списка <see cref="Trusted"/>): у большинства производителей нет открытого способа
    /// узнать свежую версию автоматически, а адрес конкретной модели собрать «по шаблону» без ошибок нельзя, поэтому рядом показываем точное название модели.</summary>
    public sealed class Vendor
    {
        public string Key, Name, Url;
        /// <summary>Драйверы этого чипа лучше брать у производителя платы/ноутбука (они подгоняют их под свою модель); сайт чипа — запасной вариант.</summary>
        public bool OemFirst;
        public bool Auto;            // версию можно узнать автоматически (есть открытая служба)
    }

    public static class Vendors
    {
        public static readonly Vendor Intel = new Vendor { Key = "intel", Name = "Intel", Url = "https://www.intel.com/content/www/us/en/download-center/home.html" };
        public static readonly Vendor Amd = new Vendor { Key = "amd", Name = "AMD", Url = "https://www.amd.com/en/support/download/drivers.html" };
        public static readonly Vendor Nvidia = new Vendor { Key = "nvidia", Name = "NVIDIA", Url = "https://www.nvidia.com/Download/index.aspx", Auto = true };
        public static readonly Vendor Realtek = new Vendor { Key = "realtek", Name = "Realtek", Url = "https://www.realtek.com/Download", OemFirst = true };
        public static readonly Vendor Qualcomm = new Vendor { Key = "qualcomm", Name = "Qualcomm / Atheros", Url = "https://www.qualcomm.com/support", OemFirst = true };
        public static readonly Vendor MediaTek = new Vendor { Key = "mediatek", Name = "MediaTek / Ralink", Url = null, OemFirst = true };
        public static readonly Vendor Broadcom = new Vendor { Key = "broadcom", Name = "Broadcom", Url = "https://www.broadcom.com/support/download-search", OemFirst = true };
        public static readonly Vendor TpLink = new Vendor { Key = "tplink", Name = "TP-Link", Url = "https://www.tp-link.com/support/download/" };
        public static readonly Vendor Samsung = new Vendor { Key = "samsung", Name = "Samsung", Url = "https://semiconductor.samsung.com/consumer-storage/support/tools/" };
        public static readonly Vendor AsMedia = new Vendor { Key = "asmedia", Name = "ASMedia", Url = null, OemFirst = true };

        // Производители плат и ноутбуков
        public static readonly Vendor Asus = new Vendor { Key = "asus", Name = "ASUS", Url = "https://www.asus.com/support/" };
        public static readonly Vendor Msi = new Vendor { Key = "msi", Name = "MSI", Url = "https://www.msi.com/support" };
        public static readonly Vendor Gigabyte = new Vendor { Key = "gigabyte", Name = "GIGABYTE", Url = "https://www.gigabyte.com/Support" };
        public static readonly Vendor AsRock = new Vendor { Key = "asrock", Name = "ASRock", Url = "https://www.asrock.com/support/index.asp" };
        public static readonly Vendor Dell = new Vendor { Key = "dell", Name = "Dell", Url = "https://www.dell.com/support/home/" };
        public static readonly Vendor Hp = new Vendor { Key = "hp", Name = "HP", Url = "https://support.hp.com/" };
        public static readonly Vendor Lenovo = new Vendor { Key = "lenovo", Name = "Lenovo", Url = "https://support.lenovo.com/" };
        public static readonly Vendor Acer = new Vendor { Key = "acer", Name = "Acer", Url = "https://www.acer.com/" };

        static readonly Dictionary<string, Vendor> ByPci = new Dictionary<string, Vendor>
        {
            { "8086", Intel }, { "8087", Intel }, { "1002", Amd }, { "1022", Amd }, { "10DE", Nvidia },
            { "10EC", Realtek }, { "0BDA", Realtek },                                   // PCI и USB-номер Realtek
            { "168C", Qualcomm }, { "17CB", Qualcomm }, { "1969", Qualcomm },
            { "14C3", MediaTek }, { "1814", MediaTek }, { "0E8D", MediaTek },
            { "14E4", Broadcom }, { "0A5C", Broadcom },
            { "144D", Samsung }, { "1B21", AsMedia }
        };

        static readonly Regex Pci = new Regex(@"(?:VEN|VID)_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Производитель чипа/устройства: по номеру из кода оборудования (VEN_xxxx, VID_xxxx), иначе по названию поставщика драйвера.</summary>
        public static Vendor OfDevice(IEnumerable<string> hardwareIds, string provider)
        {
            if (hardwareIds != null)
                foreach (var id in hardwareIds)
                {
                    var m = Pci.Match(id ?? "");
                    Vendor v;
                    if (m.Success && ByPci.TryGetValue(m.Groups[1].Value.ToUpperInvariant(), out v)) return v;
                }
            string p = provider ?? "";
            if (Regex.IsMatch(p, "NVIDIA", RegexOptions.IgnoreCase)) return Nvidia;
            if (Regex.IsMatch(p, @"Advanced Micro|\bAMD\b|\bATI\b", RegexOptions.IgnoreCase)) return Amd;
            if (Regex.IsMatch(p, "Intel", RegexOptions.IgnoreCase)) return Intel;
            if (Regex.IsMatch(p, "Realtek", RegexOptions.IgnoreCase)) return Realtek;
            if (Regex.IsMatch(p, "Qualcomm|Atheros|Killer", RegexOptions.IgnoreCase)) return Qualcomm;
            if (Regex.IsMatch(p, "MediaTek|Ralink", RegexOptions.IgnoreCase)) return MediaTek;
            if (Regex.IsMatch(p, "Broadcom", RegexOptions.IgnoreCase)) return Broadcom;
            if (Regex.IsMatch(p, "TP-?Link", RegexOptions.IgnoreCase)) return TpLink;
            if (Regex.IsMatch(p, "Samsung", RegexOptions.IgnoreCase)) return Samsung;
            if (Regex.IsMatch(p, "ASMedia", RegexOptions.IgnoreCase)) return AsMedia;
            return null;
        }

        /// <summary>Производитель платы или готового компьютера по строке из BIOS (ASUSTeK COMPUTER INC., Micro-Star International…).</summary>
        public static Vendor OfBoard(string manufacturer)
        {
            string m = manufacturer ?? "";
            if (Regex.IsMatch(m, "ASUS", RegexOptions.IgnoreCase)) return Asus;
            if (Regex.IsMatch(m, @"Micro-?Star|\bMSI\b", RegexOptions.IgnoreCase)) return Msi;
            if (Regex.IsMatch(m, "GIGA-?BYTE", RegexOptions.IgnoreCase)) return Gigabyte;
            if (Regex.IsMatch(m, "ASRock", RegexOptions.IgnoreCase)) return AsRock;
            if (Regex.IsMatch(m, "Dell", RegexOptions.IgnoreCase)) return Dell;
            if (Regex.IsMatch(m, @"^HP\b|Hewlett|^HP Inc", RegexOptions.IgnoreCase)) return Hp;
            if (Regex.IsMatch(m, "LENOVO", RegexOptions.IgnoreCase)) return Lenovo;
            if (Regex.IsMatch(m, @"\bAcer\b", RegexOptions.IgnoreCase)) return Acer;
            return null;
        }
    }
}
