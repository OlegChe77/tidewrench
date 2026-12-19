using System;
using System.Windows;
using System.Windows.Interop;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    public partial class ConfirmDialog : Window
    {
        public ConfirmDialog(string title, string text, string ok, bool danger, bool showCancel)
        {
            InitializeComponent();
            TitleText.Text = title; BodyText.Text = text; OkBtn.Content = ok;
            if (danger) OkBtn.Style = (Style)FindResource("DangerButton");
            if (!showCancel) CancelBtn.Visibility = Visibility.Collapsed;
            SourceInitialized += (s, e) => Native.SetDarkTitleBar(new WindowInteropHelper(this).Handle, App.IsDark);
        }
        void OnOk(object s, RoutedEventArgs e) { DialogResult = true; }
        void OnCancel(object s, RoutedEventArgs e) { DialogResult = false; }
    }
}
