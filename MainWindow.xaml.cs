using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tidewrench.Core;
using Tidewrench.Ui;
using Tidewrench.Ui.Pages;

namespace Tidewrench
{
    public partial class MainWindow : Window
    {
        public static MainWindow Instance;
        readonly Dictionary<string, UserControl> _pages = new Dictionary<string, UserControl>();
        readonly Dictionary<string, RadioButton> _nav = new Dictionary<string, RadioButton>();
        string _current;
        UpdateInfo _update;

        public MainWindow()
        {
            Instance = this;
            InitializeComponent();
            _nav["overview"] = NavOverview; _nav["clean"] = NavClean; _nav["disk"] = NavDisk; _nav["large"] = NavLarge; _nav["startup"] = NavStartup;
            _nav["dup"] = NavDup; _nav["tidy"] = NavTidy; _nav["disks"] = NavDisks; _nav["hw"] = NavHw; _nav["drivers"] = NavDrivers; _nav["reg"] = NavReg; _nav["programs"] = NavPrograms;
            VersionText.Text = "v" + Updater.Current.ToString(3);
            DateText.Text = Fmt.Weekday(DateTime.Now);
            App.LanguageChanged += OnLanguageChanged;
            UpdateLangSwitch();
            StatusDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            ThemeSwitch.IsChecked = App.IsDark;
            SourceInitialized += (s, e) => Native.SetDarkTitleBar(new WindowInteropHelper(this).Handle, App.IsDark);
            Loaded += OnLoaded;
        }

        /// <summary>Заголовок страницы в шапке: ключ строки «title.&lt;страница&gt;».</summary>
        static string TitleOf(string key) { return Loc.L("title." + (key ?? "overview")); }
        bool _hasStatus;

        /// <summary>Плашка состояния в шапке (только на «Обзоре»): null — скрыть.</summary>
        public void SetStatus(string text, Level? level)
        {
            _hasStatus = level.HasValue && !string.IsNullOrEmpty(text);
            StatusPill.Visibility = _hasStatus && _current == "overview" ? Visibility.Visible : Visibility.Collapsed;
            if (!_hasStatus) return;
            string k = level == Level.Ok ? "Ok" : level == Level.Warn ? "Warn" : "Bad";
            StatusPill.SetResourceReference(Border.BackgroundProperty, k + "SoftBrush");
            StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, k + "Brush");
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, k + "Brush");
            StatusText.Text = text;
        }

        UserControl Page(string key)
        {
            UserControl p;
            if (_pages.TryGetValue(key, out p)) return p;
            switch (key)
            {
                case "clean": p = new CleanupPage(); break;
                case "reg": p = new RegistryPage(); break;
                case "programs": p = new ProgramsPage(); break;
                case "disk": p = new DiskPage(); break;
                case "large": p = new LargeFilesPage(); break;
                case "startup": p = new StartupPage(); break;
                case "dup": p = new DuplicatesPage(); break;
                case "tidy": p = new TidyPage(); break;
                case "disks": p = new DisksPage(); break;
                case "hw": p = new HardwarePage(); break;
                case "drivers": p = new DriversPage(); break;
                default: p = new OverviewPage(); break;
            }
            _pages[key] = p;
            return p;
        }

        public void GoTo(string key)
        {
            if (!_nav.ContainsKey(key)) key = "overview";
            if (_current == key) return;
            _current = key;
            _nav[key].IsChecked = true;
            PageTitle.Text = TitleOf(key);
            if (key != "overview") StatusPill.Visibility = Visibility.Collapsed;
            else if (_hasStatus) StatusPill.Visibility = Visibility.Visible;
            var page = Page(key);
            Host.Content = page;
            page.Opacity = 0;
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
            var tt = new TranslateTransform(0, 10);
            page.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            var pv = page as IPage; if (pv != null) pv.OnShown();
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            string startPage = App.ArgValue("--page") ?? "overview";
            GoTo(startPage);
            StartMonitor();
            if (App.Args.Contains("--shot")) { RunScreenshotMode(); return; }
            CheckUpdate();
        }

        /// <summary>Живой замер CPU/RAM для графика «Обзора»: пока программа открыта, история копится (до 10 минут).</summary>
        async void StartMonitor()
        {
            var m = LiveMonitor.Instance;
            await System.Threading.Tasks.Task.Run(() => m.Init());
            m.Sample();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LiveMonitor.StepMs) };
            t.Tick += (s, e) => m.Sample();
            t.Start();
        }

        void OnNav(object sender, RoutedEventArgs e)
        {
            var rb = (RadioButton)sender;
            string key = Convert.ToString(rb.CommandParameter);
            if (_current == key) { rb.IsChecked = true; return; }
            GoTo(key);
        }

        // ---------- Тема ----------
        void OnThemeSwitch(object sender, RoutedEventArgs e)
        {
            bool dark = ThemeSwitch.IsChecked == true;
            App.Settings.Theme = dark ? "dark" : "light";
            App.Settings.Save();
            App.ApplyTheme(App.Settings.Theme);
            Native.SetDarkTitleBar(new WindowInteropHelper(this).Handle, dark);
        }

        // ---------- Кнопки автора ----------
        void OnHelp(object sender, RoutedEventArgs e) { Updater.Open(Updater.HelpUrl); }
        void OnContact(object sender, RoutedEventArgs e) { Updater.Open(Updater.ContactUrl); }
        void OnAbout(object sender, RoutedEventArgs e)
        {
            var dlg = new AboutDialog { Owner = this };
            dlg.ShowDialog();
            if (dlg.Found != null)
            {
                _update = dlg.Found;
                ShowUpdateText();
                UpdateBar.Visibility = Visibility.Visible;
            }
        }

        void ShowUpdateText() { UpdateText.Text = Loc.L("upd.avail", _update.Version.ToString(3)); }

        void OnVersionClick(object sender, MouseButtonEventArgs e) { Updater.Open("https://github.com/" + Updater.Repo + "/releases"); }

        // ---------- Обновление ----------
        async void CheckUpdate()
        {
            await System.Threading.Tasks.Task.Delay(2500);
            var info = await Updater.CheckAsync();
            if (info == null) return;
            _update = info;
            ShowUpdateText();
            UpdateBar.Visibility = Visibility.Visible;
        }

        async void OnUpdate(object sender, RoutedEventArgs e)
        {
            if (_update == null) return;
            if (string.IsNullOrEmpty(_update.Url)) { Updater.Open(_update.PageUrl); return; }
            UpdateBtn.IsEnabled = false; UpdateBtn.Content = Loc.L("upd.downloading");
            string err = await Updater.ApplyAsync(_update, p => Dispatcher.Invoke(() => UpdateBtn.Content = Loc.L("upd.downloadingp", p)));
            if (err == null) { UpdateText.Text = Loc.L("upd.installing"); await System.Threading.Tasks.Task.Delay(400); Application.Current.Shutdown(); }
            else { UpdateBtn.IsEnabled = true; UpdateBtn.Content = Loc.L("upd.retry"); UpdateText.Text = err; }
        }

        void OnUpdateClose(object sender, RoutedEventArgs e) { UpdateBar.Visibility = Visibility.Collapsed; }

        // ---------- Язык ----------
        void OnLangSwitch(object sender, RoutedEventArgs e)
        {
            string lang = Convert.ToString(((FrameworkElement)sender).Tag);
            if (lang == Loc.Lang) { UpdateLangSwitch(); return; }
            App.Settings.Lang = lang; App.Settings.Save();
            App.ApplyLanguage(lang);
        }

        void UpdateLangSwitch()
        {
            LangRu.IsChecked = Loc.Lang == "ru"; LangEn.IsChecked = Loc.Lang == "en";
        }

        /// <summary>Строки из XAML ({DynamicResource}) обновились сами; тексты, собранные в коде, — только вместе со страницей, поэтому страницы строим заново.</summary>
        void OnLanguageChanged()
        {
            foreach (var p in _pages.Values) { var d = p as IDetachable; if (d != null) d.Detach(); }
            _pages.Clear();
            DateText.Text = Fmt.Weekday(DateTime.Now);
            UpdateLangSwitch();
            if (_update != null && UpdateBar.Visibility == Visibility.Visible && UpdateBtn.IsEnabled) ShowUpdateText();
            string key = _current ?? "overview";
            _current = null; _hasStatus = false; StatusPill.Visibility = Visibility.Collapsed;
            GoTo(key);
        }

        static ScrollViewer FindScroll(DependencyObject d)
        {
            if (d == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                var sv = c as ScrollViewer; if (sv != null) return sv;
                var r = FindScroll(c); if (r != null) return r;
            }
            return null;
        }

        // ---------- Режим проверки: снимок окна в PNG ----------
        async void RunScreenshotMode()
        {
            string file = App.ArgValue("--shot");
            int wait = 6000; int.TryParse(App.ArgValue("--wait"), out wait); if (wait <= 0) wait = 6000;
            string w = App.ArgValue("--size");
            if (!string.IsNullOrEmpty(w)) { var p = w.Split('x'); Width = double.Parse(p[0]); Height = double.Parse(p[1]); }
            var scan = App.ArgValue("--scan");
            if (scan != null && App.ArgValue("--page") == "dup") { ((DuplicatesPage)Page("dup")).RunFor(scan); scan = null; }
            if (scan != null) { AppState.PendingScanRoot = scan; var dp = Page("disk") as IPage; if (dp != null) dp.OnShown(); }
            // проверка смены языка «на лету»: после загрузки переключаемся на язык из --switch
            string sw = App.ArgValue("--switch");
            if (sw != null) { await System.Threading.Tasks.Task.Delay(Math.Min(wait / 2, 4000)); App.ApplyLanguage(sw); }
            await System.Threading.Tasks.Task.Delay(wait);
            double scroll; if (double.TryParse(App.ArgValue("--scroll"), out scroll) && scroll > 0)      // проверка нижней части страницы
            {
                var sv = FindScroll(Host);
                if (sv != null) { sv.ScrollToVerticalOffset(scroll); await System.Threading.Tasks.Task.Delay(400); }
            }
            UpdateLayout();
            var root = (FrameworkElement)Content;
            double dpi = 96;
            var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, dpi, dpi, PixelFormats.Pbgra32);
            var bgVisual = new DrawingVisual();
            using (var dc = bgVisual.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            rtb.Render(bgVisual);
            rtb.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(file)) enc.Save(fs);
            Application.Current.Shutdown();
        }
    }

    public interface IPage { void OnShown(); }

    /// <summary>Страница, подписанная на статические события: перед выбросом (смена языка) отписывается.</summary>
    public interface IDetachable { void Detach(); }
}
