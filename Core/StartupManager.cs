using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Tidewrench.Core
{
    public enum Advice { CanDisable, KeepIt, Protection }

    public sealed class StartupItem
    {
        public string Name;          // ключ в реестре / имя ярлыка
        public string Title;         // понятное название
        public string Publisher;
        public string Command;
        public string ExePath;
        public string Source;        // ключ строки («src.user», «src.folder» …), текст — SourceText
        public string SourceText { get { return Loc.L(Source); } }
        public Advice Advice;
        public bool Enabled;
        public bool StaleOff;        // общую запись «отключили» в HKCU (до 1.2.1 включительно) — это не действовало

        // как найти запись обратно
        public RegistryHive Hive;
        public string KeyPath;       // ...\Run
        public string ApprovedKey;   // ...\StartupApproved\Run | Run32 | StartupFolder
        public string Folder;        // папка автозагрузки (для файла); в Windows 7 отключённый файл лежит в резервной папке
        public string ValueName;     // имя значения (для файла — имя файла)

        public string AdviceText
        {
            get
            {
                switch (Advice)
                {
                    case Advice.KeepIt: return Loc.L("adv.keep");
                    case Advice.Protection: return Loc.L("adv.prot");
                    default: return Loc.L("adv.off");
                }
            }
        }
    }

    /// <summary>Автозагрузка. Отключаем так же, как диспетчер задач (StartupApproved) — всё обратимо.</summary>
    public static class StartupManager
    {
        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32Path = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        // Windows 7 не знает StartupApproved: отключённая запись переносится сюда (в тот же куст), а файл — в резервную папку
        public const string LegacyBase = @"Software\Tidewrench\DisabledStartup\";

        // самопроверка подменяет кусты тестовыми разделами
        public static Func<RegistryHive, RegistryKey> OpenHive = h => RegistryKey.OpenBaseKey(h, RegistryView.Registry64);

        public static bool NeedsAdmin(StartupItem it) { return it.Hive == RegistryHive.LocalMachine && !Cleaner.IsAdmin; }

        public static List<StartupItem> Load()
        {
            var list = new List<StartupItem>();
            AddRegistry(list, RegistryHive.CurrentUser, RunPath, "Run", "src.user");
            AddRegistry(list, RegistryHive.LocalMachine, RunPath, "Run", "src.all");
            AddRegistry(list, RegistryHive.LocalMachine, Run32Path, "Run32", "src.32");
            AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "src.folder");
            AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "src.folderall");
            return list.OrderBy(i => i.Advice == Advice.CanDisable ? 0 : 1).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static void AddRegistry(List<StartupItem> list, RegistryHive hive, string path, string approvedName, string source)
        {
            try
            {
                using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = bk.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (var name in k.GetValueNames())
                    {
                        var cmd = Convert.ToString(k.GetValue(name));
                        if (string.IsNullOrWhiteSpace(cmd)) continue;
                        var it = new StartupItem
                        {
                            Name = name, Command = cmd, Source = source, Hive = hive, KeyPath = path,
                            ApprovedKey = ApprovedBase + approvedName, ValueName = name
                        };
                        Describe(it, name);
                        if (Native.IsLegacyOs) it.Enabled = true; else ReadState(it);
                        list.Add(it);
                    }
                }
                if (Native.IsLegacyOs)
                    using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                    using (var k = bk.OpenSubKey(LegacyBase + approvedName))
                    {
                        if (k == null) return;
                        foreach (var name in k.GetValueNames())
                        {
                            var cmd = Convert.ToString(k.GetValue(name));
                            if (string.IsNullOrWhiteSpace(cmd)) continue;
                            var it = new StartupItem
                            {
                                Name = name, Command = cmd, Source = source, Hive = hive, KeyPath = path,
                                ApprovedKey = ApprovedBase + approvedName, ValueName = name, Enabled = false
                            };
                            Describe(it, name);
                            list.Add(it);
                        }
                    }
            }
            catch { }
        }

        internal static string LegacyFolder(RegistryHive hive)
        {
            var root = hive == RegistryHive.LocalMachine ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.ApplicationData;
            return Path.Combine(Environment.GetFolderPath(root), "Tidewrench", "DisabledStartup", "StartupFolder");
        }

        static void AddFolder(List<StartupItem> list, string folder, string source)
        {
            try
            {
                var hive = folder == Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
                var dirs = new List<string> { folder };
                if (Native.IsLegacyOs) dirs.Add(LegacyFolder(hive));
                foreach (var dir in dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    bool off = dir != folder;
                    foreach (var f in Directory.GetFiles(dir))
                    {
                        string fn = Path.GetFileName(f);
                        if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        var it = new StartupItem
                        {
                            Name = fn, Command = f, Source = source, Hive = hive, Folder = folder,
                            ApprovedKey = ApprovedBase + "StartupFolder", ValueName = fn
                        };
                        Describe(it, Path.GetFileNameWithoutExtension(fn));
                        if (off) it.Enabled = false; else if (Native.IsLegacyOs) it.Enabled = true; else ReadState(it);
                        list.Add(it);
                    }
                }
            }
            catch { }
        }

        static string ExtractExe(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            string p;
            if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); p = e > 1 ? cmd.Substring(1, e - 1) : cmd.Trim('"'); }
            else
            {
                int idx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                p = idx > 0 ? cmd.Substring(0, idx + 4) : cmd.Split(' ')[0];
            }
            return p;
        }

        static readonly string[] SystemWords = { "microsoft", "windows", "intel", "realtek", "nvidia", "advanced micro", "amd", "synaptics", "elan", "logitech", "bluetooth" };
        internal static readonly string[] AvWords = { "kaspersky", "dr.web", "doctor web", "eset", "avast", "avg", "norton", "bitdefender", "malwarebytes", "mcafee", "defender", "securityhealth", "антивирус" };

        static void Describe(StartupItem it, string fallbackName)
        {
            string exe = ExtractExe(it.Command);
            if (exe != null && it.Command.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) exe = null;
            it.ExePath = exe;
            string title = null, pub = null;
            try
            {
                if (exe != null && File.Exists(exe))
                {
                    var vi = FileVersionInfo.GetVersionInfo(exe);
                    title = !string.IsNullOrWhiteSpace(vi.FileDescription) ? vi.FileDescription.Trim() :
                            !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName.Trim() : null;
                    pub = string.IsNullOrWhiteSpace(vi.CompanyName) ? null : vi.CompanyName.Trim();
                }
            }
            catch { }
            if (title == null || title.Length < 3 || title.Equals("Application", StringComparison.OrdinalIgnoreCase)) title = fallbackName;
            it.Title = title; it.Publisher = pub;

            string hay = ((pub ?? "") + " " + (title ?? "") + " " + (it.Command ?? "")).ToLowerInvariant();
            if (AvWords.Any(w => hay.Contains(w))) it.Advice = Advice.Protection;
            else if (SystemWords.Any(w => (pub ?? "").ToLowerInvariant().Contains(w)) && !hay.Contains("onedrive") && !hay.Contains("teams") && !hay.Contains("skype"))
                it.Advice = Advice.KeepIt;
            else it.Advice = Advice.CanDisable;
        }

        /// <summary>Как и диспетчер задач, Windows держит состояние в том же кусте, что и саму запись.</summary>
        public static void ReadState(StartupItem it)
        {
            it.Enabled = ReadApproved(it.Hive, it) ?? true;
            it.StaleOff = it.Enabled && it.Hive == RegistryHive.LocalMachine
                && ReadApproved(RegistryHive.CurrentUser, it) == false && !HasUserTwin(it);
        }

        static bool? ReadApproved(RegistryHive hive, StartupItem it)
        {
            try
            {
                using (var bk = OpenHive(hive))
                using (var k = bk.OpenSubKey(it.ApprovedKey))
                {
                    var v = k == null ? null : k.GetValue(it.ValueName) as byte[];
                    if (v == null || v.Length == 0) return null;
                    return (v[0] & 1) == 0;
                }
            }
            catch { return null; }
        }

        /// <summary>Есть ли у пользователя своя запись с тем же именем — тогда значение в HKCU относится к ней.</summary>
        static bool HasUserTwin(StartupItem it)
        {
            try
            {
                if (it.KeyPath == null)
                    return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), it.ValueName));
                using (var bk = OpenHive(RegistryHive.CurrentUser))
                using (var k = bk.OpenSubKey(it.KeyPath))
                    return k != null && k.GetValue(it.ValueName) != null;
            }
            catch { return true; }
        }

        public static bool SetEnabled(StartupItem it, bool enabled)
        {
            if (Native.IsLegacyOs) return SetEnabledLegacy(it, enabled);
            return WriteState(it, enabled);
        }

        public static bool WriteState(StartupItem it, bool enabled)
        {
            try
            {
                using (var bk = OpenHive(it.Hive))
                using (var k = bk.CreateSubKey(it.ApprovedKey))
                {
                    var data = new byte[12];
                    if (enabled) data[0] = 2;
                    else { data[0] = 3; BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4); }
                    k.SetValue(it.ValueName, data, RegistryValueKind.Binary);
                }
                it.Enabled = enabled;
                it.StaleOff = false;
                if (it.Hive == RegistryHive.LocalMachine && !HasUserTwin(it)) RemoveUserState(it);
                return true;
            }
            catch { return false; }
        }

        static void RemoveUserState(StartupItem it)
        {
            try
            {
                using (var bk = OpenHive(RegistryHive.CurrentUser))
                using (var k = bk.OpenSubKey(it.ApprovedKey, true))
                    if (k != null) k.DeleteValue(it.ValueName, false);
            }
            catch { }
        }

        /// <summary>Windows 7: переносим запись между Run и резервным разделом (или файл между папкой автозагрузки и резервной).</summary>
        static bool SetEnabledLegacy(StartupItem it, bool enabled)
        {
            try
            {
                if (it.KeyPath != null)
                {
                    string backup = LegacyBase + it.ApprovedKey.Substring(ApprovedBase.Length);
                    if (!MoveValue(it.Hive, enabled ? backup : it.KeyPath, enabled ? it.KeyPath : backup, it.ValueName)) return false;
                }
                else
                {
                    string target = Path.Combine(enabled ? it.Folder : LegacyFolder(it.Hive), it.ValueName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target)) return false;
                    File.Move(it.Command, target);
                    it.Command = target;
                }
                it.Enabled = enabled;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Переносит значение реестра из одного раздела в другой (тот же куст, 64-битное представление), сохраняя тип.</summary>
        public static bool MoveValue(RegistryHive hive, string from, string to, string name)
        {
            using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (var src = bk.OpenSubKey(from, true))
            {
                if (src == null) return false;
                object v = src.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return false;
                var kind = src.GetValueKind(name);
                using (var dst = bk.CreateSubKey(to))
                {
                    if (dst.GetValue(name) != null) return false;
                    dst.SetValue(name, v, kind);
                }
                src.DeleteValue(name, false);
                return true;
            }
        }
    }
}
