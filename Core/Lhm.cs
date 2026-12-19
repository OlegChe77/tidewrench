using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace Tidewrench.Core
{
    /// <summary>
    /// Чтение датчиков через LibreHardwareMonitorLib (температуры ядер процессора и платы, видеокарты NVIDIA/AMD/Intel, вентиляторы, напряжения).
    /// Класс вынесен отдельно: сама библиотека (DLL лежат в lib\) подгружается, только когда он создан, — то есть от администратора.
    /// Для процессоров и микросхем платы библиотеке нужен драйвер PawnIO (ставится отдельно, см. <see cref="DriverSetup"/>); без него отдают данные только видеокарты.
    /// </summary>
    sealed class LhmSession : IDisposable
    {
        readonly Computer _pc;
        // Библиотека держит общие статические данные (драйвер, процессорный код): открытие и закрытие в разных потоках одновременно ломает её
        // (NullReferenceException в CpuId). Например, ушли со страницы «Железо» и тут же вернулись — старое закрытие ещё идёт, а новое открытие уже началось.
        static readonly object Gate = new object();

        public LhmSession()
        {
            lock (Gate)
            {
                _pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
                _pc.Open();
            }
        }

        public void Dispose() { lock (Gate) { try { _pc.Close(); } catch { } } }

        sealed class Item { public string Grp, Name, Unit; public double Value; public HardwareType Hw; public SensorType Type; }

        static string Grp(HardwareType t)
        {
            switch (t)
            {
                case HardwareType.Cpu: return "cpu";
                case HardwareType.GpuNvidia: case HardwareType.GpuAmd: case HardwareType.GpuIntel: return "gpu";
                case HardwareType.Motherboard: case HardwareType.SuperIO: case HardwareType.EmbeddedController: return "board";
                default: return "other";
            }
        }

        static bool Has(string s, params string[] parts) { return parts.Any(p => s.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0); }

        void Walk(IHardware hw, List<Item> acc)
        {
            try { hw.Update(); } catch { }
            foreach (var sn in hw.Sensors)
            {
                var v = sn.Value;
                if (v == null) continue;
                double d = Convert.ToDouble(v.Value);
                if (double.IsNaN(d) || double.IsInfinity(d)) continue;
                string unit = sn.SensorType == SensorType.Temperature ? "°C" : sn.SensorType == SensorType.Fan ? "RPM" : sn.SensorType == SensorType.Voltage ? "V" :
                              sn.SensorType == SensorType.Power ? "W" : sn.SensorType == SensorType.Clock ? "MHz" : sn.SensorType == SensorType.Load ? "%" :
                              sn.SensorType == SensorType.Control ? "%" : sn.SensorType == SensorType.SmallData ? "MB" : null;
                if (unit == null) continue;
                acc.Add(new Item { Grp = Grp(hw.HardwareType), Name = sn.Name, Unit = unit, Value = d, Hw = hw.HardwareType, Type = sn.SensorType });
            }
            foreach (var sub in hw.SubHardware) Walk(sub, acc);
        }

        /// <summary>Один опрос. Заполняет только то, что нашлось; возвращает число прочитанных датчиков.</summary>
        public int Read(HwSnapshot s)
        {
            var all = new List<Item>();
            string gpuName = null; HardwareType gpuType = HardwareType.GpuIntel; bool gpuSeen = false;
            // главная видеокарта — дискретная (NVIDIA/AMD), встроенную Intel берём, только если другой нет
            var gpus = _pc.Hardware.Where(h => Grp(h.HardwareType) == "gpu").OrderBy(h => h.HardwareType == HardwareType.GpuIntel ? 1 : 0).ToList();
            foreach (var hw in _pc.Hardware)
            {
                if (Grp(hw.HardwareType) == "gpu" && gpus.Count > 0 && hw != gpus[0]) continue;
                if (Grp(hw.HardwareType) == "gpu") { gpuName = hw.Name; gpuType = hw.HardwareType; gpuSeen = true; }
                Walk(hw, all);
            }

            // ---- процессор ----
            var cpuT = all.Where(x => x.Grp == "cpu" && x.Type == SensorType.Temperature && x.Value > 0 && x.Value < 130).ToList();
            if (cpuT.Count > 0)
            {
                var pick = cpuT.FirstOrDefault(x => Has(x.Name, "Package", "Tctl", "Tdie"))
                           ?? cpuT.FirstOrDefault(x => Has(x.Name, "Core Max", "Average"))
                           ?? cpuT.OrderByDescending(x => x.Value).First();
                s.CpuTemp = pick.Value; s.CpuTempSrc = "lib";
            }

            // ---- плата: микросхема мониторинга (Super I/O) отдаёт «Temperature #N» и, на хороших платах, «Motherboard», «System», «PCH» ----
            var boardT = all.Where(x => x.Grp == "board" && x.Type == SensorType.Temperature && x.Value > 5 && x.Value < 100).ToList();
            if (boardT.Count > 0)
            {
                var pick = boardT.FirstOrDefault(x => Has(x.Name, "Motherboard", "System", "Board", "Chipset", "PCH"))
                           ?? boardT.FirstOrDefault(x => !Has(x.Name, "CPU", "Core", "Package", "VRM", "Socket"));
                if (pick != null) { s.BoardTemp = pick.Value; s.BoardTempSrc = "lib"; }
            }

            // ---- видеокарта (nvidia-smi точнее и приоритетнее — берём только то, чего ещё нет) ----
            if (gpuSeen)
            {
                var g = all.Where(x => x.Grp == "gpu").ToList();
                if (string.IsNullOrEmpty(s.GpuName)) s.GpuName = gpuName;
                if (s.GpuTemp == null)
                {
                    var t = g.FirstOrDefault(x => x.Type == SensorType.Temperature && Has(x.Name, "GPU Core", "GPU Temperature")) ?? g.FirstOrDefault(x => x.Type == SensorType.Temperature);
                    if (t != null && t.Value > 0) { s.GpuTemp = t.Value; s.GpuTempSrc = "lib"; }
                }
                if (s.GpuLoad == null)
                {
                    var l = g.FirstOrDefault(x => x.Type == SensorType.Load && Has(x.Name, "GPU Core"));
                    if (l != null) s.GpuLoad = Math.Max(0, Math.Min(100, l.Value));
                }
                if (s.GpuClockMhz == null) { var c = g.FirstOrDefault(x => x.Type == SensorType.Clock && Has(x.Name, "GPU Core")); if (c != null && c.Value > 0) s.GpuClockMhz = c.Value; }
                if (s.GpuPowerW == null) { var p = g.FirstOrDefault(x => x.Type == SensorType.Power && Has(x.Name, "Package", "GPU Power", "Total")) ?? g.FirstOrDefault(x => x.Type == SensorType.Power); if (p != null) s.GpuPowerW = p.Value; }
                if (s.GpuFan == null) { var f = g.FirstOrDefault(x => x.Type == SensorType.Control && Has(x.Name, "Fan")); if (f != null) s.GpuFan = f.Value; }
                if (s.GpuMemUsedMb == null || s.GpuMemTotalMb == null)
                {
                    var mu = g.FirstOrDefault(x => x.Type == SensorType.SmallData && Has(x.Name, "Memory Used")); var mt = g.FirstOrDefault(x => x.Type == SensorType.SmallData && Has(x.Name, "Memory Total"));
                    if (mu != null && mt != null && mt.Value > 0) { s.GpuMemUsedMb = mu.Value; s.GpuMemTotalMb = mt.Value; }
                }
            }

            // ---- таблица «Другие датчики»: температуры, мощность, вентиляторы, напряжения ----
            foreach (var x in all)
            {
                string grp = x.Grp, name = x.Name;
                if (x.Type == SensorType.Temperature)
                {
                    if (x.Value <= 0 || x.Value > 130) continue;
                    if (x.Grp == "cpu" && !Has(name, "Package", "Tctl", "Tdie", "Core Max", "Average", "CCD")) continue;       // отдельные ядра в таблице не нужны — их десятки
                }
                else if (x.Type == SensorType.Power) { if (x.Grp != "cpu" && x.Grp != "gpu") continue; if (x.Value <= 0) continue; }
                else if (x.Type == SensorType.Fan) { if (x.Value <= 0) continue; grp = "fan"; }
                else if (x.Type == SensorType.Voltage)
                {
                    if (Math.Abs(x.Value) < 0.05) continue;
                    if (x.Grp == "cpu" && !Has(name, "VID", "Vcore", "Core")) continue;
                    grp = "volt";
                }
                else continue;                                                    // загрузка, частоты и т. п. уже есть в приборах
                s.Extra.Add(new Sensor { Group = grp, Name = name, Unit = x.Unit, Value = x.Value });
            }
            return all.Count;
        }
    }

    /// <summary>Драйвер PawnIO: без него библиотека не может читать температуру ядер процессора и микросхемы платы. Подписан, совместим с защитой Windows (HVCI).</summary>
    public static class DriverSetup
    {
        // Официальный установщик (репозиторий автора драйвера). Версия зафиксирована: с ней проверена LibreHardwareMonitorLib 0.9.6.
        const string SetupUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
        public const string HomePage = "https://pawnio.eu";

        public static bool Installed
        {
            get
            {
                try
                {
                    foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                        using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                            if (k != null) return true;
                }
                catch { }
                return false;
            }
        }

        /// <summary>Скачивает установщик, проверяет подпись и запускает его (окно установщика — как у обычной программы). Возвращает текст ошибки или null.</summary>
        public static async Task<string> InstallAsync()
        {
            string file = Path.Combine(Path.GetTempPath(), "Tidewrench-PawnIO_setup.exe");
            try
            {
                try { if (File.Exists(file)) File.Delete(file); } catch { }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "Tidewrench";
                    await wc.DownloadFileTaskAsync(new Uri(SetupUrl), file);
                }
                if (!IsSignedOk(file)) { try { File.Delete(file); } catch { } return Loc.L("drv.setup.sig"); }
                var psi = new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas" };
                await Task.Run(() => { using (var p = Process.Start(psi)) { if (p != null) p.WaitForExit(); } });
                try { File.Delete(file); } catch { }
                return null;
            }
            catch (Win32Exception) { return Loc.L("drv.setup.cancel"); }
            catch (Exception e) { return Loc.L("drv.setup.fail", e.Message); }
        }

        // ---- проверка электронной подписи файла (WinVerifyTrust) ----
        static bool IsSignedOk(string path)
        {
            try
            {
                var fi = new WINTRUST_FILE_INFO { cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = path };
                IntPtr pf = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                try
                {
                    Marshal.StructureToPtr(fi, pf, false);
                    var data = new WINTRUST_DATA { cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA)), dwUIChoice = 2, dwUnionChoice = 1, pFile = pf, dwStateAction = 0, fdwRevocationChecks = 0 };
                    var action = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");
                    int r = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                    if (r != 0) return false;
                }
                finally { Marshal.FreeHGlobal(pf); }
                // подпись верна — проверяем, что подписал именно автор драйвера
                var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
                return cert.Subject.IndexOf("namazso", StringComparison.OrdinalIgnoreCase) >= 0 || cert.Subject.IndexOf("PawnIO", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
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
