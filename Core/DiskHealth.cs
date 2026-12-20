using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Один физический диск: модель, тип, понятный вердикт.</summary>
    public sealed class DiskCard
    {
        // свойства, а не поля — иначе WPF-привязки их не видят
        public string Model { get; set; }
        public string Kind { get; set; }          // NVMe SSD | SSD | HDD | USB | DISK (не текст — см. KindText)
        public string KindText { get { return Kind == "USB" ? L("dh.kind.usb") : Kind == "DISK" ? L("dh.kind.disk") : Kind; } }
        public string Letters { get; set; }
        public long Size { get; set; }
        public Level Level { get; set; }          // итоговый уровень
        public Level HwLevel { get; set; }        // что сообщил сам диск (HealthStatus)
        public string Verdict { get { return Level == Level.Ok ? L("dh.v.ok") : Level == Level.Warn ? L("dh.v.warn") : L("dh.v.bad"); } }
        public int Temp { get; set; }             // °C (−1 — неизвестно)
        public int Wear { get; set; }             // % износа (−1 — неизвестно)
        public long Hours { get; set; }           // часов наработки (−1 — неизвестно)
        public long Errors { get; set; }          // неисправленные ошибки чтения/записи
        public bool NeedsAdmin { get; set; }      // без прав админа температура и износ недоступны
        public DiskCard() { Temp = -1; Wear = -1; Hours = -1; }

        /// <summary>Пояснение собирается из данных диска при каждом обращении — поэтому следует за языком интерфейса.</summary>
        public string Detail
        {
            get
            {
                var notes = new List<string>();
                bool ssd = Kind.Contains("SSD");
                if (HwLevel == Level.Bad) notes.Add(L("dh.n.hwbad"));
                else if (HwLevel == Level.Warn) notes.Add(L("dh.n.hwwarn"));
                if (Wear >= 90) notes.Add(L("dh.n.wear90", Wear));
                else if (Wear >= 70) notes.Add(L("dh.n.wear70", Wear));
                int hot = ssd ? 70 : 50, burn = ssd ? 80 : 60;
                if (Temp >= burn) notes.Add(L("dh.n.burn", Temp));
                else if (Temp >= hot) notes.Add(L("dh.n.hot", Temp));
                if (Errors > 0) notes.Add(L("dh.n.err", Errors));
                if (Level == Level.Ok) notes.Add(Wear >= 0 || Temp > 0 ? L("dh.n.ok1") : L("dh.n.ok2"));
                else if (Level == Level.Bad) notes.Add(L("dh.n.bad"));
                if (NeedsAdmin) notes.Add(L("dh.n.admin"));
                return string.Join(" ", notes);
            }
        }

        public string Title { get { return Model + (string.IsNullOrEmpty(Letters) ? "" : "  (" + Letters + ")"); } }
        public string Facts
        {
            get
            {
                var p = new List<string> { KindText, Fmt.Size(Size) };
                if (Temp > 0) p.Add(Temp + " °C");
                if (Wear >= 0) p.Add(L("dh.wear", Wear));
                if (Hours >= 0) p.Add(L("dh.hours", Fmt.PowerOn(Hours)));
                return string.Join("  •  ", p);
            }
        }
    }

    /// <summary>Здоровье дисков через WMI (то же, что видит Windows). Только чтение.</summary>
    public static class DiskHealth
    {
        public static List<DiskCard> Read()
        {
            var list = new List<DiskCard>();
            bool storage = false;      // есть ли хранилище Storage в WMI (с Windows 8)
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();
                storage = true;
                var letters = ReadLetters();
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject o in s.Get())
                    {
                        var c = new DiskCard();
                        c.Model = (Convert.ToString(o["FriendlyName"]) ?? L("dh.kind.disk")).Trim();
                        c.Size = Convert.ToInt64(o["Size"] ?? 0);
                        int media = o["MediaType"] == null ? 0 : Convert.ToInt32(o["MediaType"]);
                        int bus = o["BusType"] == null ? 0 : Convert.ToInt32(o["BusType"]);
                        if (bus == 15 || bus == 16) continue;      // виртуальные и «дисковые пространства»
                        c.Kind = (bus == 17 ? "NVMe SSD" : media == 4 ? "SSD" : media == 3 ? "HDD" : bus == 7 ? "USB" : "DISK");
                        string id = Convert.ToString(o["DeviceId"]);
                        string lt; if (id != null && letters.TryGetValue(id, out lt)) c.Letters = lt;
                        int hs = o["HealthStatus"] == null ? 0 : Convert.ToInt32(o["HealthStatus"]);
                        c.Level = hs == 2 ? Level.Bad : hs == 1 ? Level.Warn : Level.Ok;
                        c.HwLevel = c.Level;
                        ReadCounters(o, c);
                        Judge(c);
                        list.Add(c);
                    }
            }
            catch { }
            if (!storage) list = ReadLegacy();
            return list;
        }

        /// <summary>
        /// Windows 7: хранилища Storage в WMI ещё нет, берём Win32_DiskDrive. Износа и температуры там нет,
        /// а состояние — то, что сообщает SMART диска (Status: OK / Pred Fail / Degraded).
        /// </summary>
        public static List<DiskCard> ReadLegacy()
        {
            var list = new List<DiskCard>();
            try
            {
                var letters = ReadLetters();
                using (var s = new ManagementObjectSearcher("SELECT Index, Model, Size, InterfaceType, MediaType, Status FROM Win32_DiskDrive"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var c = new DiskCard();
                        c.Model = (Convert.ToString(o["Model"]) ?? L("dh.kind.disk")).Trim();
                        c.Size = Convert.ToInt64(o["Size"] ?? 0);
                        string bus = Convert.ToString(o["InterfaceType"]) ?? "", media = Convert.ToString(o["MediaType"]) ?? "", m = c.Model.ToUpperInvariant();
                        c.Kind = m.Contains("NVME") ? "NVMe SSD" : m.Contains("SSD") ? "SSD" :
                                 bus.Equals("USB", StringComparison.OrdinalIgnoreCase) || media.StartsWith("Removable", StringComparison.OrdinalIgnoreCase) ? "USB" : "DISK";
                        string lt; if (letters.TryGetValue(Convert.ToString(o["Index"]), out lt)) c.Letters = lt;
                        string st = (Convert.ToString(o["Status"]) ?? "").Trim();
                        c.Level = st.Equals("Pred Fail", StringComparison.OrdinalIgnoreCase) ? Level.Bad :
                                  st.Length == 0 || st.Equals("OK", StringComparison.OrdinalIgnoreCase) ? Level.Ok : Level.Warn;
                        c.HwLevel = c.Level;
                        Judge(c);
                        list.Add(c);
                    }
            }
            catch { }
            return list;
        }

        static Dictionary<string, string> ReadLetters()
        {
            var map = new Dictionary<string, string>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Index, DeviceID FROM Win32_DiskDrive"))
                    foreach (ManagementObject d in s.Get())
                    {
                        var ls = new List<string>();
                        string dev = Convert.ToString(d["DeviceID"]).Replace("\\", "\\\\");
                        using (var ps = new ManagementObjectSearcher("ASSOCIATORS OF {Win32_DiskDrive.DeviceID='" + dev + "'} WHERE AssocClass = Win32_DiskDriveToDiskPartition"))
                            foreach (ManagementObject p in ps.Get())
                            {
                                string pid = Convert.ToString(p["DeviceID"]).Replace("\\", "\\\\");
                                using (var lsr = new ManagementObjectSearcher("ASSOCIATORS OF {Win32_DiskPartition.DeviceID='" + pid + "'} WHERE AssocClass = Win32_LogicalDiskToPartition"))
                                    foreach (ManagementObject l in lsr.Get()) ls.Add(Convert.ToString(l["DeviceID"]));
                            }
                        map[Convert.ToString(d["Index"])] = string.Join(" ", ls.OrderBy(x => x));
                    }
            }
            catch { }
            return map;
        }

        static void ReadCounters(ManagementObject disk, DiskCard c)
        {
            try
            {
                var opt = new RelatedObjectQuery(disk.Path.Path, "MSFT_StorageReliabilityCounter");
                using (var s = new ManagementObjectSearcher(disk.Scope, opt))
                    foreach (ManagementObject r in s.Get())
                    {
                        if (r["Temperature"] != null) c.Temp = Convert.ToInt32(r["Temperature"]);
                        if (r["Wear"] != null) c.Wear = Convert.ToInt32(r["Wear"]);
                        if (r["PowerOnHours"] != null) c.Hours = Convert.ToInt64(r["PowerOnHours"]);
                        long e = 0;
                        if (r["ReadErrorsUncorrected"] != null) e += Convert.ToInt64(r["ReadErrorsUncorrected"]);
                        if (r["WriteErrorsUncorrected"] != null) e += Convert.ToInt64(r["WriteErrorsUncorrected"]);
                        c.Errors = e;
                        break;
                    }
                if (c.Temp <= 0) c.Temp = -1;
            }
            catch { c.NeedsAdmin = !Cleaner.IsAdmin; }
            if (c.Temp < 0 && c.Wear < 0 && c.Hours < 0 && !Cleaner.IsAdmin) c.NeedsAdmin = true;
        }

        /// <summary>Итоговый уровень: к тому, что сказал сам диск, добавляем износ, температуру и ошибки. Тексты — в DiskCard.Detail / Verdict.</summary>
        static void Judge(DiskCard c)
        {
            bool ssd = c.Kind.Contains("SSD");
            if (c.Wear >= 90) c.Level = Level.Bad;
            else if (c.Wear >= 70 && c.Level < Level.Warn) c.Level = Level.Warn;
            int hot = ssd ? 70 : 50, burn = ssd ? 80 : 60;
            if (c.Temp >= burn) c.Level = Level.Bad;
            else if (c.Temp >= hot && c.Level < Level.Warn) c.Level = Level.Warn;
            if (c.Errors > 0 && c.Level < Level.Warn) c.Level = Level.Warn;
        }
    }
}
