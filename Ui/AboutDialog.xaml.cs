using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Tidewrench.Core;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Ui
{
    public partial class AboutDialog : Window
    {
        /// <summary>Если при проверке нашлась новая версия — главное окно покажет плашку «Обновить».</summary>
        public UpdateInfo Found;

        public AboutDialog()
        {
            InitializeComponent();
            VersionText.Text = L("about.version", Updater.Current.ToString(3));
            SourceInitialized += (s, e) => Native.SetDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle, App.IsDark);
        }

        async void OnCheckUpdate(object sender, RoutedEventArgs e)
        {
            UpdBtn.IsEnabled = false; UpdateText.Text = L("about.checking");
            var info = await Updater.CheckAsync();
            UpdBtn.IsEnabled = true;
            if (info == null) { UpdateText.Text = L("about.latest"); return; }
            Found = info;
            UpdateText.Text = L("about.found", info.Version.ToString(3));
        }

        void OnOpenData(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tidewrench");
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        void OnGitHub(object sender, RoutedEventArgs e) { Updater.Open("https://github.com/" + Updater.Repo); }
        void OnHelp(object sender, RoutedEventArgs e) { Updater.Open(Updater.HelpUrl); }
        void OnContact(object sender, RoutedEventArgs e) { Updater.Open(Updater.ContactUrl); }
        void OnClose(object sender, RoutedEventArgs e) { Close(); }
    }
}
