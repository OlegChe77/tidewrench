using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using Tidewrench.Core;

namespace Tidewrench
{
    public partial class App : Application
    {
        public static Settings Settings = new Settings();
        public static bool IsDark;
        public static string[] Args = new string[0];
        static Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            Args = e.Args;
            DispatcherUnhandledException += (s, ev) =>
            {
                try
                {
                    string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tidewrench");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"), DateTime.Now + "\r\n" + ev.Exception + "\r\n\r\n");
                }
                catch { }
                ev.Handled = true;
            };
            if (Args.Contains("--selftest"))
            {
                SelfTest.Run(ArgValue("--selftest") ?? "selftest.txt");
                Shutdown();
                return;
            }
            if (Args.Contains("--remind"))
            {
                // тихий запуск от планировщика: проверить мусор, при необходимости показать уведомление и выйти
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                base.OnStartup(e);
                Settings = Settings.Load();
                ApplyLanguage(ArgValue("--lang") ?? Settings.Lang);
                RunRemind();
                return;
            }
            bool shot = Args.Contains("--shot");
            if (!shot && !Args.Contains("--elevated"))
            {
                bool created;
                _single = new Mutex(true, "Tidewrench-single-instance", out created);
                if (!created) { Shutdown(); return; }
            }
            base.OnStartup(e);
            UseIconFallback();
            Settings = Settings.Load();
            ApplyLanguage(ArgValue("--lang") ?? Settings.Lang, false);
            string forceTheme = ArgValue("--theme");
            ApplyTheme(forceTheme ?? Settings.Theme);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
        }

        /// <summary>В Windows 7 и 8.1 нет шрифта Segoe MDL2 Assets — значки берутся из встроенного Fonts/TidewrenchIcons.ttf.</summary>
        public static bool UseIconFallback()
        {
            try
            {
                bool force = Args.Contains("--legacy-icons");     // проверить запасные значки на Windows 10/11
                if (!force && System.Windows.Media.Fonts.SystemFontFamilies.Any(f => f.Source == "Segoe MDL2 Assets" || f.Source == "Segoe Fluent Icons")) return false;
                Current.Resources["IconFont"] = IconFallbackFont();
                return true;
            }
            catch { return false; }
        }

        public static System.Windows.Media.FontFamily IconFallbackFont()
        {
            return new System.Windows.Media.FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Tidewrench Icons");
        }

        static async void RunRemind()
        {
            try { await Reminder.RunRemindAsync(); } catch { }
            Current.Shutdown();
        }

        public static string ArgValue(string name)
        {
            for (int i = 0; i < Args.Length - 1; i++) if (Args[i] == name) return Args[i + 1];
            return null;
        }

        public static bool SystemIsDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>mode: system | light | dark</summary>
        public static void ApplyTheme(string mode)
        {
            bool dark = mode == "dark" || (mode != "light" && SystemIsDark());
            IsDark = dark;
            var dicts = Current.Resources.MergedDictionaries;
            var nd = new ResourceDictionary { Source = new Uri("Themes/" + (dark ? "Dark" : "Light") + ".xaml", UriKind.Relative) };
            dicts[0] = nd;
            var win = Current.MainWindow;
            if (win != null)
            {
                var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                if (h != IntPtr.Zero) Native.SetDarkTitleBar(h, dark);
            }
            var h2 = ThemeChanged; if (h2 != null) h2();
        }

        public static event Action ThemeChanged;

        /// <summary>
        /// Язык: ru | en | пусто (как в Windows). Подменяет словарь строк в ресурсах приложения — всё, что в XAML через
        /// {DynamicResource}, обновляется само; страницы с текстами из кода перестраивает MainWindow по событию LanguageChanged.
        /// </summary>
        public static void ApplyLanguage(string setting, bool notify = true)
        {
            string lang = Loc.Resolve(setting);
            var dict = Loc.Set(lang);
            var dicts = Current.Resources.MergedDictionaries;
            int at = -1;
            for (int i = 0; i < dicts.Count; i++) if (dicts[i].Contains("StringsMarker")) at = i;
            if (at >= 0) dicts[at] = dict; else dicts.Add(dict);     // словарь строк — последний, тема остаётся под индексом 0
            System.Threading.Thread.CurrentThread.CurrentCulture = Loc.Culture;
            if (notify) { var h = LanguageChanged; if (h != null) h(); }
        }

        public static event Action LanguageChanged;

        public static System.Windows.Media.Brush Brush(string key)
        {
            return Current.TryFindResource(key) as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Gray;
        }
    }
}
