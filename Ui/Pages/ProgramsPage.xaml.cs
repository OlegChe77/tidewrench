using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tidewrench.Core;
using Icon = System.Drawing.Icon;
using Brush = System.Windows.Media.Brush;
using Trace = Tidewrench.Core.Trace;

namespace Tidewrench.Ui.Pages
{
    public sealed class AppRow : INotifyPropertyChanged
    {
        public InstalledApp App;
        public DisabledApp Off;          // не null — отключена кнопкой «Отключить»
        ImageSource _icon;
        public bool CanDisable { get { return Disabler.CanDisable(App); } }
        public Visibility OffVisibility { get { return Off != null ? Visibility.Collapsed : App.IsStore || App.System != SysKind.None ? Visibility.Hidden : Visibility.Visible; } }
        public Visibility OnVisibility { get { return Off != null ? Visibility.Visible : Visibility.Collapsed; } }
        public string OffTip { get { return Loc.L(CanDisable ? "prg.off.tip" : "prg.off.nofolder"); } }
        public string Name { get { return App.Name; } }
        public string Publisher { get { return App.Publisher ?? ""; } }
        public string Version { get { return App.Version; } }
        public string Subtitle
        {
            get
            {
                var parts = new List<string>();
                if (Off != null) parts.Add(Loc.L("prg.isoff"));
                if (Publisher.Length > 0) parts.Add(Publisher);
                if (App.IsStore) parts.Add(Loc.L("prg.store"));
                if (App.System != SysKind.None) parts.Add(Loc.L("prg.sys." + App.System.ToString().ToLowerInvariant()));
                return string.Join(" • ", parts);
            }
        }
        public string SizeText { get { return App.SizeBytes > 0 ? Fmt.Size(App.SizeBytes) : "—"; } }
        public string DateText { get { return App.Installed.HasValue ? App.Installed.Value.ToString("d", Loc.Culture) : "—"; } }
        public bool CanRemove { get { return !App.NoRemove; } }
        public string Tip
        {
            get
            {
                return Name + (Publisher.Length > 0 ? "\n" + Loc.L("start.publisher", Publisher) : "")
                    + (App.InstallDir != null ? "\n" + Loc.L("prg.folder", App.InstallDir) : "")
                    + (App.NoRemove ? "\n" + Loc.L("prg.noremove") : "");
            }
        }
        public ImageSource IconImage { get { return _icon; } set { _icon = value; Raise("IconImage"); Raise("GlyphVisibility"); } }
        public Visibility GlyphVisibility { get { return _icon == null ? Visibility.Visible : Visibility.Collapsed; } }
        public void Raise(string p) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed class TraceRow : INotifyPropertyChanged
    {
        public Trace Item;
        public string Path { get { return Item.Path; } }
        public string Line { get { return Loc.L("tr.k." + Item.Kind.ToString().ToLowerInvariant()) + " • " + Item.Reason + (Item.Locked ? " • " + Loc.L("prg.tr.locked") : ""); } }
        public string SizeText { get { return Item.Size > 0 ? Fmt.Size(Item.Size) : ""; } }
        public string Tip { get { return Path + "\n" + Line; } }
        public bool CanCheck { get { return !Item.Locked; } }
        bool IsFile { get { return Item.Kind == TraceKind.Folder || Item.Kind == TraceKind.Shortcut || Item.Kind == TraceKind.Autorun && Item.Reg == null; } }
        public Visibility RevealVisibility { get { return IsFile || Item.Reg != null ? Visibility.Visible : Visibility.Hidden; } }
        public string RevealTip { get { return Loc.L(IsFile ? "c.reveal" : "reg.regedit"); } }
        public bool Checked
        {
            get { return Item.Checked; }
            set { if (Item.Locked) return; Item.Checked = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class ProgramsPage : UserControl, IPage
    {
        List<AppRow> _all = new List<AppRow>();
        List<TraceRow> _traces = new List<TraceRow>();
        InstalledApp _removed;
        bool _offMode;           // список с галочками — для «Отключить», а не для следов
        readonly ProgramEnv _env = ProgramEnv.Real();
        CancellationTokenSource _wait, _sizes = new CancellationTokenSource();
        string _sort = "name";
        bool _desc, _busy, _loaded, _tracesOpen;

        public ProgramsPage()
        {
            InitializeComponent();
            UpdateHeads();
        }

        public void OnShown()
        {
            if (_loaded) return;
            _loaded = true;
            if (Tidewrench.App.Args.Contains("--shot") && Tidewrench.App.Args.Contains("--demo-traces")) { Demo(); return; }
            if (Tidewrench.App.Args.Contains("--shot") && Tidewrench.App.Args.Contains("--demo-disable")) { DemoDisable(); return; }
            if (Tidewrench.App.Args.Contains("--shot") && Tidewrench.App.Args.Contains("--demo-off")) { DemoOff(); return; }
            var pending = TakePending();
            if (pending != null) { FindTraces(pending, false); return; }
            var off = TakePendingOff();
            if (off != null) FindActive(off); else Load();
        }

        // ---------- Список ----------

        async void Load()
        {
            _busy = true; _tracesOpen = false;
            Busy(Loc.L("prg.busy"), "", false);
            List<InstalledApp> apps;
            try { apps = await Task.Run(() => Programs.List(_env)); } catch { apps = new List<InstalledApp>(); }
            _all = Rows(apps, Disabler.Load(_env));
            _busy = false;
            ShowList();
            LoadExtras();
        }

        /// <summary>Строки списка с отметкой «отключена». Отключённая, пропавшая из списка программ, остаётся строкой — чтобы её можно было вернуть.</summary>
        static List<AppRow> Rows(List<InstalledApp> apps, List<DisabledApp> state)
        {
            var rows = apps.Select(a => new AppRow { App = a, Off = state.FirstOrDefault(x => x.Is(a)) }).ToList();
            foreach (var x in state.Where(s => !rows.Any(r => r.Off == s)))
            {
                var same = rows.FirstOrDefault(r => r.Off == null && Names.Key(r.Name) == Names.Key(x.Name));     // обновление сменило раздел
                if (same != null) same.Off = x;
                else rows.Add(new AppRow { App = new InstalledApp { Name = x.Name, Key = x.Key, Hive = x.Hive, NoRemove = true }, Off = x });
            }
            return rows;
        }

        void ShowList()
        {
            _tracesOpen = false;
            BusyPanel.Visibility = Visibility.Collapsed; TraceCard.Visibility = Visibility.Collapsed; AdminBar.Visibility = Visibility.Collapsed;
            Intro.Visibility = Visibility.Visible; Tools.Visibility = Visibility.Visible; ListCard.Visibility = Visibility.Visible;
            CleanBtn.Visibility = Visibility.Collapsed;
            SecondBtn.Content = Loc.L("c.recheck"); SecondBtn.Visibility = Visibility.Visible; SecondBtn.IsEnabled = true;
            Filter();
        }

        void Busy(string text, string hint, bool skip)
        {
            BusyText.Text = text; BusyHint.Text = hint;
            SkipBtn.Visibility = skip ? Visibility.Visible : Visibility.Collapsed; SkipBtn.IsEnabled = true;
            BusyPanel.Visibility = Visibility.Visible; ListCard.Visibility = Visibility.Collapsed; TraceCard.Visibility = Visibility.Collapsed;
            Tools.Visibility = Visibility.Collapsed; AdminBar.Visibility = Visibility.Collapsed;
            CleanBtn.Visibility = Visibility.Collapsed; SecondBtn.Visibility = Visibility.Collapsed;
            SumText.Text = ""; SumHint.Text = "";
        }

        /// <summary>Значки и недостающие размеры — фоном, после показа списка.</summary>
        async void LoadExtras()
        {
            _sizes.Cancel(); _sizes = new CancellationTokenSource();
            var ct = _sizes.Token; var rows = _all.ToList();
            foreach (var r in rows)
            {
                if (ct.IsCancellationRequested) return;
                var icon = await Task.Run(() => LoadIcon(r.App.IconPath));
                if (icon != null) r.IconImage = icon;
            }
            foreach (var r in rows.Where(x => x.App.SizeBytes == 0 && x.App.InstallDir != null))
            {
                if (ct.IsCancellationRequested) return;
                long size = await Task.Run(() => Programs.FolderSize(r.App.InstallDir, ct));
                if (ct.IsCancellationRequested) return;
                r.App.SizeBytes = size; r.Raise("SizeText");
            }
            if (_sort == "size" && !_tracesOpen && !_busy) Filter();
        }

        static ImageSource LoadIcon(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg")
                {
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 48; b.UriSource = new Uri(path); b.EndInit();
                    b.Freeze(); return b;
                }
                using (var ic = ext == ".ico" ? new Icon(path, 32, 32) : Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze(); return src;
                }
            }
            catch { return null; }
        }

        bool Matches(AppRow r, string q)
        {
            return q.Length == 0 || r.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || r.Publisher.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        void Filter()
        {
            string q = Search.Text.Trim();
            bool sys = ShowSystem.IsChecked == true;
            var shown = _all.Where(r => (sys || r.App.System == SysKind.None || r.Off != null) && Matches(r, q));
            var cmp = StringComparer.CurrentCultureIgnoreCase;
            IOrderedEnumerable<AppRow> o;
            if (_sort == "publisher") o = _desc ? shown.OrderByDescending(r => r.Publisher, cmp) : shown.OrderBy(r => r.Publisher.Length == 0).ThenBy(r => r.Publisher, cmp);
            else if (_sort == "size") o = _desc ? shown.OrderByDescending(r => r.App.SizeBytes) : shown.OrderBy(r => r.App.SizeBytes);
            else if (_sort == "date") o = _desc ? shown.OrderByDescending(r => r.App.Installed ?? DateTime.MinValue) : shown.OrderBy(r => r.App.Installed ?? DateTime.MaxValue);
            else o = _desc ? shown.OrderByDescending(r => r.Name, cmp) : shown.OrderBy(r => r.Name, cmp);
            var list = o.ThenBy(r => r.Name, cmp).ToList();
            List.ItemsSource = list;
            int hidden = _all.Count(r => r.App.System != SysKind.None);
            SumText.Text = Loc.L("prg.sum", Fmt.Plural(list.Count, "p.program"), Fmt.Size(list.Sum(r => r.App.SizeBytes)));
            SumHint.Text = !sys && hidden > 0 ? Loc.L("prg.hidden", hidden) : Loc.L("prg.hint");
        }

        void OnSearch(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_busy && !_tracesOpen) Filter();
        }

        void OnShowSystem(object sender, RoutedEventArgs e) { Filter(); }
        void OnShowSystemText(object sender, MouseButtonEventArgs e) { ShowSystem.IsChecked = ShowSystem.IsChecked != true; Filter(); }

        void OnSort(object sender, RoutedEventArgs e)
        {
            string key = Convert.ToString(((FrameworkElement)sender).Tag);
            if (key == _sort) _desc = !_desc; else { _sort = key; _desc = key == "size" || key == "date"; }
            UpdateHeads(); Filter();
        }

        void UpdateHeads()
        {
            foreach (var b in new[] { SortName, SortPub, SortSize, SortDate })
            {
                string key = Convert.ToString(b.Tag);
                b.Content = Loc.L("prg.col." + key) + (key == _sort ? (_desc ? " ▼" : " ▲") : "");
            }
        }

        // ---------- Удаление ----------

        async void OnRemove(object sender, RoutedEventArgs e)
        {
            var row = ((FrameworkElement)sender).DataContext as AppRow;
            if (row == null || _busy) return;
            var app = row.App;
            var cmd = Programs.UninstallCommand(app);
            if (cmd == null)
            {
                if (Dialogs.Confirm(Loc.L("prg.broken.t"), Loc.L("prg.broken.d", app.Name), Loc.L("prg.broken.ok"), false)) FindTraces(app, true);
                return;
            }
            string text = Loc.L(app.IsStore ? "prg.conf.store" : "prg.conf.d", app.Name);
            if (app.System != SysKind.None) text += "\n\n" + Loc.L("prg.conf.sys");
            if (!Dialogs.Confirm(Loc.L("prg.conf.t"), text, Loc.L("prg.remove"), true)) return;

            _busy = true; DoneBar.Visibility = Visibility.Collapsed; Undo.Hide(); _sizes.Cancel();
            Busy(Loc.L("prg.removing", app.Name), Loc.L("prg.removing.d"), !app.IsStore);
            _wait = new CancellationTokenSource();
            var token = _wait.Token;
            bool started = await Task.Run(() => Programs.RunUninstall(cmd, token));
            // Steam и подобные: команда лишь просит удалить и сразу выходит — тогда ждём, пока программа пропадёт из списка или нажмут «Не ждать»
            bool launcher = (app.UninstallString ?? "").Contains("://");
            bool still = await Task.Run(() =>
            {
                for (int i = 0; (launcher ? !token.IsCancellationRequested : i < 5) && Programs.IsStillInstalled(app); i++) token.WaitHandle.WaitOne(600);
                return Programs.IsStillInstalled(app);
            });
            _busy = false;
            if (!started || still)
            {
                ShowDone(false, Loc.L(!started ? "prg.failstart" : "prg.still", app.Name));
                Load();
                return;
            }
            Disabler.Forget(app, _env);
            FindTraces(app, false);
        }

        // ---------- Отключить и включить обратно ----------

        void OnDisable(object sender, RoutedEventArgs e)
        {
            var row = ((FrameworkElement)sender).DataContext as AppRow;
            if (row == null || _busy) return;
            DoneBar.Visibility = Visibility.Collapsed; Undo.Hide();
            FindActive(row.App);
        }

        async void FindActive(InstalledApp app, bool afterDisable = false)
        {
            _busy = true; _sizes.Cancel();
            Busy(Loc.L("prg.off.busy", app.Name), "", false);
            List<Trace> found;
            try { found = await Task.Run(() => Disabler.Find(app, _env, Programs.List(_env))); }
            catch { found = new List<Trace>(); }
            _busy = false;
            // после отключения возвращаемся к списку, если не осталось того, что требует прав администратора
            if (found.Count == 0 || afterDisable && !found.Any(t => t.Locked))
            {
                if (!afterDisable) ShowDone(true, Loc.L("prg.off.none", app.Name));
                Load();
                return;
            }
            ShowActive(app, found);
        }

        void ShowActive(InstalledApp app, List<Trace> found)
        {
            ShowTraces(app, found, false);
            _offMode = true;
            TraceTitle.Text = Loc.L("prg.off.title", app.Name, found.Count);
            TraceNote.Text = Loc.L(Disabler.IsProtection(app) ? "prg.off.note.av" : "prg.off.note");
            AdminText.SetResourceReference(TextBlock.TextProperty, "prg.off.adminbar");
            CleanText.SetResourceReference(TextBlock.TextProperty, "prg.off.btn");
            CleanIcon.Text = "\uE7E8";
            CleanBtn.SetResourceReference(StyleProperty, "PrimaryButton");
            SecondBtn.Content = Loc.L("c.cancel");
            UpdateTraceSum();
        }

        async Task<Disabler.Result> OnSta(Func<Disabler.Result> work)
        {
            // планировщик и ярлыки — в STA-потоке
            var done = new TaskCompletionSource<Disabler.Result>();
            var th = new Thread(() => { try { done.SetResult(work()); } catch { done.SetResult(new Disabler.Result { Failed = 1 }); } });
            th.SetApartmentState(ApartmentState.STA); th.Start();
            return await done.Task;
        }

        async void DisableSelected()
        {
            var items = _traces.Where(r => r.Checked).Select(r => r.Item).ToList();
            if (items.Count == 0 || _busy) return;
            var app = _removed;
            string names = string.Join("\n", items.Take(6).Select(t => "• " + t.Path)) + (items.Count > 6 ? "\n" + Loc.L("c.andmore", items.Count - 6) : "");
            if (!Dialogs.Confirm(Loc.L("prg.off.conf.t"), app.Name + "\n\n" + names + "\n\n" + Loc.L("prg.off.conf.d"), Loc.L("prg.off"), false)) return;
            _busy = true;
            Busy(Loc.L("prg.off.working", app.Name), "", false);
            var res = await OnSta(() => Disabler.Disable(app, items, _env));
            _busy = false;
            string text = res.StateError ? Loc.L("prg.off.nostate") : Loc.L("prg.off.done", app.Name, res.Done);
            if (res.StillRunning > 0) text += " " + Loc.L("prg.off.stillrunning", res.StillRunning);
            if (res.Failed > 0) text += " " + Loc.L(Cleaner.IsAdmin ? "prg.off.failed" : "prg.off.failed.user", res.Failed);
            if (res.Done > 0) text += " " + Loc.L("prg.off.process");
            ShowDone(res.Failed == 0 && !res.StateError, text);
            FindActive(app, true);
        }

        async void OnEnable(object sender, RoutedEventArgs e)
        {
            var row = ((FrameworkElement)sender).DataContext as AppRow;
            if (row == null || row.Off == null || _busy) return;
            var off = row.Off;
            DoneBar.Visibility = Visibility.Collapsed; Undo.Hide();
            if (off.Items.All(Disabler.NeedsAdmin)) { AskElevate(); return; }
            string names = string.Join("\n", off.Items.Take(8).Select(c => "• " + Loc.L("tr.k." + (c.Kind == "file" ? "autorun" : c.Kind)) + ": " + c.Name))
                + (off.Items.Count > 8 ? "\n" + Loc.L("c.andmore", off.Items.Count - 8) : "");
            if (!Dialogs.Confirm(Loc.L("prg.on.conf.t"), off.Name + "\n\n" + names + "\n\n" + Loc.L("prg.on.conf.d"), Loc.L("prg.on"), false)) return;
            _busy = true; _sizes.Cancel();
            Busy(Loc.L("prg.on.working", off.Name), "", false);
            var res = await OnSta(() => Disabler.Restore(off, _env));
            _busy = false;
            string text = Loc.L("prg.on.done", off.Name, res.Done);
            if (res.Failed > 0) text += " " + Loc.L(Cleaner.IsAdmin ? "prg.off.failed" : "prg.off.failed.user", res.Failed);
            if (res.Locked > 0) text += " " + Loc.L("prg.on.locked", res.Locked);
            ShowDone(res.Failed == 0 && res.Locked == 0, text);
            Load();
            if (res.Locked > 0) AskElevate();
        }

        void AskElevate()
        {
            if (Dialogs.Confirm(Loc.L("prg.adm.t"), Loc.L("prg.adm.d"), Loc.L("prg.adm.ok"), false)) OnElevate(null, null);
        }

        static string PendingOffFile { get { return Path.Combine(Path.GetDirectoryName(PendingFile), "pending-disable.json"); } }

        /// <summary>Список «что отключить», открытый перед перезапуском: саму программу берём из настоящего списка.</summary>
        InstalledApp TakePendingOff()
        {
            try
            {
                if (!Tidewrench.App.Args.Contains("--elevated") || !File.Exists(PendingOffFile)) return null;
                bool fresh = DateTime.Now - File.GetLastWriteTime(PendingOffFile) < TimeSpan.FromMinutes(5);
                var a = new JavaScriptSerializer().Deserialize<InstalledApp>(File.ReadAllText(PendingOffFile));
                File.Delete(PendingOffFile);
                return fresh && a != null ? Programs.List(_env).FirstOrDefault(x => x.Hive == a.Hive && x.Key == a.Key) : null;
            }
            catch { return null; }
        }

        void OnSkip(object sender, RoutedEventArgs e) { SkipBtn.IsEnabled = false; if (_wait != null) _wait.Cancel(); }

        // ---------- Следы ----------

        async void FindTraces(InstalledApp app, bool forced)
        {
            _busy = true; _removed = app;
            Busy(Loc.L("prg.tr.busy", app.Name), "", false);
            List<Trace> traces;
            try
            {
                traces = await Task.Run(() =>
                {
                    var found = Leftovers.Scan(app, _env, Programs.List(_env), forced, CancellationToken.None);
                    if (forced && !app.IsStore)       // запись в списке программ тоже след, раз удалять её нечем
                        found.Add(new Trace { Kind = TraceKind.Registry, Path = (app.Hive == Microsoft.Win32.RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + app.Key, Why = "tr.why.entry",
                            NeedsAdmin = app.Hive == Microsoft.Win32.RegistryHive.LocalMachine, Reg = new RegItem { Hive = app.Hive, Key = app.Key } });
                    return found;
                });
            }
            catch { traces = new List<Trace>(); }
            _busy = false;
            if (traces.Count == 0)
            {
                ShowDone(true, Loc.L("prg.tr.none", app.Name));
                Load();
                return;
            }
            ShowTraces(app, traces, forced);
        }

        void ShowTraces(InstalledApp app, List<Trace> traces, bool forced)
        {
            _tracesOpen = true; _removed = app; _offMode = false;
            AdminText.SetResourceReference(TextBlock.TextProperty, "prg.adminbar");
            CleanText.SetResourceReference(TextBlock.TextProperty, "prg.tr.btn");
            CleanIcon.Text = "\uE74D";
            CleanBtn.SetResourceReference(StyleProperty, "DangerButton");
            _traces = traces.Select(t => new TraceRow { Item = t }).ToList();
            TraceList.ItemsSource = _traces;
            TraceTitle.Text = Loc.L(forced ? "prg.tr.title.forced" : "prg.tr.title", app.Name, traces.Count);
            TraceNote.Text = Loc.L(forced || app.System != SysKind.None ? "prg.tr.note.forced" : "prg.tr.note");
            BusyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Collapsed; Tools.Visibility = Visibility.Collapsed;
            Intro.Visibility = Visibility.Collapsed; TraceCard.Visibility = Visibility.Visible;
            AdminBar.Visibility = traces.Any(t => t.Locked) ? Visibility.Visible : Visibility.Collapsed;
            CleanBtn.Visibility = Visibility.Visible;
            SecondBtn.Content = Loc.L("prg.tr.keep"); SecondBtn.Visibility = Visibility.Visible;
            UpdateTraceSum();
        }

        void UpdateTraceSum()
        {
            var sel = _traces.Where(r => r.Checked).ToList();
            long size = sel.Sum(r => r.Item.Size);
            SumText.Text = sel.Count == 0 ? Loc.L("c.nothingsel") : Loc.L("prg.tr.sel", sel.Count, Fmt.Size(size));
            SumHint.Text = Loc.L(_offMode ? "prg.off.hint" : "prg.tr.hint");
            if (_offMode && sel.Count > 0) SumText.Text = Loc.L("prg.off.sel", sel.Count);
            CleanBtn.IsEnabled = sel.Count > 0;
        }

        void OnTraceCheck(object sender, RoutedEventArgs e) { UpdateTraceSum(); }

        void OnTraceClick(object sender, MouseButtonEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null) { if (d is CheckBox || d is Button) return; d = VisualTreeHelper.GetParent(d); }
            var r = ((FrameworkElement)sender).DataContext as TraceRow;
            if (r != null) { r.Checked = !r.Checked; UpdateTraceSum(); }
        }

        void OnReveal(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var r = ((FrameworkElement)sender).DataContext as TraceRow;
            if (r == null) return;
            if (r.Item.Reg != null) { RegCleaner.OpenInRegedit(r.Item.Reg); return; }
            try { Process.Start("explorer.exe", "/select,\"" + r.Path + "\""); } catch { }
        }

        void OnSecond(object sender, RoutedEventArgs e) { DoneBar.Visibility = Visibility.Collapsed; if (!_busy) Load(); }

        async void OnClean(object sender, RoutedEventArgs e)
        {
            if (_offMode) { DisableSelected(); return; }
            var sel = _traces.Where(r => r.Checked).ToList();
            if (sel.Count == 0 || _busy) return;
            string names = string.Join("\n", sel.Take(6).Select(r => "• " + r.Path)) + (sel.Count > 6 ? "\n" + Loc.L("c.andmore", sel.Count - 6) : "");
            if (!Dialogs.Confirm(Loc.L("prg.tr.conf.t"), names + "\n\n" + Loc.L("prg.tr.conf.d"), Loc.L("prg.tr.btn"), true)) return;
            _busy = true;
            var items = sel.Select(r => r.Item).ToList();
            Busy(Loc.L("prg.tr.cleaning"), "", false);
            Leftovers.CleanResult res = null;
            // Корзина (VisualBasic.FileIO) и планировщик — в STA-потоке
            var done = new TaskCompletionSource<bool>();
            var th = new Thread(() => { try { res = Leftovers.Clean(items, _env); } catch { } done.SetResult(true); });
            th.SetApartmentState(ApartmentState.STA); th.Start();
            await done.Task;
            _busy = false;
            if (res == null) res = new Leftovers.CleanResult { Failed = items.Count };
            string text = Loc.L("prg.tr.done", res.Done);
            if (res.Failed > 0) text += " " + Loc.L("prg.tr.failed", res.Failed);
            if (res.Backup != null) text += " " + Loc.L("prg.tr.backup", res.Backup);
            ShowDone(res.Failed == 0, text);
            if (res.Recycled.Count > 0) Undo.Show(Loc.L("prg.tr.recycled", res.Recycled.Count), res.Recycled, n => { });
            Load();
        }

        void ShowDone(bool ok, string text)
        {
            DoneText.Text = text;
            DoneBar.SetResourceReference(Border.BackgroundProperty, ok ? "OkSoftBrush" : "WarnSoftBrush");
            DoneIcon.SetResourceReference(TextBlock.ForegroundProperty, ok ? "OkBrush" : "WarnBrush");
            DoneIcon.Text = ok ? "\uE73E" : "\uE7BA";
            DoneBar.Visibility = Visibility.Visible;
        }

        // ---------- Перезапуск от администратора с сохранением того, чьи следы ищем ----------

        static string PendingFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tidewrench", "pending-traces.json"); } }

        void OnElevate(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_tracesOpen && _removed != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(PendingFile));
                    File.WriteAllText(_offMode ? PendingOffFile : PendingFile, new JavaScriptSerializer().Serialize(_removed));
                }
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName) { UseShellExecute = true, Verb = "runas", Arguments = "--elevated --page programs" };
                Process.Start(psi);
                Application.Current.Shutdown();
            }
            catch { try { File.Delete(PendingFile); File.Delete(PendingOffFile); } catch { } }      // отказ в UAC
        }

        /// <summary>Следы, отложенные перед перезапуском: берём один раз и только свежие; программа должна быть действительно удалена.</summary>
        InstalledApp TakePending()
        {
            try
            {
                if (!Tidewrench.App.Args.Contains("--elevated") || !File.Exists(PendingFile)) return null;
                bool fresh = DateTime.Now - File.GetLastWriteTime(PendingFile) < TimeSpan.FromMinutes(5);
                var a = new JavaScriptSerializer().Deserialize<InstalledApp>(File.ReadAllText(PendingFile));
                File.Delete(PendingFile);
                if (!fresh || a == null || string.IsNullOrEmpty(a.Name) || string.IsNullOrEmpty(a.Key) || Programs.IsStillInstalled(a)) return null;
                if (a.InstallDir != null && !Programs.IsOwnFolder(a.InstallDir, a.Name, _env)) a.InstallDir = null;
                return a;
            }
            catch { return null; }
        }

        /// <summary>Только для снимка экрана (--shot --demo-disable): выдуманная программа.</summary>
        void DemoDisable()
        {
            var app = new InstalledApp { Name = "Example Photo Editor", Key = "demo" };
            const string dir = @"C:\Program Files\Example Soft\Photo Editor";
            var found = new List<Trace>
            {
                new Trace { Kind = TraceKind.Autorun, Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run : ExampleTray", Why = "tr.why.points", WhyArg = dir + @"\tray.exe", Checked = true,
                    Reg = new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = "demo", Value = "demo" } },
                new Trace { Kind = TraceKind.Autorun, Path = @"C:\Users\user\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\Example Helper.lnk", Why = "tr.why.points", WhyArg = dir + @"\helper.exe", Checked = true },
                new Trace { Kind = TraceKind.Service, Path = "ExampleLicenseSvc", Why = "tr.why.points", WhyArg = dir + @"\svc.exe", Checked = true, NeedsAdmin = true },
                new Trace { Kind = TraceKind.Task, Path = @"\Example Update", Why = "tr.why.points", WhyArg = dir + @"\update.exe", Checked = true },
            };
            foreach (var t in found) if (t.Locked) t.Checked = false;
            ShowActive(app, found);
        }

        /// <summary>Только для снимка экрана (--shot --demo-off): выдуманный список, одна программа отключена.</summary>
        void DemoOff()
        {
            Func<string, string, InstalledApp> app = (name, dir) => new InstalledApp { Name = name, Publisher = "Example Soft", Version = "2.5", Key = name, SizeBytes = 48 * 1024 * 1024, Installed = new DateTime(2026, 3, 1), InstallDir = dir };
            var apps = new List<InstalledApp> { app("Example Backup", @"C:\Program Files\Example Backup"), app("Example Notes", null), app("Example Photo Editor", @"C:\Program Files\Example Photo Editor") };
            _all = Rows(apps, new List<DisabledApp> { new DisabledApp { Name = "Example Photo Editor", Key = "Example Photo Editor", Hive = apps[2].Hive, Items = { new Change { Kind = "task", Name = "x" } } } });
            ShowList();
        }

        /// <summary>Только для снимка экрана (--shot --demo-traces): выдуманная программа, на диске ничего не читается и не удаляется.</summary>
        void Demo()
        {
            var app = new InstalledApp { Name = "Example Photo Editor", Key = "demo" };
            const string dir = @"C:\Program Files\Example Soft\Photo Editor";
            var demo = new List<Trace>
            {
                new Trace { Kind = TraceKind.Folder, Path = dir, Why = "tr.why.installdir", Checked = true, Size = 48 * 1024 * 1024, NeedsAdmin = true },
                new Trace { Kind = TraceKind.Folder, Path = @"C:\Users\user\AppData\Roaming\Example Photo Editor", Why = "tr.why.samename", Checked = true, Size = 3 * 1024 * 1024 },
                new Trace { Kind = TraceKind.Folder, Path = @"C:\Users\user\AppData\Local\Example Photo", Why = "tr.why.similar", Size = 512 * 1024 },
                new Trace { Kind = TraceKind.Shortcut, Path = @"C:\Users\user\Desktop\Example Photo Editor.lnk", Why = "tr.why.points", WhyArg = dir + @"\editor.exe", Checked = true },
                new Trace { Kind = TraceKind.Autorun, Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run : ExampleUpdater", Why = "tr.why.points", WhyArg = dir + @"\update.exe", Checked = true,
                    Reg = new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = "demo", Value = "demo" } },
                new Trace { Kind = TraceKind.Service, Path = "ExampleLicenseSvc", Why = "tr.why.points", WhyArg = dir + @"\svc.exe", Checked = true, NeedsAdmin = true },
                new Trace { Kind = TraceKind.Task, Path = @"\Example Update", Why = "tr.why.points", WhyArg = dir + @"\update.exe", Checked = true },
                new Trace { Kind = TraceKind.Registry, Path = @"HKCU\Software\Example Photo Editor", Why = "tr.why.samename", Checked = true,
                    Reg = new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = "demo" } },
            };
            foreach (var t in demo) if (t.Locked) t.Checked = false;      // как в настоящем поиске
            ShowTraces(app, demo, false);
        }
    }
}
