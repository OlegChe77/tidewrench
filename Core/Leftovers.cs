using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Trace = Tidewrench.Core.Trace;

namespace Tidewrench.Core
{
    public enum TraceKind { Folder, Shortcut, Autorun, Service, Task, Registry }

    /// <summary>Найденный след удалённой программы и почему он считается следом.</summary>
    public sealed class Trace
    {
        public TraceKind Kind { get; set; }
        public string Path { get; set; }       // папка, ярлык, раздел реестра («HKCU\…»), имя службы или задания
        public RegItem Reg { get; set; }       // для реестра и автозагрузки
        public string Why { get; set; }        // ключ строки «tr.why.*»
        public string WhyArg { get; set; }
        public bool Checked { get; set; }      // отмечен заранее только уверенный
        public bool NeedsAdmin { get; set; }
        public long Size { get; set; }

        public bool Locked { get { return NeedsAdmin && !Cleaner.IsAdmin; } }
        public string Reason { get { return WhyArg == null ? Loc.L(Why) : Loc.L(Why, WhyArg); } }
    }

    public enum NameMatch { None, Similar, Exact }

    /// <summary>Сравнение названий программ, папок и разделов: без версий, «x64», знаков и регистра.</summary>
    public static class Names
    {
        public static string Key(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.ToLowerInvariant();
            s = Regex.Replace(s, @"\([^)]*\)|\[[^\]]*\]", " ");
            s = Regex.Replace(s, @"\b(x64|x86|amd64|win64|win32|64[- ]?bit|32[- ]?bit|version|версия)\b", " ");
            s = Regex.Replace(s, @"\bv?\d+(\.\d+)+[a-z]?\b", " ");
            s = Regex.Replace(s, @"\s+(v|-)?\s*\d+\s*$", " ");
            return new string(s.Where(char.IsLetterOrDigit).ToArray());
        }

        /// <summary>Название издателя без «Inc.», «LLC» и т. п.</summary>
        public static string Vendor(string publisher)
        {
            if (string.IsNullOrEmpty(publisher)) return "";
            return Key(Regex.Replace(publisher, @"\b(inc|llc|ltd|limited|gmbh|corporation|corp|co|company|s\.?r\.?o|oy|ab|sas|srl|пао|ооо|ао)\b\.?", " ", RegexOptions.IgnoreCase));
        }

        /// <summary>Номер версии или год в названии: «Camtasia 2025» → 2025, «Blender 5.3» → 5; нет — null.</summary>
        public static string Number(string s)
        {
            var m = Regex.Match(Regex.Replace(s ?? "", @"(?i)\b(x64|x86|amd64|win64|win32|64[- ]?bit|32[- ]?bit)\b", " "), @"(?<![\p{L}\d])v?(\d+)(\.\d+)*[a-z]?(?![\p{L}\d])");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static NameMatch Match(string candidate, string key)
        {
            string c = Key(candidate);
            if (c.Length < 2 || key.Length < 2) return NameMatch.None;
            if (c == key) return NameMatch.Exact;
            if (c.Length >= 5 && key.Length >= 5 && (c.StartsWith(key) || key.StartsWith(c))) return NameMatch.Similar;
            return NameMatch.None;
        }
    }

    /// <summary>
    /// Поиск следов после удаления программы. Отмечаем заранее только то, что точно принадлежит ей; похожее показываем без галочки,
    /// а общие и системные папки и то, чем пользуются оставшиеся программы, не предлагаем совсем.
    /// </summary>
    public static class Leftovers
    {
        /// <summary>Общие папки и разделы: целиком не предлагаем, внутри них ищем только точное название.</summary>
        static readonly HashSet<string> Shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "microsoft", "windows", "windowsnt", "windowsapps", "windowsdefender", "internetexplorer", "commonfiles", "microsoftshared", "referenceassemblies", "packages", "temp", "programs",
          "google", "mozilla", "adobe", "apple", "intel", "nvidia", "amd", "realtek", "classes", "policies", "wow6432node", "clients", "registeredapplications", "odbc", "khronos", "python", "java", "dotnet", "steam" };

        sealed class Ctx
        {
            public InstalledApp App;
            public ProgramEnv Env;
            public string Key, Vendor, Short;      // название; издатель; название без издателя («Google Chrome» → «chrome»)
            public string Dir;                     // собственная папка программы, если её никто не делит
            public List<InstalledApp> Others;
            public bool Forced;
            public List<Trace> Found = new List<Trace>();
        }

        /// <summary>
        /// others — что осталось установленным (свежий список). forced — деинсталлятор не найден или программа системная:
        /// всё показываем без галочек.
        /// </summary>
        public static List<Trace> Scan(InstalledApp app, ProgramEnv env, IEnumerable<InstalledApp> others, bool forced, CancellationToken ct)
        {
            var c = new Ctx { App = app, Env = env, Forced = forced || app.System != SysKind.None, Others = others.Where(o => o.Key != app.Key).ToList() };
            c.Key = Names.Key(app.Name);
            c.Vendor = Names.Vendor(app.Publisher);
            c.Short = c.Vendor.Length > 2 && c.Key.StartsWith(c.Vendor) && c.Key.Length - c.Vendor.Length >= 3 ? c.Key.Substring(c.Vendor.Length) : null;

            if (app.IsStore) { StoreData(c); return c.Found; }

            string dir = app.InstallDir;
            if (dir != null && Programs.IsOwnFolder(dir, app.Name, env) && !c.Others.Any(o => o.InstallDir != null && (Programs.IsUnder(o.InstallDir, dir) || Programs.IsUnder(dir, o.InstallDir))))
                c.Dir = dir;

            foreach (var step in new Action<Ctx>[] { Folders, Shortcuts, Autorun, Services, Tasks, Software })
            {
                if (ct.IsCancellationRequested) break;
                try { step(c); } catch { }
            }
            foreach (var t in c.Found.Where(x => x.Kind == TraceKind.Folder)) t.Size = Programs.FolderSize(t.Path, ct);
            return c.Found.OrderBy(t => t.Kind).ThenByDescending(t => t.Checked).ThenBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Что программа запускает сама: автозагрузка, службы и задания. Только то, что ведёт в её собственную папку, —
        /// по одному названию ничего не берём. Драйверы и RunOnce не трогаем.
        /// </summary>
        public static List<Trace> Active(InstalledApp app, ProgramEnv env, IEnumerable<InstalledApp> others)
        {
            var c = new Ctx { App = app, Env = env, Others = others.Where(o => o.Key != app.Key).ToList(), Dir = OwnDir(app, env, others) };
            if (c.Dir == null) return c.Found;
            foreach (var step in new Action<Ctx>[] { Autorun, StartupFolders, Services, Tasks })
                try { step(c); } catch { }
            c.Found.RemoveAll(t => (t.Kind == TraceKind.Registry) || (t.Kind == TraceKind.Service && t.Why == "tr.why.driver")
                || (t.Reg != null && t.Reg.Key.EndsWith("Once", StringComparison.OrdinalIgnoreCase)));
            return c.Found.OrderBy(t => t.Kind).ThenBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string OwnDir(InstalledApp app, ProgramEnv env, IEnumerable<InstalledApp> others)
        {
            string dir = app.InstallDir;
            bool own = dir != null && Programs.IsOwnFolder(dir, app.Name, env)
                && !others.Any(o => o.Key != app.Key && o.InstallDir != null && (Programs.IsUnder(o.InstallDir, dir) || Programs.IsUnder(dir, o.InstallDir)));
            return own ? dir : null;
        }

        static void StartupFolders(Ctx c)
        {
            var dirs = new[] { c.Env.UserStartupDir, c.Env.CommonStartupDir }.Where(d => d != null && Directory.Exists(d)).ToList();
            if (dirs.Count == 0) return;
            var th = new Thread(() =>
            {
                try
                {
                    Type ws = Type.GetTypeFromProgID("WScript.Shell");
                    object shell = Activator.CreateInstance(ws);
                    foreach (var dir in dirs)
                        foreach (var lnk in Directory.GetFiles(dir, "*.lnk"))
                        {
                            string target = FolderTidy.ResolveTarget(ws, shell, lnk);
                            if (string.IsNullOrEmpty(target) || !Programs.IsUnder(Programs.Normal(target), c.Dir)) continue;
                            Add(c, new Trace { Kind = TraceKind.Autorun, Path = lnk, Why = "tr.why.points", WhyArg = target, Checked = true,
                                NeedsAdmin = dir == c.Env.CommonStartupDir && NeedsAdminPath(lnk) });
                        }
                }
                catch { }
            });
            th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        }

        static void Add(Ctx c, Trace t)
        {
            if (c.Found.Any(x => x.Kind == t.Kind && string.Equals(x.Path, t.Path, StringComparison.OrdinalIgnoreCase)
                                  && (x.Reg == null ? null : x.Reg.Value) == (t.Reg == null ? null : t.Reg.Value))) return;
            if (c.Forced || t.Locked) t.Checked = false;
            c.Found.Add(t);
        }

        /// <summary>Оставшаяся программа с таким же или похожим названием (значит, папка или раздел могут быть её).</summary>
        static InstalledApp Rival(Ctx c, string name, out bool exact)
        {
            exact = false;
            var found = c.Others.FirstOrDefault(o => Names.Match(name, Names.Key(o.Name)) == NameMatch.Exact);
            if (found != null) { exact = true; return found; }
            return c.Others.FirstOrDefault(o => Names.Match(name, Names.Key(o.Name)) == NameMatch.Similar);
        }

        static NameMatch Own(Ctx c, string name)
        {
            var m = Names.Match(name, c.Key);
            if (m != NameMatch.Exact && c.Short != null && Names.Key(name) == c.Short) m = NameMatch.Exact;
            // «Camtasia 2021» — не папка «Camtasia 2025»
            string theirs = Names.Number(name), ours = Names.Number(c.App.Name) ?? Names.Number(c.App.Version);
            if (m == NameMatch.Exact && theirs != null && ours != null && theirs != ours) m = NameMatch.Similar;
            return m;
        }

        static bool NeedsAdminPath(string path)
        {
            foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                                      Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.Windows })
                if (Programs.IsUnder(path, Programs.Normal(Environment.GetFolderPath(f)))) return true;
            return Programs.IsUnder(path, Programs.Normal(Environment.GetEnvironmentVariable("ProgramW6432")));
        }

        static bool IsLink(string dir) { try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; } catch { return true; } }

        static IEnumerable<string> Subdirs(string dir)
        {
            try { return Directory.GetDirectories(dir).Where(d => !IsLink(d)).ToArray(); }
            catch { return new string[0]; }
        }

        // ---------- Папки ----------

        static void Folders(Ctx c)
        {
            if (c.Dir != null && Directory.Exists(c.Dir) && !IsLink(c.Dir) && Recycler.IsRecyclable(c.Dir))
                Add(c, new Trace { Kind = TraceKind.Folder, Path = c.Dir, Why = "tr.why.installdir", Checked = true, NeedsAdmin = NeedsAdminPath(c.Dir) });

            foreach (var root in c.Env.FolderRoots)
                foreach (var d in Subdirs(root))
                {
                    string name = Path.GetFileName(d), key = Names.Key(name);
                    bool shared = Shared.Contains(key), vendor = IsVendor(c, name);
                    if (!shared && !vendor && Own(c, name) != NameMatch.None) Candidate(c, d, name);
                    else if (vendor)
                    {
                        // папку издателя целиком не берём, пока у него есть другие программы, — только то, что внутри названо как эта
                        int before = c.Found.Count;
                        foreach (var inner in Subdirs(d)) if (Own(c, Path.GetFileName(inner)) != NameMatch.None) Candidate(c, inner, Path.GetFileName(inner));
                        if (!shared && c.Found.Count == before && key != c.Key && !VendorInUse(c) && Own(c, name) != NameMatch.None) Candidate(c, d, name);
                        else if (!shared && key == c.Key && !VendorInUse(c)) Candidate(c, d, name);
                    }
                }
        }

        static bool IsVendor(Ctx c, string name) { return c.Vendor.Length > 2 && (Names.Key(name) == c.Vendor || Names.Vendor(name) == c.Vendor); }

        static bool VendorInUse(Ctx c) { return c.Others.Any(o => Names.Vendor(o.Publisher) == c.Vendor); }

        static void Candidate(Ctx c, string dir, string name)
        {
            string full = Programs.Normal(dir);
            if (full == null || !Recycler.IsRecyclable(full) || Shared.Contains(Names.Key(name))) return;
            if (c.Env.Protected.Any(p => Programs.IsUnder(Programs.Normal(p), full))) return;
            if (c.Dir != null && Programs.IsUnder(full, c.Dir)) return;
            if (c.Others.Any(o => o.InstallDir != null && (Programs.IsUnder(o.InstallDir, full) || Programs.IsUnder(full, o.InstallDir)))) return;
            bool exact;
            var rival = Rival(c, name, out exact);
            var match = Own(c, name);
            if (rival != null && exact && match != NameMatch.Exact) return;       // это папка другой программы
            var t = new Trace { Kind = TraceKind.Folder, Path = full, NeedsAdmin = NeedsAdminPath(full) };
            if (rival != null) { t.Why = "tr.why.shared"; t.WhyArg = rival.Name; }
            else if (match == NameMatch.Exact && c.Key.Length >= 3) { t.Why = "tr.why.samename"; t.Checked = true; }
            else t.Why = "tr.why.similar";
            Add(c, t);
        }

        static void StoreData(Ctx c)
        {
            var p = c.App.PackageFullName.Split('_');
            if (p.Length < 5) return;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", p[0] + "_" + p[p.Length - 1]);
            if (Directory.Exists(dir)) Add(c, new Trace { Kind = TraceKind.Folder, Path = dir, Why = "tr.why.storedata", Checked = true, Size = Programs.FolderSize(dir, CancellationToken.None) });
        }

        // ---------- Ярлыки ----------

        static void Shortcuts(Ctx c)
        {
            var dirs = c.Env.ShortcutDirs.Where(Directory.Exists).ToList();
            if (dirs.Count == 0) return;
            Exception error = null;
            var th = new Thread(() =>
            {
                try
                {
                    Type ws = Type.GetTypeFromProgID("WScript.Shell");
                    object shell = Activator.CreateInstance(ws);
                    foreach (var root in dirs) ShortcutTree(c, ws, shell, root, 0);
                }
                catch (Exception e) { error = e; }
            });
            th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
            if (error != null) System.Diagnostics.Debug.WriteLine(error);
        }

        static void ShortcutTree(Ctx c, Type ws, object shell, string dir, int depth)
        {
            if (depth > 4) return;
            foreach (var sub in Subdirs(dir))
            {
                // папка программы в «Пуске»: все ярлыки в ней ведут в удалённую программу или никуда
                if (Own(c, Path.GetFileName(sub)) == NameMatch.Exact && !Shared.Contains(Names.Key(Path.GetFileName(sub))) && OnlyDeadLinks(c, ws, shell, sub))
                    Add(c, new Trace { Kind = TraceKind.Folder, Path = sub, Why = "tr.why.startmenu", Checked = true, NeedsAdmin = NeedsAdminPath(sub) });
                else ShortcutTree(c, ws, shell, sub, depth + 1);
            }
            string[] links;
            try { links = Directory.GetFiles(dir, "*.lnk"); } catch { return; }
            foreach (var lnk in links)
            {
                string target = FolderTidy.ResolveTarget(ws, shell, lnk);
                if (string.IsNullOrEmpty(target)) continue;
                if (c.Dir != null && Programs.IsUnder(Programs.Normal(target), c.Dir))
                    Add(c, new Trace { Kind = TraceKind.Shortcut, Path = lnk, Why = "tr.why.points", WhyArg = target, Checked = true, NeedsAdmin = NeedsAdminPath(lnk) });
                else if (FolderTidy.IsBroken(target) && Own(c, Path.GetFileNameWithoutExtension(lnk)) == NameMatch.Exact)
                    Add(c, new Trace { Kind = TraceKind.Shortcut, Path = lnk, Why = "tr.why.deadlink", WhyArg = target, Checked = true, NeedsAdmin = NeedsAdminPath(lnk) });
            }
        }

        static bool OnlyDeadLinks(Ctx c, Type ws, object shell, string dir)
        {
            string[] files;
            try { files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories); } catch { return false; }
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".url" || Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                if (ext != ".lnk") return false;
                string target = FolderTidy.ResolveTarget(ws, shell, f);
                if (string.IsNullOrEmpty(target)) continue;
                if (c.Dir != null && Programs.IsUnder(Programs.Normal(target), c.Dir)) continue;
                if (!FolderTidy.IsBroken(target) && !IsSystemUninstaller(target)) return false;
            }
            return true;
        }

        static bool IsSystemUninstaller(string target) { return target.EndsWith("\\msiexec.exe", StringComparison.OrdinalIgnoreCase); }

        // ---------- Автозагрузка и App Paths ----------

        /// <summary>Файл из командной строки или значения реестра лежит в папке программы.</summary>
        static bool PointsInside(Ctx c, string command)
        {
            if (c.Dir == null || string.IsNullOrWhiteSpace(command)) return false;
            // путь целиком — для драйверов («…\x.sys» без кавычек, с пробелами)
            return Programs.IsUnder(Programs.Normal(Programs.CommandFile(command)), c.Dir) || Programs.IsUnder(Programs.Normal(command), c.Dir);
        }

        static string FullKey(RegistryHive h, string key) { return (h == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + key; }

        static void Autorun(Ctx c)
        {
            foreach (var kv in c.Env.RunKeys)
                using (var bk = Programs.Base(kv.Key))
                using (var k = bk.OpenSubKey(kv.Value))
                {
                    if (k == null) continue;
                    foreach (var name in k.GetValueNames())
                    {
                        string cmd = Convert.ToString(k.GetValue(name));
                        if (name.Length == 0 || !PointsInside(c, cmd)) continue;
                        Add(c, new Trace { Kind = TraceKind.Autorun, Path = FullKey(kv.Key, kv.Value) + " : " + name, Why = "tr.why.points", WhyArg = cmd, Checked = true,
                            NeedsAdmin = kv.Key == RegistryHive.LocalMachine, Reg = new RegItem { Hive = kv.Key, Key = kv.Value, Value = name } });
                    }
                }
            foreach (var kv in c.Env.AppPathKeys)
                using (var bk = Programs.Base(kv.Key))
                using (var k = bk.OpenSubKey(kv.Value))
                {
                    if (k == null) continue;
                    foreach (var name in k.GetSubKeyNames())
                        using (var s = k.OpenSubKey(name))
                        {
                            if (s == null) continue;
                            string exe = Convert.ToString(s.GetValue(""));
                            if (!PointsInside(c, exe)) continue;
                            Add(c, new Trace { Kind = TraceKind.Registry, Path = FullKey(kv.Key, kv.Value + "\\" + name), Why = "tr.why.points", WhyArg = exe, Checked = true,
                                NeedsAdmin = kv.Key == RegistryHive.LocalMachine, Reg = new RegItem { Hive = kv.Key, Key = kv.Value + "\\" + name } });
                        }
                }
        }

        // ---------- Службы ----------

        static string ServicePath(string image)
        {
            if (string.IsNullOrEmpty(image)) return null;
            if (image.StartsWith(@"\??\")) image = image.Substring(4);
            if (image.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) image = "%SystemRoot%" + image.Substring(11);
            return image;
        }

        static void Services(Ctx c)
        {
            if (c.Dir == null || c.Env.ServicesKey == null) return;
            using (var bk = Programs.Base(c.Env.ServicesHive))
            using (var k = bk.OpenSubKey(c.Env.ServicesKey))
            {
                if (k == null) return;
                foreach (var name in k.GetSubKeyNames())
                    try
                    {
                        using (var s = k.OpenSubKey(name))
                        {
                            if (s == null) continue;
                            string image = ServicePath(Convert.ToString(s.GetValue("ImagePath")));
                            bool inside = PointsInside(c, image);
                            if (!inside)
                                using (var p = s.OpenSubKey("Parameters"))
                                    if (p != null && PointsInside(c, Convert.ToString(p.GetValue("ServiceDll")))) { inside = true; image = Convert.ToString(p.GetValue("ServiceDll")); }
                            if (!inside) continue;
                            int type = s.GetValue("Type") is int ? (int)s.GetValue("Type") : 0;
                            bool service = (type & 0x30) != 0;
                            Add(c, new Trace { Kind = TraceKind.Service, Path = name, Why = service ? "tr.why.points" : "tr.why.driver", WhyArg = image, Checked = service, NeedsAdmin = c.Env.ServicesHive == RegistryHive.LocalMachine });
                        }
                    }
                    catch { }
            }
        }

        // ---------- Задания планировщика ----------

        internal static dynamic Scheduler()
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            s.Connect();
            return s;
        }

        static void Tasks(Ctx c)
        {
            if (c.Dir == null || !c.Env.Tasks) return;
            TaskFolder(c, Scheduler().GetFolder("\\"), 0);
        }

        static void TaskFolder(Ctx c, dynamic folder, int depth)
        {
            foreach (dynamic task in folder.GetTasks(1))
                try
                {
                    foreach (dynamic a in task.Definition.Actions)
                    {
                        if ((int)a.Type != 0) continue;          // только «запустить программу»
                        string exe = Convert.ToString(a.Path);
                        if (!Programs.IsUnder(Programs.Normal(exe), c.Dir)) continue;
                        string path = Convert.ToString(task.Path);
                        Add(c, new Trace { Kind = TraceKind.Task, Path = path, Why = "tr.why.points", WhyArg = exe, Checked = true, NeedsAdmin = !Cleaner.IsAdmin && RunsElevated(task) });
                        break;
                    }
                }
                catch { }
            if (depth > 3) return;
            foreach (dynamic sub in folder.GetFolders(0))
                try { if (!string.Equals((string)sub.Name, "Microsoft", StringComparison.OrdinalIgnoreCase)) TaskFolder(c, sub, depth + 1); }
                catch { }
        }

        static bool RunsElevated(dynamic task)
        {
            try { return (int)task.Definition.Principal.RunLevel == 1; } catch { return true; }
        }

        // ---------- Разделы реестра ----------

        static void Software(Ctx c)
        {
            foreach (var kv in c.Env.SoftwareKeys)
                using (var bk = Programs.Base(kv.Key))
                using (var k = bk.OpenSubKey(kv.Value))
                {
                    if (k == null) continue;
                    foreach (var name in k.GetSubKeyNames())
                    {
                        string key = Names.Key(name);
                        bool shared = Shared.Contains(key), vendor = IsVendor(c, name);
                        if (!shared && Own(c, name) != NameMatch.None && (!vendor || key == c.Key && !VendorInUse(c))) Section(c, kv.Key, kv.Value + "\\" + name, name);
                        else if (vendor)
                            try
                            {
                                using (var v = k.OpenSubKey(name))
                                    if (v != null)
                                        foreach (var inner in v.GetSubKeyNames())
                                            if (Own(c, inner) != NameMatch.None) Section(c, kv.Key, kv.Value + "\\" + name + "\\" + inner, inner);
                            }
                            catch { }
                    }
                }
        }

        static void Section(Ctx c, RegistryHive hive, string key, string name)
        {
            if (Shared.Contains(Names.Key(name))) return;
            bool exact;
            var rival = Rival(c, name, out exact);
            var match = Own(c, name);
            if (rival != null && exact && match != NameMatch.Exact) return;
            var t = new Trace { Kind = TraceKind.Registry, Path = FullKey(hive, key), NeedsAdmin = hive == RegistryHive.LocalMachine, Reg = new RegItem { Hive = hive, Key = key } };
            if (rival != null) { t.Why = "tr.why.shared"; t.WhyArg = rival.Name; }
            else if (match == NameMatch.Exact && c.Key.Length >= 3) { t.Why = "tr.why.samename"; t.Checked = true; }
            else t.Why = "tr.why.similar";
            Add(c, t);
        }

        // ---------- Удаление ----------

        public sealed class CleanResult
        {
            public int Done, Failed;
            public List<string> Recycled = new List<string>();    // что можно вернуть из Корзины
            public string Backup;                                 // .reg с копией разделов
        }

        /// <summary>Удаляет только переданные (отмеченные) следы: файлы — в Корзину, реестр и службы — с копией .reg, задания — с копией .xml.</summary>
        public static CleanResult Clean(IList<Trace> traces, ProgramEnv env)
        {
            var r = new CleanResult();

            foreach (var t in traces.Where(x => x.Kind == TraceKind.Service && !x.Locked))
                if (RemoveService(t.Path)) r.Done++; else r.Failed++;

            foreach (var t in traces.Where(x => x.Kind == TraceKind.Task && !x.Locked))
                if (RemoveTask(t.Path)) r.Done++; else r.Failed++;

            var reg = traces.Where(x => x.Reg != null && !x.Locked).Select(x => x.Reg).ToList();
            if (reg.Count > 0)
            {
                int n = 0;
                try { n = RegCleaner.Clean(reg, out r.Backup); } catch { }
                r.Done += n; r.Failed += Math.Max(0, reg.Count - n);
            }

            // сначала ярлыки, потом папки: вложенное в удаляемую папку уедет вместе с ней
            foreach (var t in traces.Where(x => (x.Kind == TraceKind.Shortcut || x.Kind == TraceKind.Folder) && !x.Locked).OrderBy(x => x.Kind == TraceKind.Folder ? 1 : 0).ThenBy(x => x.Path.Length))
            {
                if (!File.Exists(t.Path) && !Directory.Exists(t.Path)) { r.Done++; continue; }
                if (t.Kind == TraceKind.Folder && env.Protected.Any(p => Programs.IsUnder(Programs.Normal(p), Programs.Normal(t.Path)))) { r.Failed++; continue; }
                bool ok = Recycler.IsRecyclable(t.Path) && (Directory.Exists(t.Path) ? Recycler.DeleteDirectory(t.Path) : Recycler.Delete(t.Path));
                if (ok) { r.Done++; r.Recycled.Add(t.Path); } else r.Failed++;
            }
            return r;
        }

        static bool RemoveService(string name)
        {
            if (!Regex.IsMatch(name, @"^[^\\/""]+$")) return false;
            Directory.CreateDirectory(RegCleaner.BackupDir);
            string bak = Path.Combine(RegCleaner.BackupDir, "service-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".reg");
            if (!RegCleaner.Export(@"HKLM\SYSTEM\CurrentControlSet\Services\" + name, bak)) return false;      // без копии не трогаем
            Sc("stop \"" + name + "\"");
            return Sc("delete \"" + name + "\"") == 0;
        }

        internal static int Sc(string args)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi)) return p.WaitForExit(20000) ? p.ExitCode : -1;
            }
            catch { return -1; }
        }

        static bool RemoveTask(string path)
        {
            try
            {
                int i = path.LastIndexOf('\\');
                dynamic folder = Scheduler().GetFolder(i <= 0 ? "\\" : path.Substring(0, i));
                string name = path.Substring(i + 1);
                dynamic task = folder.GetTask(name);
                Directory.CreateDirectory(RegCleaner.BackupDir);
                File.WriteAllText(Path.Combine(RegCleaner.BackupDir, "task-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".xml"),
                    (string)task.Xml, System.Text.Encoding.Unicode);
                folder.DeleteTask(name, 0);
                return true;
            }
            catch { return false; }
        }
    }
}
