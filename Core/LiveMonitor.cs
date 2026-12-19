using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Tidewrench.Core
{
    /// <summary>
    /// Живая нагрузка процессора и памяти для графика «Обзора».
    /// Читает счётчики производительности Windows (PerformanceCounter); если счётчики сломаны — запасной путь через GetSystemTimes / GlobalMemoryStatusEx.
    /// История хранится в памяти (до 10 минут), шаг — StepMs.
    /// </summary>
    public sealed class LiveMonitor
    {
        public const int StepMs = 1200;                          // раз в 1,2 с
        public const int Capacity = 10 * 60 * 1000 / StepMs;     // 10 минут = 500 точек

        public static readonly LiveMonitor Instance = new LiveMonitor();

        readonly object _lock = new object();
        readonly List<double> _cpu = new List<double>(), _ram = new List<double>();
        PerformanceCounter _cpuCounter, _ramCounter;
        bool _inited, _cpuCounterOk, _ramCounterOk;
        long _lastIdle, _lastKernel, _lastUser;
        public ulong TotalPhys { get; private set; }

        public double LastCpu { get; private set; }
        public double LastRam { get; private set; }
        public double LastUsedBytes { get { return LastRam / 100.0 * TotalPhys; } }
        public bool UsesCounters { get { return _cpuCounterOk && _ramCounterOk; } }

        /// <summary>Создание счётчиков медленное (сотни мс) — вызывать не из потока интерфейса.</summary>
        public void Init()
        {
            if (_inited) return;
            _inited = true;
            try { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true); _cpuCounter.NextValue(); _cpuCounterOk = true; }
            catch { _cpuCounter = null; }
            try { _ramCounter = new PerformanceCounter("Memory", "Available MBytes", true); _ramCounter.NextValue(); _ramCounterOk = true; }
            catch { _ramCounter = null; }
            try
            {
                var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
                if (Native.GlobalMemoryStatusEx(ref m)) TotalPhys = m.ullTotalPhys;
            }
            catch { }
            long i, k, u;
            if (Native.GetSystemTimes(out i, out k, out u)) { _lastIdle = i; _lastKernel = k; _lastUser = u; }
            // Два замера подряд без паузы дают мусор (до 100 %) — даём счётчикам «прогреться» и выбрасываем первый результат.
            System.Threading.Thread.Sleep(400);
            try { if (_cpuCounter != null) _cpuCounter.NextValue(); } catch { }
        }

        /// <summary>Снять одно значение и положить в историю. Возвращает (процессор %, память %).</summary>
        public void Sample()
        {
            double cpu = ReadCpu(), ram = ReadRam();
            lock (_lock)
            {
                _cpu.Add(cpu); _ram.Add(ram);
                if (_cpu.Count > Capacity) { _cpu.RemoveAt(0); _ram.RemoveAt(0); }
                LastCpu = cpu; LastRam = ram;
            }
            var h = Sampled; if (h != null) h();
        }

        /// <summary>Сработало после каждого замера (в потоке, который вызвал Sample).</summary>
        public event Action Sampled;

        double ReadCpu()
        {
            if (_cpuCounter != null)
            {
                try { return Clamp(_cpuCounter.NextValue()); } catch { _cpuCounter = null; _cpuCounterOk = false; }
            }
            long i, k, u;
            if (!Native.GetSystemTimes(out i, out k, out u)) return LastCpu;
            long di = i - _lastIdle, dk = k - _lastKernel, du = u - _lastUser;
            _lastIdle = i; _lastKernel = k; _lastUser = u;
            long total = dk + du;                       // ядро включает простой
            return total <= 0 ? LastCpu : Clamp(100.0 * (total - di) / total);
        }

        double ReadRam()
        {
            if (_ramCounter != null && TotalPhys > 0)
            {
                try
                {
                    double availMb = _ramCounter.NextValue();
                    double totalMb = TotalPhys / 1048576.0;
                    return Clamp(100.0 * (1 - availMb / totalMb));
                }
                catch { _ramCounter = null; _ramCounterOk = false; }
            }
            var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            if (Native.GlobalMemoryStatusEx(ref m)) { TotalPhys = m.ullTotalPhys; return Clamp(m.dwMemoryLoad); }
            return LastRam;
        }

        static double Clamp(double v) { return double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(100, v)); }

        /// <summary>Последние n точек (меньше, если истории ещё нет).</summary>
        public void Snapshot(int n, out double[] cpu, out double[] ram)
        {
            lock (_lock)
            {
                int take = Math.Min(n, _cpu.Count);
                cpu = _cpu.GetRange(_cpu.Count - take, take).ToArray();
                ram = _ram.GetRange(_ram.Count - take, take).ToArray();
            }
        }

        public int Count { get { lock (_lock) return _cpu.Count; } }
    }
}
