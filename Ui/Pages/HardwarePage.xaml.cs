using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tidewrench.Core;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Ui.Pages
{
    public sealed class SensorRow
    {
        public string Label { get; set; }
        public string Value { get; set; }
    }

    /// <summary>«Железо»: живые приборы (загрузка, частота, температуры), описание комплектующих и проверка всех устройств.</summary>
    public partial class HardwarePage : UserControl, IPage, IDetachable
    {
        const int TestSeconds = 15;

        readonly HardwareMonitor _mon = new HardwareMonitor();
        readonly GaugeCard _cpu, _cpuT, _freq, _ram, _gpu, _gpuT, _board, _disk;
        HwReport _report;
        HwSnapshot _last;
        int _ticks;
        bool _started, _busy;
        List<Check> _extra = new List<Check>();      // результат теста процессора — добавляется к списку проверок

        // тест процессора
        CancellationTokenSource _testCts;
        DispatcherTimer _testTimer;
        DateTime _testStart;
        readonly List<HwSnapshot> _testSamples = new List<HwSnapshot>();

        public HardwarePage()
        {
            InitializeComponent();
            _cpu = Add("hw.g.cpu", 0, 100, double.NaN, double.NaN, "0", "%");
            _cpuT = Add("hw.g.cput", 0, 110, 85, 95, "0", "°C");
            _freq = Add("hw.g.freq", 0, 6, double.NaN, double.NaN, "0.0", L("u.ghz"));
            _ram = Add("hw.g.ram", 0, 100, 80, 92, "0", "%");
            _gpu = Add("hw.g.gpu", 0, 100, double.NaN, double.NaN, "0", "%");
            _gpuT = Add("hw.g.gput", 0, 110, 83, 92, "0", "°C");
            _board = Add("hw.g.board", 0, 100, 60, 75, "0", "°C");
            _disk = Add("hw.g.disk", 0, 100, 85, 98, "0", "%");
            Loaded += (s, e) => { _mon.Updated += OnSnap; _mon.Start(); };
            Unloaded += (s, e) => { _mon.Updated -= OnSnap; _mon.Stop(); if (_testCts != null) FinishCpuTest(true); };
        }

        GaugeCard Add(string key, double min, double max, double warn, double bad, string fmt, string unit)
        {
            var c = new GaugeCard(key, min, max, warn, bad, fmt, unit);
            Gauges.Children.Add(c);
            return c;
        }

        public void OnShown()
        {
            if (_started) return;
            _started = true;
            Refresh();
            if (App.Args.Contains("--cputest")) OnCpuTest(null, null);          // для проверки снимком экрана
        }

        public void Detach() { _mon.Updated -= OnSnap; _mon.Stop(); if (_testCts != null) FinishCpuTest(true); }

        // ---------- Живые данные ----------
        void OnSnap(HwSnapshot s) { Dispatcher.BeginInvoke(new Action(() => Apply(s))); }

        static string Ghz(double mhz) { return Fmt.Num(mhz / 1000.0, "0.0#") + " " + L("u.ghz"); }
        static string Rate(double bytes) { return Fmt.Size((long)bytes) + L("u.persec"); }

        void Apply(HwSnapshot s)
        {
            _last = s; _ticks++;
            HardwareInfo.HardwareMonitorLast = s;
            if (_testCts != null) _testSamples.Add(s);

            _cpu.Set(s.CpuLoad, s.Threads.Length > 0 ? Fmt.Plural(s.Threads.Length, "p.thread") : "");
            _cpuT.Set(s.CpuTemp, s.CpuTemp.HasValue ? SrcText(s.CpuTempSrc) : L("hw.sub.cput.none"));
            if (s.CpuBaseMhz > 0)
            {
                double max = Math.Max(4, Math.Ceiling(s.CpuBaseMhz * 2.5 / 1000.0));
                if (Math.Abs(_freq.G.Maximum - max) > 0.01) _freq.G.Maximum = max;
                _freq.Set(s.CpuMhz / 1000.0, L("hw.sub.base", Ghz(s.CpuBaseMhz)));
            }
            else _freq.Set(null, "");
            _ram.Set(s.RamTotal > 0 ? (double?)s.RamLoad : null, s.RamTotal > 0 ? L("hw.sub.ram", Fmt.Size(s.RamUsed), Fmt.Size(s.RamTotal)) : "");
            _gpu.Set(s.GpuLoad, !string.IsNullOrEmpty(s.GpuName) ? s.GpuName : L("hw.sub.gpu.none"));
            var gp = new List<string>();
            if (s.GpuClockMhz.HasValue) gp.Add(Fmt.Num(s.GpuClockMhz.Value, "0") + " " + L("u.mhz"));
            if (s.GpuPowerW.HasValue) gp.Add(Fmt.Num(s.GpuPowerW.Value, "0") + " " + L("u.w"));
            if (s.GpuFan.HasValue) gp.Add(L("hw.sub.fan", Fmt.Num(s.GpuFan.Value, "0")));
            _gpuT.Set(s.GpuTemp, s.GpuTemp.HasValue ? (gp.Count > 0 ? string.Join("  •  ", gp) : SrcText(s.GpuTempSrc)) : L("hw.sub.gput.none"));
            _board.Set(s.BoardTemp, s.BoardTemp.HasValue ? SrcText(s.BoardTempSrc) : L("hw.sub.board.none"));
            _disk.Set(s.DiskBusy, L("hw.sub.disk", Rate(s.DiskBytes)));

            if (s.Threads.Length > 0)
            {
                Bars.Set(s.Threads);
                ThreadsInfo.Text = L("hw.threads.avg", Fmt.Num(s.CpuLoad, "0"));
            }
            ShowHint(s);
            FillSensors(s);
        }

        static string SrcText(string src) { return src == "lib" ? L("hw.src.lib") : src == "LHM" ? L("hw.src.lhm") : src == "ACPI" ? L("hw.src.acpi") : src == "nvidia-smi" ? L("hw.src.nv") : ""; }

        void FillSensors(HwSnapshot s)
        {
            var rows = new List<SensorRow>();
            if (s.GpuMemTotalMb.HasValue && s.GpuMemUsedMb.HasValue)
                rows.Add(new SensorRow { Label = L("hw.s.vram"), Value = Fmt.Size((long)(s.GpuMemUsedMb.Value * 1048576)) + " / " + Fmt.Size((long)(s.GpuMemTotalMb.Value * 1048576)) });
            if (s.GpuClockMhz.HasValue) rows.Add(new SensorRow { Label = L("hw.s.gclk"), Value = Fmt.Num(s.GpuClockMhz.Value, "0") + " " + L("u.mhz") });
            if (s.GpuPowerW.HasValue) rows.Add(new SensorRow { Label = L("hw.s.gpow"), Value = Fmt.Num(s.GpuPowerW.Value, "0.#") + " " + L("u.w") });
            if (s.GpuFan.HasValue) rows.Add(new SensorRow { Label = L("hw.s.gfan"), Value = Fmt.Num(s.GpuFan.Value, "0") + " %" });
            rows.Add(new SensorRow { Label = L("hw.s.disk"), Value = Rate(s.DiskBytes) });
            rows.Add(new SensorRow { Label = L("hw.s.net"), Value = Rate(s.NetBytes) });
            foreach (var x in s.Extra.OrderBy(e => e.Group).ThenBy(e => e.Name).Take(40))
                rows.Add(new SensorRow { Label = L("hw.grp." + x.Group) + " · " + x.Name, Value = x.Text });
            SensorList.ItemsSource = rows;
        }

        // ---------- Подсказка про датчики температуры ----------
        string _hintMode = "";
        bool _installing;

        /// <summary>Что мешает читать температуру: нужны права администратора, нужен драйвер PawnIO, библиотека не запустилась или датчика нет.</summary>
        void ShowHint(HwSnapshot s)
        {
            string mode = "";
            if (_ticks >= 2)
            {
                if (s.Lhm == "admin") { if (!s.CpuTemp.HasValue || !s.BoardTemp.HasValue || s.BoardTempSrc == "ACPI") mode = "admin"; }
                else if (s.Lhm == "driver") mode = "driver";
                else if (!s.CpuTemp.HasValue) mode = s.Lhm == "ok" ? "nodata" : "lhm";
            }
            if (_installing) { if (mode != "driver") _installing = false; else return; }
            if (mode != _hintMode)
            {
                _hintMode = mode;
                if (mode == "admin") { HintT.Text = L("hw.hint.admin.t"); HintD.Text = L("hw.hint.admin.d"); HintBtn.Content = L("hw.hint.admin.btn"); }
                else if (mode == "driver") { HintT.Text = L("hw.hint.drv.t"); HintD.Text = L("hw.hint.drv.d"); HintBtn.Content = L("hw.hint.drv.btn"); }
                else if (mode == "nodata") { HintT.Text = L("hw.hint.nodata.t"); HintD.Text = L("hw.hint.nodata.d"); }
                else { HintT.Text = L("hw.hint.t"); HintD.Text = L("hw.hint.d"); HintBtn.Content = L("hw.hint.btn"); }
            }
            HintBtn.Visibility = mode == "nodata" ? Visibility.Collapsed : Visibility.Visible;
            HintBar.Visibility = mode == "" ? Visibility.Collapsed : Visibility.Visible;
        }

        async void OnHintClick(object sender, RoutedEventArgs e)
        {
            if (_hintMode == "admin") { Elevate.Restart(); return; }
            if (_hintMode == "lhm") { Updater.Open("https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases"); return; }
            if (_hintMode != "driver" || _installing) return;
            if (!Dialogs.Confirm(L("drv.confirm.t"), L("drv.confirm.d"), L("drv.confirm.ok"), false)) return;
            _installing = true; HintD.Text = L("drv.setup.run");
            string err = await DriverSetup.InstallAsync();
            _installing = false; _hintMode = "";
            if (err != null) Dialogs.Info(L("drv.setup.t"), err);
        }

        // ---------- Опись и проверка ----------
        void OnRunAll(object sender, RoutedEventArgs e) { Refresh(); }

        async void Refresh()
        {
            if (_busy) return;
            _busy = true;
            TestBusy.Visibility = Visibility.Visible; InvBusy.Visibility = _report == null ? Visibility.Visible : Visibility.Collapsed;
            try
            {
                var rep = await Task.Run(() => HardwareInfo.Read());
                _report = rep;
                Cards.ItemsSource = rep.Cards;
                InvBusy.Visibility = Visibility.Collapsed;
                ShowChecks();
            }
            catch { TestBusy.Visibility = Visibility.Collapsed; }
            finally { _busy = false; }
        }

        void ShowChecks()
        {
            TestBusy.Visibility = Visibility.Collapsed;
            if (_report == null) return;
            var all = _report.Checks.Concat(HardwareInfo.TempChecks(_last)).Concat(_extra).OrderByDescending(c => c.Level).ToList();
            Results.ItemsSource = all;
            int bad = all.Count(c => c.Level != Level.Ok);
            var worst = all.Count == 0 ? Level.Ok : all.Max(c => c.Level);
            string k = worst == Level.Ok ? "Ok" : worst == Level.Warn ? "Warn" : "Bad";
            TestSummary.SetResourceReference(TextBlock.ForegroundProperty, k + "Brush");
            TestSummary.Text = bad == 0 ? L("hw.sum.ok") : L("hw.sum.bad", Fmt.Plural(bad, "p.remark"));
        }

        void OnResultAction(object sender, RoutedEventArgs e)
        {
            var page = ((FrameworkElement)sender).Tag as string;
            if (page != null && MainWindow.Instance != null) MainWindow.Instance.GoTo(page);
        }

        // ---------- Тест процессора ----------
        void OnCpuTest(object sender, RoutedEventArgs e)
        {
            if (_testCts != null) { FinishCpuTest(true); return; }
            _testCts = new CancellationTokenSource();
            var ct = _testCts.Token;
            _testSamples.Clear();
            CpuRun.Visibility = Visibility.Visible; CpuRunBar.Value = 0; CpuRunText.Text = L("hw.cpu.run", TestSeconds);
            int n = Math.Max(1, Environment.ProcessorCount);
            for (int i = 0; i < n; i++)
            {
                var th = new Thread(() =>
                {
                    double x = 1.0001;
                    while (!ct.IsCancellationRequested)
                    {
                        for (int k = 1; k < 20000; k++) x = Math.Sqrt(x * 1.0000001 + k);
                        if (x < 0) Thread.Sleep(1);
                    }
                }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                th.Start();
            }
            _testStart = DateTime.Now;
            _testTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _testTimer.Tick += (s, a) =>
            {
                double el = (DateTime.Now - _testStart).TotalSeconds;
                CpuRunBar.Value = Math.Min(100, el * 100.0 / TestSeconds);
                CpuRunText.Text = L("hw.cpu.run", Math.Max(0, (int)Math.Ceiling(TestSeconds - el)));
                if (el >= TestSeconds) FinishCpuTest(false);
            };
            _testTimer.Start();
        }

        void FinishCpuTest(bool cancelled)
        {
            if (_testCts == null) return;
            _testCts.Cancel(); _testCts = null;
            if (_testTimer != null) { _testTimer.Stop(); _testTimer = null; }
            CpuRun.Visibility = Visibility.Collapsed;
            var tail = _testSamples.Skip(2).ToList();
            _extra = new List<Check>();
            if (!cancelled && tail.Count >= 4)
            {
                double load = tail.Average(x => x.CpuLoad);
                double fmax = tail.Max(x => x.CpuMhz), fend = tail.Skip(Math.Max(0, tail.Count - 4)).Average(x => x.CpuMhz);
                var temps = tail.Where(x => x.CpuTemp.HasValue).Select(x => x.CpuTemp.Value).ToList();
                double? peak = temps.Count > 0 ? (double?)temps.Max() : null;
                bool throttled = fmax > 0 && fend < fmax * 0.8;
                var lvl = peak.HasValue && peak.Value >= 95 ? Level.Bad : (peak.HasValue && peak.Value >= 85) || throttled ? Level.Warn : Level.Ok;
                string detail = L("hw.cpu.r.load", Fmt.Num(load, "0")) + " " + (fmax > 0 ? L("hw.cpu.r.freq", Ghz(fend), Ghz(fmax)) + " " : "") +
                                (peak.HasValue ? L("hw.cpu.r.temp", Fmt.Num(peak.Value, "0")) : L("hw.cpu.r.notemp")) + " " +
                                (lvl == Level.Ok ? L("hw.cpu.r.ok") : throttled ? L("hw.cpu.r.throttle") : L("hw.cpu.r.hot"));
                _extra.Add(new Check { Id = "cputest", Title = L("hw.c.cputest"), Value = lvl == Level.Ok ? L("hw.v.ok") : lvl == Level.Warn ? L("hw.v.warn") : L("hw.v.bad"), Detail = detail, Level = lvl });
            }
            ShowChecks();
        }
    }
}
