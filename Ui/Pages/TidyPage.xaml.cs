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
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public sealed class TidyRow : INotifyPropertyChanged
    {
        public TidyItem Item;
        public string Icon { get { return Item.Kind == TidyKind.EmptyFolder ? "" : ""; } }
        public string Name { get { return Item.Kind == TidyKind.EmptyFolder ? Item.Name : Item.Name + "  (" + Loc.L("tidy.shortcut") + ")"; } }
        public string Detail
        {
            get
            {
                return Item.Kind == TidyKind.EmptyFolder ? Loc.L("tidy.emptyin", Item.Folder)
                    : Loc.L("tidy.leadsnowhere", Item.Target);
            }
        }
        public string Tip
        {
            get
            {
                if (Item.Kind == TidyKind.EmptyFolder)
                    return Item.Name + "\n" + Loc.L("ft.where", Item.Folder) + "\n" + Loc.L("tidy.tip.empty", Fmt.Date(Item.Modified), Fmt.Age(Item.Modified));
                return Item.Name + "\n" + Loc.L("tidy.tip.link", Item.Folder, Item.Target);
            }
        }
        bool _checked;
        public bool Checked { get { return _checked; } set { _checked = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Checked")); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class TidyPage : UserControl, IPage
    {
        List<TidyRow> _rows = new List<TidyRow>();
        bool _started, _busy;

        public TidyPage() { InitializeComponent(); }

        public void OnShown() { if (!_started) { _started = true; Scan(); } }

        void OnRescan(object sender, RoutedEventArgs e) { Scan(); }

        async void Scan()
        {
            if (_busy) return;
            _busy = true; Undo.Hide();
            BusyPanel.Visibility = Visibility.Visible; EmptyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Collapsed; ActionBar.Visibility = Visibility.Collapsed;
            List<TidyItem> items;
            try { items = await FolderTidy.ScanAsync(CancellationToken.None); } catch { items = new List<TidyItem>(); }
            _busy = false;
            _rows = items.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(i => new TidyRow { Item = i, Checked = i.Kind == TidyKind.BrokenShortcut }).ToList();   // пустые папки отмечает сам человек
            Show();
        }

        void Show()
        {
            BusyPanel.Visibility = Visibility.Collapsed;
            if (_rows.Count == 0) { EmptyPanel.Visibility = Visibility.Visible; ListCard.Visibility = Visibility.Collapsed; ActionBar.Visibility = Visibility.Collapsed; return; }
            int f = _rows.Count(r => r.Item.Kind == TidyKind.EmptyFolder), s = _rows.Count - f;
            var parts = new List<string>();
            if (f > 0) parts.Add(Fmt.Plural(f, "p.emptyfolder"));
            if (s > 0) parts.Add(Fmt.Plural(s, "p.brokenlink"));
            FoundText.Text = Loc.L("tidy.found", string.Join(" " + Loc.L("c.and") + " ", parts));
            List.ItemsSource = null; List.ItemsSource = _rows;
            EmptyPanel.Visibility = Visibility.Collapsed; ListCard.Visibility = Visibility.Visible; ActionBar.Visibility = Visibility.Visible;
            UpdateSelection();
        }

        void OnAll(object sender, RoutedEventArgs e)
        {
            bool allOn = _rows.All(r => r.Checked);
            foreach (var r in _rows) r.Checked = !allOn;
            UpdateSelection();
        }

        void OnCheck(object sender, RoutedEventArgs e) { UpdateSelection(); }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject d = e.OriginalSource as DependencyObject;
            while (d != null) { if (d is CheckBox || d is Button) return; d = VisualTreeHelper.GetParent(d); }
            var r = ((FrameworkElement)sender).DataContext as TidyRow;
            if (r != null) { r.Checked = !r.Checked; UpdateSelection(); }
        }

        void UpdateSelection()
        {
            int n = _rows.Count(r => r.Checked);
            SelText.Text = n == 0 ? Loc.L("c.nothingsel") : Loc.L("tidy.marked", n, _rows.Count);
            SelHint.Text = Loc.L("tidy.hint");
            CleanBtn.IsEnabled = n > 0;
        }

        void OnReveal(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var r = ((FrameworkElement)sender).DataContext as TidyRow; if (r == null) return;
            try
            {
                if (r.Item.Kind == TidyKind.EmptyFolder) Process.Start("explorer.exe", "\"" + r.Item.Path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + r.Item.Path + "\"");
            }
            catch { }
        }

        void OnClean(object sender, RoutedEventArgs e)
        {
            var sel = _rows.Where(r => r.Checked).ToList();
            if (sel.Count == 0) return;
            string names = string.Join("\n", sel.Take(6).Select(r => "• " + r.Name)) + (sel.Count > 6 ? "\n" + Loc.L("c.andmore", sel.Count - 6) : "");
            if (!Dialogs.Confirm(Loc.L("tidy.conf.t"), names + "\n\n" + Loc.L("tidy.conf.d"), Loc.L("tidy.conf.ok"), false)) return;
            int folders = 0, links = 0, fail = 0; var paths = new List<string>();
            foreach (var r in sel)
            {
                bool ok = r.Item.Kind == TidyKind.EmptyFolder ? FolderTidy.DeleteEmptyTree(r.Item.Path) : Recycler.Delete(r.Item.Path);
                if (!ok) { fail++; continue; }
                if (r.Item.Kind == TidyKind.EmptyFolder) folders++; else { links++; paths.Add(r.Item.Path); }
                _rows.Remove(r);
            }
            Show();
            var parts = new List<string>();
            if (folders > 0) parts.Add(Fmt.Plural(folders, "p.emptyfolder"));
            if (links > 0) parts.Add(Loc.L("tidy.inbin", Fmt.Plural(links, "p.link")));
            string msg = (parts.Count > 0 ? Loc.L("tidy.removed", string.Join(", ", parts)) : Loc.L("tidy.removed0")) + (fail > 0 ? " " + Loc.L("tidy.fail", fail) : "");
            Undo.Show(msg, paths, n => { _started = true; Scan(); });
        }
    }
}
