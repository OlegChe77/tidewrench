using System;
using System.Collections.Generic;
using System.ComponentModel;
using Icon = System.Drawing.Icon;
using Brush = System.Windows.Media.Brush;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public sealed class StartupRow : INotifyPropertyChanged
    {
        public StartupItem Item;
        public event PropertyChangedEventHandler PropertyChanged;
        Action _changed;
        public StartupRow(StartupItem it, Action changed) { Item = it; _changed = changed; }

        public string Title { get { return Item.Title; } }
        public double SlowSeconds { get; set; }     // на сколько замедляет загрузку (по журналу Windows)
        public string Subtitle
        {
            get
            {
                return (string.IsNullOrEmpty(Item.Publisher) ? "" : Item.Publisher + " • ") + Item.SourceText
                    + (SlowSeconds > 0 ? " • " + Loc.L("start.slows", Fmt.Num(SlowSeconds, "0.#")) : "")
                    + (Item.StaleOff ? " • " + Loc.L("start.stale") : "");
            }
        }
        public string Tip
        {
            get
            {
                string why = Item.Advice == Core.Advice.CanDisable ? Loc.L("start.why.off")
                    : Item.Advice == Core.Advice.Protection ? Loc.L("start.why.prot")
                    : Loc.L("start.why.sys");
                return Item.Title + (string.IsNullOrEmpty(Item.Publisher) ? "" : "\n" + Loc.L("start.publisher", Item.Publisher)) +
                    "\n" + Loc.L("start.runs", string.IsNullOrEmpty(Item.Command) ? Item.ExePath : Item.Command) +
                    "\n" + Loc.L("start.source", Item.SourceText) +
                    (SlowSeconds > 0 ? "\n" + Loc.L("start.slowlog", Fmt.Num(SlowSeconds, "0.#")) : "") +
                    "\n\n" + why;
            }
        }
        public string Advice { get { return Item.AdviceText; } }
        public Brush AdviceBack { get { return App.Brush(Item.Advice == Core.Advice.CanDisable ? "AccentSoftBrush" : Item.Advice == Core.Advice.Protection ? "OkSoftBrush" : "WarnSoftBrush"); } }
        public Brush AdviceFore { get { return App.Brush(Item.Advice == Core.Advice.CanDisable ? "AccentBrush" : Item.Advice == Core.Advice.Protection ? "OkBrush" : "WarnBrush"); } }
        public ImageSource IconImage { get; set; }

        public bool Enabled
        {
            get { return Item.Enabled; }
            set
            {
                if (Item.Enabled == value) return;
                if (!StartupManager.SetEnabled(Item, value))
                {
                    var h0 = PropertyChanged; if (h0 != null) h0(this, new PropertyChangedEventArgs("Enabled"));
                    if (StartupManager.NeedsAdmin(Item)) StartupPage.OfferElevate();
                    else Dialogs.Info(Loc.L("start.fail.t"), Loc.L("start.fail.d"));
                    return;
                }
                Refresh();
                if (_changed != null) _changed();
            }
        }

        public void Refresh()
        {
            var h = PropertyChanged; if (h == null) return;
            h(this, new PropertyChangedEventArgs("Enabled"));
            h(this, new PropertyChangedEventArgs("Subtitle"));
        }
    }

    public partial class StartupPage : UserControl, IPage
    {
        List<StartupRow> _rows = new List<StartupRow>();
        bool _loaded;

        public StartupPage() { InitializeComponent(); }

        public void OnShown() { Load(); }

        async void Load()
        {
            var items = AppState.Startup;
            if (!_loaded || items == null || items.Count == 0) items = await Task.Run(() => StartupManager.Load());
            AppState.Startup = items;
            _loaded = true;
            var boot = AppState.Report != null ? AppState.Report.Boot : null;
            if (boot == null || (!boot.HasData && !boot.NoAccess)) boot = await Task.Run(() => BootInfo.Read());
            _rows = items.Select(i => new StartupRow(i, UpdateSummary) { IconImage = GetIcon(i.ExePath), SlowSeconds = boot.SlowFor(i.ExePath) }).ToList();
            List.ItemsSource = _rows;
            EmptyPanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowBoot(boot);
            UpdateSummary();
        }

        void ShowBoot(BootInfo b)
        {
            BootCard.Visibility = Visibility.Visible; BootElevate.Visibility = Visibility.Collapsed;
            if (b.HasData)
            {
                BootBig.Text = Loc.L("t.sec", Fmt.Num(b.LastSeconds, "0")); BootVerdict.Text = b.Verdict;
                BootBig.Foreground = App.Brush(b.Level == Level.Ok ? "OkBrush" : b.Level == Level.Warn ? "WarnBrush" : "BadBrush");
                string hist = b.Boots.Count > 1 ? Loc.L("start.hist", string.Join(", ", b.Boots.Skip(1).Take(4).Select(x => Loc.L("t.sec", Fmt.Num(x.Seconds, "0"))))) + " " : "";
                string slow = b.Slow.Count > 0
                    ? Loc.L("start.slowest", string.Join(", ", b.Slow.Take(3).Select(s => (string.IsNullOrEmpty(s.Friendly) ? s.Exe : s.Friendly) + " (+" + Loc.L("t.sec", Fmt.Num(s.Seconds, "0.#")) + ")")))
                    : Loc.L("start.noslow");
                BootText.Text = hist + slow;
            }
            else if (b.NoAccess)
            {
                BootBig.Text = "—"; BootVerdict.Text = Loc.L("start.nodata"); BootBig.ClearValue(TextBlock.ForegroundProperty);
                BootText.Text = Loc.L("start.noaccess");
                BootElevate.Visibility = Visibility.Visible;
            }
            else
            {
                BootBig.Text = "—"; BootVerdict.Text = Loc.L("start.nodata"); BootBig.ClearValue(TextBlock.ForegroundProperty);
                BootText.Text = Loc.L("start.nolog");
            }
        }

        void OnElevate(object sender, RoutedEventArgs e) { Elevate.Restart(); }

        public static void OfferElevate()
        {
            if (Dialogs.Confirm(Loc.L("start.adm.t"), Loc.L("start.adm.d"), Loc.L("drv.adm.ok"), false)) Elevate.Restart();
        }

        static ImageSource GetIcon(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
                using (var ic = Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze(); return src;
                }
            }
            catch { return null; }
        }

        void UpdateSummary()
        {
            int on = _rows.Count(r => r.Item.Enabled);
            int toOff = _rows.Count(r => r.Item.Enabled && r.Item.Advice == Advice.CanDisable);
            SumText.Text = Loc.L("start.sum", on, _rows.Count);
            SumHint.Text = toOff > 0 ? Loc.L("start.sumhint", toOff) : Loc.L("start.sumnone");
            DisableBtn.IsEnabled = toOff > 0;
        }

        void OnDisableAll(object sender, RoutedEventArgs e)
        {
            var targets = _rows.Where(r => r.Item.Enabled && r.Item.Advice == Advice.CanDisable).ToList();
            if (targets.Count == 0) return;
            string names = string.Join("\n", targets.Take(8).Select(r => "• " + r.Title)) + (targets.Count > 8 ? "\n" + Loc.L("c.andmore", targets.Count - 8) : "");
            if (!Dialogs.Confirm(Loc.L("start.conf.t"), Loc.L("start.conf.d", names), Loc.L("start.conf.ok"), false)) return;
            foreach (var r in targets.Where(r => !StartupManager.NeedsAdmin(r.Item))) { r.Enabled = false; r.Refresh(); }
            UpdateSummary();
            if (targets.Any(r => StartupManager.NeedsAdmin(r.Item))) OfferElevate();    // один вопрос на все общие записи
        }
    }
}
