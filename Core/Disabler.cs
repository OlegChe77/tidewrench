using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Trace = Tidewrench.Core.Trace;

namespace Tidewrench.Core
{
    /// <summary>
    /// Одно изменение и то, как было до него. Путей и разделов реестра здесь нет намеренно: они берутся из ProgramEnv,
    /// чтобы подправленный файл состояния не заставил программу с правами администратора писать куда угодно.
    /// </summary>
    public sealed class Change
    {
        public string Kind { get; set; }           // autorun | file | service | task
        public bool Machine { get; set; }          // общее для всех пользователей
        public string Source { get; set; }         // autorun: Run | Run32
        public string Name { get; set; }           // значение реестра, имя файла, служба, путь задания
        public string Approved { get; set; }       // прежнее значение StartupApproved (Base64) или null — значения не было
        public bool Legacy { get; set; }           // Windows 7: запись перенесена в резервный раздел
        public int Start { get; set; }             // служба: 2 авто, 3 вручную, 4 отключена
        public bool Delayed { get; set; }
        public bool Running { get; set; }

        public string Id() { return (Kind + "|" + Machine + "|" + Source + "|" + Name).ToLowerInvariant(); }
    }

    public sealed class DisabledApp
    {
        public string Name { get; set; }
        public string Key { get; set; }
        public RegistryHive Hive { get; set; }
        public List<Change> Items { get; set; }
        public DisabledApp() { Items = new List<Change>(); }

        public bool Is(InstalledApp a) { return Hive == a.Hive && string.Equals(Key, a.Key, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>Управление службами. Самопроверка подставляет свою реализацию и настоящие службы не трогает.</summary>
    public class ServiceControl
    {
        /// <summary>false — службы нет.</summary>
        public virtual bool Read(ProgramEnv env, string name, out int start, out bool delayed, out bool running)
        {
            start = 0; delayed = false; running = false;
            using (var bk = Programs.Base(env.ServicesHive))
            using (var k = bk.OpenSubKey(env.ServicesKey + "\\" + name))
            {
                if (k == null || !(k.GetValue("Start") is int)) return false;
                start = (int)k.GetValue("Start");
                delayed = k.GetValue("DelayedAutostart") is int && (int)k.GetValue("DelayedAutostart") == 1;
            }
            try { using (var s = new ServiceController(name)) running = s.Status != ServiceControllerStatus.Stopped; } catch { }
            return true;
        }

        public virtual bool SetStart(string name, int start, bool delayed)
        {
            string mode = start == 2 ? (delayed ? "delayed-auto" : "auto") : start == 3 ? "demand" : "disabled";
            return Leftovers.Sc("config \"" + name + "\" start= " + mode) == 0;
        }

        public virtual bool Stop(string name)
        {
            try
            {
                using (var s = new ServiceController(name))
                {
                    if (s.Status == ServiceControllerStatus.Stopped) return true;
                    // чужие зависимые службы ради этой не останавливаем
                    if (s.DependentServices.Any(d => d.Status != ServiceControllerStatus.Stopped)) return false;
                    s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    return true;
                }
            }
            catch { return false; }
        }

        public virtual bool Start(string name)
        {
            try
            {
                using (var s = new ServiceController(name))
                {
                    if (s.Status == ServiceControllerStatus.Running) return true;
                    s.Start();
                    s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                    return true;
                }
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// «Отключить» без удаления: автозагрузка, службы и задания планировщика, запускающие файлы из собственной папки программы.
    /// Прежнее состояние записывается на диск до каждого изменения, поэтому «Включить» работает и после перезапуска.
    /// </summary>
    public static class Disabler
    {
        public sealed class Result
        {
            public int Done, Failed, Locked, StillRunning;
            public bool StateError;        // не удалось записать прежнее состояние — дальше ничего не меняли
        }

        /// <summary>Есть ли смысл предлагать отключение: не системная, не из Магазина и с известной собственной папкой.</summary>
        public static bool CanDisable(InstalledApp a) { return a.System == SysKind.None && !a.IsStore && a.InstallDir != null; }

        public static bool IsProtection(InstalledApp a)
        {
            string hay = (a.Name + " " + a.Publisher).ToLowerInvariant();
            return StartupManager.AvWords.Any(w => Regex.IsMatch(hay, @"(?<!\p{L})" + Regex.Escape(w)));
        }

        // ---------- Что отключать ----------

        /// <summary>Только то, что сейчас включено и точно принадлежит программе.</summary>
        public static List<Trace> Find(InstalledApp app, ProgramEnv env, IEnumerable<InstalledApp> others)
        {
            if (!CanDisable(app)) return new List<Trace>();
            var found = Leftovers.Active(app, env, others).Where(t => IsActive(t, env)).ToList();
            if (IsProtection(app)) foreach (var t in found) t.Checked = false;
            return found;
        }

        static bool IsActive(Trace t, ProgramEnv env)
        {
            var c = ToChange(t, env);
            if (c.Kind == "service")
            {
                int start; bool delayed, running;
                return env.ServiceControl.Read(env, c.Name, out start, out delayed, out running) && start >= 2 && (start != 4 || running);
            }
            if (c.Kind == "task")
            {
                try { return (bool)Task(c.Name).Enabled; } catch { return false; }
            }
            if (env.Legacy) return true;      // в Windows 7 отключённой записи в Run уже нет
            var v = ReadApproved(c.Machine, env.ApprovedBase + ApprovedName(c), c.Name);
            return v == null || v.Length == 0 || (v[0] & 1) == 0;
        }

        static Change ToChange(Trace t, ProgramEnv env)
        {
            if (t.Kind == TraceKind.Service) return new Change { Kind = "service", Machine = env.ServicesHive == RegistryHive.LocalMachine, Name = t.Path };
            if (t.Kind == TraceKind.Task) return new Change { Kind = "task", Name = t.Path };
            if (t.Reg != null)
                return new Change { Kind = "autorun", Machine = t.Reg.Hive == RegistryHive.LocalMachine, Name = t.Reg.Value, Source = Source(t.Reg.Key) };
            return new Change { Kind = "file", Machine = Programs.IsUnder(Programs.Normal(t.Path), Programs.Normal(env.CommonStartupDir)), Name = Path.GetFileName(t.Path) };
        }

        static string Source(string runKey) { return runKey.IndexOf("WOW6432Node", StringComparison.OrdinalIgnoreCase) >= 0 ? "Run32" : "Run"; }
        static string ApprovedName(Change c) { return c.Kind == "file" ? "StartupFolder" : c.Source == "Run32" ? "Run32" : "Run"; }
        static RegistryHive HiveOf(Change c) { return c.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser; }

        static string RunKey(ProgramEnv env, Change c)
        {
            return env.RunKeys.Where(kv => kv.Key == HiveOf(c) && !kv.Value.EndsWith("Once") && Source(kv.Value) == c.Source).Select(kv => kv.Value).FirstOrDefault();
        }

        public static bool NeedsAdmin(Change c) { return c.Machine && !Cleaner.IsAdmin; }

        // ---------- Отключить ----------

        public static Result Disable(InstalledApp app, IList<Trace> traces, ProgramEnv env)
        {
            var r = new Result();
            var state = Load(env);
            var record = state.FirstOrDefault(x => x.Is(app));
            if (record == null) state.Add(record = new DisabledApp { Name = app.Name, Key = app.Key, Hive = app.Hive });

            foreach (var t in traces)
            {
                if (t.Locked) { r.Locked++; continue; }
                Change added = null;
                try
                {
                    var c = ToChange(t, env);
                    if (!Capture(c, env)) { r.Failed++; continue; }
                    // повторное отключение не затирает самое первое состояние
                    if (!record.Items.Any(x => x.Id() == c.Id())) record.Items.Add(added = c);
                    if (!Save(env, state)) { r.StateError = true; record.Items.Remove(added); break; }
                    bool running;
                    if (Apply(c, env, out running)) { r.Done++; if (running) r.StillRunning++; }
                    else { r.Failed++; record.Items.Remove(added); }
                }
                catch { r.Failed++; record.Items.Remove(added); }
            }
            Save(env, state);
            return r;
        }

        /// <summary>Запоминает прежнее состояние. false — объекта уже нет.</summary>
        static bool Capture(Change c, ProgramEnv env)
        {
            if (c.Kind == "service")
            {
                int start; bool delayed, running;
                if (!env.ServiceControl.Read(env, c.Name, out start, out delayed, out running)) return false;
                c.Start = start; c.Delayed = delayed; c.Running = running;
                return true;
            }
            if (c.Kind == "task") { Task(c.Name); return true; }
            c.Legacy = env.Legacy;
            if (!c.Legacy)
            {
                var v = ReadApproved(c.Machine, env.ApprovedBase + ApprovedName(c), c.Name);
                c.Approved = v == null ? null : Convert.ToBase64String(v);
            }
            return true;
        }

        static bool Apply(Change c, ProgramEnv env, out bool stillRunning)
        {
            stillRunning = false;
            if (c.Kind == "service")
            {
                if (!env.ServiceControl.SetStart(c.Name, 4, false)) return false;
                stillRunning = !env.ServiceControl.Stop(c.Name);
                return true;
            }
            if (c.Kind == "task")
            {
                var task = Task(c.Name);
                task.Enabled = false;
                try { task.Stop(0); } catch { }
                return true;
            }
            if (c.Legacy)
            {
                if (c.Kind == "autorun") return StartupManager.MoveValue(HiveOf(c), RunKey(env, c), env.LegacyBase + ApprovedName(c), c.Name);
                return MoveFile(StartupDir(env, c), env.LegacyFolder(HiveOf(c)), c.Name);
            }
            var data = new byte[12];
            data[0] = 3; BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            WriteApproved(c.Machine, env.ApprovedBase + ApprovedName(c), c.Name, data);
            return true;
        }

        static string StartupDir(ProgramEnv env, Change c) { return c.Machine ? env.CommonStartupDir : env.UserStartupDir; }

        static bool MoveFile(string from, string to, string name)
        {
            if (name != Path.GetFileName(name)) return false;
            string src = Path.Combine(from, name), dst = Path.Combine(to, name);
            if (!File.Exists(src) || File.Exists(dst)) return false;
            Directory.CreateDirectory(to);
            File.Move(src, dst);
            return true;
        }

        // ---------- Включить обратно ----------

        /// <summary>Возвращает всё, что записано для программы. Чего уже нет — забываем; что без прав не вернуть — остаётся в записи.</summary>
        public static Result Restore(DisabledApp app, ProgramEnv env)
        {
            var r = new Result();
            var state = Load(env);
            var record = state.FirstOrDefault(x => x.Hive == app.Hive && x.Key == app.Key);
            if (record == null) return r;
            foreach (var c in record.Items.ToList())
            {
                if (NeedsAdmin(c)) { r.Locked++; continue; }
                bool ok;
                try { ok = Undo(c, env); } catch { ok = false; }
                if (ok) { r.Done++; record.Items.Remove(c); } else r.Failed++;
            }
            if (!Save(env, state)) r.StateError = true;
            return r;
        }

        /// <summary>true — возвращено или возвращать уже нечего.</summary>
        static bool Undo(Change c, ProgramEnv env)
        {
            if (c.Kind == "service")
            {
                int start; bool delayed, running;
                if (!Regex.IsMatch(c.Name, @"^[^\\/""]+$")) return false;
                if (!env.ServiceControl.Read(env, c.Name, out start, out delayed, out running)) return true;
                if (!env.ServiceControl.SetStart(c.Name, c.Start, c.Delayed)) return false;
                // не запустилась сейчас — тип запуска уже вернули, запустится при загрузке
                if (c.Running && c.Start != 4) env.ServiceControl.Start(c.Name);
                return true;
            }
            if (c.Kind == "task")
            {
                dynamic task;
                try { task = Task(c.Name); }
                catch (FileNotFoundException) { return true; }
                catch (DirectoryNotFoundException) { return true; }
                task.Enabled = true;
                return true;
            }
            if (c.Legacy)
            {
                if (c.Kind == "autorun")
                {
                    string run = RunKey(env, c), backup = env.LegacyBase + ApprovedName(c);
                    if (StartupManager.MoveValue(HiveOf(c), backup, run, c.Name)) return true;
                    using (var bk = Programs.Base(HiveOf(c)))
                    using (var k = bk.OpenSubKey(backup, true))
                    {
                        if (k == null || k.GetValue(c.Name) == null) return true;
                        using (var dst = bk.OpenSubKey(run)) if (dst == null || dst.GetValue(c.Name) == null) return false;
                        k.DeleteValue(c.Name, false);      // программа уже вернула запись сама
                        return true;
                    }
                }
                string kept = env.LegacyFolder(HiveOf(c));
                return MoveFile(kept, StartupDir(env, c), c.Name) || !File.Exists(Path.Combine(kept, c.Name)) || File.Exists(Path.Combine(StartupDir(env, c), c.Name));
            }
            string key = env.ApprovedBase + ApprovedName(c);
            WriteApproved(c.Machine, key, c.Name, c.Approved == null ? null : Convert.FromBase64String(c.Approved));
            return true;
        }

        /// <summary>Программу удалили — запись о её отключении больше не нужна.</summary>
        public static void Forget(InstalledApp app, ProgramEnv env)
        {
            var state = Load(env);
            if (state.RemoveAll(x => x.Is(app)) > 0) Save(env, state);
        }

        // ---------- StartupApproved и планировщик ----------

        static byte[] ReadApproved(bool machine, string key, string name)
        {
            using (var bk = Programs.Base(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser))
            using (var k = bk.OpenSubKey(key))
                return k == null ? null : k.GetValue(name) as byte[];
        }

        static void WriteApproved(bool machine, string key, string name, byte[] data)
        {
            using (var bk = Programs.Base(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser))
            {
                if (data == null) { using (var k = bk.OpenSubKey(key, true)) if (k != null) k.DeleteValue(name, false); }
                else using (var k = bk.CreateSubKey(key)) k.SetValue(name, data, RegistryValueKind.Binary);
            }
        }

        static dynamic Task(string path)
        {
            int slash = path.LastIndexOf('\\');
            return Leftovers.Scheduler().GetFolder(slash <= 0 ? "\\" : path.Substring(0, slash)).GetTask(path.Substring(slash + 1));
        }

        // ---------- Файл состояния ----------

        public static List<DisabledApp> Load(ProgramEnv env)
        {
            try
            {
                if (!File.Exists(env.DisabledFile)) return new List<DisabledApp>();
                var list = new JavaScriptSerializer().Deserialize<List<DisabledApp>>(File.ReadAllText(env.DisabledFile)) ?? new List<DisabledApp>();
                return list.Where(x => x != null && x.Items != null && x.Items.Count > 0).ToList();
            }
            catch
            {
                // нечитаемый файл откладываем, а не затираем: по нему можно вернуть вручную
                try { File.Copy(env.DisabledFile, env.DisabledFile + ".bad", true); } catch { }
                return new List<DisabledApp>();
            }
        }

        static bool Save(ProgramEnv env, List<DisabledApp> state)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(env.DisabledFile));
                string tmp = env.DisabledFile + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(state.Where(x => x.Items.Count > 0).ToList()));
                if (File.Exists(env.DisabledFile)) File.Replace(tmp, env.DisabledFile, null); else File.Move(tmp, env.DisabledFile);
                return true;
            }
            catch { return false; }
        }
    }
}
