using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public sealed class DupFileVM : INotifyPropertyChanged
    {
        public DupFile File; public DupGroupVM Group; public bool Removed;
        public string Name { get { return File.Name; } }
        public string Folder { get { return File.Folder; } }
        public string AgeText { get { return Fmt.Age(File.Modified); } }
        public string Tip { get { return FileTip.ForFile(File.Path, File.Size, File.Modified); } }
        bool _checked;
        public bool Checked { get { return _checked; } set { _checked = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed class DupGroupVM
    {
        public DupGroup Group; public List<DupFileVM> All = new List<DupFileVM>();
        public List<DupFileVM> Live { get; private set; }   // свойство: WPF-привязки не видят поля
        public DupGroupVM() { Live = new List<DupFileVM>(); }
        public void Refresh() { Live = All.Where(f => !f.Removed).ToList(); }
        public string Title { get { return Group.Files[0].Name + "  •  " + Fmt.Size(Group.Size) + "  •  " + Fmt.Plural(Live.Count, "p.copy"); } }
        public string Gain { get { return Loc.L("dup.extra", Fmt.Size(Group.Size * (Live.Count - 1))); } }
    }

    public partial class DuplicatesPage : UserControl, IPage
    {
        List<string> _roots = DuplicateFinder.DefaultRoots();
        List<DupGroupVM> _groups = new List<DupGroupVM>();
        CancellationTokenSource _cts;
        DuplicateFinder _finder;
        DispatcherTimer _timer;
        bool _busy;
        List<DupFileVM> _lastDeleted = new List<DupFileVM>();

        public DuplicatesPage()
        {
            InitializeComponent();
            ScopeNote.Text = "";
        }

        public void OnShown() { }

        /// <summary>Для режима снимков экрана: сразу искать в указанной папке.</summary>
        public void RunFor(string root) { _roots = new List<string> { root }; OnStart(null, null); }

        // ---------- где искать ----------
        void OnScopeMy(object sender, RoutedEventArgs e) { _roots = DuplicateFinder.DefaultRoots(); ScopeNote.Text = ""; }

        void OnScopePick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = Loc.L("dup.pick"), ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) { _roots = new List<string> { dlg.SelectedPath }; ScopeNote.Text = dlg.SelectedPath; }
                else { ChipMy.IsChecked = true; OnScopeMy(null, null); }
            }
        }

        // ---------- поиск ----------
        async void OnStart(object sender, RoutedEventArgs e)
        {
            if (_busy || _roots.Count == 0) return;
            _busy = true; StartBtn.IsEnabled = false;
            Undo.Hide();
            IntroPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Collapsed; ActionBar.Visibility = Visibility.Collapsed; ScanPanel.Visibility = Visibility.Visible;
            ScanBar.IsIndeterminate = true; ScanTitle.Text = Loc.L("dup.finding");
            _cts = new CancellationTokenSource(); _finder = new DuplicateFinder();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _timer.Tick += (s, ev) =>
            {
                ScanTitle.Text = Loc.L(_finder.Phase == "compare" ? "dup.comparing" : "dup.finding");
                if (_finder.Phase == "compare")
                {
                    ScanBar.IsIndeterminate = false; ScanBar.Value = _finder.HashProgress;
                    ScanCounters.Text = Loc.L("dup.progress", Fmt.Percent(_finder.HashProgress));
                }
                else ScanCounters.Text = Loc.L("dup.seen", Fmt.Count(_finder.FilesSeen));
                ScanPath.Text = _finder.Current;
            };
            _timer.Start();
            DupResult res = null;
            try { res = await _finder.RunAsync(_roots, _cts.Token); } catch { }
            _timer.Stop();
            _busy = false; StartBtn.IsEnabled = true; ScanPanel.Visibility = Visibility.Collapsed;
            StartText.Text = Loc.L("dup.again");
            if (res == null || res.Cancelled) { ShowIntro(Loc.L("dup.stopped.t"), Loc.L("dup.stopped.d")); return; }
            _groups = res.Groups.Take(400).Select(g =>
            {
                var gv = new DupGroupVM { Group = g };
                foreach (var f in g.Files) gv.All.Add(new DupFileVM { File = f, Group = gv });
                gv.Refresh(); return gv;
            }).ToList();
            if (_groups.Count == 0) { ShowIntro(Loc.L("dup.none.t"), Loc.L("dup.none.d", Fmt.Count(res.FilesSeen))); return; }
            FoundText.Text = Loc.L("dup.found", Fmt.Count(res.Groups.Count), Fmt.Size(res.Wasted))
                + (res.Groups.Count > 400 ? "  •  " + Loc.L("dup.top400") : "");
            Render();
        }

        void OnCancel(object sender, RoutedEventArgs e) { if (_cts != null) _cts.Cancel(); }

        void ShowIntro(string title, string text)
        {
            IntroTitle.Text = title; IntroText.Text = text;
            IntroPanel.Visibility = Visibility.Visible; ListCard.Visibility = Visibility.Collapsed; ActionBar.Visibility = Visibility.Collapsed;
        }

        void Render()
        {
            foreach (var g in _groups) g.Refresh();
            var live = _groups.Where(g => g.Live.Count >= 2).ToList();
            if (live.Count == 0) { ShowIntro(Loc.L("dup.clean.t"), Loc.L("dup.clean.d")); return; }
            Groups.ItemsSource = null; Groups.ItemsSource = live;
            IntroPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Visible; ActionBar.Visibility = Visibility.Visible;
            UpdateSelection();
        }

        // ---------- отметки ----------
        IEnumerable<DupFileVM> AllLive() { return _groups.SelectMany(g => g.Live); }

        void OnAutoSelect(object sender, RoutedEventArgs e)
        {
            foreach (var g in _groups)
            {
                g.Refresh();
                for (int i = 0; i < g.Live.Count; i++) g.Live[i].Checked = i > 0;   // первый (самый старый) остаётся
            }
            UpdateSelection();
        }

        void OnClearSelect(object sender, RoutedEventArgs e) { foreach (var f in AllLive()) f.Checked = false; UpdateSelection(); }

        /// <summary>Нельзя отметить все копии в группе — один файл всегда остаётся.</summary>
        bool Toggle(DupFileVM f, bool? value)
        {
            bool nv = value ?? !f.Checked;
            f.Checked = nv;
            if (nv && f.Group.Live.All(x => x.Checked))
            {
                f.Checked = false;
                return false;
            }
            return true;
        }

        static string KeepOneHint { get { return Loc.L("dup.keepone"); } }

        void OnCheck(object sender, RoutedEventArgs e)
        {
            var f = ((FrameworkElement)sender).DataContext as DupFileVM; if (f == null) return;
            bool ok = Toggle(f, f.Checked);
            UpdateSelection(ok ? null : KeepOneHint);
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject d = e.OriginalSource as DependencyObject;
            while (d != null) { if (d is CheckBox || d is Button) return; d = VisualTreeHelper.GetParent(d); }
            var f = ((FrameworkElement)sender).DataContext as DupFileVM; if (f == null) return;
            bool ok = Toggle(f, null);
            UpdateSelection(ok ? null : KeepOneHint);
        }

        void UpdateSelection(string hint = null)
        {
            var sel = AllLive().Where(f => f.Checked).ToList();
            long total = sel.Sum(f => f.File.Size);
            SelText.Text = sel.Count == 0 ? Loc.L("c.nothingsel") : Loc.L("c.selfiles", Fmt.Plural(sel.Count, "p.file"), Fmt.Size(total));
            SelHint.Text = hint ?? (sel.Count == 0 ? Loc.L("dup.hint0") : Loc.L("dup.hint1"));
            DeleteBtn.IsEnabled = sel.Count > 0;
        }

        void OnReveal(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var f = ((FrameworkElement)sender).DataContext as DupFileVM; if (f == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + f.File.Path + "\""); } catch { }
        }

        // ---------- удаление ----------
        void OnDelete(object sender, RoutedEventArgs e)
        {
            var sel = AllLive().Where(f => f.Checked).ToList();
            if (sel.Count == 0) return;
            // перестраховка: в группе обязательно остаётся один файл
            foreach (var g in _groups) if (g.Live.Count > 0 && g.Live.All(x => x.Checked)) { g.Live[0].Checked = false; }
            sel = AllLive().Where(f => f.Checked).ToList();
            long total = sel.Sum(f => f.File.Size);
            string names = string.Join("\n", sel.Take(5).Select(f => "• " + f.Name + "  (" + f.Folder + ")")) + (sel.Count > 5 ? "\n" + Loc.L("c.andmore", sel.Count - 5) : "");
            bool forever = sel.Any(f => !Recycler.IsRecyclable(f.File.Path));
            string tail = forever ? "\n\n" + Loc.L("dup.warn") : "\n\n" + Loc.L("dup.undo");
            if (!Dialogs.Confirm(Loc.L("dup.conf.t"), Loc.L("c.listhead", Fmt.Plural(sel.Count, "p.file"), Fmt.Size(total)) + "\n" + names + tail, Loc.L("c.torecycle"), true)) return;

            long freed = 0; int fail = 0; var paths = new List<string>(); _lastDeleted = new List<DupFileVM>();
            foreach (var f in sel)
            {
                if (Recycler.Delete(f.File.Path)) { f.Removed = true; f.Checked = false; freed += f.File.Size; paths.Add(f.File.Path); _lastDeleted.Add(f); }
                else fail++;
            }
            Render();
            string msg = Loc.L("dup.done", Fmt.Plural(paths.Count, "p.file"), Fmt.Size(freed)) + (fail > 0 ? " " + Loc.L("c.failbusy", fail) : "");
            var deleted = _lastDeleted;
            Undo.Show(msg, forever ? new List<string>() : paths, n =>
            {
                foreach (var f in deleted) if (File.Exists(f.File.Path)) { f.Removed = false; f.Checked = false; }
                Render();
            });
        }
    }
}
