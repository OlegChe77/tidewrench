using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    public sealed class BoolToVisibility : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { return (v is bool && (bool)v) ? Visibility.Visible : Visibility.Collapsed; }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
}

namespace Tidewrench.Ui.Pages
{
    public partial class OverviewPage : UserControl, IPage, IDetachable
    {
        bool _started, _busy;
        HealthReport _report;
        readonly Action _onTheme;

        public OverviewPage()
        {
            InitializeComponent();
            _onTheme = () => { if (_report != null) ApplyLevelColors(_report.Level); };
            App.ThemeChanged += _onTheme;
            Loaded += (s, e) => { LiveMonitor.Instance.Sampled += OnSampled; RefreshChart(); };
            Unloaded += (s, e) => LiveMonitor.Instance.Sampled -= OnSampled;
        }

        public void Detach() { App.ThemeChanged -= _onTheme; LiveMonitor.Instance.Sampled -= OnSampled; }

        public void OnShown()
        {
            if (!_started)
            {
                _started = true;
                string r = App.ArgValue("--range");           // для снимков экрана: 1 / 5 / 10 минут
                if (r == "1") { Rng1.IsChecked = true; SetRange(60); }
                else if (r == "5") { Rng5.IsChecked = true; SetRange(300); }
                RunCheck(); LoadReminder();
            }
        }

        // ---------- Живой график ----------
        void OnSampled() { RefreshChart(); }

        void RefreshChart()
        {
            Chart.Refresh();
            var m = LiveMonitor.Instance;
            if (m.Count == 0) return;
            CpuNow.Text = Math.Round(m.LastCpu).ToString();
            RamNow.Text = Math.Round(m.LastRam).ToString();
            RamSub.Text = m.TotalPhys > 0
                ? Loc.L("ov.ramsub", Fmt.Num(m.LastUsedBytes / 1073741824.0, "0.0"), Fmt.Size((long)m.TotalPhys))
                : "%";
        }

        void OnRange(object sender, RoutedEventArgs e) { SetRange(int.Parse((string)((FrameworkElement)sender).Tag)); }

        void SetRange(int seconds)
        {
            Chart.Seconds = seconds;
            Ax0.Text = Loc.L("age.ago", seconds >= 60 ? Loc.L("t.min", seconds / 60) : Loc.L("t.sec", seconds));
            Ax1.Text = seconds == 60 ? Loc.L("t.sec", 30) : seconds == 300 ? Loc.L("t.min", Fmt.Num(2.5, "0.#")) : Loc.L("t.min", 5);
        }

        // ---------- Напоминание о чистке (задача планировщика Windows) ----------
        bool _remindLoading;

        int RemindDays { get { return Rem30.IsChecked == true ? 30 : Rem14.IsChecked == true ? 14 : 7; } }

        async void LoadReminder()
        {
            _remindLoading = true;
            int d = App.Settings.ReminderDays > 0 ? App.Settings.ReminderDays : 7;
            (d == 30 ? Rem30 : d == 14 ? Rem14 : Rem7).IsChecked = true;
            bool on = await Task.Run(() => Reminder.IsOn());
            RemindSwitch.IsChecked = on;
            _remindLoading = false;
            UpdateRemindText(on);
        }

        void UpdateRemindText(bool on)
        {
            RemindText.Text = on
                ? Loc.L("ov.rem.on", RemindDays)
                : Loc.L("ov.rem.off");
        }

        async void ApplyReminder()
        {
            if (_remindLoading) return;
            bool want = RemindSwitch.IsChecked == true;
            int days = RemindDays;
            RemindSwitch.IsEnabled = false;
            bool ok = await Task.Run(() => want ? Reminder.Enable(days) : Reminder.Disable());
            RemindSwitch.IsEnabled = true;
            if (!ok)
            {
                RemindSwitch.IsChecked = !want;
                Dialogs.Info(Loc.L("ov.rem.fail.t"), Loc.L(want ? "ov.rem.fail.on" : "ov.rem.fail.off"));
                return;
            }
            App.Settings.ReminderDays = want ? days : 0; App.Settings.Save();
            UpdateRemindText(want);
        }

        void OnRemindSwitch(object sender, RoutedEventArgs e) { ApplyReminder(); }

        void OnRemindDays(object sender, RoutedEventArgs e)
        {
            if (RemindSwitch.IsChecked == true) ApplyReminder(); else UpdateRemindText(false);
        }

        // ---------- Отчёт ----------
        void OnReport(object sender, RoutedEventArgs e)
        {
            if (_report == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc.L("ov.report.save"), Filter = Loc.L("ov.report.filter"), DefaultExt = ".html",
                FileName = Loc.L("ov.report.file", DateTime.Now.ToString("yyyy-MM-dd"))
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                System.IO.File.WriteAllText(dlg.FileName, Report.Build(_report, AppState.Startup, Updater.Current.ToString(3)), new System.Text.UTF8Encoding(true));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
            catch (Exception ex) { Dialogs.Info(Loc.L("ov.report.fail"), ex.Message); }
        }

        void OnRescan(object s, RoutedEventArgs e) { RunCheck(); }

        void OnAction(object sender, RoutedEventArgs e)
        {
            var c = ((FrameworkElement)sender).DataContext as Check;
            if (c != null && c.ActionPage != null) MainWindow.Instance.GoTo(c.ActionPage);
        }

        void OnGoDisk(object s, RoutedEventArgs e) { MainWindow.Instance.GoTo("disk"); }
        void OnGoClean(object s, RoutedEventArgs e) { MainWindow.Instance.GoTo("clean"); }
        void OnGoStartup(object s, RoutedEventArgs e) { MainWindow.Instance.GoTo("startup"); }

        static string LevelKey(Level lv) { return lv == Level.Ok ? "OkBrush" : lv == Level.Warn ? "WarnBrush" : "BadBrush"; }

        void ApplyLevelColors(Level lv)
        {
            ScoreRing.Stroke = App.Brush(LevelKey(lv));
        }

        async void RunCheck()
        {
            if (_busy) return;
            _busy = true;
            QuickBtn.IsEnabled = false; RescanBtn.IsEnabled = false;
            Headline.Text = Loc.L("ov.checking"); SubLine.Text = Loc.L("ov.checking.d");
            ScoreText.Text = "…"; ScoreCaption.Text = Loc.L("ov.checking.cap");
            ScoreRing.Stroke = App.Brush("AccentBrush");
            ScoreRing.BeginAnimation(Ring.ValueProperty, new DoubleAnimation(0, 30, TimeSpan.FromMilliseconds(900)) { EasingFunction = new QuadraticEase() });
            try
            {
                var cats = AppState.Categories;
                foreach (var c in cats) { c.Scanned = false; c.Busy = true; }
                var scans = cats.Select(c => Cleaner.ScanAsync(c, CancellationToken.None)).ToList();
                var startupTask = Task.Run(() => StartupManager.Load());
                await Task.WhenAll(scans);
                AppState.Startup = await startupTask;
                long junk = cats.Where(c => !c.IsRecycleBin && !c.Locked).Sum(c => c.Size);
                int enabled = AppState.Startup.Count(i => i.Enabled);
                _report = await Health.RunAsync(junk, enabled);
                AppState.Report = _report;
                Show(_report);
            }
            catch (Exception ex)
            {
                Headline.Text = Loc.L("ov.checkfail"); SubLine.Text = ex.Message;
            }
            finally { _busy = false; QuickBtn.IsEnabled = true; RescanBtn.IsEnabled = true; ReportBtn.IsEnabled = _report != null; }
        }

        /// <summary>Строка «Остальных проверок»: коротко, подробности — в подсказке.</summary>
        public sealed class OtherChip { public string Icon { get; set; } public string Text { get; set; } public Level Level { get; set; } public string Tip { get; set; } }

        static string[] SplitUnit(string text)
        {
            int i = text.LastIndexOf(' ');
            return i < 0 ? new[] { text, "" } : new[] { text.Substring(0, i), text.Substring(i + 1) };
        }

        void Show(HealthReport r)
        {
            ApplyLevelColors(r.Level);
            Headline.Text = r.Headline; SubLine.Text = r.SubLine;
            ScoreCaption.Text = Loc.L("ov.outof");
            MainWindow.Instance.SetStatus(Loc.L(r.Level == Level.Ok ? "ov.status.ok" : r.Level == Level.Warn ? "ov.status.warn" : "ov.status.bad"), r.Level);
            var anim = new DoubleAnimation(0, r.Score, TimeSpan.FromMilliseconds(1100)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            ScoreRing.BeginAnimation(Ring.ValueProperty, anim);
            var counter = new DispatcherCounter(ScoreText, r.Score, 1100); counter.Start();

            // «Что поправить»: сначала самое серьёзное
            var fix = r.Checks.Where(c => c.Level != Level.Ok).OrderByDescending(c => c.Level).ToList();
            FixList.ItemsSource = fix;
            FixEmpty.Text = Loc.L("ov.fixempty");
            FixEmpty.Visibility = fix.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // плитки
            var space = r.Checks.FirstOrDefault(c => c.Id == "space");
            if (space != null)
            {
                SpaceBig.Text = Math.Round(space.Fraction * 100).ToString();
                SpaceCap.Text = space.Value;
                SpaceBar.Value = space.Fraction * 100;
                SpaceBar.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, LevelKey(space.Level));
            }
            var junk = SplitUnit(Fmt.Size(r.JunkBytes));
            JunkBig.Text = junk[0]; JunkUnit.Text = junk[1];
            var st = SplitUnit(Fmt.Plural(r.StartupEnabled, "p.program"));
            StartBig.Text = st[0]; StartUnit.Text = st[1];

            var other = new List<OtherChip>();
            foreach (var c in r.Checks)
            {
                if (c.Id == "smart") other.Add(new OtherChip { Icon = c.Icon, Level = c.Level, Tip = c.Value + "\n" + c.Detail, Text = Loc.L("ov.chip.disks", Loc.L(c.Level == Level.Ok ? "ov.state.ok" : c.Level == Level.Warn ? "ov.state.warn" : "ov.state.bad")) });
                else if (c.Id == "boot") other.Add(new OtherChip { Icon = c.Icon, Level = c.Level, Tip = c.Value + "\n" + c.Detail, Text = Loc.L("ov.chip.boot", Fmt.Num(r.Boot.LastSeconds, "0")) });
                else if (c.Id == "uptime") other.Add(new OtherChip { Icon = c.Icon, Level = c.Level, Tip = c.Value + "\n" + c.Detail, Text = Loc.L("ov.chip.up", Fmt.Uptime(TimeSpan.FromMilliseconds(Native.GetTickCount64()))) });
            }
            OtherList.ItemsSource = other;
            var worst = r.Checks.Where(c => (c.Id == "smart" || c.Id == "boot" || c.Id == "uptime") && c.Level != Level.Ok).OrderByDescending(c => c.Level).FirstOrDefault();
            OtherCap.Text = worst != null ? worst.Detail
                : !r.Boot.HasData && r.Boot.NoAccess ? Loc.L("ov.other.admin")
                : Loc.L("ov.other.ok");
        }

        async void OnQuickClean(object sender, RoutedEventArgs e)
        {
            var cats = AppState.Categories.Where(c => c.DefaultOn && !c.Locked && !c.IsRecycleBin).ToList();
            QuickBtn.IsEnabled = false; RescanBtn.IsEnabled = false;
            Headline.Text = Loc.L("ov.cleaning"); SubLine.Text = Loc.L("ov.cleaning.d");
            var res = await Cleaner.CleanAsync(cats, null, CancellationToken.None);
            ResultText.Text = res.Freed > 0
                ? Loc.L("ov.freed", Fmt.Size(res.Freed), Fmt.Plural(res.Deleted, "p.file"))
                : Loc.L("ov.clean0");
            ResultBar.Visibility = Visibility.Visible;
            _busy = false;
            RunCheck();
        }
    }

    /// <summary>Плавный счётчик числа в TextBlock.</summary>
    sealed class DispatcherCounter
    {
        readonly TextBlock _t; readonly int _to; readonly int _ms; readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
        System.Windows.Threading.DispatcherTimer _timer;
        public DispatcherCounter(TextBlock t, int to, int ms) { _t = t; _to = to; _ms = ms; }
        public void Start()
        {
            _sw.Start();
            _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (s, e) =>
            {
                double p = Math.Min(1, _sw.ElapsedMilliseconds / (double)_ms);
                double eased = 1 - Math.Pow(1 - p, 3);
                _t.Text = ((int)Math.Round(_to * eased)).ToString();
                if (p >= 1) _timer.Stop();
            };
            _timer.Start();
        }
    }
}
