using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace Tidewrench.Core
{
    public enum RegGroup { Apps, Run, Mui, History }

    /// <summary>Что удалить из реестра: значение (Value) или весь раздел (Value == null).</summary>
    public sealed class RegItem
    {
        public RegistryHive Hive;
        public string Key;
        public string Value;
        public int Count = 1;      // сколько записей стоит за пунктом (для раздела — число значений в нём)
        public RegGroup Group;
        public string Title;       // имя программы, значения или раздела истории (RunMRU и т. п.)
        public string DataName;    // для раздела: какое значение показываем в Data ("" — по умолчанию)
        public string Data;        // данные значения как текст
        public string Missing;     // путь, которого нет на диске (почему это мусор); null — история
        public string Missing2;    // вторая пропавшая папка (InstallLocation)

        public string FullKey { get { return (Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + Key; } }
    }

    /// <summary>
    /// Чистка реестра. Удаляем только то, что заведомо мертво: ссылки на файлы, которых нет на локальном диске.
    /// Пути на флешках, сетевых и отключённых дисках не трогаем (диск могли просто вынуть). Перед удалением —
    /// резервная копия .reg (двойной щелчок по ней возвращает всё назад); если копию снять не вышло, раздел не трогаем.
    /// </summary>
    public static class RegCleaner
    {
        const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        const string Uninstall32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
        const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";

        public static string BackupDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tidewrench", "regbackup"); } }

        static RegistryKey Base(RegistryHive h) { return RegistryKey.OpenBaseKey(h, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default); }

        // ---------- Проверка путей ----------

        /// <summary>Путь к файлу из командной строки: "C:\a b\x.exe" -k → C:\a b\x.exe; C:\x\y.exe /s → C:\x\y.exe.</summary>
        public static string ExtractPath(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int e = cmd.IndexOf('"', 1);
                return e > 1 ? cmd.Substring(1, e - 1) : cmd.Trim('"');
            }
            int idx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (idx > 0 && (idx + 4 == cmd.Length || cmd[idx + 4] == ' ' || cmd[idx + 4] == ',')) return cmd.Substring(0, idx + 4);
            return cmd.IndexOf(' ') < 0 ? cmd : null;     // без кавычек и не .exe с аргументами — не гадаем
        }

        /// <summary>true — только если путь полный, лежит на подключённом локальном диске и такого файла/папки нет.</summary>
        public static bool IsMissing(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return false;
                path = path.Trim().TrimEnd('\\');
                if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
                var d = new DriveInfo(path.Substring(0, 3));
                if (d.DriveType != DriveType.Fixed || !d.IsReady) return false;
                // 32-битный процесс видит вместо System32 папку SysWOW64 — смотрим настоящую
                if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
                {
                    string sys = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\System32\\";
                    if (path.StartsWith(sys, StringComparison.OrdinalIgnoreCase))
                        path = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\Sysnative\\" + path.Substring(sys.Length);
                }
                return !File.Exists(path) && !Directory.Exists(path);
            }
            catch { return false; }
        }

        // ---------- Категории ----------

        /// <summary>Записи «Установки и удаления программ» и App Paths, чьих файлов уже нет. HKLM — только с правами администратора.</summary>
        public static List<RegItem> Apps()
        {
            var res = new List<RegItem>();
            var hives = new List<KeyValuePair<RegistryHive, string>> { new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, Uninstall) };
            if (Cleaner.IsAdmin)
            {
                hives.Add(new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, Uninstall));
                if (Environment.Is64BitOperatingSystem) hives.Add(new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, Uninstall32));
            }
            foreach (var h in hives)
                ForEachSubKey(h.Key, h.Value, (name, k) =>
                {
                    if (ToInt(k.GetValue("SystemComponent")) == 1 || ToInt(k.GetValue("WindowsInstaller")) == 1) return;
                    string un = Convert.ToString(k.GetValue("UninstallString"));
                    if (string.IsNullOrWhiteSpace(un) || un.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0) return;
                    if (!IsMissing(ExtractPath(un))) return;
                    string loc = Convert.ToString(k.GetValue("InstallLocation"));
                    string locPath = string.IsNullOrWhiteSpace(loc) ? null : ExtractPath(loc.Contains("\"") ? loc : "\"" + loc.Trim() + "\"");
                    if (locPath != null && !IsMissing(locPath)) return;
                    string title = Convert.ToString(k.GetValue("DisplayName"));
                    res.Add(new RegItem { Group = RegGroup.Apps, Hive = h.Key, Key = h.Value + "\\" + name, Title = string.IsNullOrWhiteSpace(title) ? name : title.Trim(),
                        DataName = "UninstallString", Data = un, Missing = ExtractPath(un), Missing2 = locPath });
                });

            var apHives = new List<RegistryHive> { RegistryHive.CurrentUser };
            if (Cleaner.IsAdmin) apHives.Add(RegistryHive.LocalMachine);
            foreach (var hive in apHives)
                ForEachSubKey(hive, AppPaths, (name, k) =>
                {
                    string exe = Convert.ToString(k.GetValue(""));
                    if (exe.Length > 0 && !exe.Contains("\"")) exe = "\"" + exe.Trim() + "\"";
                    string p = ExtractPath(exe);
                    if (IsMissing(p)) res.Add(new RegItem { Group = RegGroup.Apps, Hive = hive, Key = AppPaths + "\\" + name, Title = name, DataName = "", Data = Convert.ToString(k.GetValue("")), Missing = p });
                });
            return res;
        }

        /// <summary>Кэш имён программ (MuiCache) и пометки совместимости для файлов, которых уже нет. Только HKCU.</summary>
        public static List<RegItem> Mui()
        {
            var res = new List<RegItem>();
            foreach (var key in new[] { @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", @"Software\Microsoft\Windows\ShellNoRoam\MUICache" })
                ForEachValue(RegistryHive.CurrentUser, key, (name, val) =>
                {
                    if (name.StartsWith("@")) return;                    // ресурсы вида @shell32.dll,-123
                    int i = name.LastIndexOf(".exe.", StringComparison.OrdinalIgnoreCase);
                    string p = i > 0 ? name.Substring(0, i + 4) : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : null;
                    if (IsMissing(p)) res.Add(new RegItem { Group = RegGroup.Mui, Hive = RegistryHive.CurrentUser, Key = key, Value = name, Title = name, Data = DataText(val), Missing = p });
                });
            foreach (var key in new[] { @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers" })
                ForEachValue(RegistryHive.CurrentUser, key, (name, val) =>
                {
                    if (IsMissing(name)) res.Add(new RegItem { Group = RegGroup.Mui, Hive = RegistryHive.CurrentUser, Key = key, Value = name, Title = name, Data = DataText(val), Missing = name });
                });
            return res;
        }

        /// <summary>Строки автозагрузки, указывающие на удалённые файлы. HKLM — только с правами администратора.</summary>
        public static List<RegItem> Run()
        {
            var res = new List<RegItem>();
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", once = @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                         run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
            var keys = new List<KeyValuePair<RegistryHive, string>> {
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, run), new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, once) };
            if (Cleaner.IsAdmin)
            {
                keys.Add(new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, run));
                if (Environment.Is64BitOperatingSystem) keys.Add(new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, run32));
            }
            foreach (var kv in keys)
                ForEachValue(kv.Key, kv.Value, (name, val) =>
                {
                    if (name.Length == 0) return;
                    string p = ExtractPath(Convert.ToString(val));
                    if (IsMissing(p)) res.Add(new RegItem { Group = RegGroup.Run, Hive = kv.Key, Key = kv.Value, Value = name, Title = name, Data = DataText(val), Missing = p });
                });
            return res;
        }

        /// <summary>История: «Выполнить», адреса в проводнике, недавние документы, папки в окнах «Открыть/Сохранить». Проводник создаёт разделы заново.</summary>
        public static List<RegItem> History()
        {
            var res = new List<RegItem>();
            foreach (var sub in new[] { "RunMRU", "TypedPaths", "RecentDocs", @"ComDlg32\OpenSavePidlMRU", @"ComDlg32\LastVisitedPidlMRU" })
            {
                string key = Explorer + "\\" + sub;
                try
                {
                    using (var bk = Base(RegistryHive.CurrentUser))
                    using (var k = bk.OpenSubKey(key))
                    {
                        if (k == null) continue;
                        int n = CountValues(k);
                        if (n > 0) res.Add(new RegItem { Group = RegGroup.History, Hive = RegistryHive.CurrentUser, Key = key, Count = n, Title = sub.Substring(sub.LastIndexOf('\\') + 1) });
                    }
                }
                catch { }
            }
            return res;
        }

        /// <summary>Все четыре группы разом.</summary>
        public static List<RegItem> ScanAll()
        {
            var res = new List<RegItem>();
            foreach (var f in new Func<List<RegItem>>[] { Apps, Run, Mui, History })
                try { res.AddRange(f()); } catch { }
            return res;
        }

        /// <summary>Данные значения как текст: строка как есть, число, список через «; », двоичные — «[N B]».</summary>
        static string DataText(object v)
        {
            if (v == null) return "";
            var b = v as byte[]; if (b != null) return "[" + b.Length + " B]";
            var a = v as string[]; if (a != null) return string.Join("; ", a);
            return Convert.ToString(v);
        }

        static int CountValues(RegistryKey k)
        {
            int n = k.GetValueNames().Count(v => v.Length > 0 && !v.StartsWith("MRUList", StringComparison.OrdinalIgnoreCase));
            foreach (var s in k.GetSubKeyNames())
                try { using (var c = k.OpenSubKey(s)) if (c != null) n += CountValues(c); } catch { }
            return n;
        }

        // ---------- Удаление ----------

        /// <summary>Снимает резервную копию затронутых разделов в один .reg и удаляет пункты (те, чей файл появился снова, пропускает). Возвращает число удалённых записей.</summary>
        public static int Clean(List<RegItem> items, out string backupFile)
        {
            backupFile = null;
            if (items == null || items.Count == 0) return 0;
            Directory.CreateDirectory(BackupDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string work = Path.Combine(BackupDir, "tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            var saved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parts = new List<string>();
            int deleted = 0;
            try
            {
                foreach (var g in items.GroupBy(i => (i.Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + i.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string part = Path.Combine(work, parts.Count.ToString("D4") + ".reg");
                    if (!Export(g.Key, part)) continue;          // без копии — не трогаем
                    parts.Add(part); saved.Add(g.Key);
                }
                if (parts.Count == 0) return 0;
                backupFile = Path.Combine(BackupDir, "registry-" + stamp + ".reg");
                Merge(parts, backupFile);

                foreach (var it in items)
                {
                    if (it.Missing != null && !IsMissing(it.Missing)) continue;   // файл вернулся с момента проверки — запись уже не мусор
                    if (!saved.Contains((it.Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + it.Key)) continue;
                    try
                    {
                        using (var bk = Base(it.Hive))
                        {
                            if (it.Value == null) { bk.DeleteSubKeyTree(it.Key, false); deleted += it.Count; }
                            else using (var k = bk.OpenSubKey(it.Key, true)) { if (k != null && k.GetValue(it.Value) != null) { k.DeleteValue(it.Value, false); deleted += it.Count; } }
                        }
                    }
                    catch { }
                }
            }
            finally { try { Directory.Delete(work, true); } catch { } }
            return deleted;
        }

        internal static bool Export(string key, string file)
        {
            return RunReg("export \"" + key + "\" \"" + file + "\" /y") && File.Exists(file) && new FileInfo(file).Length > 0;
        }

        /// <summary>Самая свежая резервная копия или null.</summary>
        public static string LatestBackup()
        {
            try
            {
                if (!Directory.Exists(BackupDir)) return null;
                return new DirectoryInfo(BackupDir).GetFiles("registry-*.reg").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
            }
            catch { return null; }
        }

        /// <summary>Возвращает записи из .reg (reg import). false — не всё записалось (обычно HKLM без прав администратора).</summary>
        public static bool Restore(string file)
        {
            return !string.IsNullOrEmpty(file) && File.Exists(file) && RunReg("import \"" + file + "\"");
        }

        /// <summary>Открывает редактор реестра на разделе: regedit при запуске переходит к LastKey (путь без «Компьютер\» понимает любая локализация); -m — отдельное окно, даже если regedit уже открыт.</summary>
        public static bool OpenInRegedit(RegItem it)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                    k.SetValue("LastKey", ExistingParent(it));
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), "-m") { UseShellExecute = true });
                return true;
            }
            catch { return false; }     // в том числе отказ в UAC
        }

        /// <summary>Ближайший существующий раздел (после удаления сам раздел пропадает — открываем родителя).</summary>
        static string ExistingParent(RegItem it)
        {
            string key = it.Key;
            try
            {
                using (var bk = Base(it.Hive))
                    while (key.Length > 0)
                    {
                        using (var k = bk.OpenSubKey(key)) if (k != null) break;
                        int i = key.LastIndexOf('\\'); key = i > 0 ? key.Substring(0, i) : "";
                    }
            }
            catch { }
            return (it.Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER") + (key.Length > 0 ? "\\" + key : "");
        }

        static bool RunReg(string args)
        {
            try
            {
                args += Environment.Is64BitOperatingSystem ? " /reg:64" : "";
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return false; }
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>reg export пишет UTF-16 с заголовком в каждом файле — склеиваем в один, заголовок оставляем один раз.</summary>
        static void Merge(List<string> parts, string target)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                string t = File.ReadAllText(parts[i], Encoding.Unicode);
                if (i > 0)
                {
                    int nl = t.IndexOf('\n');
                    t = nl >= 0 ? t.Substring(nl + 1) : "";
                }
                sb.Append(t);
                if (!t.EndsWith("\r\n")) sb.Append("\r\n");
            }
            File.WriteAllText(target, sb.ToString(), Encoding.Unicode);
        }

        // ---------- Обход ----------

        static void ForEachSubKey(RegistryHive hive, string path, Action<string, RegistryKey> act)
        {
            try
            {
                using (var bk = Base(hive))
                using (var k = bk.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (var name in k.GetSubKeyNames())
                        try { using (var s = k.OpenSubKey(name)) if (s != null) act(name, s); } catch { }
                }
            }
            catch { }
        }

        static void ForEachValue(RegistryHive hive, string path, Action<string, object> act)
        {
            try
            {
                using (var bk = Base(hive))
                using (var k = bk.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (var name in k.GetValueNames())
                        try { act(name, k.GetValue(name)); } catch { }
                }
            }
            catch { }
        }

        static int ToInt(object o) { try { return o == null ? 0 : Convert.ToInt32(o); } catch { return 0; } }
    }
}
