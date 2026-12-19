using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Tidewrench.Core
{
    public enum TidyKind { EmptyFolder, BrokenShortcut }

    public sealed class TidyItem
    {
        public TidyKind Kind;
        public string Path, Name, Target;
        public DateTime Modified;
        public string Folder { get { return System.IO.Path.GetDirectoryName(Path); } }
    }

    /// <summary>Пустые папки и ярлыки, ведущие в никуда. Ищем только в личных папках и меню «Пуск» — системные места не трогаем.</summary>
    public static class FolderTidy
    {
        public static List<string> EmptyRoots()
        {
            var r = new List<string>();
            string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Action<string> add = p => { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !r.Contains(p, StringComparer.OrdinalIgnoreCase)) r.Add(p); };
            add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            add(System.IO.Path.Combine(prof, "Downloads"));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            return r;
        }

        public static List<string> ShortcutRoots()
        {
            var r = new List<string>();
            Action<string> add = p => { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !r.Contains(p, StringComparer.OrdinalIgnoreCase)) r.Add(p); };
            add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            add(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
            return r;
        }

        public static Task<List<TidyItem>> ScanAsync(CancellationToken ct, int minAgeDays = 14, IEnumerable<string> emptyRoots = null, IEnumerable<string> lnkRoots = null)
        {
            var er = (emptyRoots ?? EmptyRoots()).ToList();
            var lr = (lnkRoots ?? ShortcutRoots()).ToList();
            return Task.Run(() =>
            {
                var res = new List<TidyItem>();
                try
                {
                    foreach (var root in er) WalkEmpty(root, res, minAgeDays, 0, ct);
                    // ярлыки читаются через COM — ему нужен однопоточный (STA) поток
                    var lnks = new List<TidyItem>();
                    var th = new Thread(() => { try { FindBroken(lr, lnks, ct); } catch { } });
                    th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
                    res.AddRange(lnks);
                }
                catch (OperationCanceledException) { }
                return res;
            }, ct);
        }

        // ---------- пустые папки ----------
        static void WalkEmpty(string dir, List<TidyItem> res, int minAgeDays, int depth, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 10) return;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { return; }
            foreach (var s in subs)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var at = File.GetAttributes(s);
                    if ((at & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden)) != 0) continue;
                }
                catch { continue; }
                string nm = System.IO.Path.GetFileName(s);
                if (nm.StartsWith(".") || ServiceNames.Contains(nm)) continue;       // служебные папки программ и проектов
                if (IsEmptyTree(s, 0, ct))
                {
                    DateTime m = Directory.GetLastWriteTime(s);
                    if ((DateTime.Now - m).TotalDays >= minAgeDays)
                        res.Add(new TidyItem { Kind = TidyKind.EmptyFolder, Path = s, Name = nm, Modified = m });
                }
                else if (!LooksLikeAppOrProject(s, 0, new int[1], ct)) WalkEmpty(s, res, minAgeDays, depth + 1, ct);
            }
        }

        static readonly HashSet<string> ServiceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "node_modules", "__pycache__", "venv", "site-packages", "bin", "obj", "target", "build", "dist", "packages", "My Games" };

        static readonly HashSet<string> ProjectMarkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".sln", ".csproj", ".jar", ".godot", ".pyc", ".msi" };
        static readonly HashSet<string> ProjectFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "package.json", "project.godot", "pyproject.toml", "requirements.txt", "Cargo.toml", "pom.xml", "CMakeLists.txt", "Makefile" };

        /// <summary>Внутри программа или проект разработчика — там пустые папки бывают нужны, поэтому такие места не трогаем.</summary>
        static bool LooksLikeAppOrProject(string dir, int depth, int[] budget, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 3) return false;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (++budget[0] > 3000) return true;
                    string n = System.IO.Path.GetFileName(f);
                    if (ProjectMarkers.Contains(System.IO.Path.GetExtension(n)) || ProjectFiles.Contains(n)) return true;
                }
                foreach (var s in Directory.GetDirectories(dir))
                {
                    string nm = System.IO.Path.GetFileName(s);
                    if (nm.Equals(".git", StringComparison.OrdinalIgnoreCase) || nm.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) return true;
                    if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue;
                    if (LooksLikeAppOrProject(s, depth + 1, budget, ct)) return true;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { return true; }     // не смогли прочитать — на всякий случай не трогаем
            return false;
        }

        /// <summary>true, если внутри нет ни одного файла (только такие же пустые папки).</summary>
        public static bool IsEmptyTree(string dir, int depth, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 12) return false;
            try
            {
                if (Directory.EnumerateFiles(dir).Any()) return false;
                foreach (var s in Directory.GetDirectories(dir))
                {
                    if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) return false;
                    if (!IsEmptyTree(s, depth + 1, ct)) return false;
                }
                return true;
            }
            catch (OperationCanceledException) { throw; }
            catch { return false; }
        }

        /// <summary>Удаляет пустую папку вместе с пустыми вложенными — снизу вверх, без рекурсивного удаления: если вдруг появился файл, папка останется.</summary>
        public static bool DeleteEmptyTree(string dir)
        {
            try
            {
                if (!IsEmptyTree(dir, 0, CancellationToken.None)) return false;
                var all = new List<string>();
                Collect(dir, all);
                foreach (var d in all.OrderByDescending(x => x.Length)) Directory.Delete(d, false);
                return !Directory.Exists(dir);
            }
            catch { return false; }
        }

        static void Collect(string dir, List<string> all)
        {
            all.Add(dir);
            foreach (var s in Directory.GetDirectories(dir)) Collect(s, all);
        }

        // ---------- битые ярлыки ----------
        static void FindBroken(List<string> roots, List<TidyItem> res, CancellationToken ct)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            object shell = Activator.CreateInstance(t);
            try
            {
                var files = new List<string>();
                foreach (var r in roots) ListLnk(r, files, 0, ct);
                foreach (var f in files.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    string target = ResolveTarget(t, shell, f);
                    if (IsBroken(target))
                        res.Add(new TidyItem { Kind = TidyKind.BrokenShortcut, Path = f, Name = System.IO.Path.GetFileNameWithoutExtension(f), Target = target, Modified = File.GetLastWriteTime(f) });
                }
            }
            finally { try { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); } catch { } }
        }

        static void ListLnk(string dir, List<string> files, int depth, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 6 || files.Count > 4000) return;
            try { files.AddRange(Directory.GetFiles(dir, "*.lnk")); } catch { }
            string[] subs; try { subs = Directory.GetDirectories(dir); } catch { return; }
            foreach (var s in subs)
            {
                try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                ListLnk(s, files, depth + 1, ct);
            }
        }

        public static string ResolveTarget(Type shellType, object shell, string lnkPath)
        {
            object lnk = null;
            try
            {
                lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                return Convert.ToString(lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null));
            }
            catch { return null; }
            finally { if (lnk != null) try { System.Runtime.InteropServices.Marshal.ReleaseComObject(lnk); } catch { } }
        }

        /// <summary>Битый — это когда цель на обычном диске компьютера и её там нет. Сетевые пути, флешки и «умные» ярлыки не трогаем.</summary>
        public static bool IsBroken(string target)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(target) || target.Contains("%") || target.StartsWith("\\\\")) return false;
                if (!System.IO.Path.IsPathRooted(target)) return false;
                if (target.IndexOf("\\Windows\\", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                var d = new DriveInfo(System.IO.Path.GetPathRoot(target));
                if (d.DriveType != DriveType.Fixed || !d.IsReady) return false;
                return !File.Exists(target) && !Directory.Exists(target);
            }
            catch { return false; }
        }
    }
}
