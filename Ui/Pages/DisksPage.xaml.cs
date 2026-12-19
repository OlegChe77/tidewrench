using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Tidewrench.Core;

namespace Tidewrench.Ui.Pages
{
    public partial class DisksPage : UserControl, IPage
    {
        bool _loading;

        public DisksPage() { InitializeComponent(); }

        public void OnShown() { Load(); }

        async void Load()
        {
            if (_loading) return;
            _loading = true;
            var cached = AppState.Report;
            List<DiskCard> disks = cached != null && cached.Disks.Count > 0 ? cached.Disks : null;
            if (disks == null) { LoadingText.Visibility = Visibility.Visible; disks = await Task.Run(() => DiskHealth.Read()); }
            LoadingText.Visibility = Visibility.Collapsed;
            Cards.ItemsSource = disks;
            NoneText.Visibility = disks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AdminBar.Visibility = disks.Any(d => d.NeedsAdmin) ? Visibility.Visible : Visibility.Collapsed;
            _loading = false;
        }

        void OnElevate(object sender, RoutedEventArgs e) { Elevate.Restart(); }
    }

    /// <summary>Перезапуск программы от имени администратора (после согласия в окне Windows).</summary>
    public static class Elevate
    {
        public static void Restart()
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
