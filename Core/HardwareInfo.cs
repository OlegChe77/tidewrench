using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    public sealed class HwRow
    {
        public string Label { get; set; }
        public string Value { get; set; }
    }

    /// <summary>Карточка одного компонента: процессор, плата, память, видеокарта, диски…</summary>
    public sealed class HwCard
    {
        public string Kind { get; set; }                 // cpu | board | ram | gpu | screen | disks | net | audio | battery (не текст)
        public string Icon { get; set; }
        public string Title { get; set; }
        public string Caption { get { return L("hw.k." + Kind); } }
        public Level Level { get; set; }
        public string Verdict { get { return Level == Level.Ok ? L("hw.v.ok") : Level == Level.Warn ? L("hw.v.warn") : L("hw.v.bad"); } }
        public string Note { get; set; }
        public bool HasNote { get { return !string.IsNullOrEmpty(Note); } }
        public List<HwRow> Rows { get; private set; }
        public HwCard() { Rows = new List<HwRow>(); }
        public void Add(string labelKey, string value) { if (!string.IsNullOrWhiteSpace(value)) Rows.Add(new HwRow { Label = L(labelKey), Value = value }); }
    }

    /// <summary>Устройство, которое Windows отметила как неисправное (код ошибки диспетчера устройств).</summary>
    public sealed class PnpProblem
    {
        public string Name { get; set; }
        public string Class { get; set; }
        public int Code { get; set; }
        public string Text { get { return L(Code == 28 || Code == 10 || Code == 43 || Code == 52 || Code == 45 || Code == 31 || Code == 32 ? "hw.pe." + Code : "hw.pe.x", Code); } }
    }

    public sealed class HwReport
    {
        public List<HwCard> Cards = new List<HwCard>();
        public List<Check> Checks = new List<Check>();
        public List<PnpProblem> Problems = new List<PnpProblem>();
        public Level Worst { get { return Checks.Count == 0 ? Level.Ok : Checks.Max(c => c.Level); } }
    }

    /// <summary>Опись железа и «тест» всех устройств: данные Windows (WMI, реестр, журналы), только чтение, права администратора не нужны.</summary>
    public static class HardwareInfo
    {
        // ---------- помощники ----------
        internal static List<Dictionary<string, object>> Query(string wql, string ns = @"root\cimv2")
        {
            var res = new List<Dictionary<string, object>>();
            try
            {
                using (var s = new ManagementObjectSearcher(ns, wql))
                using (var col = s.Get())
                    foreach (ManagementBaseObject o in col)
                        using (o)
                        {
                            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            foreach (PropertyData p in o.Properties) d[p.Name] = p.Value;
                            res.Add(d);
                        }
            }
            catch { }
            return res;
        }

        internal static string S(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? Regex.Replace(Convert.ToString(v).Trim(), @"\s{2,}", " ") : "";
        }
        internal static long LN(Dictionary<string, object> d, string k)
        {
            object v; if (!d.TryGetValue(k, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }
        internal static DateTime? Dt(Dictionary<string, object> d, string k)
        {
            object v; if (!d.TryGetValue(k, out v) || v == null) return null;
            try { return ManagementDateTimeConverter.ToDateTime(Convert.ToString(v)); } catch { return null; }
        }
        static Level Worse(Level a, Level b) { return a > b ? a : b; }

        static string MemType(long smbios)
        {
            switch (smbios) { case 20: return "DDR"; case 21: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4"; case 30: return "LPDDR4"; case 34: return "DDR5"; case 35: return "LPDDR5"; default: return ""; }
        }

        static string GHz(double mhz) { return Fmt.Num(mhz / 1000.0, "0.0#") + " " + L("u.ghz"); }

        // ---------- главный вызов ----------
        public static HwReport Read()
        {
            var r = new HwReport();
            try { r.Cards.Add(Cpu()); } catch { }
            try { r.Cards.Add(Board()); } catch { }
            try { r.Cards.Add(Ram()); } catch { }
            try { r.Cards.AddRange(Gpus()); } catch { }
            try { var s = Screens(); if (s != null) r.Cards.Add(s); } catch { }
            try { var d = Disks(); if (d != null) r.Cards.Add(d); } catch { }
            try { var n = Network(); if (n != null) r.Cards.Add(n); } catch { }
            try { var a = Audio(); if (a != null) r.Cards.Add(a); } catch { }
            try { var b = Battery(); if (b != null) r.Cards.Add(b); } catch { }
            r.Problems = Problems();
            BuildChecks(r);
            return r;
        }

        // ---------- процессор ----------
        static HwCard Cpu()
        {
            var o = Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation, VirtualizationFirmwareEnabled, Status FROM Win32_Processor").FirstOrDefault();
            if (o == null) return null;
            var c = new HwCard { Kind = "cpu", Icon = "\uE950", Title = S(o, "Name") };
            long cores = LN(o, "NumberOfCores"), thr = LN(o, "NumberOfLogicalProcessors");
            c.Add("hw.r.cores", L("hw.cores", Fmt.Plural(cores, "p.core"), Fmt.Plural(thr, "p.thread")));
            c.Add("hw.r.base", GHz(LN(o, "MaxClockSpeed")));
            long l2 = LN(o, "L2CacheSize"), l3 = LN(o, "L3CacheSize");
            if (l2 > 0 || l3 > 0) c.Add("hw.r.cache", (l2 > 0 ? "L2 " + Fmt.Size(l2 * 1024) : "") + (l2 > 0 && l3 > 0 ? "  •  " : "") + (l3 > 0 ? "L3 " + Fmt.Size(l3 * 1024) : ""));
            c.Add("hw.r.socket", S(o, "SocketDesignation"));
            object virt; if (o.TryGetValue("VirtualizationFirmwareEnabled", out virt) && virt != null) c.Add("hw.r.virt", (bool)virt ? L("hw.on") : L("hw.off"));
            string st = S(o, "Status");
            if (st.Length > 0 && !st.Equals("OK", StringComparison.OrdinalIgnoreCase)) { c.Level = Level.Warn; c.Note = L("hw.n.cpu.bad", st); }
            else c.Note = L("hw.n.cpu.ok");
            return c;
        }

        // ---------- материнская плата и BIOS ----------
        static HwCard Board()
        {
            var b = Query("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").FirstOrDefault() ?? new Dictionary<string, object>();
            var bios = Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault() ?? new Dictionary<string, object>();
            var cs = Query("SELECT Manufacturer, Model, SystemType FROM Win32_ComputerSystem").FirstOrDefault() ?? new Dictionary<string, object>();
            string title = (S(b, "Manufacturer") + " " + S(b, "Product")).Trim();
            if (title.Length == 0) title = (S(cs, "Manufacturer") + " " + S(cs, "Model")).Trim();
            var c = new HwCard { Kind = "board", Icon = "\uE9A6", Title = title };
            string model = (S(cs, "Manufacturer") + " " + S(cs, "Model")).Trim();
            if (model.Length > 0 && !Regex.IsMatch(model, "System Product|To Be Filled|Default string|O\\.E\\.M", RegexOptions.IgnoreCase) && !title.Contains(S(cs, "Model"))) c.Add("hw.r.pc", model);
            string bv = S(bios, "SMBIOSBIOSVersion"); var bd = Dt(bios, "ReleaseDate");
            c.Add("hw.r.bios", bv + (bd.HasValue ? "  •  " + Fmt.Date(bd.Value) : ""));
            try
            {
                uint fw; bool uefi = GetFirmwareType(out fw) && fw == 2;
                if (!uefi) c.Add("hw.r.boot", L("hw.legacy"));
                else
                {
                    string sb = "";
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                    {
                        object v = k == null ? null : k.GetValue("UEFISecureBootEnabled");
                        if (v != null) sb = ", " + (Convert.ToInt32(v) == 1 ? L("hw.sb.on") : L("hw.sb.off"));
                    }
                    c.Add("hw.r.boot", L("hw.uefi") + sb);
                }
            }
            catch { }
            if (bd.HasValue && (DateTime.Now - bd.Value).TotalDays > 365 * 5) { c.Level = Level.Warn; c.Note = L("hw.n.bios.old", (int)((DateTime.Now - bd.Value).TotalDays / 365.25)); }
            else c.Note = L("hw.n.board.ok");
            return c;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        internal static extern bool GetFirmwareType(out uint type);      // 1 — BIOS (Legacy), 2 — UEFI

        // ---------- оперативная память ----------
        static HwCard Ram()
        {
            var mods = Query("SELECT BankLabel, DeviceLocator, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, Manufacturer, PartNumber FROM Win32_PhysicalMemory");
            long total = mods.Sum(m => LN(m, "Capacity"));
            if (total == 0) total = (long)LiveMonitor.Instance.TotalPhys;
            long slots = Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(a => LN(a, "MemoryDevices"));
            string type = mods.Select(m => MemType(LN(m, "SMBIOSMemoryType"))).FirstOrDefault(t => t.Length > 0) ?? "";
            var c = new HwCard { Kind = "ram", Icon = "\uE964", Title = Fmt.Size(total) + (type.Length > 0 ? "  •  " + type : "") };
            if (mods.Count > 0) c.Add("hw.r.modules", slots > 0 ? L("hw.slots", mods.Count, Fmt.Plural(slots, "p.slot")) : Fmt.Count(mods.Count));
            foreach (var m in mods)
            {
                long sp = LN(m, "Speed"), cf = LN(m, "ConfiguredClockSpeed");
                string mk = S(m, "Manufacturer"); if (mk == "Unknown" || mk.StartsWith("0000") || mk.Length == 0) mk = "";
                string part = S(m, "PartNumber");
                string loc = S(m, "DeviceLocator"); if (loc.Length == 0) loc = S(m, "BankLabel");
                c.Rows.Add(new HwRow
                {
                    Label = loc.Length > 0 ? loc : L("hw.r.module"),
                    Value = Fmt.Size(LN(m, "Capacity")) + (cf > 0 ? "  •  " + L("hw.mts", cf) : sp > 0 ? "  •  " + L("hw.mts", sp) : "") + (mk.Length > 0 ? "  •  " + mk : "") + (part.Length > 0 && part != mk ? " " + part : "")
                });
            }
            var lvl = Level.Ok; var notes = new List<string>();
            double gb = total / 1073741824.0;
            if (gb < 3.8) { lvl = Level.Bad; notes.Add(L("hw.n.ram.low", Fmt.Size(total))); }
            else if (gb < 7.5) { lvl = Level.Warn; notes.Add(L("hw.n.ram.low", Fmt.Size(total))); }
            if (mods.Count == 1 && slots >= 2) { lvl = Worse(lvl, Level.Warn); notes.Add(L("hw.n.ram.single")); }
            var slow = mods.FirstOrDefault(m => LN(m, "Speed") > 0 && LN(m, "ConfiguredClockSpeed") > 0 && LN(m, "ConfiguredClockSpeed") < LN(m, "Speed") * 0.9);
            if (slow != null) { lvl = Worse(lvl, Level.Warn); notes.Add(L("hw.n.ram.xmp", LN(slow, "ConfiguredClockSpeed"), LN(slow, "Speed"))); }
            if (lvl == Level.Ok) notes.Add(L("hw.n.ram.ok"));
            c.Level = lvl; c.Note = string.Join(" ", notes);
            return c;
        }

        // ---------- видеокарты ----------
        static long VramFromRegistry(string name)
        {
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return 0;
                    foreach (var sub in cls.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;
                        using (var k = cls.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            if (!string.Equals(Convert.ToString(k.GetValue("DriverDesc")), name, StringComparison.OrdinalIgnoreCase)) continue;
                            object v = k.GetValue("HardwareInformation.qwMemorySize");
                            if (v is long) return (long)v;
                            if (v is byte[] && ((byte[])v).Length >= 8) return BitConverter.ToInt64((byte[])v, 0);
                            if (v is int) return (int)v;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        static IEnumerable<HwCard> Gpus()
        {
            var list = new List<HwCard>();
            var nv = HardwareMonitorLast;
            foreach (var g in Query("SELECT Name, DriverVersion, DriverDate, AdapterRAM, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate, ConfigManagerErrorCode FROM Win32_VideoController"))
            {
                string name = S(g, "Name");
                if (name.Length == 0 || Regex.IsMatch(name, "Remote|Virtual|Parsec|Meta Virtual|Mirage", RegexOptions.IgnoreCase)) continue;
                var c = new HwCard { Kind = "gpu", Icon = "\uE7F4", Title = name };
                long vram = VramFromRegistry(name); if (vram <= 0) vram = LN(g, "AdapterRAM");
                if (nv != null && nv.GpuMemTotalMb.HasValue && name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) vram = (long)(nv.GpuMemTotalMb.Value * 1048576);
                if (vram > 0) c.Add("hw.r.vram", Fmt.Size(vram));
                string ver = S(g, "DriverVersion"); var dd = Dt(g, "DriverDate");
                if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var p = ver.Split('.');
                    if (p.Length == 4) { string dg = (p[2] + p[3]); if (dg.Length >= 5) ver = dg.Substring(dg.Length - 5, 3) + "." + dg.Substring(dg.Length - 2); }
                }
                c.Add("hw.r.driver", ver + (dd.HasValue ? "  •  " + Fmt.Date(dd.Value) : ""));
                long w = LN(g, "CurrentHorizontalResolution"), h = LN(g, "CurrentVerticalResolution"), hz = LN(g, "CurrentRefreshRate");
                if (w > 0 && h > 0) c.Add("hw.r.mode", w + "×" + h + (hz > 1 ? " @ " + hz + " " + L("u.hz") : ""));
                var lvl = Level.Ok; string note;
                if (name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0) { lvl = Level.Bad; note = L("hw.n.gpu.basic"); }
                else if (LN(g, "ConfigManagerErrorCode") != 0) { lvl = Level.Bad; note = L("hw.n.gpu.err"); }
                else if (dd.HasValue && (DateTime.Now - dd.Value).TotalDays > 365) { lvl = Level.Warn; note = L("hw.n.gpu.old", Fmt.PowerOn((long)(DateTime.Now - dd.Value).TotalHours)); }
                else note = L("hw.n.gpu.ok");
                c.Level = lvl; c.Note = note;
                list.Add(c);
            }
            return list;
        }

        /// <summary>Последний замер датчиков (чтобы взять объём видеопамяти у nvidia-smi: AdapterRAM в WMI обрезан до 4 ГБ).</summary>
        public static HwSnapshot HardwareMonitorLast;

        // ---------- мониторы ----------
        static HwCard Screens()
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length == 0) return null;
            var names = new List<string>();
            foreach (var m in Query("SELECT UserFriendlyName, ManufacturerName FROM WmiMonitorID", @"root\wmi"))
            {
                string n = Dec(m, "UserFriendlyName");
                if (n.Length == 0) n = Dec(m, "ManufacturerName");
                names.Add(n);
            }
            var c = new HwCard { Kind = "screen", Icon = "\uE7F4", Title = Fmt.Plural(screens.Length, "p.screen") };
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                string nm = i < names.Count && names[i].Length > 0 ? names[i] : L("hw.r.screen") + " " + (i + 1);
                c.Rows.Add(new HwRow { Label = nm, Value = sc.Bounds.Width + "×" + sc.Bounds.Height + (sc.Primary ? "  •  " + L("hw.main") : "") });
            }
            c.Note = L("hw.n.screen.ok");
            return c;
        }

        static string Dec(Dictionary<string, object> d, string k)
        {
            object v; if (!d.TryGetValue(k, out v) || v == null) return "";
            var us = v as ushort[]; if (us == null) return "";
            return new string(us.TakeWhile(x => x != 0).Select(x => (char)x).ToArray()).Trim();
        }

        // ---------- диски ----------
        static HwCard Disks()
        {
            var disks = DiskHealth.Read();
            if (disks.Count == 0) return null;
            var c = new HwCard { Kind = "disks", Icon = "\uEDA2", Title = Fmt.Plural(disks.Count, "p.disk") };
            foreach (var d in disks) c.Rows.Add(new HwRow { Label = d.Title, Value = d.Facts + "  •  " + d.Verdict });
            c.Level = disks.Max(d => d.Level);
            var bad = disks.Where(d => d.Level != Level.Ok).ToList();
            c.Note = bad.Count == 0 ? L("hw.n.disks.ok") : string.Join(" ", bad.Select(d => d.Model + ": " + d.Detail));
            if (disks.Any(d => d.NeedsAdmin) && bad.Count == 0) c.Note += " " + L("dh.n.admin");
            return c;
        }

        // ---------- сеть, звук ----------
        static HwCard Network()
        {
            var ad = Query("SELECT Name, NetConnectionStatus, Speed, ConfigManagerErrorCode, NetEnabled FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True")
                .Where(a => a.ContainsKey("NetConnectionStatus") && a["NetConnectionStatus"] != null).ToList();
            if (ad.Count == 0) return null;
            var c = new HwCard { Kind = "net", Icon = "\uE839", Title = Fmt.Plural(ad.Count, "p.adapter") };
            var lvl = Level.Ok;
            foreach (var a in ad)
            {
                long st = LN(a, "NetConnectionStatus"), sp = LN(a, "Speed"), err = LN(a, "ConfigManagerErrorCode");
                string v = err != 0 ? L("hw.net.err") : st == 2 ? L("hw.net.on") + (sp > 0 && sp < 100000000000L ? ", " + (sp >= 1000000000L ? Fmt.Num(sp / 1e9, "0.#") + " " + L("u.gbit") : Fmt.Num(sp / 1e6, "0") + " " + L("u.mbit")) : "") : L("hw.net.off");
                if (err != 0) lvl = Level.Warn;
                c.Rows.Add(new HwRow { Label = S(a, "Name"), Value = v });
            }
            c.Level = lvl; c.Note = lvl == Level.Ok ? L("hw.n.net.ok") : L("hw.n.net.err");
            return c;
        }

        static HwCard Audio()
        {
            var au = Query("SELECT Name, Status, ConfigManagerErrorCode FROM Win32_SoundDevice");
            if (au.Count == 0) return null;
            var c = new HwCard { Kind = "audio", Icon = "\uE767", Title = Fmt.Plural(au.Count, "p.device") };
            var lvl = Level.Ok;
            foreach (var a in au)
            {
                bool bad = LN(a, "ConfigManagerErrorCode") != 0 || (S(a, "Status").Length > 0 && !S(a, "Status").Equals("OK", StringComparison.OrdinalIgnoreCase));
                if (bad) lvl = Level.Warn;
                c.Rows.Add(new HwRow { Label = S(a, "Name"), Value = bad ? L("hw.dev.bad") : L("hw.dev.ok") });
            }
            c.Level = lvl; c.Note = lvl == Level.Ok ? L("hw.n.audio.ok") : L("hw.n.audio.bad");
            return c;
        }

        // ---------- батарея ----------
        static HwCard Battery()
        {
            var b = Query("SELECT EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery").FirstOrDefault();
            if (b == null) return null;
            var c = new HwCard { Kind = "battery", Icon = "\uEBA0", Title = LN(b, "EstimatedChargeRemaining") + " %" };
            long design = LN(Query("SELECT DesignedCapacity FROM BatteryStaticData", @"root\wmi").FirstOrDefault() ?? new Dictionary<string, object>(), "DesignedCapacity");
            long full = LN(Query("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi").FirstOrDefault() ?? new Dictionary<string, object>(), "FullChargedCapacity");
            long st = LN(b, "BatteryStatus");
            c.Add("hw.r.state", st == 2 || st >= 6 && st <= 9 ? L("hw.bat.charge") : L("hw.bat.dis"));
            if (design > 0 && full > 0)
            {
                int wear = (int)Math.Max(0, Math.Round(100.0 - 100.0 * full / design));
                c.Add("hw.r.wear", wear + " %");
                if (wear >= 60) { c.Level = Level.Bad; c.Note = L("hw.n.bat.bad", wear); }
                else if (wear >= 40) { c.Level = Level.Warn; c.Note = L("hw.n.bat.warn", wear); }
                else c.Note = L("hw.n.bat.ok", wear);
            }
            else c.Note = L("hw.n.bat.nodata");
            return c;
        }

        /// <summary>Название основной (дискретной, если есть) видеокарты — для ссылки на сайт её драйверов.</summary>
        public static string MainGpuName()
        {
            var names = Query("SELECT Name FROM Win32_VideoController").Select(g => S(g, "Name"))
                .Where(n => n.Length > 0 && !Regex.IsMatch(n, "Remote|Virtual|Parsec|Basic Display", RegexOptions.IgnoreCase)).ToList();
            return names.FirstOrDefault(n => Regex.IsMatch(n, "NVIDIA|GeForce|Radeon RX|Radeon Pro", RegexOptions.IgnoreCase)) ?? names.FirstOrDefault();
        }

        // ---------- устройства с ошибками ----------
        public static List<PnpProblem> Problems()
        {
            var list = new List<PnpProblem>();
            foreach (var d in Query("SELECT Name, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
            {
                long code = LN(d, "ConfigManagerErrorCode");
                if (code == 22 || code == 24 || code == 45) continue;         // отключено пользователем / ненастоящее / «не подключено»
                string nm = S(d, "Name"); if (nm.Length == 0) nm = L("hw.unknown");
                list.Add(new PnpProblem { Name = nm, Class = S(d, "PNPClass"), Code = (int)code });
            }
            return list.OrderBy(p => p.Code != 28).ThenBy(p => p.Name).ToList();
        }

        // ---------- итоговые проверки ----------
        static int CountEvents(string log, string query, int cap)
        {
            try
            {
                using (var rd = new EventLogReader(new EventLogQuery(log, PathType.LogName, query)))
                {
                    int n = 0; EventRecord ev;
                    while (n < cap && (ev = rd.ReadEvent()) != null) { ev.Dispose(); n++; }
                    return n;
                }
            }
            catch { return -1; }
        }

        const string Days30 = " and TimeCreated[timediff(@SystemTime) <= 2592000000]";

        static void BuildChecks(HwReport r)
        {
            foreach (var c in r.Cards.Where(x => x.Kind != "screen" && x.Kind != "audio"))
                r.Checks.Add(new Check { Id = c.Kind, Title = c.Caption, Value = c.Verdict, Detail = c.Note, Level = c.Level });

            // устройства с ошибками
            if (r.Problems.Count == 0)
                r.Checks.Add(new Check { Id = "pnp", Title = L("hw.c.pnp"), Value = L("hw.v.ok"), Detail = L("hw.c.pnp.ok"), Level = Level.Ok });
            else
                r.Checks.Add(new Check
                {
                    Id = "pnp", Title = L("hw.c.pnp"), Value = Fmt.Plural(r.Problems.Count, "p.device"), Level = r.Problems.Any(p => p.Code == 28 || p.Code == 43) ? Level.Bad : Level.Warn,
                    Detail = string.Join("; ", r.Problems.Take(4).Select(p => p.Name)) + (r.Problems.Count > 4 ? "…" : "") + ". " + L("hw.c.pnp.bad"),
                    ActionPage = "drivers", ActionText = L("hw.act.drivers")
                });

            // журнал Windows за 30 дней: аппаратные ошибки, нештатные выключения, ошибки дисков
            int whea = CountEvents("System", "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger']" + Days30 + "]]", 50);
            if (whea >= 0) r.Checks.Add(new Check
            {
                Id = "whea", Title = L("hw.c.whea"), Value = whea == 0 ? L("hw.v.ok") : Fmt.Plural(whea >= 50 ? 50 : whea, "p.event") + (whea >= 50 ? "+" : ""),
                Level = whea == 0 ? Level.Ok : whea < 10 ? Level.Warn : Level.Bad, Detail = whea == 0 ? L("hw.c.whea.ok") : L("hw.c.whea.bad")
            });
            int kp = CountEvents("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41" + Days30 + "]]", 50);
            if (kp >= 0) r.Checks.Add(new Check
            {
                Id = "kp", Title = L("hw.c.kp"), Value = kp == 0 ? L("hw.v.ok") : Fmt.Plural(kp >= 50 ? 50 : kp, "p.time"),
                Level = kp == 0 ? Level.Ok : kp < 5 ? Level.Warn : Level.Bad, Detail = kp == 0 ? L("hw.c.kp.ok") : L("hw.c.kp.bad")
            });
            int de = CountEvents("System", "*[System[((Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51 or EventID=153)) or (Provider[@Name='Ntfs'] and EventID=55))" + Days30 + "]]", 50);
            if (de >= 0) r.Checks.Add(new Check
            {
                Id = "diskerr", Title = L("hw.c.disk"), Value = de == 0 ? L("hw.v.ok") : Fmt.Plural(de >= 50 ? 50 : de, "p.event") + (de >= 50 ? "+" : ""),
                Level = de == 0 ? Level.Ok : de < 10 ? Level.Warn : Level.Bad, Detail = de == 0 ? L("hw.c.disk.ok") : L("hw.c.disk.bad")
            });
        }

        /// <summary>Проверка температур по живому замеру (для кнопки «Проверить всё»).</summary>
        public static List<Check> TempChecks(HwSnapshot s)
        {
            var l = new List<Check>();
            if (s == null) return l;
            Action<string, double?, double, double, string> add = (key, v, warn, bad, src) =>
            {
                if (!v.HasValue) return;
                var lvl = v.Value >= bad ? Level.Bad : v.Value >= warn ? Level.Warn : Level.Ok;
                l.Add(new Check { Id = "t." + key, Title = L("hw.c.t." + key), Value = Fmt.Num(v.Value, "0") + " °C", Level = lvl, Detail = lvl == Level.Ok ? L("hw.c.t.ok") : lvl == Level.Warn ? L("hw.c.t.warn") : L("hw.c.t.bad") });
            };
            add("cpu", s.CpuTemp, 85, 95, s.CpuTempSrc);
            add("gpu", s.GpuTemp, 83, 92, s.GpuTempSrc);
            add("board", s.BoardTemp, 60, 75, s.BoardTempSrc);
            if (!s.CpuTemp.HasValue)
                l.Add(new Check { Id = "t.cpu.none", Title = L("hw.c.t.cpu"), Value = L("hw.nodata"), Level = Level.Ok, Detail = L("hw.c.t.none") });
            return l;
        }
    }
}
