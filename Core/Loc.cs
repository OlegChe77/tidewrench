using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace Tidewrench.Core
{
    /// <summary>
    /// Язык интерфейса. Тексты лежат в Strings.ru.xaml / Strings.en.xaml (как Themes\Light|Dark.xaml).
    /// В XAML — {DynamicResource ключ} (меняется на лету), в коде — Loc.L("ключ") (в файле: using static Tidewrench.Core.Loc;).
    /// </summary>
    public static class Loc
    {
        public static string Lang = "ru";                                    // ru | en
        public static CultureInfo Culture = new CultureInfo("ru-RU");        // для чисел и дат
        static ResourceDictionary _dict;
        static Dictionary<string, string> _map = new Dictionary<string, string>();   // копия строк: не меняется после создания, поэтому безопасна для фоновых потоков
        public static readonly HashSet<string> Missing = new HashSet<string>();   // ключи, которых не нашлось (для --selftest)

        /// <summary>Язык Windows: русский — ru, всё остальное — en.</summary>
        public static string Detect()
        {
            try { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en"; }
            catch { return "en"; }
        }

        /// <summary>Настройка (ru | en | пусто) → язык: пустое значит «как в Windows».</summary>
        public static string Resolve(string setting)
        {
            return setting == "ru" || setting == "en" ? setting : Detect();
        }

        /// <summary>Подменяет словарь и культуру. Страницы при этом не трогает — это делает App.ApplyLanguage.</summary>
        public static ResourceDictionary Set(string lang)
        {
            Lang = lang == "en" ? "en" : "ru";
            Culture = new CultureInfo(Lang == "en" ? "en-US" : "ru-RU");
            var d = new ResourceDictionary { Source = new Uri("Strings." + Lang + ".xaml", UriKind.Relative) };
            var map = new Dictionary<string, string>();
            foreach (System.Collections.DictionaryEntry e in d) { var s = e.Value as string; if (s != null) map[(string)e.Key] = s; }
            _map = map; _dict = d;
            return d;
        }

        public static ResourceDictionary Dict { get { if (_dict == null) Set(Lang); return _dict; } }

        public static bool Has(string key) { var m = Map; return m.ContainsKey(key); }

        static Dictionary<string, string> Map { get { if (_dict == null) Set(Lang); return _map; } }

        public static string L(string key)
        {
            string s;
            if (!Map.TryGetValue(key, out s)) { lock (Missing) Missing.Add(key); return key; }
            return s;
        }

        public static string L(string key, params object[] args)
        {
            return string.Format(Culture, L(key), args);
        }
    }
}
