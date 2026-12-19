using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public sealed class DriveChip { public string Label { get; set; } public string Root { get; set; } public bool Selected { get; set; } }

    public sealed class DiskRow
    {
        public Node Node;
        public string Icon { get; set; }
        public string Name { get; set; }
        public string SizeText { get; set; }
        public string Caption { get; set; }
        public double Fraction { get; set; }
        public string Tip { get; set; }
    }

    public partial class DiskPage : UserControl, IPage, IDetachable
    {
        readonly Action _onTheme;
        public void Detach() { App.ThemeChanged -= _onTheme; if (_cts != null && _scanning) _cts.Cancel(); }

        string _root;
        Node _cur;
        CancellationTokenSource _cts;
        DiskScanner _scanner;
        DispatcherTimer _timer;
        bool _scanning;

        public DiskPage()
        {
            InitializeComponent();
            BuildDrives();
            Map.NodeActivated += n => Enter(n);
            Map.NodeHovered += OnHover;
            Map.NodeSelected += n => OnHover(n);
            BuildLegend();
            _onTheme = () => { if (_cur != null) Map.InvalidateVisual(); };
            App.ThemeChanged += _onTheme;
        }

        public void OnShown()
        {
            if (AppState.PendingScanRoot != null)
            {
                string r = AppState.PendingScanRoot; AppState.PendingScanRoot = null;
                _root = r; SelectChip(r); StartScan();
                return;
            }
            if (AppState.Scan != null && _cur == null) ShowResult(AppState.Scan.Root, AppState.ScanRoot);
        }

        void BuildDrives()
        {
            string def = AppState.DefaultDrive();
            var chips = new List<DriveChip>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    string lab = d.Name.TrimEnd('\\') + "  " + Fmt.Size(d.TotalSize) + (string.IsNullOrEmpty(d.VolumeLabel) ? "" : "  " + d.VolumeLabel);
                    chips.Add(new DriveChip { Label = lab, Root = d.Name, Selected = string.Equals(d.Name, def, StringComparison.OrdinalIgnoreCase) });
                }
                catch { }
            }
            if (chips.Count > 0 && !chips.Any(c => c.Selected)) chips[0].Selected = true;
            DriveChips.ItemsSource = chips;
            _root = chips.Where(c => c.Selected).Select(c => c.Root).FirstOrDefault() ?? def;
        }

        void SelectChip(string root)
        {
            var chips = (List<DriveChip>)DriveChips.ItemsSource;
            foreach (var c in chips) c.Selected = string.Equals(c.Root, root, StringComparison.OrdinalIgnoreCase);
            DriveChips.ItemsSource = null; DriveChips.ItemsSource = chips;
        }

        void BuildLegend()
        {
            var items = new[] { ".mp4", ".jpg", ".zip", ".mp3", ".pdf", ".exe", ".xyz" };
            foreach (var e in items)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
                sp.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(TreemapView.KindColor(e)), Margin = new Thickness(0, 0, 6, 0) });
                var t = new TextBlock { Text = TreemapView.KindName(e), FontSize = 12 };
                t.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                sp.Children.Add(t);
                Legend.Children.Add(sp);
            }
        }

        void OnDriveChecked(object sender, RoutedEventArgs e)
        {
            var rb = (RadioButton)sender;
            if (rb.Tag != null) _root = rb.Tag.ToString();
        }

        void OnPickFolder(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = Loc.L("disk.pick"), ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) { _root = dlg.SelectedPath; StartScan(); }
            }
        }

        void OnScan(object sender, RoutedEventArgs e) { StartScan(); }

        async void StartScan()
        {
            if (_scanning || string.IsNullOrEmpty(_root)) return;
            _scanning = true;
            _cts = new CancellationTokenSource();
            _scanner = new DiskScanner();
            EmptyPanel.Visibility = Visibility.Collapsed; ResultPanel.Visibility = Visibility.Collapsed; ScanPanel.Visibility = Visibility.Visible;
            ScanBtn.IsEnabled = false;
            ScanTitle.Text = Loc.L("disk.scanning", _root);
            Spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever });
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _timer.Tick += (s, e) =>
            {
                ScanCounters.Text = Loc.L("disk.seen", Fmt.Plural(_scanner.FilesScanned, "p.file"), Fmt.Size(_scanner.BytesScanned));
                ScanPath.Text = _scanner.Current;
            };
            _timer.Start();
            ScanResult res = null;
            try { res = await _scanner.ScanAsync(_root, _cts.Token); }
            catch (Exception) { }
            _timer.Stop();
            Spin.BeginAnimation(RotateTransform.AngleProperty, null);
            _scanning = false; ScanBtn.IsEnabled = true;
            if (res == null || (res.Cancelled && res.Root.Children == null))
            {
                ScanPanel.Visibility = Visibility.Collapsed;
                if (AppState.Scan != null) ShowResult(AppState.Scan.Root, AppState.ScanRoot); else EmptyPanel.Visibility = Visibility.Visible;
                return;
            }
            AppState.SetScan(res, _root);
            App.Settings.LastDrive = _root; App.Settings.Save();
            ShowResult(res.Root, _root);
        }

        void OnCancelScan(object sender, RoutedEventArgs e) { if (_cts != null) _cts.Cancel(); }

        void ShowResult(Node root, string rootPath)
        {
            ScanPanel.Visibility = Visibility.Collapsed; EmptyPanel.Visibility = Visibility.Collapsed; ResultPanel.Visibility = Visibility.Visible;
            ScanBtnText.Text = Loc.L("disk.rescan");
            Enter(root);
        }

        void Enter(Node n)
        {
            if (n == null || !n.IsDir) return;
            _cur = n;
            Map.SetNode(n);
            PathText.Text = n.Path;
            SummaryText.Text = Fmt.Size(n.Size) + " • " + Fmt.Plural(n.FileCount, "p.file") + (n.Denied ? " • " + Loc.L("disk.denied") : "");
            UpBtn.IsEnabled = n.Parent != null;
            HoverText.Text = Loc.L("disk.hover");
            double total = Math.Max(1, n.Size);
            var rows = new List<DiskRow>();
            foreach (var c in (n.Children ?? new List<Node>()).Take(80))
            {
                rows.Add(new DiskRow
                {
                    Node = c, Name = c.Name, SizeText = Fmt.Size(c.Size), Fraction = c.Size / total,
                    Tip = c.IsOther ? Loc.L("tm.small", Fmt.Size(c.Size), Fmt.Plural(c.FileCount, "p.file"))
                        : c.IsDir ? FileTip.ForFolder(c.Path, c.Size, c.FileCount) + "\n\n" + Loc.L("tm.click")
                        : FileTip.ForFile(c.Path, c.Size, c.Modified),
                    Icon = c.IsDir ? "" : c.IsOther ? "" : "",
                    Caption = Loc.L("disk.pctof", Fmt.Percent(c.Size / total)) + (c.IsDir ? " • " + Fmt.Plural(c.FileCount, "p.file") : c.IsOther ? "" : " • " + Fmt.Age(c.Modified))
                });
            }
            Rows.ItemsSource = rows;
            RowsScroll.ScrollToTop();
        }

        void OnUp(object sender, RoutedEventArgs e) { if (_cur != null && _cur.Parent != null) Enter(_cur.Parent); }

        void OnHover(Node n)
        {
            if (n == null || _cur == null) { HoverText.Text = Loc.L("disk.hover"); return; }
            double pct = _cur.Size > 0 ? (double)n.Size / _cur.Size : 0;
            string kind = n.IsDir ? Loc.L("kind.folder") : n.IsOther ? Loc.L("kind.small") : TreemapView.KindName(n.Ext);
            HoverText.Text = n.Name + "  —  " + Fmt.Size(n.Size) + " (" + Fmt.Percent(pct) + ")  •  " + kind;
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            var r = ((FrameworkElement)sender).DataContext as DiskRow;
            if (r != null && r.Node.IsDir) Enter(r.Node);
        }

        void OnRowReveal(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var r = ((FrameworkElement)sender).DataContext as DiskRow;
            if (r != null) Reveal(r.Node);
        }

        void OnOpenCurrent(object sender, RoutedEventArgs e) { if (_cur != null) Reveal(_cur); }

        public static void Reveal(Node n)
        {
            try
            {
                if (n.IsDir) Process.Start("explorer.exe", "\"" + n.Path + "\"");
                else if (n.IsOther) Process.Start("explorer.exe", "\"" + n.Path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + n.Path + "\"");
            }
            catch { }
        }
    }
}
