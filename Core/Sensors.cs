using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Tidewrench.Core
{
    /// <summary>Одна строка таблицы датчиков: имя, значение, единица.</summary>
    public sealed class Sensor
    {
        public string Group { get; set; }     // cpu | board | gpu | disk | net | fan | volt | other (не текст — на нём ключ строки)
        public string Name { get; set; }
        public string Unit { get; set; }
        public double Value { get; set; }
        public string Text { get { return Value.ToString(Unit == "V" ? "0.000" : Unit == "W" || Unit == "°C" || Unit == "GHz" ? "0.#" : "0", Loc.Culture) + " " + Unit; } }
    }

    /// <summary>Один замер всех живых датчиков. «null» — датчика на этом компьютере нет или Windows его не отдаёт.</summary>
    public sealed class HwSnapshot
    {
        public double CpuLoad, RamLoad;
        public long RamUsed, RamTotal;
        public double[] Threads = new double[0];
        public double CpuMhz, CpuBaseMhz;
        public double? CpuTemp, BoardTemp, GpuTemp;
        public string CpuTempSrc, BoardTempSrc, GpuTempSrc;
        public double? GpuLoad, GpuClockMhz, GpuPowerW, GpuFan, GpuMemUsedMb, GpuMemTotalMb;
        public string GpuName;
        public double DiskBusy, DiskBytes, NetBytes;
        public bool External;                          // найден запущенный LibreHardwareMonitor / OpenHardwareMonitor
        public string Lhm = "";                       // встроенное чтение датчиков: admin (нужны права) | driver (нет драйвера PawnIO) | fail | ok | "" (ещё не запускалось)
        public List<Sensor> Extra = new List<Sensor>();
    }

    /// <summary>
    /// Живые датчики для страницы «Железо»: раз в секунду, только пока страница открыта (Start/Stop).
    /// Без драйверов и прав администратора доступно: загрузка и частота процессора (по потокам), память, видеокарта (счётчики Windows;
    /// у NVIDIA — ещё температура, частота, питание и вентилятор через nvidia-smi), диски, сеть и температурные зоны ACPI.
    /// Температуру ядер процессора и платы Windows сама не отдаёт — её читает встроенная LibreHardwareMonitorLib (<see cref="LhmSession"/>: от администратора, с драйвером PawnIO)
    /// или, если её нет, запущенный у пользователя LibreHardwareMonitor/OpenHardwareMonitor (через WMI).
    /// </summary>
    public sealed class HardwareMonitor
    {
        public event Action<HwSnapshot> Updated;
        CancellationTokenSource _cts;
        public HwSnapshot Last { get; private set; }

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var th = new Thread(() => Loop(ct)) { IsBackground = true, Name = "hw-monitor" };
            th.Start();
        }

        public void Stop()
        {
            if (_cts == null) return;
            _cts.Cancel(); _cts = null;
        }

        void Loop(CancellationToken ct)
        {
            var st = new State();
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    HwSnapshot s = null;
                    try { s = Collect(st); } catch { }
                    if (s != null && !ct.IsCancellationRequested)
                    {
                        Last = s;
                        var h = Updated; if (h != null) h(s);
                    }
                    ct.WaitHandle.WaitOne(1000);
                }
            }
            finally { if (st.Lhm != null) { try { st.Lhm.Dispose(); } catch { } st.Lhm = null; } }
        }

        sealed class State
        {
            public CatSampler Thr, Perf, Freq, Gpu, Disk, DiskTime, Net, Thermal;
            public bool Tried;
            public string Nvidia;                      // путь к nvidia-smi или ""
            public int Tick;
            public NvData NvLast;
            public ManagementScope Ext; public DateTime ExtRetry = DateTime.MinValue; public string ExtNs;
            public List<ExtSensor> ExtLast = new List<ExtSensor>();
            public double BaseMhz;
            public IDisposable Lhm; public bool LhmFailed, LhmDriver; public int LhmCount, LhmFails, LhmRetryTick;      // встроенное чтение (LhmSession лежит за IDisposable, чтобы библиотека не грузилась зря)
        }

        static CatSampler Mk(string cat, string counter) { try { return new CatSampler(cat, counter); } catch { return null; } }

        HwSnapshot Collect(State st)
        {
            var s = new HwSnapshot();
            if (!st.Tried)
            {
                st.Tried = true;
                st.Thr = Mk("Processor Information", "% Processor Time");
                st.Perf = Mk("Processor Information", "% Processor Performance");
                st.Freq = Mk("Processor Information", "Processor Frequency");
                st.Gpu = Mk("GPU Engine", "Utilization Percentage");
                st.Disk = Mk("PhysicalDisk", "Disk Bytes/sec");
                st.DiskTime = Mk("PhysicalDisk", "% Disk Time");
                st.Net = Mk("Network Interface", "Bytes Total/sec");
                st.Thermal = Mk("Thermal Zone Information", "Temperature");
                st.Nvidia = FindNvidia();
            }
            st.Tick++;

            var lm = LiveMonitor.Instance;
            s.CpuLoad = lm.LastCpu; s.RamLoad = lm.LastRam; s.RamTotal = (long)lm.TotalPhys; s.RamUsed = (long)lm.LastUsedBytes;

            try
            {
                if (st.Thr != null)
                {
                    var d = st.Thr.Read();
                    s.Threads = d.Where(k => k.Key != "_Total" && !k.Key.EndsWith("_Total"))
                                 .OrderBy(k => Order(k.Key)).Select(k => Math.Max(0, Math.Min(100, k.Value))).ToArray();
                }
            }
            catch { }
            try
            {
                double baseMhz = 0, perf = 0;
                if (st.Freq != null) { var f = st.Freq.ReadRaw(); double v; if (f.TryGetValue("_Total", out v)) baseMhz = v; }
                if (st.Perf != null) { var p = st.Perf.Read(); double v; if (p.TryGetValue("_Total", out v)) perf = v; }
                if (baseMhz > 0) st.BaseMhz = baseMhz;
                s.CpuBaseMhz = st.BaseMhz;
                s.CpuMhz = st.BaseMhz > 0 ? (perf > 0 ? st.BaseMhz * perf / 100.0 : st.BaseMhz) : 0;
            }
            catch { s.CpuBaseMhz = st.BaseMhz; }

            // ---- видеокарта ----
            if (!string.IsNullOrEmpty(st.Nvidia) && (st.Tick % 2 == 1 || st.NvLast == null))
            {
                var nv = RunNvidia(st.Nvidia);
                if (nv != null) st.NvLast = nv;
            }
            if (st.NvLast != null)
            {
                var n = st.NvLast;
                s.GpuName = n.Name; s.GpuLoad = n.Load; s.GpuTemp = n.Temp; s.GpuTempSrc = "nvidia-smi";
                s.GpuClockMhz = n.Clock; s.GpuPowerW = n.Power; s.GpuFan = n.Fan; s.GpuMemUsedMb = n.MemUsed; s.GpuMemTotalMb = n.MemTotal;
            }
            else
            {
                try
                {
                    if (st.Gpu != null)
                    {
                        // «GPU Engine» даёт загрузку по каждому процессу и движку; как в диспетчере задач — суммируем по движку и берём самый занятый
                        var d = st.Gpu.Read();
                        if (d.Count > 0)
                        {
                            var byEng = new Dictionary<string, double>();
                            foreach (var kv in d)
                            {
                                int i = kv.Key.IndexOf("_luid_"); int e = kv.Key.IndexOf("_eng_");
                                string eng = i >= 0 && e > i ? kv.Key.Substring(i, e - i) + kv.Key.Substring(kv.Key.IndexOf("_engtype_") >= 0 ? kv.Key.IndexOf("_engtype_") : e) : kv.Key;
                                double cur; byEng.TryGetValue(eng, out cur); byEng[eng] = cur + kv.Value;
                            }
                            s.GpuLoad = Math.Min(100, byEng.Values.Max());
                        }
                    }
                }
                catch { }
            }

            // ---- диски и сеть ----
            try
            {
                if (st.Disk != null) { var d = st.Disk.Read(); double v; if (d.TryGetValue("_Total", out v)) s.DiskBytes = v; }
                if (st.DiskTime != null) { var d = st.DiskTime.Read(); double v; if (d.TryGetValue("_Total", out v)) s.DiskBusy = Math.Max(0, Math.Min(100, v)); }
                if (st.Net != null) { var d = st.Net.Read(); s.NetBytes = d.Values.Sum(); }
            }
            catch { }

            // ---- температура: зоны ACPI (на многих настольных платах — заглушка ~27,8 °C, её отбрасываем) ----
            try
            {
                if (st.Thermal != null)
                {
                    var z = st.Thermal.ReadRaw().Values.Select(k => k - 273.15).Where(c => c >= 30 && c <= 110).ToList();
                    if (z.Count > 0) { s.BoardTemp = z.Max(); s.BoardTempSrc = "ACPI"; }
                }
            }
            catch { }

            // ---- встроенная LibreHardwareMonitorLib (от администратора) — температуры ядер и платы, видеокарты AMD/Intel, вентиляторы, напряжения ----
            try { ReadLib(st, s); } catch { }
            // ---- запасной путь: запущенный у пользователя LibreHardwareMonitor / OpenHardwareMonitor ----
            if (st.LhmCount == 0) { try { ReadExternal(st, s); } catch { } }
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] static IDisposable OpenLib() { return new LhmSession(); }
        [MethodImpl(MethodImplOptions.NoInlining)] static int ReadLibNow(IDisposable l, HwSnapshot s) { return ((LhmSession)l).Read(s); }

        static void ReadLib(State st, HwSnapshot s)
        {
            if (!Cleaner.IsAdmin) { s.Lhm = "admin"; return; }
            bool drv = DriverSetup.Installed;
            if (st.Lhm != null && drv != st.LhmDriver)                  // драйвер поставили, пока страница открыта — открываем заново
            {
                try { st.Lhm.Dispose(); } catch { }
                st.Lhm = null; st.LhmFailed = false; st.LhmCount = 0;
            }
            if (st.Lhm == null)
            {
                if (st.LhmFailed) { s.Lhm = "fail"; return; }
                if (st.Tick < 2 || st.Tick < st.LhmRetryTick) return;     // первый снимок отдаём сразу, библиотека открывается секунду-две
                try { st.Lhm = OpenLib(); st.LhmDriver = drv; }
                catch (Exception e) { LibFailed(st, s, e); return; }
            }
            try { st.LhmCount = ReadLibNow(st.Lhm, s); }
            catch (Exception e) { st.LhmCount = 0; try { st.Lhm.Dispose(); } catch { } st.Lhm = null; LibFailed(st, s, e); return; }
            s.Lhm = !drv && !s.CpuTemp.HasValue ? "driver" : "ok";
        }

        /// <summary>Сбой библиотеки: нет файла/не та разрядность — сразу «fail»; случайный сбой (гонка при быстром возврате на страницу) — до трёх попыток с паузой.</summary>
        static void LibFailed(State st, HwSnapshot s, Exception e)
        {
            bool permanent = e is System.IO.FileNotFoundException || e is System.IO.FileLoadException || e is BadImageFormatException || e is TypeLoadException || e is DllNotFoundException;
            if (permanent || ++st.LhmFails >= 3) { st.LhmFailed = true; s.Lhm = "fail"; }
            else st.LhmRetryTick = st.Tick + 2;
        }

        static int Order(string inst)
        {
            // «0,15» → 15 (группа*64 + номер)
            var p = inst.Split(',');
            int g, i;
            if (p.Length == 2 && int.TryParse(p[0], out g) && int.TryParse(p[1], out i)) return g * 64 + i;
            return int.MaxValue;
        }

        // ---------- NVIDIA ----------
        sealed class NvData { public string Name; public double? Load, Temp, Clock, Power, Fan, MemUsed, MemTotal; }

        static string FindNvidia()
        {
            try
            {
                string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");
                if (File.Exists(sys)) return sys;
                string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvidia-smi.exe");
                if (File.Exists(pf)) return pf;
            }
            catch { }
            return "";
        }

        static double? Num(string s)
        {
            s = (s ?? "").Trim(); double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? (double?)v : null;
        }

        static NvData RunNvidia(string exe)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,clocks.gr,power.draw,fan.speed --format=csv,noheader,nounits")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } return null; }
                    string line = (o ?? "").Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0);
                    if (line == null) return null;
                    var f = line.Split(',').Select(x => x.Trim()).ToArray();
                    if (f.Length < 8) return null;
                    return new NvData { Name = f[0], Temp = Num(f[1]), Load = Num(f[2]), MemUsed = Num(f[3]), MemTotal = Num(f[4]), Clock = Num(f[5]), Power = Num(f[6]), Fan = Num(f[7]) };
                }
            }
            catch { return null; }
        }

        // ---------- LibreHardwareMonitor / OpenHardwareMonitor ----------
        sealed class ExtSensor { public string Id, Name, Type; public double Value; }

        static readonly string[] ExtNamespaces = { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" };

        static void ReadExternal(State st, HwSnapshot s)
        {
            if (st.Ext == null)
            {
                if (DateTime.Now < st.ExtRetry) return;
                st.ExtRetry = DateTime.Now.AddSeconds(15);
                foreach (var ns in ExtNamespaces)
                {
                    try { var sc = new ManagementScope(@"\\.\" + ns); sc.Connect(); st.Ext = sc; st.ExtNs = ns; break; } catch { }
                }
                if (st.Ext == null) return;
            }
            if (st.Tick % 2 == 1 || st.ExtLast.Count == 0)
            {
                var list = new List<ExtSensor>();
                try
                {
                    using (var q = new ManagementObjectSearcher(st.Ext, new ObjectQuery("SELECT Name, SensorType, Value, Identifier FROM Sensor")))
                        foreach (ManagementObject o in q.Get())
                        {
                            if (o["Value"] == null) continue;
                            list.Add(new ExtSensor { Id = Convert.ToString(o["Identifier"]) ?? "", Name = Convert.ToString(o["Name"]) ?? "", Type = Convert.ToString(o["SensorType"]) ?? "", Value = Convert.ToDouble(o["Value"]) });
                        }
                }
                catch { st.Ext = null; st.ExtLast.Clear(); return; }      // программу закрыли — ищем снова
                st.ExtLast = list;
            }
            var all = st.ExtLast;
            if (all.Count == 0) return;
            s.External = true;

            var cpuT = all.Where(x => x.Type == "Temperature" && (x.Id.Contains("cpu"))).ToList();
            if (cpuT.Count > 0)
            {
                var pick = cpuT.FirstOrDefault(x => x.Name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("Tctl", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0)
                           ?? cpuT.OrderByDescending(x => x.Value).First();
                s.CpuTemp = pick.Value; s.CpuTempSrc = "LHM";
            }
            var boardT = all.Where(x => x.Type == "Temperature" && (x.Id.StartsWith("/lpc/") || x.Id.StartsWith("/motherboard/"))).ToList();
            if (boardT.Count > 0)
            {
                var pick = boardT.FirstOrDefault(x => x.Name.IndexOf("Motherboard", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("System", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("Board", StringComparison.OrdinalIgnoreCase) >= 0)
                           ?? boardT.First();
                s.BoardTemp = pick.Value; s.BoardTempSrc = "LHM";
            }
            if (s.GpuTemp == null)
            {
                var g = all.FirstOrDefault(x => x.Type == "Temperature" && x.Id.StartsWith("/gpu") && x.Name.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0);
                if (g != null) { s.GpuTemp = g.Value; s.GpuTempSrc = "LHM"; }
            }
            foreach (var x in all)
            {
                string unit = x.Type == "Temperature" ? "°C" : x.Type == "Fan" ? "RPM" : x.Type == "Voltage" ? "V" : x.Type == "Power" ? "W" : null;
                if (unit == null) continue;
                string grp = x.Type == "Fan" ? "fan" : x.Type == "Voltage" ? "volt" : x.Id.Contains("cpu") ? "cpu" : x.Id.StartsWith("/gpu") ? "gpu" : x.Id.StartsWith("/lpc/") || x.Id.StartsWith("/motherboard/") ? "board" : "other";
                s.Extra.Add(new Sensor { Group = grp, Name = x.Name, Unit = unit, Value = x.Value });
            }
        }
    }

    /// <summary>Чтение целой категории счётчиков Windows одним вызовом (быстрее, чем сотни PerformanceCounter).</summary>
    sealed class CatSampler
    {
        readonly PerformanceCounterCategory _cat;
        readonly string _counter;
        Dictionary<string, CounterSample> _prev = new Dictionary<string, CounterSample>();

        public CatSampler(string category, string counter)
        {
            _cat = new PerformanceCounterCategory(category);
            _counter = counter;
            if (!PerformanceCounterCategory.Exists(category)) throw new InvalidOperationException(category);
        }

        /// <summary>Готовые значения по экземплярам (для «процентных» счётчиков нужны два замера — в первый раз пусто).</summary>
        public Dictionary<string, double> Read()
        {
            var res = new Dictionary<string, double>();
            var col = _cat.ReadCategory()[_counter];
            var cur = new Dictionary<string, CounterSample>();
            foreach (InstanceData d in col.Values)
            {
                cur[d.InstanceName] = d.Sample;
                CounterSample p;
                if (_prev.TryGetValue(d.InstanceName, out p)) { try { res[d.InstanceName] = CounterSample.Calculate(p, d.Sample); } catch { } }
            }
            _prev = cur;
            return res;
        }

        /// <summary>Значения «как есть» (для мгновенных счётчиков: температура, частота).</summary>
        public Dictionary<string, double> ReadRaw()
        {
            var res = new Dictionary<string, double>();
            var col = _cat.ReadCategory()[_counter];
            foreach (InstanceData d in col.Values) res[d.InstanceName] = d.Sample.RawValue;
            return res;
        }
    }
}
