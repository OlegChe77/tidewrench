using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualBasic.FileIO;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public sealed class LargeRow : INotifyPropertyChanged
    {
        public LargeFile File;
        public string Name { get { return File.Name; } }
        public string Folder { get { return File.Folder; } }
        public string Tip { get { return FileTip.ForFile(File.Path, File.Size, File.Modified); } }
        public string SizeText { get { return Fmt.Size(File.Size); } }
        public string AgeText { get { return Fmt.Age(File.Modified); } }
        public string Icon
        {
            get
            {
                switch (TreemapView.KindKey(File.Ext))
                {
                    case "video": return "";
                    case "photo": return "";
                    case "music": return "";
                    case "arc": return "";
                    case "docs": return "";
                    default: return "";
                }
            }
        }
        public Brush KindBrush { get { var b = new SolidColorBrush(TreemapView.KindColor(File.Ext)); b.Freeze(); return b; } }
        bool _checked;
        public bool Checked { get { return _checked; } set { _checked = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class LargeFilesPage : UserControl, IPage, IDetachable
    {
        public void Detach() { AppState.ScanChanged -= Reload; }
        List<LargeRow> _all = new List<LargeRow>();
        string _filter = "all";

        public LargeFilesPage()
        {
            InitializeComponent();
            AppState.ScanChanged += Reload;
        }

        public void OnShown() { Reload(); }

        void Reload()
        {
            var scan = AppState.Scan;
            if (scan == null)
            {
                _all = new List<LargeRow>(); ShowEmpty(false); return;
            }
            _all = scan.Large.Select(f => new LargeRow { File = f }).ToList();
            if (_all.Count == 0) { ShowEmpty(true); return; }
            ApplyFilter();
        }

        void ShowEmpty(bool scannedButNone)
        {
            ListCard.Visibility = Visibility.Collapsed; ActionBar.Visibility = Visibility.Collapsed; EmptyPanel.Visibility = Visibility.Visible;
            if (scannedButNone)
            {
                EmptyTitle.Text = Loc.L("large.none.t");
                EmptyText.Text = Loc.L("large.none.d");
                EmptyBtn.Content = Loc.L("large.scanother");
            }
            else
            {
                EmptyTitle.Text = Loc.L("large.first.t");
                EmptyText.Text = Loc.L("large.first.d");
                EmptyBtn.Content = Loc.L("large.scandrive", AppState.DefaultDrive().TrimEnd('\\'));
            }
        }

        void OnGoScan(object sender, RoutedEventArgs e)
        {
            // без готового скана сразу запускаем сканирование системного диска, иначе просто открываем карту
            if (AppState.Scan == null) AppState.PendingScanRoot = AppState.DefaultDrive();
            MainWindow.Instance.GoTo("disk");
        }

        void OnFilter(object sender, RoutedEventArgs e)
        {
            var rb = sender as RadioButton; if (rb == null) return;
            _filter = Convert.ToString(rb.Tag);
            if (_all != null && _all.Count > 0) ApplyFilter();
        }

        void ApplyFilter()
        {
            IEnumerable<LargeRow> q = _all;
            switch (_filter)
            {
                case "old": q = q.Where(r => (DateTime.Now - r.File.Modified).TotalDays > 365); break;
                case "video": q = q.Where(r => TreemapView.KindKey(r.File.Ext) == "video"); break;
                case "arc": q = q.Where(r => TreemapView.KindKey(r.File.Ext) == "arc"); break;
                case "img": q = q.Where(r => TreemapView.KindKey(r.File.Ext) == "photo"); break;
            }
            var list = q.ToList();
            List.ItemsSource = list;
            EmptyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Visible; ActionBar.Visibility = Visibility.Visible;
            UpdateSelection();
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject)
            {
                DependencyObject d = (DependencyObject)e.OriginalSource;
                while (d != null) { if (d is CheckBox || d is Button) return; d = VisualTreeHelper.GetParent(d); }
            }
            var r = ((FrameworkElement)sender).DataContext as LargeRow;
            if (r != null) { r.Checked = !r.Checked; UpdateSelection(); }
        }

        void OnCheck(object sender, RoutedEventArgs e) { UpdateSelection(); }

        void UpdateSelection()
        {
            var sel = _all.Where(r => r.Checked).ToList();
            long total = sel.Sum(r => r.File.Size);
            SelText.Text = sel.Count == 0 ? Loc.L("c.nothingsel") : Loc.L("c.selfiles", Fmt.Plural(sel.Count, "p.file"), Fmt.Size(total));
            SelHint.Text = sel.Count == 0 ? Loc.L("large.hint0") : Loc.L("large.hint1");
            DeleteBtn.IsEnabled = sel.Count > 0;
        }

        void OnReveal(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var r = ((FrameworkElement)sender).DataContext as LargeRow;
            if (r == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + r.File.Path + "\""); } catch { }
        }

        void OnDelete(object sender, RoutedEventArgs e)
        {
            var sel = _all.Where(r => r.Checked).ToList();
            if (sel.Count == 0) return;
            long total = sel.Sum(r => r.File.Size);
            string names = string.Join("\n", sel.Take(5).Select(r => "• " + r.Name)) + (sel.Count > 5 ? "\n" + Loc.L("c.andmore", sel.Count - 5) : "");
            bool forever = sel.Any(r => !Recycler.IsRecyclable(r.File.Path));
            string tail = forever ? "\n\n" + Loc.L("large.warn") : "\n\n" + Loc.L("large.undo");
            if (!Dialogs.Confirm(Loc.L("large.conf.t"), Loc.L("c.listhead", Fmt.Plural(sel.Count, "p.file"), Fmt.Size(total)) + "\n" + names + tail, Loc.L("c.torecycle"), true)) return;
            long freed = 0; int fail = 0; var done = new List<LargeRow>(); var paths = new List<string>();
            foreach (var r in sel)
            {
                if (Recycler.Delete(r.File.Path))
                {
                    freed += r.File.Size; done.Add(r); paths.Add(r.File.Path); r.Checked = false; _all.Remove(r);
                    if (AppState.Scan != null) AppState.Scan.Large.Remove(r.File);
                }
                else fail++;
            }
            if (_all.Count == 0) ShowEmpty(true); else ApplyFilter();
            Undo.Show(Loc.L("large.done", Fmt.Plural(done.Count, "p.file"), Fmt.Size(freed)) +
                (fail > 0 ? " " + Loc.L("c.failbusy", fail) : ""), forever ? new List<string>() : paths,
                n =>
                {
                    foreach (var r in done) if (System.IO.File.Exists(r.File.Path)) { _all.Add(r); if (AppState.Scan != null) AppState.Scan.Large.Add(r.File); }
                    _all = _all.OrderByDescending(r => r.File.Size).ToList();
                    ApplyFilter();
                });
        }
    }
}
