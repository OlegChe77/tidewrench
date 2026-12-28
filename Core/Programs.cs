using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Tidewrench.Core
{
    /// <summary>Почему программа попала в «системные»: такие по умолчанию скрыты.</summary>
    public enum SysKind { None, Component, Update, Driver, Runtime }

    public sealed class InstalledApp
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public long SizeBytes { get; set; }            // 0 — неизвестно
        public DateTime? Installed { get; set; }
        public string InstallDir { get; set; }         // собственная папка программы (проверенная) или null
        public string IconPath { get; set; }
        public string UninstallString { get; set; }
        public string ProductCode { get; set; }        // {GUID} для Windows Installer
        public string PackageFullName { get; set; }    // приложения Магазина
        public SysKind System { get; set; }
        public bool NoRemove { get; set; }
        public RegistryHive Hive { get; set; }
        public string Key { get; set; }                // раздел в Uninstall (для Store — раздел пакета)

        public bool IsStore { get { return PackageFullName != null; } }
    }

    /// <summary>Где искать программы и их следы. Для настоящей системы — Real(), самопроверка подставляет тестовые папки и разделы.</summary>
    public sealed class ProgramEnv
    {
        public const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        public const string PackagesPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        public List<KeyValuePair<RegistryHive, string>> UninstallKeys = new List<KeyValuePair<RegistryHive, string>>();
        public bool StoreApps;
        public List<string> FolderRoots = new List<string>();      // здесь ищем папки с названием программы
        public List<string> ShortcutDirs = new List<string>();
        public List<KeyValuePair<RegistryHive, string>> SoftwareKeys = new List<KeyValuePair<RegistryHive, string>>();
        public List<KeyValuePair<RegistryHive, string>> RunKeys = new List<KeyValuePair<RegistryHive, string>>();
        public List<KeyValuePair<RegistryHive, string>> AppPathKeys = new List<KeyValuePair<RegistryHive, string>>();
        public RegistryHive ServicesHive = RegistryHive.LocalMachine;
        public string ServicesKey;
        public bool Tasks;
        public List<string> Protected = new List<string>();        // эти папки и всё, что выше них, не предлагаем никогда

        // «Отключить»: папки автозагрузки, где лежит прежнее состояние и чем управлять службами
        public string UserStartupDir, CommonStartupDir;
        public string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        public string LegacyBase = StartupManager.LegacyBase;
        public Func<RegistryHive, string> LegacyFolder = StartupManager.LegacyFolder;
        public bool Legacy = Native.IsLegacyOs;
        public string DisabledFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tidewrench", "disabled.json");
        public ServiceControl ServiceControl = new ServiceControl();

        static KeyValuePair<RegistryHive, string> P(RegistryHive h, string p) { return new KeyValuePair<RegistryHive, string>(h, p); }
        static string Dir(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        public static ProgramEnv Real()
        {
            var e = new ProgramEnv { StoreApps = !Native.IsLegacyOs, Tasks = true, ServicesKey = @"SYSTEM\CurrentControlSet\Services" };
            bool x64 = Environment.Is64BitOperatingSystem;
            e.UninstallKeys.Add(P(RegistryHive.LocalMachine, UninstallPath));
            if (x64) e.UninstallKeys.Add(P(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"));
            e.UninstallKeys.Add(P(RegistryHive.CurrentUser, UninstallPath));
            e.UserStartupDir = Dir(Environment.SpecialFolder.Startup);
            e.CommonStartupDir = Dir(Environment.SpecialFolder.CommonStartup);

            string local = Dir(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Dir(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Dir(Environment.SpecialFolder.ProgramFilesX86);
            foreach (var d in new[] { pf, pf86, Dir(Environment.SpecialFolder.CommonApplicationData), Dir(Environment.SpecialFolder.ApplicationData), local,
                                      Path.Combine(local, "Programs"), local + "Low" })
                if (!string.IsNullOrEmpty(d) && !e.FolderRoots.Contains(d, StringComparer.OrdinalIgnoreCase)) e.FolderRoots.Add(d);

            foreach (var f in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
                if (!string.IsNullOrEmpty(Dir(f))) e.ShortcutDirs.Add(Dir(f));
            e.ShortcutDirs.Add(Path.Combine(Dir(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch"));

            e.SoftwareKeys.Add(P(RegistryHive.CurrentUser, "Software"));
            e.SoftwareKeys.Add(P(RegistryHive.LocalMachine, "Software"));
            if (x64) e.SoftwareKeys.Add(P(RegistryHive.LocalMachine, @"Software\WOW6432Node"));
            foreach (var h in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                e.RunKeys.Add(P(h, @"Software\Microsoft\Windows\CurrentVersion\Run"));
                e.RunKeys.Add(P(h, @"Software\Microsoft\Windows\CurrentVersion\RunOnce"));
                e.AppPathKeys.Add(P(h, @"Software\Microsoft\Windows\CurrentVersion\App Paths"));
            }
            if (x64) e.RunKeys.Add(P(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"));

            string profile = Dir(Environment.SpecialFolder.UserProfile);
            e.Protected.AddRange(new[] { Dir(Environment.SpecialFolder.Windows), pf, pf86, Dir(Environment.SpecialFolder.CommonApplicationData),
                Dir(Environment.SpecialFolder.ApplicationData), local, local + "Low", Path.Combine(local, "Programs"), Path.Combine(local, "Temp"),
                profile, Dir(Environment.SpecialFolder.MyDocuments), Dir(Environment.SpecialFolder.DesktopDirectory), Dir(Environment.SpecialFolder.MyPictures),
                Dir(Environment.SpecialFolder.MyMusic), Dir(Environment.SpecialFolder.MyVideos), Path.Combine(profile, "Downloads"),
                Dir(Environment.SpecialFolder.CommonProgramFiles), Dir(Environment.SpecialFolder.CommonProgramFilesX86), Dir(Environment.SpecialFolder.StartMenu),
                Dir(Environment.SpecialFolder.CommonStartMenu), Dir(Environment.SpecialFolder.Programs), Dir(Environment.SpecialFolder.CommonPrograms) }
                .Where(s => !string.IsNullOrEmpty(s)));
            return e;
        }
    }

    /// <summary>Список установленных программ и запуск их штатного удаления.</summary>
    public static class Programs
    {
        internal static RegistryKey Base(RegistryHive h) { return RegistryKey.OpenBaseKey(h, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default); }

        // ---------- Список ----------

        public static List<InstalledApp> List(ProgramEnv env)
        {
            var res = new List<InstalledApp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in env.UninstallKeys)
            {
                try
                {
                    using (var bk = Base(kv.Key))
                    using (var k = bk.OpenSubKey(kv.Value))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                            try
                            {
                                using (var s = k.OpenSubKey(sub))
                                {
                                    if (s == null) continue;
                                    var a = ReadDesktop(s, sub, kv.Key, kv.Value + "\\" + sub);
                                    if (a == null) continue;
                                    if (!seen.Add(a.Name + "|" + a.Version + "|" + a.UninstallString)) continue;
                                    a.InstallDir = OwnFolder(a, Str(s, "InstallLocation"), env);
                                    res.Add(a);
                                }
                            }
                            catch { }
                    }
                }
                catch { }
            }
            if (env.StoreApps) try { res.AddRange(StoreApps.List()); } catch { }
            return res.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string Str(RegistryKey k, string name) { return (Convert.ToString(k.GetValue(name)) ?? "").Trim().Trim('\0').Trim(); }
        static long Num(RegistryKey k, string name) { try { var v = k.GetValue(name); return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; } }

        static InstalledApp ReadDesktop(RegistryKey k, string sub, RegistryHive hive, string key)
        {
            string name = Str(k, "DisplayName");
            if (name.Length == 0) return null;
            string un = Str(k, "UninstallString");
            bool msi = Num(k, "WindowsInstaller") == 1;
            string code = Regex.IsMatch(sub, @"^\{[0-9A-Fa-f\-]{36}\}$") ? sub : null;
            if (un.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var m = Regex.Match(un, @"\{[0-9A-Fa-f\-]{36}\}");
                if (m.Success) { code = m.Value; msi = true; }
            }
            if (!msi) code = null;
            if (un.Length == 0 && code == null) return null;      // «Программы и компоненты» таких тоже не показывают

            var a = new InstalledApp
            {
                Name = name, Publisher = Str(k, "Publisher"), Version = Str(k, "DisplayVersion"), Hive = hive, Key = key,
                UninstallString = un, ProductCode = code, NoRemove = Num(k, "NoRemove") == 1,
                SizeBytes = Math.Max(0, Num(k, "EstimatedSize")) * 1024,
                Installed = ParseDate(Str(k, "InstallDate"))
            };
            string icon = Str(k, "DisplayIcon");
            if (icon.Length > 0)
            {
                int comma = icon.LastIndexOf(',');
                int n;
                if (comma > 0 && int.TryParse(icon.Substring(comma + 1).Trim(), out n)) icon = icon.Substring(0, comma);
                a.IconPath = Environment.ExpandEnvironmentVariables(icon.Trim().Trim('"'));
            }
            a.System = Classify(name, a.Publisher, Num(k, "SystemComponent") == 1, Str(k, "ParentKeyName"), Str(k, "ReleaseType"));
            return a;
        }

        public static SysKind Classify(string name, string publisher, bool systemComponent, string parent, string releaseType)
        {
            if (parent.Length > 0 || releaseType.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || releaseType.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0
                || Regex.IsMatch(name, @"\bKB\d{6,}\b")) return SysKind.Update;
            if (Regex.IsMatch(name, @"\bdrivers?\b|драйвер|\bchipset\b|чипсет|Management Engine|Serial IO|Rapid Storage|PhysX", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(name, @"driver (booster|updater|genius|easy|max)", RegexOptions.IgnoreCase)) return SysKind.Driver;
            if (Regex.IsMatch(name, @"Visual C\+\+.*(Redistributable|Runtime)|Microsoft \.NET|Microsoft ASP\.NET|Windows Desktop Runtime|WebView2|DirectX|Vulkan Run ?Time|XNA Framework|Visual Studio.*Tools for Office Runtime", RegexOptions.IgnoreCase))
                return SysKind.Runtime;
            return systemComponent ? SysKind.Component : SysKind.None;
        }

        static DateTime? ParseDate(string s)
        {
            DateTime d;
            return DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d.Year > 1990 ? d : (DateTime?)null;
        }

        // ---------- Собственная папка программы ----------

        /// <summary>Путь в обычном виде («C:\a\b», без кавычек и хвостовой черты) или null, если это не полный локальный путь.</summary>
        public static string Normal(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"').Trim());
                if (path.Length < 3 || path[1] != ':' || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
                return Path.GetFullPath(path).TrimEnd('\\');
            }
            catch { return null; }
        }

        /// <summary>path лежит внутри dir (или это он сам).</summary>
        public static bool IsUnder(string path, string dir)
        {
            if (path == null || dir == null) return false;
            return path.Equals(dir, StringComparison.OrdinalIgnoreCase) || path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static readonly HashSet<string> GenericFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Common Files", "Microsoft", "Windows", "bin", "app", "Temp", "Games", "Programs", "Program", "Soft", "Software", "Apps", "Steam", "steamapps", "common", "Portable", "Tools", "System32", "SysWOW64", "Installer" };

        /// <summary>Можно ли считать папку собственной папкой программы appName (не системная, не общая, не корень).</summary>
        public static bool IsOwnFolder(string dir, string appName, ProgramEnv env)
        {
            dir = Normal(dir);
            if (dir == null || dir.Length <= 3) return false;
            string leaf = Path.GetFileName(dir);
            bool named = Names.Match(leaf, Names.Key(appName)) != NameMatch.None;
            if (GenericFolders.Contains(leaf)) return false;
            if (env.Protected.Any(p => IsUnder(Normal(p), dir))) return false;            // сама защищённая папка или то, что выше неё
            string win = Normal(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (IsUnder(dir, win)) return false;
            if (dir.IndexOf("\\Common Files\\", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dir.Count(c => c == '\\') < 2 && !named) return false;                    // D:\Что-то — только если названа как программа
            foreach (var f in new[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyPictures })
                if (IsUnder(dir, Normal(Environment.GetFolderPath(f))) && !named) return false;
            return true;
        }

        static string OwnFolder(InstalledApp a, string location, ProgramEnv env)
        {
            var candidates = new List<string> { Normal(location) };
            foreach (var exe in new[] { a.IconPath, a.ProductCode == null ? CommandFile(a.UninstallString) : null })
            {
                string p = Normal(exe);
                if (p == null) continue;
                string d = Path.GetDirectoryName(p);
                if (d != null && Regex.IsMatch(Path.GetFileName(d), "^_?uninst(all)?$", RegexOptions.IgnoreCase)) d = Path.GetDirectoryName(d);
                if (d == null) continue;
                d = d.TrimEnd('\\');
                // без InstallLocation берём только папку, названную как программа (или лежащую в такой): удалялка бывает общей
                string key = Names.Key(a.Name);
                if (Names.Match(Path.GetFileName(d), key) != NameMatch.None || Names.Match(Path.GetFileName(Path.GetDirectoryName(d) ?? ""), key) != NameMatch.None) candidates.Add(d);
            }
            return candidates.FirstOrDefault(d => d != null && IsOwnFolder(d, a.Name, env));
        }

        // ---------- Удаление ----------

        /// <summary>Файл из командной строки удаления (в том числе путь с пробелами без кавычек).</summary>
        public static string CommandFile(string cmd)
        {
            string file, args;
            return Split(cmd, out file, out args) ? file : null;
        }

        public static bool Split(string cmd, out string file, out string args)
        {
            file = null; args = "";
            if (string.IsNullOrWhiteSpace(cmd)) return false;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int e = cmd.IndexOf('"', 1);
                if (e < 2) return false;
                file = cmd.Substring(1, e - 1); args = cmd.Substring(e + 1).Trim();
                return true;
            }
            var m = Regex.Match(cmd, @"^(.+?\.(exe|cmd|bat|com))(?=$|[\s,])", RegexOptions.IgnoreCase);
            if (m.Success) { file = m.Groups[1].Value; args = cmd.Substring(m.Length).Trim(); return true; }
            int sp = cmd.IndexOf(' ');
            file = sp < 0 ? cmd : cmd.Substring(0, sp); args = sp < 0 ? "" : cmd.Substring(sp + 1).Trim();
            return true;
        }

        /// <summary>Что именно запустить для удаления. null — удалить штатными средствами нечем.</summary>
        public static ProcessStartInfo UninstallCommand(InstalledApp a)
        {
            if (a.IsStore)
            {
                if (!Regex.IsMatch(a.PackageFullName, @"^[A-Za-z0-9._~\-]+$")) return null;
                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                return new ProcessStartInfo(ps, "-NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '" + a.PackageFullName + "'\"")
                { UseShellExecute = false, CreateNoWindow = true };
            }
            // MSI: в UninstallString часто /I (окно «Изменить») — просим удаление явно
            if (a.ProductCode != null)
                return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/x " + a.ProductCode) { UseShellExecute = true };
            string file, args;
            if (!Split(a.UninstallString, out file, out args)) return null;
            if (file.IndexOf('\\') < 0)
            {
                string sys = Path.Combine(Environment.SystemDirectory, file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file : file + ".exe");
                if (!File.Exists(sys)) return null;
                file = sys;
            }
            if (!File.Exists(file)) return null;
            if (file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
                return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c \"\"" + file + "\" " + args + "\"")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(file) };
            return new ProcessStartInfo(file, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file) };
        }

        /// <summary>
        /// Запускает деинсталлятор и ждёт его вместе с порождёнными процессами (многие копируют себя в Temp и сразу выходят).
        /// stop — «не ждать дальше». false — запустить не удалось (или пользователь отказал в UAC).
        /// </summary>
        public static bool RunUninstall(ProcessStartInfo psi, CancellationToken stop)
        {
            if (psi == null) return false;
            var tracked = new HashSet<int>();
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (p == null) return true;
                    tracked.Add(p.Id);
                    int quiet = 0;
                    while (!stop.IsCancellationRequested && quiet < 3)
                    {
                        bool alive = false;
                        var snapshot = Snapshot();
                        for (bool added = true; added; )
                        {
                            added = false;
                            foreach (var e in snapshot)
                                if (tracked.Contains(e.Parent) && !IsBrowser(e.Exe) && tracked.Add(e.Id)) added = true;
                        }
                        alive = snapshot.Any(e => tracked.Contains(e.Id) && !IsBrowser(e.Exe));
                        quiet = alive || !p.HasExitedSafe() ? 0 : quiet + 1;
                        stop.WaitHandle.WaitOne(400);
                    }
                    return true;
                }
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        static bool HasExitedSafe(this Process p) { try { return p.HasExited; } catch { return !Snapshot().Any(e => e.Id == p.Id); } }

        /// <summary>Деинсталляторы любят открыть страницу «почему удалили» или перезапустить проводник — их не ждём.</summary>
        static bool IsBrowser(string exe) { return Regex.IsMatch(exe ?? "", @"^(chrome|firefox|msedge|iexplore|opera|browser|brave|vivaldi|explorer)\.exe$", RegexOptions.IgnoreCase); }

        /// <summary>Программа всё ещё числится установленной (удаление отменили или оно не прошло).</summary>
        public static bool IsStillInstalled(InstalledApp a)
        {
            try
            {
                using (var bk = Base(a.Hive))
                using (var k = bk.OpenSubKey(a.Key))
                    return k != null && (a.IsStore || Str(k, "DisplayName").Length > 0);
            }
            catch { return true; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref PROCESSENTRY32 e);

        struct Proc { public int Id, Parent; public string Exe; }

        static List<Proc> Snapshot()
        {
            var list = new List<Proc>();
            IntPtr h = CreateToolhelp32Snapshot(2, 0);
            if (h == Native.InvalidHandle) return list;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                for (bool ok = Process32FirstW(h, ref e); ok; ok = Process32NextW(h, ref e))
                    list.Add(new Proc { Id = (int)e.th32ProcessID, Parent = (int)e.th32ParentProcessID, Exe = e.szExeFile });
            }
            finally { Native.FindCloseHandle(h); }
            return list;
        }

        // ---------- Размер папки (когда программа его не указала) ----------

        public static long FolderSize(string dir, CancellationToken ct)
        {
            long total = 0; int files = 0;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(dir));
            while (stack.Count > 0 && files < 100000 && !ct.IsCancellationRequested)
            {
                var d = stack.Pop();
                try
                {
                    foreach (var f in d.EnumerateFiles()) { total += f.Length; files++; }
                    foreach (var s in d.EnumerateDirectories()) if ((s.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(s);
                }
                catch { }
            }
            return total;
        }
    }

    /// <summary>Приложения Магазина Windows: из реестра пакетов текущего пользователя и их манифестов (Windows 8 и новее).</summary>
    static class StoreApps
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHLoadIndirectString(string source, StringBuilder buffer, int size, IntPtr reserved);

        static string Indirect(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith("@")) return s;
            var sb = new StringBuilder(1024);
            return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : null;
        }

        public static List<InstalledApp> List()
        {
            var res = new List<InstalledApp>();
            using (var bk = Programs.Base(RegistryHive.CurrentUser))
            using (var k = bk.OpenSubKey(ProgramEnv.PackagesPath))
            {
                if (k == null) return res;
                foreach (var full in k.GetSubKeyNames())
                    try
                    {
                        using (var s = k.OpenSubKey(full))
                        {
                            var a = Read(s, full);
                            if (a != null) res.Add(a);
                        }
                    }
                    catch { }
            }
            return res;
        }

        static InstalledApp Read(RegistryKey k, string full)
        {
            var parts = full.Split('_');                       // Name_Version_Arch_ResourceId_PublisherHash
            string root = Convert.ToString(k.GetValue("PackageRootFolder"));
            if (parts.Length < 5 || string.IsNullOrEmpty(root)) return null;
            var x = XDocument.Load(Path.Combine(root, "AppxManifest.xml")).Root;
            var props = x.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
            if (props == null) return null;
            Func<string, string> prop = n => { var e = props.Elements().FirstOrDefault(c => c.Name.LocalName == n); return e == null ? "" : e.Value.Trim(); };
            if (prop("Framework") == "true" || prop("ResourcePackage") == "true") return null;

            Func<string, string> resolve = v =>
            {
                if (!v.StartsWith("ms-resource:")) return v;
                string res = v.Substring("ms-resource:".Length).TrimStart('/');
                string uri = v.StartsWith("ms-resource://") ? v : "ms-resource://" + parts[0] + "/" + (res.IndexOf('/') >= 0 ? res : "Resources/" + res);
                return Indirect("@{" + full + "?" + uri + "}") ?? "";
            };
            string name = Indirect(Convert.ToString(k.GetValue("DisplayName")));
            if (string.IsNullOrWhiteSpace(name)) name = resolve(prop("DisplayName"));
            if (string.IsNullOrWhiteSpace(name)) name = parts[0];
            string publisher = resolve(prop("PublisherDisplayName"));

            // без значка в «Пуске» это часть Windows или другой программы
            var apps = x.Descendants().Where(e => e.Name.LocalName == "Application").ToList();
            bool visible = apps.Any(ap => !ap.Descendants().Any(e => e.Name.LocalName == "VisualElements" && (string)e.Attribute("AppListEntry") == "none"));
            bool windows = Programs.IsUnder(root.TrimEnd('\\'), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps"))
                || root.IndexOf(@"\Windows\ImmersiveControlPanel", StringComparison.OrdinalIgnoreCase) >= 0;

            var a = new InstalledApp
            {
                Name = name.Trim(), Publisher = publisher, Version = parts[1], PackageFullName = full, Hive = RegistryHive.CurrentUser,
                Key = ProgramEnv.PackagesPath + "\\" + full, System = !visible || windows ? SysKind.Component : SysKind.None, NoRemove = windows,
                InstallDir = root.TrimEnd('\\'), IconPath = Logo(root, prop("Logo"))
            };
            try { a.Installed = Directory.GetCreationTime(root); } catch { }
            return a;
        }

        /// <summary>В манифесте имя без суффикса масштаба («Logo.png»), на диске — «Logo.scale-200.png».</summary>
        static string Logo(string root, string rel)
        {
            try
            {
                if (string.IsNullOrEmpty(rel)) return null;
                string p = Path.Combine(root, rel);
                if (File.Exists(p)) return p;
                string dir = Path.GetDirectoryName(p);
                return Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(p) + ".*" + Path.GetExtension(p)).OrderBy(f => f.Length).FirstOrDefault();
            }
            catch { return null; }
        }
    }
}
