using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Tidewrench.Core;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Ui.Pages
{
    /// <summary>«Драйверы»: всё оборудование с драйвером и BIOS/UEFI, поиск новых версий (Центр обновления Windows, NVIDIA) и установка по кнопке — с подтверждением и точкой восстановления.</summary>
    public partial class DriversPage : UserControl, IPage
    {
        bool _started, _searching, _running;
        List<DriverRow> _rows = new List<DriverRow>();
        FirmwareInfo _fw;
        DriverSearch _last;

        public DriversPage() { InitializeComponent(); }

        public void OnShown()
        {
            if (_started) return;
            _started = true;
            LoadInstalled();
        }

        async void LoadInstalled()
        {
            InstBusy.Visibility = Visibility.Visible;
            try
            {
                var data = await Task.Run(() =>
                {
                    var fw = FirmwareInfo.Read();
                    var rows = Drivers.Platform(fw).Concat(Drivers.Enumerate(true)).ToList();
                    DriverFinder.AttachPages(rows, fw);
                    return Tuple.Create(fw, rows, HardwareInfo.Problems());
                });
                _fw = data.Item1; _rows = data.Item2;
                ShowRows();
                ShowFirmware();
                ProbList.ItemsSource = data.Item3;
                ProbCard.Visibility = data.Item3.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch { }
            InstBusy.Visibility = Visibility.Collapsed;
            Search();
        }

        void ShowRows()
        {
            bool win = ShowWin.IsChecked == true;
            var shown = _rows.Where(r => win || !r.Windows).ToList();
            InstList.ItemsSource = shown;
            int nWin = _rows.Count(r => r.Windows);
            InstCount.Text = Fmt.Plural(shown.Count, "p.device");
            ShowWinText.Text = L("drv.show.win", nWin);
        }

        void OnShowWin(object sender, RoutedEventArgs e) { ShowRows(); }
        void OnShowWinText(object sender, System.Windows.Input.MouseButtonEventArgs e) { ShowWin.IsChecked = ShowWin.IsChecked != true; ShowRows(); }

        // ---------- BIOS / UEFI ----------
        void ShowFirmware()
        {
            var f = _fw; if (f == null) return;
            FwModel.Text = f.Model.Length > 0 ? f.Model : L("hw.unknown");
            var rows = new List<HwRow>();
            if (f.BoardVendor.Length + f.BoardModel.Length > 0) rows.Add(new HwRow { Label = L("drv.fw.board"), Value = (f.BoardVendor + " " + f.BoardModel).Trim() });
            if (f.SystemModel.Length > 0 && f.Model != (f.BoardVendor + " " + f.BoardModel).Trim()) rows.Add(new HwRow { Label = L("drv.fw.pc"), Value = (f.SystemVendor + " " + f.SystemModel).Trim() });
            if (!string.IsNullOrEmpty(f.BiosVendor)) rows.Add(new HwRow { Label = L("drv.fw.vendor"), Value = f.BiosVendor });
            rows.Add(new HwRow { Label = L("drv.fw.ver"), Value = f.VersionLine });
            rows.Add(new HwRow { Label = L("drv.fw.mode"), Value = f.Uefi ? L("hw.uefi") + (f.SecureBoot == "on" ? ", " + L("hw.sb.on") : f.SecureBoot == "off" ? ", " + L("hw.sb.off") : "") : L("hw.legacy") });
            FwRows.ItemsSource = rows;
            if (f.BiosDate.HasValue && f.Old)
            {
                FwSummary.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                FwSummary.Text = L("drv.fw.old", Fmt.Plural(f.AgeYears, "p.year"));
                FwNote.Text = L("drv.fw.note.old");
            }
            else
            {
                FwSummary.SetResourceReference(TextBlock.ForegroundProperty, "OkBrush");
                FwSummary.Text = L("drv.fw.recent");
                FwNote.Text = L("drv.fw.note.ok");
            }
            if (f.Maker != null && Trusted.IsPage(f.Maker.Url)) { FwPageBtn.Content = L("drv.fw.page", f.Maker.Name); FwPageBtn.Visibility = Visibility.Visible; }
            else { FwPageBtn.Visibility = Visibility.Collapsed; FwNote.Text += "\n" + L("drv.fw.nomaker"); }
            FwCopyBtn.Visibility = f.ModelOnly.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void OnFwPage(object sender, RoutedEventArgs e) { if (_fw != null && _fw.Maker != null) Trusted.OpenPage(_fw.Maker.Url); }
        void OnFwCopy(object sender, RoutedEventArgs e)
        {
            if (_fw == null) return;
            try { Clipboard.SetText(_fw.ModelOnly); FwCopyBtn.Content = L("drv.fw.copied"); } catch { }
        }

        void OnRowPage(object sender, RoutedEventArgs e)
        {
            var r = (sender as FrameworkElement).DataContext as DriverRow;
            if (r != null) Trusted.OpenPage(r.PageUrl);
        }

        // ---------- Поиск ----------
        void OnSearch(object sender, RoutedEventArgs e) { Search(); }

        async void Search()
        {
            if (_searching || _running) return;
            _searching = true;
            WuBusy.Visibility = Visibility.Visible; WuMsg.Text = ""; WuSources.Text = ""; WuList.ItemsSource = null;
            WuOpenBtn.Visibility = Visibility.Collapsed; WuAllBtn.Visibility = Visibility.Collapsed; WuSummary.Text = "";
            DriverSearch res;
            var rows = _rows.ToList();
            try { res = await Task.Run(() => DriverFinder.SearchAll(rows)); }
            catch (Exception ex) { res = new DriverSearch { Error = L("drv.err.other", ex.GetType().Name) }; }
            _last = res;
            WuBusy.Visibility = Visibility.Collapsed;
            var src = new List<string>();
            if (res.Ok) src.Add(L("drv.src.wu")); else src.Add(L("drv.src.wu.fail"));
            if (res.Nvidia) src.Add(res.NvidiaError == null ? L("drv.src.nvidia") : L("drv.src.nv.fail"));
            WuSources.Text = L("drv.checked", string.Join(", ", src)) + (res.NvidiaError != null ? "\n" + res.NvidiaError : "");
            int n = res.Found.Count;
            if (!res.Ok && n == 0)
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                WuSummary.Text = L("drv.wu.fail");
                WuMsg.Text = res.Error;
            }
            else if (n == 0)
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "OkBrush");
                WuSummary.Text = L("drv.wu.none");
                WuMsg.Text = L("drv.wu.none.d", Fmt.DateTimeText(DateTime.Now));
            }
            else
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                WuSummary.Text = L("drv.wu.found", Fmt.Plural(n, "p.driver"));
                WuMsg.Text = (res.Ok ? "" : res.Error + "\n") + L("drv.wu.found.d");
                WuList.ItemsSource = res.Found;
                int wu = res.Found.Count(x => x.IsWu && x.CanInstall);
                WuAllBtn.Visibility = wu > 1 ? Visibility.Visible : Visibility.Collapsed;
                WuOpenBtn.Visibility = res.Found.Any(x => x.IsWu) ? Visibility.Visible : Visibility.Collapsed;
            }
            ShowRows();
            _searching = false;
        }

        void OnOpenOptional(object sender, RoutedEventArgs e) { Updater.Open("ms-settings:windowsupdate-optionalupdates"); }
        void OnOpenWu(object sender, RoutedEventArgs e) { Updater.Open("ms-settings:windowsupdate"); }

        void OnItemPage(object sender, RoutedEventArgs e)
        {
            var u = (sender as FrameworkElement).DataContext as DriverUpdate;
            if (u != null) Trusted.OpenPage(u.PageUrl);
        }

        // ---------- Установка ----------
        async void OnItemAction(object sender, RoutedEventArgs e)
        {
            var u = (sender as FrameworkElement).DataContext as DriverUpdate;
            if (u == null || _running || _searching) return;
            if (!u.CanInstall)
            {
                if (u.IsWu || u.IsFirmware || u.EulaPending) Updater.Open("ms-settings:windowsupdate-optionalupdates"); else Trusted.OpenPage(u.PageUrl);
                return;
            }
            await Install(new List<DriverUpdate> { u });
        }

        async void OnInstallAllWu(object sender, RoutedEventArgs e)
        {
            if (_last == null || _running || _searching) return;
            await Install(_last.Found.Where(x => x.IsWu && x.CanInstall).ToList());
        }

        void Progress(string text, int pct = -1)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RunText.Text = text;
                if (pct >= 0) { RunBar.IsIndeterminate = false; RunBar.Value = pct; } else RunBar.IsIndeterminate = true;
            }));
        }

        /// <summary>Установка: права администратора → понятное подтверждение → точка восстановления → скачивание/установка → итог. Ничего не делается молча.</summary>
        async Task Install(List<DriverUpdate> items)
        {
            if (items.Count == 0 || _running) return;
            if (!Cleaner.IsAdmin)
            {
                if (Dialogs.Confirm(L("drv.adm.t"), L("drv.adm.d"), L("drv.adm.ok"), false)) Elevate.Restart();
                return;
            }
            var sb = new StringBuilder();
            foreach (var u in items.Take(8)) sb.AppendLine("• " + u.Title + (u.Size > 0 ? " (" + Fmt.Size(u.Size) + ")" : ""));
            if (items.Count > 8) sb.AppendLine(L("drv.cf.more", items.Count - 8));
            sb.AppendLine();
            bool vendor = items.Any(x => !x.IsWu);
            sb.AppendLine(vendor ? L("drv.cf.vendor", "download.nvidia.com", items[0].Signer ?? "") : L("drv.cf.wu"));
            sb.Append(L("drv.cf.rp"));
            if (!Dialogs.Confirm(items.Count == 1 ? L("drv.cf.t1") : L("drv.cf.t", Fmt.Plural(items.Count, "p.driver")), sb.ToString(), L("drv.cf.ok"), false)) return;

            _running = true; RunBox.Visibility = Visibility.Visible; Progress(L("drv.run.rp"));
            try
            {
                var rp = await Task.Run(() => RestorePoint.Create(L("drv.rp.name")));
                if (rp == RestorePoint.Result.Failed)
                {
                    if (!Dialogs.Confirm(L("drv.rp.fail.t"), L("drv.rp.fail.d"), L("drv.rp.fail.ok"), true)) return;
                }
                var wu = items.Where(x => x.IsWu).ToList();
                if (wu.Count > 0)
                {
                    var ids = wu.Select(x => x.Id).ToList();
                    var o = await Task.Run(() => Drivers.InstallWindowsUpdate(ids, s => Progress(s)));
                    string msg = o.Message + (o.Reboot ? "\n\n" + L("drv.run.reboot") : "");
                    Dialogs.Info(L("drv.run.t"), msg);
                    if (o.Ok) { _running = false; RunBox.Visibility = Visibility.Collapsed; Search(); return; }
                }
                foreach (var u in items.Where(x => !x.IsWu))
                {
                    Progress(L("drv.run.dl.v", u.NewVersion), 0);
                    var cts = new CancellationTokenSource();
                    var d = await Task.Run(() => DriverFinder.DownloadInstaller(u, p => Progress(L("drv.run.dl.v", u.NewVersion) + "  " + p + " %", p), cts.Token));
                    if (d.File == null) { Dialogs.Info(L("drv.run.t"), d.Error); continue; }
                    Progress(L("drv.run.launch"));
                    if (DriverFinder.LaunchInstaller(d.File)) Dialogs.Info(L("drv.run.t"), L("drv.run.launched", u.Title));
                    else Dialogs.Info(L("drv.run.t"), L("drv.run.cancel"));
                }
            }
            catch (Exception ex) { Dialogs.Info(L("drv.run.t"), L("drv.err.other", ex.GetType().Name)); }
            finally { _running = false; RunBox.Visibility = Visibility.Collapsed; }
        }
    }
}
