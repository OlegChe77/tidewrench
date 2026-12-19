using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Tidewrench.Core;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Ui.Pages
{
    /// <summary>«Драйверы»: поиск новых драйверов для установленного оборудования через Центр обновления Windows, опись установленных и устройства с ошибками.</summary>
    public partial class DriversPage : UserControl, IPage
    {
        bool _started, _searching;
        string _vendorUrl;

        public DriversPage() { InitializeComponent(); }

        public void OnShown()
        {
            if (_started) return;
            _started = true;
            LoadInstalled();
            Search();
        }

        async void LoadInstalled()
        {
            InstBusy.Visibility = Visibility.Visible;
            try
            {
                var list = await Task.Run(() => Drivers.Installed());
                var probs = await Task.Run(() => HardwareInfo.Problems());
                InstList.ItemsSource = list;
                InstCount.Text = Fmt.Plural(list.Count, "p.driver");
                ProbList.ItemsSource = probs;
                ProbCard.Visibility = probs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                string gpu = await Task.Run(() => HardwareInfo.MainGpuName());
                string url = Drivers.VendorUrl(gpu);
                if (url != null)
                {
                    _vendorUrl = url;
                    VendorBtn.Content = L("drv.vendor.btn", gpu);
                    VendorBox.Visibility = Visibility.Visible;
                }
            }
            catch { }
            InstBusy.Visibility = Visibility.Collapsed;
        }

        void OnSearch(object sender, RoutedEventArgs e) { Search(); }

        async void Search()
        {
            if (_searching) return;
            _searching = true;
            WuBusy.Visibility = Visibility.Visible; WuMsg.Text = ""; WuList.ItemsSource = null;
            WuOpenBtn.Visibility = Visibility.Collapsed; WuSummary.Text = "";
            DriverSearch res;
            try { res = await Task.Run(() => Drivers.SearchWindowsUpdate()); }
            catch (Exception ex) { res = new DriverSearch { Error = L("drv.err.other", ex.GetType().Name) }; }
            WuBusy.Visibility = Visibility.Collapsed;
            if (!res.Ok)
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                WuSummary.Text = L("drv.wu.fail");
                WuMsg.Text = res.Error;
            }
            else if (res.Found.Count == 0)
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "OkBrush");
                WuSummary.Text = L("drv.wu.none");
                WuMsg.Text = L("drv.wu.none.d", Fmt.DateTimeText(DateTime.Now));
            }
            else
            {
                WuSummary.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                WuSummary.Text = L("drv.wu.found", Fmt.Plural(res.Found.Count, "p.driver"));
                WuMsg.Text = L("drv.wu.found.d");
                WuList.ItemsSource = res.Found;
                WuOpenBtn.Visibility = Visibility.Visible;
            }
            _searching = false;
        }

        void OnOpenWu(object sender, RoutedEventArgs e) { Updater.Open("ms-settings:windowsupdate"); }
        void OnOpenOptional(object sender, RoutedEventArgs e) { Updater.Open("ms-settings:windowsupdate-optionalupdates"); }
        void OnVendor(object sender, RoutedEventArgs e) { if (_vendorUrl != null) Updater.Open(_vendorUrl); }
    }
}
