using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    /// <summary>Группа записей реестра: заголовок с общей галочкой (частично отмечена — «неопределённо»).</summary>
    public sealed class RegGroupRow : INotifyPropertyChanged
    {
        public RegGroup Group;
        public readonly List<RegEntryRow> Items = new List<RegEntryRow>();
        static string Id(RegGroup g) { return g == RegGroup.Apps ? "apps" : g == RegGroup.Run ? "run" : g == RegGroup.Mui ? "mui" : "hist"; }
        public string Icon { get { return Group == RegGroup.Apps ? "\uE71D" : Group == RegGroup.Run ? "\uE768" : Group == RegGroup.Mui ? "\uE8EC" : "\uE81C"; } }
        public string Title { get { return Loc.L("reg.g." + Id(Group)); } }
        public string Description { get { return Loc.L("reg.g." + Id(Group) + ".d"); } }
        public string CountText { get { return Fmt.Plural(Items.Sum(i => i.Item.Count), "p.regentry"); } }
        public bool? Checked
        {
            get { int n = Items.Count(i => i.Checked); return n == 0 ? false : n == Items.Count ? true : (bool?)null; }
            set { bool v = value == true; foreach (var i in Items) i.Set(v); Changed(); }
        }
        public void Changed() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); }
        public bool Expanded;
        public string Chevron { get { return Expanded ? "\uE70E" : "\uE70D"; } }
        public string ChevronTip { get { return Loc.L(Expanded ? "reg.collapse" : "reg.expand"); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>Одна запись: раздел полностью, значение и данные, причина.</summary>
    public sealed class RegEntryRow : INotifyPropertyChanged
    {
        public RegItem Item;
        public RegGroupRow Owner;

        public string Title { get { return Item.Group == RegGroup.History ? Loc.L("reg.h." + Item.Title.ToLowerInvariant()) : Item.Title; } }
        public string KeyText { get { return Loc.L("reg.key", Item.FullKey); } }
        public string ValueText
        {
            get
            {
                if (Item.Value != null) return Loc.L("reg.val", Item.Value, Data(Item.Data));
                if (Item.Group == RegGroup.History) return Loc.L("reg.whole", Fmt.Plural(Item.Count, "p.regentry"));
                return Loc.L("reg.whole", (Item.DataName == "" ? Loc.L("reg.default") : Item.DataName) + " = " + Data(Item.Data));
            }
        }
        public string ReasonIcon { get { return Item.Missing == null ? "\uE81C" : "\uE783"; } }
        public string Reason
        {
            get
            {
                if (Item.Missing == null) return Loc.L("reg.why.hist");
                if (Item.Missing2 != null) return Loc.L("reg.why.app", Item.Missing, Item.Missing2);
                return Loc.L("reg.why.file", Item.Missing);
            }
        }
        public string Tip { get { return Title + "\n" + KeyText + "\n" + ValueText + "\n" + Reason; } }
        static string Data(string d) { return string.IsNullOrEmpty(d) ? Loc.L("reg.empty") : d; }

        bool _checked;
        public bool Checked { get { return _checked; } set { Set(value); if (Owner != null) Owner.Changed(); } }
        public void Set(bool v) { if (_checked == v) return; _checked = v; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class RegistryPage : UserControl, IPage
    {
        List<RegGroupRow> _groups = new List<RegGroupRow>();
        bool _started, _busy;

        public RegistryPage()
        {
            InitializeComponent();
            AdminBar.Visibility = Cleaner.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            UpdateBackup();
            UpdateSelection();
        }

        public void OnShown() { UpdateBackup(); if (!_started) { _started = true; Scan(); } }

        void OnRescan(object sender, RoutedEventArgs e) { DoneBar.Visibility = Visibility.Collapsed; Scan(); }

        async void Scan()
        {
            if (_busy) return;
            _busy = true; UpdateSelection();
            BusyPanel.Visibility = Visibility.Visible; EmptyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Collapsed;
            List<RegItem> items;
            try { items = await Task.Run(() => RegCleaner.ScanAll()); } catch { items = new List<RegItem>(); }
            _groups = new List<RegGroupRow>();
            foreach (var g in items.GroupBy(i => i.Group).OrderBy(g => g.Key))
            {
                var gr = new RegGroupRow { Group = g.Key, Expanded = g.Count() <= 12 };     // длинные группы — свёрнутыми, галочка работает и так
                bool on = g.Key != RegGroup.History;        // историю человек отмечает сам
                foreach (var it in g.OrderBy(i => i.FullKey, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
                {
                    var r = new RegEntryRow { Item = it, Owner = gr }; r.Set(on);
                    gr.Items.Add(r);
                }
                _groups.Add(gr);
            }
            _busy = false;
            Show();
        }

        void Show()
        {
            BusyPanel.Visibility = Visibility.Collapsed;
            int total = _groups.Sum(g => g.Items.Sum(i => i.Item.Count));
            if (total == 0) { EmptyPanel.Visibility = Visibility.Visible; ListCard.Visibility = Visibility.Collapsed; UpdateSelection(); return; }
            FoundText.Text = Loc.L("reg.found", Fmt.Plural(total, "p.regentry"));
            Fill();
            EmptyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Visible;
            UpdateSelection();
        }

        void Fill()
        {
            var flat = new List<object>();
            foreach (var g in _groups) { flat.Add(g); if (g.Expanded) flat.AddRange(g.Items); }
            List.ItemsSource = null; List.ItemsSource = flat;
        }

        void OnToggleGroup(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var g = ((FrameworkElement)sender).DataContext as RegGroupRow;
            if (g != null) { g.Expanded = !g.Expanded; Fill(); }
        }

        IEnumerable<RegEntryRow> Rows { get { return _groups.SelectMany(g => g.Items); } }

        void UpdateSelection()
        {
            var sel = Rows.Where(r => r.Checked).ToList();
            int n = sel.Sum(r => r.Item.Count);
            SelText.Text = n == 0 ? Loc.L("c.nothingsel") : Loc.L("reg.sel", Fmt.Plural(n, "p.regentry"));
            CleanBtn.IsEnabled = !_busy && sel.Count > 0;
            RefreshBtn.IsEnabled = !_busy;
        }

        void UpdateBackup()
        {
            string last = RegCleaner.LatestBackup();
            BackupText.Text = last == null ? Loc.L("reg.bak.none") : Loc.L("reg.bak.last", Fmt.DateTimeText(File.GetLastWriteTime(last)));
            RestoreBtn.IsEnabled = last != null;
        }

        void OnAll(object sender, RoutedEventArgs e)
        {
            bool allOn = Rows.All(r => r.Checked);
            foreach (var g in _groups) g.Checked = !allOn;
            UpdateSelection();
        }

        void OnCheck(object sender, RoutedEventArgs e) { UpdateSelection(); }

        static bool FromControl(MouseButtonEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null) { if (d is CheckBox || d is Button) return true; d = VisualTreeHelper.GetParent(d); }
            return false;
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            if (FromControl(e)) return;
            var r = ((FrameworkElement)sender).DataContext as RegEntryRow;
            if (r != null) { r.Checked = !r.Checked; UpdateSelection(); }
        }

        void OnGroupClick(object sender, MouseButtonEventArgs e)
        {
            if (FromControl(e)) return;
            var g = ((FrameworkElement)sender).DataContext as RegGroupRow;
            if (g != null) { g.Checked = g.Checked != true; UpdateSelection(); }
        }

        void OnRegedit(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var r = ((FrameworkElement)sender).DataContext as RegEntryRow;
            if (r != null) RegCleaner.OpenInRegedit(r.Item);
        }

        void OnClean(object sender, RoutedEventArgs e)
        {
            var sel = Rows.Where(r => r.Checked).ToList();
            if (sel.Count == 0) return;
            string names = string.Join("\n", sel.Take(6).Select(r => "• " + r.Title)) + (sel.Count > 6 ? "\n" + Loc.L("c.andmore", sel.Count - 6) : "");
            if (!Dialogs.Confirm(Loc.L("reg.conf.t"), names + "\n\n" + Loc.L("reg.conf.d"), Loc.L("reg.conf.ok"), true)) return;
            string bak;
            int n = 0;
            try { n = RegCleaner.Clean(sel.Select(r => r.Item).ToList(), out bak); } catch { bak = null; }
            ShowDone(n > 0, n > 0 ? Loc.L("reg.done", Fmt.Plural(n, "p.regentry"), bak) : Loc.L("reg.done0"));
            UpdateBackup();
            Scan();
        }

        void OnOpenBackups(object sender, RoutedEventArgs e)
        {
            try { Directory.CreateDirectory(RegCleaner.BackupDir); Process.Start("explorer.exe", "\"" + RegCleaner.BackupDir + "\""); } catch { }
        }

        void OnRestore(object sender, RoutedEventArgs e)
        {
            string last = RegCleaner.LatestBackup();
            if (last == null) { UpdateBackup(); return; }
            string when = Fmt.DateTimeText(File.GetLastWriteTime(last));
            if (!Dialogs.Confirm(Loc.L("reg.rest.t"), Loc.L("reg.rest.d", when, last), Loc.L("reg.rest.ok"), false)) return;
            bool ok = RegCleaner.Restore(last);
            ShowDone(ok, ok ? Loc.L("reg.rest.done", when) : Loc.L("reg.rest.fail"));
            Scan();
        }

        void ShowDone(bool ok, string text)
        {
            DoneText.Text = text;
            DoneBar.SetResourceReference(Border.BackgroundProperty, ok ? "OkSoftBrush" : "WarnSoftBrush");
            DoneIcon.SetResourceReference(TextBlock.ForegroundProperty, ok ? "OkBrush" : "WarnBrush");
            DoneIcon.Text = ok ? "\uE73E" : "\uE7BA";
            DoneBar.Visibility = Visibility.Visible;
        }

        void OnElevate(object sender, RoutedEventArgs e)
        {
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName) { UseShellExecute = true, Verb = "runas", Arguments = "--elevated" };
                Process.Start(psi);
                Application.Current.Shutdown();
            }
            catch { /* пользователь отказал в UAC */ }
        }
    }
}
