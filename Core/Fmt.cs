using System;
using System.Globalization;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    /// <summary>Форматирование размеров, чисел, дат и времени под язык интерфейса (Loc.Lang).</summary>
    public static class Fmt
    {
        static CultureInfo C { get { return Loc.Culture; } }

        public static string Size(long bytes)
        {
            var units = L("u.size").Split('|');
            if (bytes < 0) bytes = 0;
            double v = bytes; int u = 0;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            string f = u == 0 ? "0" : (v >= 100 ? "0" : (v >= 10 ? "0.#" : "0.##"));
            return v.ToString(f, C) + " " + units[u];
        }

        public static string Percent(double fraction)
        {
            return (fraction * 100).ToString(fraction >= 0.1 ? "0" : "0.#", C) + "%";
        }

        public static string Count(long n)
        {
            return n.ToString("N0", C);
        }

        /// <summary>Число с десятичной долей по правилам языка: Num(1.5, "0.#") → «1,5» / «1.5».</summary>
        public static string Num(double v, string format) { return v.ToString(format, C); }

        /// <summary>Склонение: 1 файл, 2 файла, 5 файлов. key — ключ вида «p.file» со словами «один|два|много» (в английском — «one|many»).</summary>
        public static string Plural(long n, string key)
        {
            return Count(n) + " " + Word(n, key);
        }

        /// <summary>Только слово без числа.</summary>
        public static string Word(long n, string key)
        {
            var w = L(key).Split('|');
            if (w.Length == 2) return n == 1 ? w[0] : w[1];
            long a = Math.Abs(n) % 100, b = a % 10;
            return (a >= 11 && a <= 19) ? w[2] : b == 1 ? w[0] : (b >= 2 && b <= 4) ? w[1] : w[2];
        }

        public static string Age(DateTime when)
        {
            var d = DateTime.Now - when;
            if (d.TotalDays < 1) return L("age.today");
            if (d.TotalDays < 31) return L("age.ago", Plural((long)d.TotalDays, "p.day"));
            if (d.TotalDays < 365) return L("age.ago", Plural((long)(d.TotalDays / 30.4), "p.month"));
            return L("age.ago", Plural((long)(d.TotalDays / 365.25), "p.year"));
        }

        /// <summary>Наработка диска в часах → «3 месяца», «2 года».</summary>
        public static string PowerOn(long hours)
        {
            if (hours < 48) return L("t.h", hours);
            double days = hours / 24.0;
            if (days < 60) return Plural((long)days, "p.day");
            if (days < 730) return Plural((long)(days / 30.4), "p.month");
            return Plural((long)(days / 365.25), "p.year");
        }

        public static string Date(DateTime d) { return d.ToString(L("fmt.date"), C); }
        public static string DateTimeText(DateTime d) { return d.ToString(L("fmt.datetime"), C); }

        /// <summary>«Понедельник, 5 января» — для шапки.</summary>
        public static string Weekday(DateTime d)
        {
            string s = d.ToString(L("fmt.weekday"), C);
            return char.ToUpper(s[0], C) + s.Substring(1);
        }

        public static string Uptime(TimeSpan t)
        {
            if (t.TotalDays >= 1) return Plural((long)t.TotalDays, "p.day") + " " + L("t.h", t.Hours);
            if (t.TotalHours >= 1) return L("t.hm", t.Hours, t.Minutes);
            return L("t.min", Math.Max(1, t.Minutes));
        }
    }
}
