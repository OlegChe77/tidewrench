using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public partial class CleanupPage : UserControl, IPage, IDetachable
    {
        public void Detach() { foreach (var c in AppState.Categories) c.PropertyChanged -= OnCatChanged; }
        bool _busy;

        public CleanupPage()
        {
            InitializeComponent();
            List.ItemsSource = AppState.Categories;
            foreach (var c in AppState.Categories) c.PropertyChanged += OnCatChanged;
            AdminBar.Visibility = Cleaner.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            UpdateTotals();
        }

        public void OnShown()
        {
            if (AppState.Categories.Any(c => !c.Scanned && !c.Busy)) Refresh();
            UpdateTotals();
        }

        void OnCatChanged(object s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsChecked" || e.PropertyName == "Size" || e.PropertyName == "Scanned")
                Dispatcher.BeginInvoke(new Action(UpdateTotals));
        }

        void UpdateTotals()
        {
            var sel = AppState.Categories.Where(c => c.IsChecked && !c.Locked).ToList();
            long total = sel.Sum(c => c.Size), reg = sel.Where(c => c.IsRegistry).Sum(c => c.Files);
            string amount = Fmt.Size(total) + (reg > 0 ? " + " + Fmt.Plural(reg, "p.regentry") : "");
            TotalText.Text = sel.Count == 0 ? Loc.L("c.nothingsel") : Loc.L("clean.selected", amount);
            StatusText.Text = _busy ? StatusText.Text : sel.Count == 0 ? Loc.L("clean.hint0") : Loc.L("clean.hint1", amount);
            CleanBtn.IsEnabled = !_busy && sel.Count > 0;
            RefreshBtn.IsEnabled = !_busy;
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject && FindParent<CheckBox>((DependencyObject)e.OriginalSource) != null) return;
            var c = ((FrameworkElement)sender).DataContext as CleanCategory;
            if (c != null && c.CanCheck) c.IsChecked = !c.IsChecked;
        }

        static T FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null) { if (d is T) return (T)d; d = System.Windows.Media.VisualTreeHelper.GetParent(d); }
            return null;
        }

        async void Refresh()
        {
            if (_busy) return;
            _busy = true; UpdateTotals();
            StatusText.Text = Loc.L("clean.checkingall");
            foreach (var c in AppState.Categories) { c.Scanned = false; c.Busy = true; }
            await Task.WhenAll(AppState.Categories.Select(c => Cleaner.ScanAsync(c, CancellationToken.None)));
            _busy = false; UpdateTotals();
        }

        void OnRefresh(object s, RoutedEventArgs e) { Refresh(); }

        async void OnClean(object sender, RoutedEventArgs e)
        {
            var sel = AppState.Categories.Where(c => c.IsChecked && !c.Locked).ToList();
            if (sel.Count == 0) return;
            if (sel.Any(c => c.IsRecycleBin))
            {
                if (!Dialogs.Confirm(Loc.L("clean.bin.t"), Loc.L("clean.bin.d"), Loc.L("clean.bin.ok"), true)) return;
            }
            _busy = true; DoneBar.Visibility = Visibility.Collapsed; UpdateTotals();
            long freed = 0, deleted = 0, skipped = 0, regDeleted = 0;
            foreach (var c in sel)
            {
                StatusText.Text = Loc.L("clean.cleaning", c.Title);
                var res = await Cleaner.CleanAsync(new[] { c }, null, CancellationToken.None);
                freed += res.Freed; deleted += res.Deleted; skipped += res.Skipped; regDeleted += res.RegDeleted;
            }
            DoneText.Text = (freed > 0
                ? Loc.L("clean.done", Fmt.Size(freed), Fmt.Plural(deleted, "p.file"))
                  + (skipped > 0 ? " " + Loc.L("clean.skipped", Fmt.Plural(skipped, "p.file")) : "")
                : regDeleted > 0 ? Loc.L("clean.done.reg")
                : Loc.L("clean.done0") + (skipped > 0 ? " " + Loc.L("clean.busy") : ""))
                + (regDeleted > 0 ? " " + Loc.L("clean.reg.done", Fmt.Plural(regDeleted, "p.regentry"), RegCleaner.BackupDir) : "");
            DoneBar.Visibility = Visibility.Visible;
            _busy = false;
            Refresh();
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
