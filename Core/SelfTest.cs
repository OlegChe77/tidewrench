using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tidewrench.Core
{
    /// <summary>Проверка движка без UI: Tidewrench.exe --selftest out.txt. Работает только в собственной временной папке.</summary>
    public static class SelfTest
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int LhmProbe(HwSnapshot s) { using (var l = new LhmSession()) { var n = l.Read(s); System.Threading.Thread.Sleep(500); return l.Read(s); } }

        /// <summary>Всё — в своей временной папке и своём разделе HKCU; настоящие программы только читаются.</summary>
        static void ProgramsTest(StringBuilder sb, Action<string, bool> check)
        {
            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string root = Path.Combine(Path.GetTempPath(), "tw-prg-" + id), reg = @"Software\Tidewrench-selftest-" + id, taskName = "Tidewrench-selftest-" + id;
            var hkcu = Microsoft.Win32.Registry.CurrentUser;
            var res = new Leftovers.CleanResult();
            try
            {
                Func<string[], string> mk = parts => { var d = Path.Combine(new[] { root }.Concat(parts).ToArray()); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "data.txt"), "x"); return d; };
                string dir = mk(new[] { "pf", "Acme", "Photo Studio" }), exe = Path.Combine(dir, "studio.exe");
                File.WriteAllText(exe, "MZ");
                string exact = mk(new[] { "data", "Acme Photo Studio" }), similar = mk(new[] { "data", "Acme Photo Studio Extras" }), foreign = mk(new[] { "data", "Acme Photo Viewer" }),
                    shared = mk(new[] { "data", "Microsoft", "Windows" }), vendor = mk(new[] { "local", "Acme", "Photo Studio" }), vendorOther = mk(new[] { "local", "Acme", "Viewer" }),
                    other = mk(new[] { "pf", "Acme", "Photo Viewer" }), menu = Path.Combine(root, "menu", "Acme Photo Studio"), desk = Path.Combine(root, "desk");
                Directory.CreateDirectory(menu); Directory.CreateDirectory(desk);
                var sta = new Thread(() =>
                {
                    Type ws = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(ws);
                    foreach (var lnk in new[] { Path.Combine(menu, "Studio.lnk"), Path.Combine(desk, "Studio.lnk") })
                    {
                        object l = ws.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                        l.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, l, new object[] { exe });
                        l.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, l, null);
                    }
                });
                sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join();

                // деинсталлятор-пустышка: сразу выходит, а запись из списка убирает порождённый им процесс (как NSIS и Inno)
                string un = Path.Combine(dir, "uninstall.cmd"), child = Path.Combine(dir, "child.cmd");
                File.WriteAllText(un, "@echo off\r\nstart \"\" /b cmd /c \"%~dp0child.cmd\"\r\nexit /b 0\r\n", Encoding.Default);
                File.WriteAllText(child, "@echo off\r\nping -n 3 127.0.0.1 >nul\r\nreg delete \"HKCU\\" + reg + "\\Uninstall\\studio\" /f >nul\r\n", Encoding.Default);

                Action<string, object[]> set = (key, pairs) =>
                {
                    using (var k = hkcu.CreateSubKey(reg + "\\" + key))
                        for (int i = 0; i < pairs.Length; i += 2) k.SetValue((string)pairs[i], pairs[i + 1]);
                };
                set(@"Uninstall\studio", new object[] { "DisplayName", "Acme Photo Studio 2.5 (x64)", "Publisher", "Acme Inc.", "DisplayVersion", "2.5", "InstallDate", "20260301", "EstimatedSize", 2048,
                    "InstallLocation", dir + "\\", "UninstallString", "\"" + un + "\"" });
                set(@"Uninstall\viewer", new object[] { "DisplayName", "Acme Photo Viewer", "Publisher", "Acme Inc.", "InstallLocation", other, "UninstallString", "\"" + Path.Combine(other, "u.exe") + "\"" });
                set(@"Uninstall\drv", new object[] { "DisplayName", "Acme Chipset Driver", "UninstallString", "x.exe" });
                set(@"Uninstall\hidden", new object[] { "DisplayName", "Acme Core", "SystemComponent", 1, "UninstallString", "x.exe" });
                set(@"Uninstall\noname", new object[] { "UninstallString", "x.exe" });
                set(@"Uninstall\{11111111-2222-3333-4444-555555555555}", new object[] { "DisplayName", "Acme Msi", "WindowsInstaller", 1, "UninstallString", "MsiExec.exe /I{11111111-2222-3333-4444-555555555555}" });
                set(@"Soft\Acme Photo Studio", new object[] { "a", "1" });
                set(@"Soft\Acme\Photo Studio", new object[] { "a", "1" });
                set(@"Soft\Acme\Photo Viewer", new object[] { "a", "1" });
                set(@"Soft\Microsoft", new object[] { "a", "1" });
                set("Run", new object[] { "StudioTray", "\"" + exe + "\" /tray", "Other", @"C:\Windows\explorer.exe" });
                set(@"AppPaths\studio.exe", new object[] { "", exe });
                set(@"Services\AcmeSvc", new object[] { "ImagePath", "\"" + exe + "\" -s", "Type", 16 });
                set(@"Services\AcmeDrv", new object[] { "ImagePath", @"\??\" + Path.Combine(dir, "acme.sys"), "Type", 1 });
                set(@"Services\Other", new object[] { "ImagePath", @"C:\Windows\System32\svchost.exe -k x", "Type", 32 });

                var cu = Microsoft.Win32.RegistryHive.CurrentUser;
                Func<string, System.Collections.Generic.KeyValuePair<Microsoft.Win32.RegistryHive, string>> at = k => new System.Collections.Generic.KeyValuePair<Microsoft.Win32.RegistryHive, string>(cu, reg + "\\" + k);
                var env = new ProgramEnv { ServicesHive = cu, ServicesKey = reg + "\\Services", Tasks = true };
                env.UninstallKeys.Add(at("Uninstall")); env.SoftwareKeys.Add(at("Soft")); env.RunKeys.Add(at("Run")); env.AppPathKeys.Add(at("AppPaths"));
                foreach (var f in new[] { "pf", "data", "local" }) env.FolderRoots.Add(Path.Combine(root, f));
                env.ShortcutDirs.Add(Path.Combine(root, "menu")); env.ShortcutDirs.Add(desk);
                env.Protected.AddRange(env.FolderRoots.Concat(env.ShortcutDirs));

                var apps = Programs.List(env);
                var app = apps.FirstOrDefault(a => a.Name.StartsWith("Acme Photo Studio"));
                check("programs: list reads name, publisher, version, size, date, folder; entries without a name are skipped", apps.Count == 5 && app != null && app.Publisher == "Acme Inc."
                    && app.Version == "2.5" && app.SizeBytes == 2048 * 1024 && app.Installed == new DateTime(2026, 3, 1) && string.Equals(app.InstallDir, dir, StringComparison.OrdinalIgnoreCase));
                check("programs: drivers and system components are marked", apps.First(a => a.Name == "Acme Chipset Driver").System == SysKind.Driver && apps.First(a => a.Name == "Acme Core").System == SysKind.Component
                    && app.System == SysKind.None && Programs.Classify("Microsoft Visual C++ 2015-2022 Redistributable (x64)", "Microsoft", false, "", "") == SysKind.Runtime
                    && Programs.Classify("Security Update (KB5001234)", "Microsoft", false, "", "") == SysKind.Update);
                var msi = Programs.UninstallCommand(apps.First(a => a.Name == "Acme Msi"));
                string cf, ca;
                check("programs: uninstall commands (msiexec /x instead of /I, unquoted path with spaces)", msi.FileName.EndsWith("msiexec.exe") && msi.Arguments == "/x {11111111-2222-3333-4444-555555555555}"
                    && Programs.Split(@"C:\Program Files\A B\unins000.exe /SILENT", out cf, out ca) && cf == @"C:\Program Files\A B\unins000.exe" && ca == "/SILENT"
                    && Programs.UninstallCommand(apps.First(a => a.Name == "Acme Photo Viewer")) == null);

                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), pfReal = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var real = ProgramEnv.Real();
                check("programs: system and shared folders are never a program folder", new[] { @"C:\", win, win + @"\System32", pfReal, pfReal + @"\Common Files\Acme", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs", @"D:\Games", @"\\server\share\app", "app" }
                    .All(d => !Programs.IsOwnFolder(d, "Acme Photo Studio", real)) && Programs.IsOwnFolder(pfReal + @"\Acme\Photo Studio", "Acme Photo Studio", real));

                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool ran = Programs.RunUninstall(Programs.UninstallCommand(app), new CancellationTokenSource(30000).Token);
                check("programs: waits for the uninstaller and the process it leaves behind (" + clock.ElapsedMilliseconds + " ms)", ran && clock.ElapsedMilliseconds >= 1500 && clock.ElapsedMilliseconds < 25000 && !Programs.IsStillInstalled(app));

                var st = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/create /f /tn \"" + taskName + "\" /sc once /st 00:00 /tr \"\\\"" + exe + "\\\"\"") { UseShellExecute = false, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(st)) p.WaitForExit(20000);

                var traces = Leftovers.Scan(app, env, Programs.List(env), false, CancellationToken.None);
                foreach (var t in traces) sb.AppendLine("INFO trace " + t.Kind + (t.Checked ? " [x] " : " [ ] ") + t.Path.Replace(root, "~").Replace(reg, "~") + " (" + t.Why + ")");
                Func<TraceKind, string, Trace> find = (kind, end) => traces.FirstOrDefault(t => t.Kind == kind && t.Path.EndsWith(end, StringComparison.OrdinalIgnoreCase));
                Func<string, Trace> folder = d => traces.FirstOrDefault(t => t.Kind == TraceKind.Folder && string.Equals(t.Path, d, StringComparison.OrdinalIgnoreCase));
                check("traces: install folder, folder named after the program and publisher\\product are ticked", new[] { dir, exact, vendor, menu }.All(d => folder(d) != null && folder(d).Checked));
                check("traces: similar name is shown without a tick", folder(similar) != null && !folder(similar).Checked);
                check("traces: other program's, shared and root folders are not offered", folder(foreign) == null && folder(other) == null && folder(vendorOther) == null
                    && !traces.Any(t => t.Path.IndexOf("\\Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) && env.Protected.All(d => folder(d) == null));
                check("traces: desktop shortcut and startup entry that point into the folder", find(TraceKind.Shortcut, @"desk\Studio.lnk") != null && find(TraceKind.Autorun, ": StudioTray") != null && !traces.Any(t => t.Path.EndsWith(": Other")));
                check("traces: service ticked, driver not, foreign service not offered", find(TraceKind.Service, "AcmeSvc") != null && (find(TraceKind.Service, "AcmeSvc").Checked || !Cleaner.IsAdmin)
                    && find(TraceKind.Service, "AcmeDrv") != null && !find(TraceKind.Service, "AcmeDrv").Checked && find(TraceKind.Service, "Other") == null);
                check("traces: scheduled task is found", find(TraceKind.Task, taskName) != null);
                check("traces: registry keys of the program, not of the other one", find(TraceKind.Registry, @"Soft\Acme Photo Studio") != null && find(TraceKind.Registry, @"Soft\Acme\Photo Studio") != null
                    && find(TraceKind.Registry, @"AppPaths\studio.exe") != null && find(TraceKind.Registry, "Photo Viewer") == null && find(TraceKind.Registry, @"\Microsoft") == null && find(TraceKind.Registry, @"Soft\Acme") == null);
                var forced = Leftovers.Scan(app, env, Programs.List(env), true, CancellationToken.None);
                check("traces: nothing is ticked when the uninstaller is missing", forced.Count > 0 && forced.All(t => !t.Checked));

                var chosen = traces.Where(t => t.Checked && t.Kind != TraceKind.Service).ToList();
                var th = new Thread(() => res = Leftovers.Clean(chosen, env));
                th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
                sb.AppendLine("INFO trace clean: done " + res.Done + ", failed " + res.Failed);
                check("traces: ticked folders and shortcuts go, unticked and foreign stay", res.Failed == 0 && !Directory.Exists(dir) && !Directory.Exists(exact) && !Directory.Exists(menu)
                    && !File.Exists(Path.Combine(desk, "Studio.lnk")) && Directory.Exists(similar) && Directory.Exists(foreign) && Directory.Exists(other) && Directory.Exists(shared));
                using (var k = hkcu.OpenSubKey(reg + "\\Run"))
                    check("traces: registry entries removed with a .reg backup, neighbours kept", k.GetValue("StudioTray") == null && k.GetValue("Other") != null && hkcu.OpenSubKey(reg + @"\Soft\Acme Photo Studio") == null
                        && hkcu.OpenSubKey(reg + @"\Soft\Acme\Photo Viewer") != null && res.Backup != null && File.Exists(res.Backup));
                check("traces: registry comes back from the backup", RegCleaner.Restore(res.Backup) && hkcu.OpenSubKey(reg + @"\Soft\Acme Photo Studio") != null);
                check("traces: folder comes back from the recycle bin", Recycler.Restore(new[] { exact }) == 1 && File.Exists(Path.Combine(exact, "data.txt")));
                check("traces: the task is gone", Leftovers.Scan(app, env, Programs.List(env), false, CancellationToken.None).All(t => t.Kind != TraceKind.Task));

                // настоящий список — только чтение
                var all = Programs.List(real);
                sb.AppendLine("INFO programs installed: " + all.Count + " (system " + all.Count(a => a.System != SysKind.None) + ", store " + all.Count(a => a.IsStore)
                    + ", with folder " + all.Count(a => a.InstallDir != null) + ", removable " + all.Count(a => Programs.UninstallCommand(a) != null) + ")");
                check("programs: the real list is read and every program folder is safe", all.Count > 0 && all.All(a => a.InstallDir == null || a.IsStore || Programs.IsOwnFolder(a.InstallDir, a.Name, real)));
                foreach (var a in all.Where(a => a.System == SysKind.None && !a.IsStore).Take(12))
                    sb.AppendLine("INFO program: " + a.Name + " | " + a.InstallDir + " | would-be traces: "
                        + string.Join("; ", Leftovers.Scan(a, real, all, false, CancellationToken.None).Select(t => (t.Checked ? "[x] " : "[ ] ") + t.Path)));
            }
            finally
            {
                try { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/delete /f /tn \"" + taskName + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(20000); } catch { }
                try { hkcu.DeleteSubKeyTree(reg, false); } catch { }
                try { Directory.Delete(root, true); } catch { }
                try { if (res.Backup != null) File.Delete(res.Backup); } catch { }
                try { foreach (var f in Directory.GetFiles(RegCleaner.BackupDir, "task-*-" + taskName + ".xml")) File.Delete(f); } catch { }
            }
        }

        /// <summary>Службы только в памяти: настоящих самопроверка не касается.</summary>
        sealed class FakeServices : ServiceControl
        {
            public sealed class Svc { public int Start; public bool Delayed, Running; }
            public readonly System.Collections.Generic.Dictionary<string, Svc> All = new System.Collections.Generic.Dictionary<string, Svc>();
            public override bool Read(ProgramEnv env, string name, out int start, out bool delayed, out bool running)
            {
                Svc s; bool ok = All.TryGetValue(name, out s);
                start = ok ? s.Start : 0; delayed = ok && s.Delayed; running = ok && s.Running;
                return ok;
            }
            public override bool SetStart(string name, int start, bool delayed) { All[name].Start = start; All[name].Delayed = delayed; return true; }
            public override bool Stop(string name) { All[name].Running = false; return true; }
            public override bool Start(string name) { All[name].Running = true; return true; }
        }

        /// <summary>«Отключить» и «Включить»: выдуманная программа, свои папки, раздел HKCU, задание и службы в памяти.</summary>
        static void DisableTest(StringBuilder sb, Action<string, bool> check)
        {
            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string root = Path.Combine(Path.GetTempPath(), "tw-off-" + id), reg = @"Software\Tidewrench-selftest-off-" + id, taskName = "Tidewrench-selftest-off-" + id;
            var hkcu = Microsoft.Win32.Registry.CurrentUser;
            var cu = Microsoft.Win32.RegistryHive.CurrentUser;
            try
            {
                string dir = Path.Combine(root, "pf", "Acme Player"), otherDir = Path.Combine(root, "pf", "Acme Viewer"), startup = Path.Combine(root, "startup");
                foreach (var d in new[] { dir, otherDir, startup }) Directory.CreateDirectory(d);
                string exe = Path.Combine(dir, "player.exe"), otherExe = Path.Combine(otherDir, "viewer.exe"), lnk = Path.Combine(startup, "Player helper.lnk"), foreignLnk = Path.Combine(startup, "Viewer.lnk");
                File.WriteAllText(exe, "MZ"); File.WriteAllText(otherExe, "MZ");
                var sta = new Thread(() =>
                {
                    Type ws = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(ws);
                    foreach (var pair in new[] { new[] { lnk, exe }, new[] { foreignLnk, otherExe } })
                    {
                        object l = ws.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { pair[0] });
                        l.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, l, new object[] { pair[1] });
                        l.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, l, null);
                    }
                });
                sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join();

                Action<string, object[]> set = (key, pairs) =>
                {
                    using (var k = hkcu.CreateSubKey(reg + "\\" + key))
                        for (int i = 0; i < pairs.Length; i += 2) k.SetValue((string)pairs[i], pairs[i + 1]);
                };
                Func<string, string, object> get = (key, name) => { using (var k = hkcu.OpenSubKey(reg + "\\" + key)) return k == null ? null : k.GetValue(name); };
                string cmd = "\"" + exe + "\" /tray";
                set("Run", new object[] { "PlayerTray", cmd, "PlayerOff", "\"" + exe + "\" /old", "Viewer", otherExe });
                set("RunOnce", new object[] { "PlayerSetup", cmd });
                var offBytes = new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 };
                set(@"Approved\Run", new object[] { "PlayerOff", offBytes });
                var onBytes = new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                set(@"Approved\StartupFolder", new object[] { "Player helper.lnk", onBytes });
                set(@"Services\AcmeSvc", new object[] { "ImagePath", "\"" + exe + "\" -s", "Type", 16 });
                set(@"Services\AcmeIdle", new object[] { "ImagePath", "\"" + exe + "\" -i", "Type", 16 });
                set(@"Services\AcmeDrv", new object[] { "ImagePath", @"\??\" + Path.Combine(dir, "a.sys"), "Type", 1 });
                set(@"Services\ViewerSvc", new object[] { "ImagePath", "\"" + otherExe + "\"", "Type", 16 });
                var svc = new FakeServices();
                svc.All["AcmeSvc"] = new FakeServices.Svc { Start = 2, Delayed = true, Running = true };
                svc.All["AcmeIdle"] = new FakeServices.Svc { Start = 4 };
                svc.All["AcmeDrv"] = new FakeServices.Svc { Start = 3 };
                svc.All["ViewerSvc"] = new FakeServices.Svc { Start = 2, Running = true };

                Func<ProgramEnv> newEnv = () =>
                {
                    var e = new ProgramEnv { ServicesHive = cu, ServicesKey = reg + "\\Services", Tasks = true, ServiceControl = svc, Legacy = false,
                        UserStartupDir = startup, CommonStartupDir = Path.Combine(root, "startup-all"), ApprovedBase = reg + @"\Approved\", LegacyBase = reg + @"\Legacy\",
                        LegacyFolder = h => Path.Combine(root, "kept"), DisabledFile = Path.Combine(root, "state", "disabled.json") };
                    foreach (var k in new[] { "Run", "RunOnce" }) e.RunKeys.Add(new System.Collections.Generic.KeyValuePair<Microsoft.Win32.RegistryHive, string>(cu, reg + "\\" + k));
                    return e;
                };
                var st = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/create /f /tn \"" + taskName + "\" /sc once /st 00:00 /tr \"\\\"" + exe + "\\\"\"") { UseShellExecute = false, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(st)) p.WaitForExit(20000);
                Func<bool> taskOn = () => (bool)Leftovers.Scheduler().GetFolder("\\").GetTask(taskName).Enabled;

                var app = new InstalledApp { Name = "Acme Player", Key = "player", Hive = cu, InstallDir = dir };
                var viewer = new InstalledApp { Name = "Acme Viewer", Key = "viewer", Hive = cu, InstallDir = otherDir };
                var others = new[] { app, viewer };
                var env = newEnv();
                var found = Disabler.Find(app, env, others);
                foreach (var t in found) sb.AppendLine("INFO off " + t.Kind + " " + t.Path.Replace(root, "~").Replace(reg, "~"));
                Func<string, bool> has = end => found.Any(t => t.Path.EndsWith(end, StringComparison.OrdinalIgnoreCase));
                check("disable: finds only the program's active startup entries, shortcut, service and task", found.Count == 4 && has(": PlayerTray") && has("Player helper.lnk") && has("AcmeSvc") && has(taskName)
                    && found.All(t => t.Checked));
                check("disable: nothing for a system component, a shared or an unknown folder",
                    Disabler.Find(new InstalledApp { Name = "Acme Player", Key = "player", Hive = cu, InstallDir = dir, System = SysKind.Component }, env, others).Count == 0
                    && Disabler.Find(app, env, new[] { app, new InstalledApp { Key = "x", Name = "Acme Plugin", InstallDir = Path.Combine(dir, "plugin") } }).Count == 0
                    && !Disabler.CanDisable(new InstalledApp { Name = "Acme Player" }));

                var res = Disabler.Disable(app, found, env);
                var tray = get(@"Approved\Run", "PlayerTray") as byte[];
                var help = get(@"Approved\StartupFolder", "Player helper.lnk") as byte[];
                check("disable: startup entry and shortcut are switched off like Task Manager does, the command stays", res.Done == 4 && res.Failed == 0 && tray != null && tray[0] == 3 && help != null && help[0] == 3
                    && (string)get("Run", "PlayerTray") == cmd && File.Exists(lnk));
                check("disable: service stopped and disabled, task disabled", svc.All["AcmeSvc"].Start == 4 && !svc.All["AcmeSvc"].Running && !taskOn());
                check("disable: foreign service, driver and RunOnce are untouched", svc.All["ViewerSvc"].Running && svc.All["ViewerSvc"].Start == 2 && svc.All["AcmeDrv"].Start == 3
                    && get(@"Approved\Run", "PlayerSetup") == null && get(@"Approved\Run", "Viewer") == null);
                check("disable: a second search finds nothing left", Disabler.Find(app, env, others).Count == 0);
                Disabler.Disable(app, found, env);      // повторное нажатие не должно запомнить «отключено» как прежнее состояние

                env = newEnv();      // «перезапуск программы»: всё берётся из файла
                var saved = Disabler.Load(env);
                check("disable: previous state is on disk (" + (saved.Count == 1 ? saved[0].Items.Count : 0) + " items)", saved.Count == 1 && saved[0].Is(app) && saved[0].Items.Count == 4);
                var back = Disabler.Restore(saved[0], env);
                check("enable: startup entries return to exactly what they were", back.Done == 4 && back.Failed == 0 && get(@"Approved\Run", "PlayerTray") == null
                    && ((byte[])get(@"Approved\StartupFolder", "Player helper.lnk")).SequenceEqual(onBytes) && ((byte[])get(@"Approved\Run", "PlayerOff")).SequenceEqual(offBytes));
                check("enable: service start type and running state, task are back", svc.All["AcmeSvc"].Start == 2 && svc.All["AcmeSvc"].Delayed && svc.All["AcmeSvc"].Running && taskOn() && Disabler.Load(env).Count == 0);

                env = newEnv(); env.Legacy = true; env.Tasks = false;
                var old = Disabler.Find(app, env, others).Where(t => t.Kind == TraceKind.Autorun && !t.Path.EndsWith(": PlayerOff")).ToList();
                Disabler.Disable(app, old, env);
                check("win7: disable moves the Run value and the startup shortcut aside", old.Count == 2 && get("Run", "PlayerTray") == null && (string)get(@"Legacy\Run", "PlayerTray") == cmd
                    && !File.Exists(lnk) && File.Exists(Path.Combine(root, "kept", "Player helper.lnk")) && File.Exists(foreignLnk));
                Disabler.Restore(Disabler.Load(env)[0], env);
                check("win7: enable puts them back", (string)get("Run", "PlayerTray") == cmd && get(@"Legacy\Run", "PlayerTray") == null && File.Exists(lnk) && Disabler.Load(env).Count == 0);

                env = newEnv(); env.Tasks = false;
                Disabler.Disable(app, Disabler.Find(app, env, others).Where(t => t.Kind == TraceKind.Service).ToList(), env);
                svc.All.Remove("AcmeSvc");
                Disabler.Restore(Disabler.Load(env)[0], env);
                check("enable: a service that no longer exists is forgotten", Disabler.Load(env).Count == 0);
                File.WriteAllText(env.DisabledFile, "{ broken");
                check("disable: an unreadable state file is kept aside", Disabler.Load(env).Count == 0 && File.Exists(env.DisabledFile + ".bad"));

                // настоящая система — только чтение: ничего не отключаем
                var real = ProgramEnv.Real();
                int start; bool delayed, running;
                check("disable: a real service is read correctly", real.ServiceControl.Read(real, "EventLog", out start, out delayed, out running) && start == 2 && running);
                var all = Programs.List(real);
                foreach (var a in all.Where(Disabler.CanDisable))
                {
                    var f = Disabler.Find(a, real, all);
                    if (f.Count > 0) sb.AppendLine("INFO would disable: " + a.Name + " | " + string.Join("; ", f.Select(t => t.Kind + " " + t.Path)));
                }
            }
            finally
            {
                try { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/delete /f /tn \"" + taskName + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(20000); } catch { }
                try { hkcu.DeleteSubKeyTree(reg, false); } catch { }
                try { Directory.Delete(root, true); } catch { }
            }
        }

        public static void Run(string outFile)
        {
            var sb = new StringBuilder();
            bool ok = true;
            Action<string, bool> check = (name, pass) => { sb.AppendLine((pass ? "PASS " : "FAIL ") + name); if (!pass) ok = false; };
            try
            {
                Loc.Set("ru");     // проверки ниже — на русском; английский и словари проверяются в самом конце
                string dir = Path.Combine(Path.GetTempPath(), "pkd-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string sub = Path.Combine(dir, "a", "b");
                Directory.CreateDirectory(sub);
                var old = DateTime.Now.AddDays(-3);
                for (int i = 0; i < 5; i++)
                {
                    string f = Path.Combine(sub, "f" + i + ".tmp");
                    File.WriteAllBytes(f, new byte[1000 + i]);
                    File.SetLastWriteTime(f, old);
                }
                string big = Path.Combine(dir, "big.bin");
                using (var fs = File.Create(big)) fs.SetLength(6L * 1024 * 1024);
                File.SetLastWriteTime(big, old);
                string fresh = Path.Combine(dir, "fresh.tmp");
                File.WriteAllText(fresh, "new");   // свежий файл (моложе часа) — чистка в Temp его пропускает

                // --- Сканер диска ---
                var scan = new DiskScanner().ScanAsync(dir, CancellationToken.None).Result;
                check("scanner total size = 5*~1002 + 6 MB + 3", scan.Root.Size == 1000 * 5 + 10 + 6L * 1024 * 1024 + 3);
                check("scanner file count = 7", scan.Root.FileCount == 7);
                check("scanner keeps big file as node", scan.Root.Children.Any(c => c.Name == "big.bin" && !c.IsDir));
                check("scanner sorted desc", scan.Root.Children.First().Name == "big.bin");

                // --- Очистка: своя категория на тестовой папке ---
                var cat = new CleanCategory { Id = "t", Title = "t", Roots = () => new System.Collections.Generic.List<CleanRoot> { new CleanRoot { Path = dir } } };
                Cleaner.ScanAsync(cat, CancellationToken.None).Wait();
                bool temp = dir.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0;
                check("cleaner scan sees old files (+fresh only if not in Temp)", cat.Files == (temp ? 6 : 7));
                var res = Cleaner.CleanAsync(new[] { cat }, null, CancellationToken.None).Result;
                check("cleaner freed bytes > 6 MB", res.Freed > 6L * 1024 * 1024);
                check("cleaner removed empty subfolders", !Directory.Exists(Path.Combine(dir, "a")));
                check("cleaner kept fresh file in Temp", !temp || File.Exists(fresh));
                try { Directory.Delete(dir, true); } catch { }

                // --- Автозагрузка и здоровье (только чтение) ---
                var st = StartupManager.Load();
                sb.AppendLine("INFO startup items: " + st.Count + " enabled: " + st.Count(i => i.Enabled));
                var rep = Health.RunAsync(0, st.Count(i => i.Enabled)).Result;
                check("health produced checks", rep.Checks.Count >= 5);
                sb.AppendLine("INFO health score: " + rep.Score + " (" + rep.Level + ")");
                foreach (var c in rep.Checks) sb.AppendLine("INFO  " + c.Title + ": " + c.Value + " [" + c.Level + "]");
                var cats = Cleaner.CreateCategories();
                sb.AppendLine("INFO categories: " + cats.Count + ", admin: " + Cleaner.IsAdmin);

                // --- Корзина и реестр ---
                long rbSize, rbItems;
                check("recycle bin: query works", Cleaner.QueryRecycleBin(out rbSize, out rbItems));
                sb.AppendLine("INFO recycle bin: " + rbItems + " items, " + rbSize + " bytes");
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                check("reg: missing path on system drive is missing", RegCleaner.IsMissing(Path.Combine(Path.GetPathRoot(winDir), "no-such-" + Guid.NewGuid().ToString("N"), "a.exe")));
                check("reg: existing file/folder is not missing", !RegCleaner.IsMissing(Path.Combine(winDir, "explorer.exe")) && !RegCleaner.IsMissing(winDir) && !RegCleaner.IsMissing(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
                check("reg: relative, network and empty paths are never missing", !RegCleaner.IsMissing("nosuch.exe") && !RegCleaner.IsMissing(@"\\nosuchserver\share\a.exe") && !RegCleaner.IsMissing(null) && !RegCleaner.IsMissing(""));
                check("reg: path extraction", RegCleaner.ExtractPath("\"C:\\A B\\x.exe\" -k") == @"C:\A B\x.exe" && RegCleaner.ExtractPath(@"C:\x\y.exe /s") == @"C:\x\y.exe"
                    && RegCleaner.ExtractPath(@"C:\x\y.exe") == @"C:\x\y.exe" && RegCleaner.ExtractPath(@"C:\Program Files\x run") == null);
                string tk = @"Software\Tidewrench-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(tk)) { k.SetValue("dead", @"C:\nosuch\a.exe"); k.SetValue("keep", "x"); }
                string bak1, bak2;
                int n1 = RegCleaner.Clean(new System.Collections.Generic.List<RegItem> { new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = tk, Value = "dead" } }, out bak1);
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk))
                    check("reg: value deleted, neighbour kept", n1 == 1 && k != null && k.GetValue("dead") == null && Convert.ToString(k.GetValue("keep")) == "x");
                check("reg: backup .reg written with the deleted value", bak1 != null && File.Exists(bak1) && File.ReadAllText(bak1, Encoding.Unicode).Contains("\"dead\"="));
                check("reg: latest backup is the one just written", string.Equals(RegCleaner.LatestBackup(), bak1, StringComparison.OrdinalIgnoreCase));
                bool restored = RegCleaner.Restore(bak1);
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk))
                    check("reg: restore from backup brings the value back", restored && k != null && Convert.ToString(k.GetValue("dead")) == @"C:\nosuch\a.exe");
                string alive = Path.Combine(winDir, "explorer.exe"), bak3;
                int n3 = RegCleaner.Clean(new System.Collections.Generic.List<RegItem> { new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = tk, Value = "keep", Missing = alive } }, out bak3);
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk))
                    check("reg: entry whose file exists again is not deleted", n3 == 0 && k != null && k.GetValue("keep") != null);
                RegCleaner.Clean(new System.Collections.Generic.List<RegItem> { new RegItem { Hive = Microsoft.Win32.RegistryHive.CurrentUser, Key = tk } }, out bak2);
                check("reg: whole key deleted", Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk) == null);
                foreach (var b in new[] { bak1, bak2, bak3 }) try { if (b != null) File.Delete(b); } catch { }
                try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(tk, false); } catch { }
                var regAll = RegCleaner.ScanAll();
                foreach (var g in regAll.GroupBy(i => i.Group))
                    sb.AppendLine("INFO reg " + g.Key + ": " + g.Sum(i => i.Count) + " | " + string.Join(" | ", g.Take(8).Select(i => i.FullKey + (i.Value == null ? "" : " :: " + i.Value) + (i.Missing == null ? "" : " -> " + i.Missing))));
                check("reg: every found entry has a reason (missing file or history)", regAll.All(i => (i.Missing != null && RegCleaner.IsMissing(i.Missing)) || (i.Group == RegGroup.History && i.Value == null)));
                check("reg: every found entry shows its full key", regAll.All(i => i.FullKey.StartsWith("HKCU\\Software\\") || i.FullKey.StartsWith("HKLM\\Software\\")));
                check("reg: registry is no longer a cleanup category", !cats.Any(c => c.Id.StartsWith("reg")));

                // --- Windows 7 ---
                Func<string, bool, string, System.Collections.Generic.Dictionary<string, object>> relOf = (tag, draft, file) =>
                    new System.Collections.Generic.Dictionary<string, object> { { "tag_name", tag }, { "draft", draft },
                        { "assets", new object[] { new System.Collections.Generic.Dictionary<string, object> { { "name", file }, { "browser_download_url", "u:" + file } } } } };
                var rels = new[] { relOf("v9.0.0", false, "Tidewrench-9.0.0.zip"), relOf("win7-8.0.0", true, "Tidewrench-win7-8.0.0.zip"),
                    relOf("win7-1.10.0", false, "Tidewrench-win7-1.10.0.zip"), relOf("win7-1.9.0", false, "Tidewrench-win7-1.9.0.zip") };
                var w7 = Updater.ToUpdate(Updater.PickWin7Release(rels), new Version(1, 2, 0));
                var mainUpd = Updater.ToUpdate(rels[0], new Version(1, 2, 0));
                check("win7: updater on Windows 7 takes only its own win7-* releases (newest, no drafts), main releases only v*",
                    w7 != null && w7.Version == new Version(1, 10, 0) && w7.Url == "u:Tidewrench-win7-1.10.0.zip"
                    && mainUpd != null && mainUpd.Url == "u:Tidewrench-9.0.0.zip"
                    && Updater.PickWin7Release(new[] { rels[0] }) == null && Updater.ToUpdate(rels[2], new Version(1, 10, 0)) == null
                    && Updater.TagVersion("win7-1.2.0", false) == null);
                string sk = @"Software\Tidewrench-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(sk + @"\Run")) k.SetValue("app", @"%SystemRoot%\x.exe /min", Microsoft.Win32.RegistryValueKind.ExpandString);
                bool mv1 = StartupManager.MoveValue(Microsoft.Win32.RegistryHive.CurrentUser, sk + @"\Run", sk + @"\Off", "app");
                bool mv2 = StartupManager.MoveValue(Microsoft.Win32.RegistryHive.CurrentUser, sk + @"\Run", sk + @"\Off", "app");
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(sk + @"\Off"))
                    check("win7: startup value moves to the backup key with its type and text", mv1 && !mv2 && k != null
                        && k.GetValueKind("app") == Microsoft.Win32.RegistryValueKind.ExpandString
                        && Convert.ToString(k.GetValue("app", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames)) == @"%SystemRoot%\x.exe /min");
                bool mv3 = StartupManager.MoveValue(Microsoft.Win32.RegistryHive.CurrentUser, sk + @"\Off", sk + @"\Run", "app");
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(sk + @"\Run"))
                    check("win7: and back", mv3 && k != null && k.GetValue("app") != null);
                try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sk, false); } catch { }

                // --- Автозагрузка: состояние — в кусте самой записи (кусты подменены тестовыми разделами) ---
                string hk = @"Software\Tidewrench-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                var realHive = StartupManager.OpenHive;
                try
                {
                    StartupManager.OpenHive = h => Microsoft.Win32.Registry.CurrentUser.CreateSubKey(hk + (h == Microsoft.Win32.RegistryHive.LocalMachine ? @"\lm" : @"\cu"));
                    Func<Microsoft.Win32.RegistryHive, StartupItem> itemOf = h => new StartupItem { Hive = h, KeyPath = "Run", ApprovedKey = "Approved", ValueName = "app" };
                    Func<string, int> stateOf = side =>
                    {
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(hk + side + @"\Approved"))
                        {
                            var v = k == null ? null : k.GetValue("app") as byte[];
                            return v == null ? -1 : v[0];
                        }
                    };
                    var all = itemOf(Microsoft.Win32.RegistryHive.LocalMachine);
                    using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(hk + @"\cu\Approved")) k.SetValue("app", new byte[] { 3, 0, 0, 0 });
                    StartupManager.ReadState(all);
                    check("startup: old HKCU mark does not turn off an all-users entry, it is flagged", all.Enabled && all.StaleOff);
                    bool w = StartupManager.WriteState(all, false); StartupManager.ReadState(all);
                    check("startup: all-users state goes to HKLM, the useless HKCU mark is removed", w && stateOf(@"\lm") == 3 && stateOf(@"\cu") == -1 && !all.Enabled && !all.StaleOff);
                    var own = itemOf(Microsoft.Win32.RegistryHive.CurrentUser);
                    using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(hk + @"\cu\Run")) k.SetValue("app", "x.exe");
                    w = StartupManager.WriteState(own, false) && StartupManager.WriteState(all, true);
                    StartupManager.ReadState(own); StartupManager.ReadState(all);
                    check("startup: user entry of the same name keeps its own state", w && stateOf(@"\cu") == 3 && stateOf(@"\lm") == 2 && !own.Enabled && all.Enabled && !all.StaleOff);
                }
                finally
                {
                    StartupManager.OpenHive = realHive;
                    try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(hk, false); } catch { }
                }
                System.Windows.Media.GlyphTypeface igt = null;
                foreach (var tf in App.IconFallbackFont().GetTypefaces()) if (tf.TryGetGlyphTypeface(out igt)) break;
                var codes = new[] { 0xE70D, 0xE70E, 0xE711, 0xE71D, 0xE721, 0xE72C, 0xE73E, 0xE74A, 0xE74D, 0xE767, 0xE768, 0xE777, 0xE783, 0xE7A7, 0xE7B8, 0xE7BA, 0xE7E8, 0xE7EF, 0xE7F4, 0xE81C,
                                    0xE81E, 0xE839, 0xE896, 0xE8A5, 0xE8A7, 0xE8C8, 0xE8EC, 0xE945, 0xE946, 0xE950, 0xE95E, 0xE964, 0xE9A6, 0xE9CA, 0xE9F5, 0xEB51, 0xEBA0, 0xED25, 0xEDA2 };
                check("win7: built-in icon font loads and has every icon the UI uses", igt != null && codes.All(c => igt.CharacterToGlyphMap.ContainsKey(c)));
                var legacyDisks = DiskHealth.ReadLegacy();
                sb.AppendLine("INFO win7 disks: " + string.Join(" | ", legacyDisks.Select(d => d.Title + " " + d.Kind + " " + d.Level)));
                check("win7: disks are read without the Storage WMI namespace", legacyDisks.Count > 0 && legacyDisks.All(d => d.Size > 0 && !string.IsNullOrEmpty(d.Model)));

                // --- Дубликаты ---
                string dd = Path.Combine(Path.GetTempPath(), "pkd-selftest-dup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(Path.Combine(dd, "x")); Directory.CreateDirectory(Path.Combine(dd, "y"));
                var rnd = new Random(7); var blob = new byte[1200 * 1024]; rnd.NextBytes(blob);
                var blob2 = (byte[])blob.Clone(); blob2[blob2.Length - 1] ^= 0xFF;          // тот же размер, другое содержимое в самом конце
                File.WriteAllBytes(Path.Combine(dd, "x", "photo.bin"), blob);
                File.WriteAllBytes(Path.Combine(dd, "y", "photo copy.bin"), blob);
                File.WriteAllBytes(Path.Combine(dd, "y", "other.bin"), blob2);
                File.WriteAllBytes(Path.Combine(dd, "small.bin"), new byte[1000]);
                File.WriteAllBytes(Path.Combine(dd, "small2.bin"), new byte[1000]);         // дубликат, но мельче 1 МБ — не ищем
                var dup = new DuplicateFinder().RunAsync(new[] { dd }, CancellationToken.None).Result;
                check("duplicates: exactly 1 group of 2 (same size, other content ignored)", dup.Groups.Count == 1 && dup.Groups[0].Files.Count == 2);
                check("duplicates: wasted = one copy", dup.Wasted == blob.Length);
                check("duplicates: small files skipped", dup.FilesSeen >= 3);

                // --- Корзина и возврат ---
                string rf = Path.Combine(dd, "recycle-me.txt"); File.WriteAllText(rf, "bye " + Guid.NewGuid());
                if (Recycler.IsRecyclable(rf))
                {
                    check("recycler: file went to recycle bin", Recycler.Delete(rf) && !File.Exists(rf));
                    int back = Recycler.Restore(new[] { rf });
                    check("recycler: file restored from recycle bin", back == 1 && File.Exists(rf));
                }
                else sb.AppendLine("INFO recycler test skipped (temp is not on a fixed drive)");

                // --- Пустые папки и ярлыки ---
                string td = Path.Combine(Path.GetTempPath(), "pkd-selftest-tidy-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(Path.Combine(td, "empty", "inner")); Directory.CreateDirectory(Path.Combine(td, "full"));
                File.WriteAllText(Path.Combine(td, "full", "a.txt"), "x");
                string lnkBroken = Path.Combine(td, "dead.lnk"), lnkOk = Path.Combine(td, "alive.lnk");
                var th = new Thread(() =>
                {
                    Type ws = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(ws);
                    Action<string, string> mk = (lnk, target) =>
                    {
                        object l = ws.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                        l.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, l, new object[] { target });
                        l.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, l, null);
                    };
                    mk(lnkBroken, Path.Combine(td, "no-such-file.exe")); mk(lnkOk, Path.Combine(td, "full", "a.txt"));
                });
                th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
                var tidy = FolderTidy.ScanAsync(CancellationToken.None, 0, new[] { td }, new[] { td }).Result;
                check("tidy: finds empty folder (top-most only)", tidy.Count(i => i.Kind == TidyKind.EmptyFolder) == 1 && tidy.First(i => i.Kind == TidyKind.EmptyFolder).Name == "empty");
                check("tidy: finds exactly the broken shortcut", tidy.Count(i => i.Kind == TidyKind.BrokenShortcut) == 1 && tidy.First(i => i.Kind == TidyKind.BrokenShortcut).Name == "dead");
                check("tidy: non-empty folder is kept", !tidy.Any(i => i.Name == "full"));
                check("tidy: delete empty tree", FolderTidy.DeleteEmptyTree(Path.Combine(td, "empty")) && !Directory.Exists(Path.Combine(td, "empty")));
                check("tidy: refuses to delete folder with a file", !FolderTidy.DeleteEmptyTree(Path.Combine(td, "full")) && File.Exists(Path.Combine(td, "full", "a.txt")));
                try { Directory.Delete(td, true); Directory.Delete(dd, true); } catch { }

                // --- Диски, загрузка, отчёт, напоминание ---
                var disks = DiskHealth.Read();
                sb.AppendLine("INFO disks: " + disks.Count + (disks.Count > 0 ? " — " + string.Join("; ", disks.Select(d => d.Title + " [" + d.Kind + ", " + d.Verdict + ", temp " + d.Temp + ", wear " + d.Wear + "]")) : ""));
                check("disks: at least one physical disk is reported", disks.Count > 0);
                var boot = BootInfo.Read();
                sb.AppendLine("INFO boot: has data " + boot.HasData + ", no access " + boot.NoAccess + (boot.HasData ? ", last " + boot.LastSeconds + " s" : ""));
                check("report: html is built", Report.Build(rep, st, "x").Contains(Loc.L("rp.title")) && Report.Build(rep, st, "x").Contains("</html>"));
                check("reminder: task xml has --remind", Reminder.BuildXml(7, @"C:\a b\Tidewrench.exe").Contains("--remind") && Reminder.BuildXml(7, @"C:\a b\Tidewrench.exe").Contains("<DaysInterval>7</DaysInterval>"));
                const string testTask = "Tidewrench-selftest";
                bool created = Reminder.Enable(7, testTask);
                check("reminder: scheduled task can be created", created && Reminder.IsOn(testTask));
                check("reminder: scheduled task can be removed", Reminder.Disable(testTask) && !Reminder.IsOn(testTask));
                check("Fmt.PowerOn(5000 h) = 6 месяцев", Fmt.PowerOn(5000) == "6 месяцев");

                // --- Живой график: счётчики дают значения 0..100, история растёт ---
                var live = new LiveMonitor(); live.Init(); live.Sample(); System.Threading.Thread.Sleep(300); live.Sample();
                sb.AppendLine("INFO live: cpu " + Math.Round(live.LastCpu) + "%, ram " + Math.Round(live.LastRam) + "%, counters " + live.UsesCounters + ", total " + Fmt.Size((long)live.TotalPhys));
                double[] lc, lr; live.Snapshot(10, out lc, out lr);
                check("live: two samples in history", lc.Length == 2 && lr.Length == 2);
                check("live: values within 0..100", lc.All(v => v >= 0 && v <= 100) && lr.All(v => v >= 0 && v <= 100));
                check("live: ram load is above zero", live.LastRam > 0 && live.TotalPhys > 0);

                // --- Железо: датчики, опись, драйверы ---
                var hm = new HardwareMonitor(); HwSnapshot snap = null; hm.Updated += x => snap = x; hm.Start(); System.Threading.Thread.Sleep(3500); hm.Stop();
                sb.AppendLine("INFO sensors: " + (snap == null ? "none" : "threads " + snap.Threads.Length + ", " + Math.Round(snap.CpuMhz) + " MHz (base " + Math.Round(snap.CpuBaseMhz) + "), gpu " + snap.GpuName + " load " + snap.GpuLoad + " temp " + snap.GpuTemp + ", cpu temp " + snap.CpuTemp + ", board temp " + snap.BoardTemp + ", external " + snap.External + ", disk " + Math.Round(snap.DiskBytes) + " B/s, net " + Math.Round(snap.NetBytes) + " B/s"));
                check("sensors: cpu threads and frequency are read", snap != null && snap.Threads.Length > 0 && snap.CpuMhz > 0);
                check("sensors: gpu load is read when a gpu is present", snap != null && (snap.GpuName == null || snap.GpuLoad.HasValue));
                check("sensors: built-in reader state is known", snap != null && new[] { "admin", "driver", "fail", "ok", "" }.Contains(snap.Lhm));
                // встроенная LibreHardwareMonitorLib: загрузка DLL из lib\\ и один опрос (без админа часть датчиков недоступна — это не ошибка, важно, что библиотека грузится)
                {
                    string lhmErr = null; int lhmN = -1; var ls = new HwSnapshot();
                    try { lhmN = LhmProbe(ls); } catch (Exception e) { lhmErr = e.GetType().Name + ": " + e.Message; sb.AppendLine("INFO lhm stack: " + string.Join(" | ", (e.StackTrace ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(4).Select(x => x.Trim()))); }
                    sb.AppendLine("INFO lhm: admin " + Cleaner.IsAdmin + ", PawnIO " + DriverSetup.Installed + ", " + (lhmErr ?? ("sensors " + lhmN + ", cpu temp " + ls.CpuTemp + ", board temp " + ls.BoardTemp + ", gpu " + ls.GpuName + " " + ls.GpuTemp + ", extra " + ls.Extra.Count)));
                    if (Cleaner.IsAdmin)     // открытие в том же процессе снова и снова (ушли со страницы «Железо» и вернулись) — каждый раз должно читать датчики
                    {
                        for (int k = 2; k <= 4; k++)
                        {
                            string e2 = null; int n2 = -1; var ls2 = new HwSnapshot();
                            try { n2 = LhmProbe(ls2); } catch (Exception e) { e2 = e.GetType().Name + ": " + e.Message; }
                            sb.AppendLine("INFO lhm probe #" + k + ": " + (e2 ?? ("sensors " + n2 + ", cpu temp " + ls2.CpuTemp)));
                            check("lhm: open #" + k + " in the same process works", e2 == null);
                        }
                    }
                    check("lhm: library loads and answers", lhmErr == null || !(lhmErr.StartsWith("FileNotFound") || lhmErr.StartsWith("BadImage") || lhmErr.StartsWith("FileLoad") || lhmErr.StartsWith("TypeLoad")));
                }
                var hw = HardwareInfo.Read();
                sb.AppendLine("INFO hardware: " + string.Join("; ", hw.Cards.Select(c => c.Kind + " [" + c.Title + ", " + c.Verdict + "]")) + " | checks: " + string.Join("; ", hw.Checks.Select(c => c.Id + "=" + c.Level)) + " | problems: " + hw.Problems.Count);
                check("hardware: cpu, board and ram cards exist", hw.Cards.Any(c => c.Kind == "cpu") && hw.Cards.Any(c => c.Kind == "board") && hw.Cards.Any(c => c.Kind == "ram"));
                check("hardware: every card has rows or a note", hw.Cards.All(c => c.Rows.Count > 0 || c.HasNote));
                var drv = Drivers.Installed();
                sb.AppendLine("INFO drivers: " + drv.Count + " non-Microsoft, oldest " + (drv.Count > 0 && drv.Any(d => d.Date.HasValue) ? Fmt.Date(drv.Where(d => d.Date.HasValue).Min(d => d.Date.Value)) : "-"));
                check("drivers: installed list is read", drv.Count > 0);
                check("drivers: nvidia vendor link", Drivers.VendorUrl("NVIDIA GeForce RTX 3070") != null && Drivers.VendorUrl("Unknown X") == null);

                // --- Драйверы: белый список, подписи, оборудование, BIOS, поиск ---
                check("trust: official https pages pass", Trusted.IsPage("https://www.nvidia.com/Download/index.aspx") && Trusted.IsPage("https://support.hp.com/") && Trusted.IsPage("https://www.asus.com/support/"));
                check("trust: http is rejected", !Trusted.IsPage("http://www.nvidia.com/") && !Trusted.IsDownload("http://us.download.nvidia.com/a.exe"));
                check("trust: look-alike domains are rejected", !Trusted.IsPage("https://nvidia.com.evil.example/") && !Trusted.IsPage("https://evilnvidia.com/") && !Trusted.IsPage("https://example.com/nvidia.com") && !Trusted.IsPage("https://nvidia.com@evil.example/"));
                check("trust: login, port, IP address and non-http are rejected", !Trusted.IsPage("https://user:pw@www.nvidia.com/") && !Trusted.IsPage("https://www.nvidia.com:8443/") && !Trusted.IsPage("https://1.2.3.4/") && !Trusted.IsPage("ftp://www.nvidia.com/") && !Trusted.IsPage("file:///C:/Windows/notepad.exe") && !Trusted.IsPage("javascript:alert(1)") && !Trusted.IsPage("") && !Trusted.IsPage(null));
                check("trust: downloads only from download.nvidia.com", Trusted.IsDownload("https://us.download.nvidia.com/Windows/1/a.exe") && !Trusted.IsDownload("https://www.nvidia.com/a.exe") && !Trusted.IsDownload("https://www.intel.com/a.exe") && !Trusted.IsDownload("https://download.nvidia.com.evil.example/a.exe"));
                check("trust: only the two NVIDIA services answer queries", Trusted.IsApi("https://gfwsl.geforce.com/x") && Trusted.IsApi("https://www.nvidia.com/x") && !Trusted.IsApi("https://www.amd.com/x") && !Trusted.IsApi("https://sub.www.nvidia.com/x"));
                {
                    bool blocked1 = false, blocked2 = false, blocked3 = false;
                    try { Trusted.GetString("https://example.com/"); } catch (System.Security.SecurityException) { blocked1 = true; } catch { }
                    try { Trusted.Download("https://example.com/a.exe", Path.Combine(Path.GetTempPath(), "tw-never.exe"), null, 0, System.Threading.CancellationToken.None); } catch (System.Security.SecurityException) { blocked2 = true; } catch { }
                    try { Trusted.GetString("http://www.nvidia.com/"); } catch (System.Security.SecurityException) { blocked3 = true; } catch { }
                    check("trust: foreign and http addresses are refused before any request", blocked1 && blocked2 && blocked3 && !File.Exists(Path.Combine(Path.GetTempPath(), "tw-never.exe")));
                }
                {
                    var vf = typeof(Vendors).GetFields().Where(f => f.FieldType == typeof(Vendor)).Select(f => (Vendor)f.GetValue(null)).ToList();
                    check("vendors: every official page is on the allow-list (" + vf.Count + " vendors)", vf.Count > 10 && vf.Where(v => v.Url != null).All(v => Trusted.IsPage(v.Url)));
                    check("vendors: chip and board makers are recognised", Vendors.OfDevice(new[] { "PCI\\VEN_10DE&DEV_2484" }, "") == Vendors.Nvidia && Vendors.OfDevice(new[] { "USB\\VID_0BDA&PID_8153" }, "") == Vendors.Realtek
                        && Vendors.OfDevice(null, "Intel Corporation") == Vendors.Intel && Vendors.OfBoard("ASUSTeK COMPUTER INC.") == Vendors.Asus && Vendors.OfBoard("Micro-Star International Co., Ltd.") == Vendors.Msi && Vendors.OfBoard("LENOVO") == Vendors.Lenovo && Vendors.OfBoard("System manufacturer") == null);
                }
                {
                    var bfw = new FirmwareInfo { Maker = Vendors.Asus };
                    Func<string, string, string, DriverRow> dr = (cls, prov, id) => new DriverRow { Device = "x", Class = cls, Provider = prov, Important = cls != "SYSTEM", HardwareIds = new System.Collections.Generic.List<string> { id }, Vendor = Vendors.OfDevice(new[] { id }, prov) };
                    var pr = new[] { dr("MEDIA", "Yamaha Corporation.", "USB\\VID_0499&PID_1509"), dr("CAMERA", "Logitech", "USB\\VID_046D&PID_0825"),
                        dr("SYSTEM", "Logitech", "ROOT\\LGVIRHID"), dr("SYSTEM", "INTEL", "PCI\\VEN_8086&DEV_A2E7"),
                        dr("MEDIA", "ASUSTeK Computer Inc.", "USB\\VID_0B05&PID_1234"), dr("MOUSE", "Synaptics", "ACPI\\SYN1234") };
                    pr[5].Important = true;
                    DriverFinder.AttachPages(pr, bfw);
                    check("pages: board maker's site only for its own devices, not for USB/virtual devices of other makers",
                        !pr[0].HasPage && !pr[1].HasPage && !pr[2].HasPage && pr[3].PageName == "ASUS" && pr[4].PageName == "ASUS" && pr[5].PageName == "ASUS");
                }
                check("nvidia: names and versions are converted", DriverFinder.NvName("NVIDIA GeForce RTX 3070") == "GeForce RTX 3070" && DriverFinder.NvVersion("31.0.15.3623") == "536.23" && DriverFinder.NvVersion("32.0.15.6094") == "560.94" && DriverFinder.NvVersion("garbage") == null);
                {
                    string unsigned = Path.Combine(Path.GetTempPath(), "tw-unsigned.exe");
                    File.WriteAllText(unsigned, "MZ not a real program");
                    string win = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                    string sg = File.Exists(win) ? Authenticode.Signer(win) : null;
                    sb.AppendLine("INFO signature of notepad.exe: " + (sg ?? "none (catalog-signed files have no embedded signer)"));
                    check("signature: an unsigned file is rejected", Authenticode.Signer(unsigned) == null && !Authenticode.SignedBy(unsigned, "NVIDIA"));
                    check("signature: signer names are matched exactly by CN/O", Authenticode.SubjectHas("CN=NVIDIA Corporation, O=NVIDIA Corporation, C=US", "NVIDIA") && !Authenticode.SubjectHas("CN=Evil, O=Evil, OU=NVIDIA", "NVIDIA") && !Authenticode.SubjectHas(null, "NVIDIA"));
                    var fake = new DriverUpdate { Source = "nvidia", NewVersion = "1.0", DownloadUrl = "https://example.com/a.exe", Signer = "NVIDIA" };
                    check("install: an offer with a foreign download address cannot be installed", !fake.CanInstall && DriverFinder.DownloadInstaller(fake, null, System.Threading.CancellationToken.None).File == null);
                    check("install: firmware and licence-pending updates are never installed in the app", !new DriverUpdate { Source = "wu", Id = "x", IsFirmware = true }.CanInstall && !new DriverUpdate { Source = "wu", Id = "x", EulaPending = true }.CanInstall && new DriverUpdate { Source = "wu", Id = "x" }.CanInstall);
                    try { File.Delete(unsigned); } catch { }
                }
                {
                    var fw = FirmwareInfo.Read();
                    sb.AppendLine("INFO firmware: model [" + fw.Model + "], bios [" + fw.BiosVendor + " " + fw.VersionLine + "], uefi " + fw.Uefi + ", laptop " + fw.Laptop + ", maker " + (fw.Maker == null ? "-" : fw.Maker.Name) + ", smbios " + fw.Smbios);
                    check("firmware: BIOS version and date are read", !string.IsNullOrEmpty(fw.BiosVersion) && fw.BiosDate.HasValue);
                    var all = Drivers.Platform(fw).Concat(Drivers.Enumerate(true)).ToList();
                    DriverFinder.AttachPages(all, fw);
                    sb.AppendLine("INFO inventory: " + all.Count + " rows, " + all.Count(r => r.Windows) + " from Windows, " + all.Count(r => r.HasPage) + " with an official page, " + all.Count(r => r.HardwareIds.Count > 0) + " with hardware ids; classes: " + string.Join(",", all.Select(r => r.Class).Distinct().Take(25)));
                    check("inventory: platform rows (cpu, board, BIOS) come first", all.Count > 3 && all[0].Class == "CPU" && all.Any(r => r.Class == "BIOS" && r.Version == fw.BiosVersion));
                    check("inventory: includes Windows drivers and hardware ids", all.Count(r => r.Windows) > 0 && all.Count(r => r.HardwareIds.Count > 0) > 0 && all.Count >= Drivers.Installed().Count);
                    check("inventory: every page link is on the allow-list", all.All(r => !r.HasPage || Trusted.IsPage(r.PageUrl)));
                    var rp = RestorePoint.Latest();
                    sb.AppendLine("INFO restore points: latest " + (rp.HasValue ? rp.Value.ToString("yyyy-MM-dd HH:mm") : "none"));
                    DriverSearch ds = null; string sErr = null;
                    try { ds = DriverFinder.SearchAll(all); } catch (Exception e) { sErr = e.GetType().Name + ": " + e.Message; }
                    check("search: Windows Update and NVIDIA lookups finish without exceptions", sErr == null && ds != null);
                    if (ds != null)
                    {
                        sb.AppendLine("INFO search: wu " + (ds.Ok ? "ok" : "error") + ", nvidia " + (ds.Nvidia ? (ds.NvidiaError ?? "ok") : "no GeForce"));
                        foreach (var f in ds.Found) sb.AppendLine("INFO found: [" + f.Source + "] " + f.Title + " | " + f.CurrentVersion + " -> " + f.NewVersion + " | install " + f.CanInstall + " | firmware " + f.IsFirmware);
                        check("search: every found offer is from a known source, vendor downloads are on the allow-list", ds.Found.All(f => (f.IsWu && !string.IsNullOrEmpty(f.Id)) || (f.Source == "nvidia" && (f.DownloadUrl == null || Trusted.IsDownload(f.DownloadUrl)))));
                    }
                }

                // --- Программы: список, удаление и следы на выдуманной программе ---
                ProgramsTest(sb, check);
                DisableTest(sb, check);

                // --- Форматирование ---
                check("Fmt.Size(1536) = 1,5 КБ", Fmt.Size(1536) == "1,5 КБ");
                check("Fmt.Plural(2) = 2 файла", Fmt.Plural(2, "p.file") == "2 файла");
                check("Fmt.Plural(11) = 11 файлов", Fmt.Plural(11, "p.file") == "11 файлов");
                check("Fmt.Plural(21) = 21 файл", Fmt.Plural(21, "p.file") == "21 файл");
                check("ru: Fmt.Age(5 days) = 5 дней назад", Fmt.Age(DateTime.Now.AddDays(-5)) == "5 дней назад");
                check("ru: Fmt.Date", Fmt.Date(new DateTime(2026, 3, 5)) == "5 марта 2026");

                // --- Язык: английский, словари, окончания ---
                var ru = Loc.Dict;
                Loc.Set("en");
                var en = Loc.Dict;
                check("en: Fmt.Size(1536) = 1.5 KB", Fmt.Size(1536) == "1.5 KB");
                check("en: Fmt.Size(5 GB) = 5 GB", Fmt.Size(5L << 30) == "5 GB");
                check("en: Fmt.Plural(1) = 1 file", Fmt.Plural(1, "p.file") == "1 file");
                check("en: Fmt.Plural(2) = 2 files", Fmt.Plural(2, "p.file") == "2 files");
                check("en: Fmt.Plural(1234) = 1,234 files", Fmt.Plural(1234, "p.file") == "1,234 files");
                check("en: Fmt.PowerOn(5000 h) = 6 months", Fmt.PowerOn(5000) == "6 months");
                check("en: Fmt.Age(5 days) = 5 days ago", Fmt.Age(DateTime.Now.AddDays(-5)) == "5 days ago");
                check("en: Fmt.Date", Fmt.Date(new DateTime(2026, 3, 5)) == "March 5, 2026");
                check("en: Fmt.Uptime(1d 3h)", Fmt.Uptime(new TimeSpan(1, 3, 0, 0)) == "1 day 3 h");
                var enRep = Health.RunAsync(0, st.Count(i => i.Enabled)).Result;
                check("en: health texts are English", !enRep.Checks.Any(c => System.Text.RegularExpressions.Regex.IsMatch(c.Title + c.Value + c.Detail, "[А-Яа-я]")) && !System.Text.RegularExpressions.Regex.IsMatch(enRep.Headline + enRep.SubLine, "[А-Яа-я]"));
                {
                    var enHtml = Report.Build(enRep, st, "x");
                    if (enRep.Boot != null) foreach (var bs in enRep.Boot.Slow) if (!string.IsNullOrEmpty(bs.Friendly)) enHtml = enHtml.Replace(bs.Friendly, "");   // описание программы берётся из самого exe — на языке Windows
                    var cyr = System.Text.RegularExpressions.Regex.Matches(enHtml, "[^<>]{0,30}[А-Яа-я]+[^<>]{0,30}");
                    if (cyr.Count > 0) sb.AppendLine("INFO report cyrillic: " + string.Join(" || ", cyr.Cast<System.Text.RegularExpressions.Match>().Take(6).Select(m => m.Value)));
                    check("en: report is English", cyr.Count == 0);
                }
                check("en: reminder task xml is English", !System.Text.RegularExpressions.Regex.IsMatch(Reminder.BuildXml(7, @"C:\a\Tidewrench.exe"), "[А-Яа-я]"));
                var enCats = Cleaner.CreateCategories();
                check("en: cleanup categories are English", enCats.All(c => !System.Text.RegularExpressions.Regex.IsMatch(c.Title + c.Description, "[А-Яа-я]")));
                check("en: registry-page strings are English", en.Keys.Cast<string>().Where(k => k.StartsWith("reg.")).All(k => !System.Text.RegularExpressions.Regex.IsMatch((string)en[k], "[А-Яа-я]")));
                check("en: registry rows are English (" + regAll.Count + ")", regAll.All(i =>
                {
                    var rr = new Tidewrench.Ui.Pages.RegEntryRow { Item = i };
                    string own = rr.Tip;     // все тексты строки: заодно ловит недостающие ключи
                    return !System.Text.RegularExpressions.Regex.IsMatch(rr.KeyText.Replace(i.FullKey, "") + string.Join("", rr.Reason.Split(new[] { i.Missing ?? "\0", i.Missing2 ?? "\0" }, StringSplitOptions.None)), "[А-Яа-я]");
                }));
                foreach (RegGroup g in Enum.GetValues(typeof(RegGroup)))
                    check("en: registry group " + g + " title is English", !System.Text.RegularExpressions.Regex.IsMatch(new Tidewrench.Ui.Pages.RegGroupRow { Group = g }.Title + new Tidewrench.Ui.Pages.RegGroupRow { Group = g }.Description, "[А-Яа-я]"));
                check("en: driver-page strings are English", en.Keys.Cast<string>().Where(k => k.StartsWith("drv.")).All(k => !System.Text.RegularExpressions.Regex.IsMatch((string)en[k], "[А-Яа-я]")));
                var enHw = HardwareInfo.Read();
                check("en: hardware texts are English", enHw.Cards.All(c => !System.Text.RegularExpressions.Regex.IsMatch(c.Caption + c.Verdict + c.Note + string.Join(" ", c.Rows.Select(r => r.Label)), "[А-Яа-я]")) && enHw.Checks.All(c => !System.Text.RegularExpressions.Regex.IsMatch(c.Title + c.Value + c.Detail, "[А-Яа-я]")));
                check("en: driver texts are English", Drivers.Installed().All(d => !System.Text.RegularExpressions.Regex.IsMatch(d.ClassText + d.AgeText + d.Line, "[А-Яа-я]")));
                foreach (var d in DiskHealth.Read()) check("en: disk '" + d.Title + "' texts are English", !System.Text.RegularExpressions.Regex.IsMatch(d.Verdict + d.Detail + d.Facts, "[А-Яа-я]"));

                check("en: programs-page strings are English", en.Keys.Cast<string>().Where(k => k.StartsWith("prg.") || k.StartsWith("tr.")).All(k => !System.Text.RegularExpressions.Regex.IsMatch((string)en[k], "[А-Яа-я]")));
                var ruKeys = ru.Keys.Cast<string>().ToList(); var enKeys = en.Keys.Cast<string>().ToList();
                check("strings: same keys in ru and en (" + ruKeys.Count + ")", ruKeys.Count == enKeys.Count && ruKeys.All(k => en.Contains(k)));
                var ph = new System.Text.RegularExpressions.Regex(@"\{(\d+)\}");
                var badPh = ruKeys.Where(k => en.Contains(k) && !k.StartsWith("p.") && string.Join(",", ph.Matches((string)ru[k]).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).Distinct().OrderBy(x => x))
                    != string.Join(",", ph.Matches((string)en[k]).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).Distinct().OrderBy(x => x))).ToList();
                check("strings: same {0}/{1} placeholders in both languages" + (badPh.Count > 0 ? " [" + string.Join(" ", badPh) + "]" : ""), badPh.Count == 0);
                var badPl = ruKeys.Where(k => k.StartsWith("p.") && ((string)ru[k]).Split('|').Length != 3 | ((string)en[k]).Split('|').Length != 2).ToList();
                check("strings: plural keys have 3 forms (ru) and 2 (en)" + (badPl.Count > 0 ? " [" + string.Join(" ", badPl) + "]" : ""), badPl.Count == 0);
                check("strings: no key was missing during the run" + (Loc.Missing.Count > 0 ? " [" + string.Join(" ", Loc.Missing) + "]" : ""), Loc.Missing.Count == 0);
                Loc.Set("ru");
            }
            catch (Exception e) { sb.AppendLine("EXCEPTION " + e); ok = false; }
            sb.AppendLine(ok ? "ALL OK" : "FAILED");
            File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
