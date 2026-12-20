using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Tidewrench.Core
{
    public sealed class CleanRoot
    {
        public string Path;
        public string Pattern;   // null — всё содержимое
        public bool Recurse = true;
    }

    /// <summary>Категория мусора. Чистим только по белому списку мест.</summary>
    public sealed class CleanCategory : INotifyPropertyChanged
    {
        public string Id { get; set; }
        string _title, _desc;
        /// <summary>Название и описание берутся из словаря по Id («cat.&lt;Id&gt;», «cat.&lt;Id&gt;.d») — поэтому следуют за языком.</summary>
        public string Title { get { return _title ?? Loc.L("cat." + Id); } set { _title = value; } }
        public string Description { get { return _desc ?? Loc.L("cat." + Id + ".d"); } set { _desc = value; } }
        public string Icon { get; set; }
        public bool NeedsAdmin { get; set; }
        public bool DefaultOn { get; set; }
        public bool IsRecycleBin { get; set; }
        public bool IsRegistry { get; set; }
        public Func<List<CleanRoot>> Roots;
        public Func<List<RegItem>> RegScan;
        public List<RegItem> Found;

        bool _checked; long _size; long _files; bool _scanned; bool _busy;
        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(params string[] names) { var h = PropertyChanged; if (h != null) foreach (var n in names) h(this, new PropertyChangedEventArgs(n)); }

        public bool IsChecked { get { return _checked; } set { if (_checked != value) { _checked = value; Raise("IsChecked"); } } }
        public long Size { get { return _size; } set { _size = value; Raise("Size", "SizeText", "HasSize"); } }
        public long Files { get { return _files; } set { _files = value; Raise("Files", "FilesText"); } }
        public bool Scanned { get { return _scanned; } set { _scanned = value; Raise("Scanned", "SizeText", "FilesText"); } }
        public bool Busy { get { return _busy; } set { _busy = value; Raise("Busy", "SizeText"); } }

        public bool Locked { get { return NeedsAdmin && !Cleaner.IsAdmin; } }
        public bool CanCheck { get { return !Locked; } }
        public bool HasSize { get { return _scanned && _size > 0; } }
        public string SizeText
        {
            get
            {
                if (_busy) return "…";
                if (!_scanned) return "—";
                if (IsRegistry) return _files > 0 ? Fmt.Plural(_files, "p.regentry") : Loc.L("clean.empty");
                return _size > 0 ? Fmt.Size(_size) : Loc.L("clean.empty");
            }
        }
        public string FilesText
        {
            get
            {
                if (Locked) return Loc.L("clean.needadmin");
                if (!_scanned) return Loc.L("clean.checking");
                if (IsRegistry) return _files > 0 ? Loc.L("clean.reg.backup") : Loc.L("clean.nothing");
                return _files > 0 ? Fmt.Plural(_files, "p.file") : Loc.L("clean.nothing");
            }
        }
    }

    public sealed class CleanResult
    {
        public long Freed; public long Deleted; public long Skipped;
        public long RegDeleted; public string Backup;
    }

    public static class Cleaner
    {
        static bool? _admin;
        public static bool IsAdmin
        {
            get
            {
                if (_admin == null)
                {
                    try { _admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
                    catch { _admin = false; }
                }
                return _admin.Value;
            }
        }

        static string Env(string n) { return Environment.GetEnvironmentVariable(n) ?? ""; }

        public static List<CleanCategory> CreateCategories()
        {
            string local = Env("LOCALAPPDATA"), win = Env("WINDIR"), pd = Env("ProgramData"), temp = Path.GetTempPath();
            var list = new List<CleanCategory>
            {
                new CleanCategory { Id = "usertemp", Icon = "", 
                    DefaultOn = true, Roots = () => new List<CleanRoot> { new CleanRoot { Path = temp } } },
                new CleanCategory { Id = "browsers", Icon = "", 
                    DefaultOn = true, Roots = BrowserCaches },
                new CleanCategory { Id = "thumbs", Icon = "", 
                    DefaultOn = true, Roots = () => new List<CleanRoot> {
                        new CleanRoot { Path = Path.Combine(local, "Microsoft\\Windows\\Explorer"), Pattern = "thumbcache_*.db", Recurse = false },
                        new CleanRoot { Path = Path.Combine(local, "Microsoft\\Windows\\Explorer"), Pattern = "iconcache_*.db", Recurse = false } } },
                new CleanCategory { Id = "dumps", Icon = "", 
                    DefaultOn = true, Roots = () => new List<CleanRoot> {
                        new CleanRoot { Path = Path.Combine(local, "CrashDumps") },
                        new CleanRoot { Path = Path.Combine(local, "Microsoft\\Windows\\WER") },
                        new CleanRoot { Path = Path.Combine(pd, "Microsoft\\Windows\\WER\\ReportArchive") },
                        new CleanRoot { Path = Path.Combine(pd, "Microsoft\\Windows\\WER\\ReportQueue") },
                        new CleanRoot { Path = Path.Combine(win, "Minidump") } } },
                new CleanCategory { Id = "recycle", Icon = "", IsRecycleBin = true, 
                    DefaultOn = false, Roots = () => new List<CleanRoot>() },
                new CleanCategory { Id = "wutemp", Icon = "", 
                    NeedsAdmin = true, DefaultOn = true, Roots = () => new List<CleanRoot> {
                        new CleanRoot { Path = Path.Combine(win, "SoftwareDistribution\\Download") },
                        new CleanRoot { Path = Path.Combine(win, "ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization\\Cache") } } },
                new CleanCategory { Id = "wintemp", Icon = "", 
                    NeedsAdmin = true, DefaultOn = true, Roots = () => new List<CleanRoot> { new CleanRoot { Path = Path.Combine(win, "Temp") } } },
                // Реестр: только записи, указывающие на удалённые файлы, и история; перед удалением — резервная копия
                new CleanCategory { Id = "regapps", Icon = "\uE71D", IsRegistry = true, DefaultOn = true, RegScan = RegCleaner.Apps },
                new CleanCategory { Id = "regrun", Icon = "\uE768", IsRegistry = true, DefaultOn = true, RegScan = RegCleaner.Run },
                new CleanCategory { Id = "regmui", Icon = "\uE8EC", IsRegistry = true, DefaultOn = true, RegScan = RegCleaner.Mui },
                new CleanCategory { Id = "reghist", Icon = "\uE81C", IsRegistry = true, DefaultOn = false, RegScan = RegCleaner.History },
            };
            foreach (var c in list) c.IsChecked = c.DefaultOn && !c.Locked;
            return list;
        }

        static List<CleanRoot> BrowserCaches()
        {
            var res = new List<CleanRoot>();
            string local = Env("LOCALAPPDATA");
            string[] userData = {
                "Google\\Chrome\\User Data", "Microsoft\\Edge\\User Data", "BraveSoftware\\Brave-Browser\\User Data",
                "Yandex\\YandexBrowser\\User Data", "Vivaldi\\User Data", "Chromium\\User Data" };
            string[] cacheNames = { "Cache", "Code Cache", "GPUCache", "DawnCache", "GrShaderCache" };
            foreach (var ud in userData)
            {
                string root = Path.Combine(local, ud);
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var prof in Directory.GetDirectories(root))
                    {
                        string n = Path.GetFileName(prof);
                        if (n != "Default" && !n.StartsWith("Profile ") && n != "Guest Profile") continue;
                        foreach (var c in cacheNames) res.Add(new CleanRoot { Path = Path.Combine(prof, c) });
                    }
                    res.Add(new CleanRoot { Path = Path.Combine(root, "ShaderCache") });
                    res.Add(new CleanRoot { Path = Path.Combine(root, "GrShaderCache") });
                }
                catch { }
            }
            string opera = Path.Combine(local, "Opera Software\\Opera Stable");
            foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) res.Add(new CleanRoot { Path = Path.Combine(opera, c) });
            string ff = Path.Combine(local, "Mozilla\\Firefox\\Profiles");
            try { if (Directory.Exists(ff)) foreach (var p in Directory.GetDirectories(ff)) res.Add(new CleanRoot { Path = Path.Combine(p, "cache2") }); } catch { }
            return res;
        }

        // ---------- Сканирование размера ----------
        static readonly TimeSpan MinAge = TimeSpan.FromHours(1);

        public static Task ScanAsync(CleanCategory c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                long size = 0, files = 0;
                if (c.IsRecycleBin) QueryRecycleBin(out size, out files);
                else if (c.IsRegistry)
                {
                    try { c.Found = c.RegScan(); files = c.Found.Sum(i => i.Count); } catch { c.Found = null; }
                }
                else
                {
                    foreach (var r in c.Roots())
                    {
                        if (ct.IsCancellationRequested) break;
                        Visit(r, ct, (fi) => { size += SafeLen(fi); files++; }, null);
                    }
                }
                c.Size = size; c.Files = files; c.Scanned = true; c.Busy = false;
            }, ct);
        }

        /// <summary>Размер и число объектов во всех корзинах. Раскладка структуры зависит от разрядности — пробуем родную, затем другую.</summary>
        public static bool QueryRecycleBin(out long size, out long items)
        {
            size = 0; items = 0;
            bool x64 = IntPtr.Size == 8;
            foreach (bool packed in new[] { !x64, x64 })
            {
                int cb = packed ? 20 : 24, off = packed ? 4 : 8;
                IntPtr p = System.Runtime.InteropServices.Marshal.AllocHGlobal(cb);
                try
                {
                    for (int i = 0; i < cb; i++) System.Runtime.InteropServices.Marshal.WriteByte(p, i, 0);
                    System.Runtime.InteropServices.Marshal.WriteInt32(p, cb);
                    if (Native.SHQueryRecycleBinW(null, p) == 0)
                    {
                        size = System.Runtime.InteropServices.Marshal.ReadInt64(p, off);
                        items = System.Runtime.InteropServices.Marshal.ReadInt64(p, off + 8);
                        return true;
                    }
                }
                catch { }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
            }
            return false;
        }

        static long SafeLen(FileInfo f) { try { return f.Length; } catch { return 0; } }

        static void Visit(CleanRoot r, CancellationToken ct, Action<FileInfo> onFile, Action<DirectoryInfo> onDirPost)
        {
            if (string.IsNullOrEmpty(r.Path) || !Directory.Exists(r.Path)) return;
            VisitDir(new DirectoryInfo(r.Path), r, ct, onFile, onDirPost, true);
        }

        static void VisitDir(DirectoryInfo dir, CleanRoot r, CancellationToken ct, Action<FileInfo> onFile, Action<DirectoryInfo> onDirPost, bool top)
        {
            if (ct.IsCancellationRequested) return;
            IEnumerable<FileInfo> files = null;
            try { files = r.Pattern == null ? dir.EnumerateFiles() : dir.EnumerateFiles(r.Pattern); } catch { }
            if (files != null)
            {
                try
                {
                    foreach (var f in files)
                    {
                        if (ct.IsCancellationRequested) return;
                        try { if (DateTime.Now - f.LastWriteTime < MinAge && r.Pattern == null && IsLiveFolder(r)) continue; } catch { }
                        onFile(f);
                    }
                }
                catch { }
            }
            if (r.Recurse)
            {
                IEnumerable<DirectoryInfo> subs = null;
                try { subs = dir.EnumerateDirectories(); } catch { }
                if (subs != null)
                {
                    try
                    {
                        foreach (var s in subs)
                        {
                            try { if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                            VisitDir(s, r, ct, onFile, onDirPost, false);
                        }
                    }
                    catch { }
                }
            }
            if (!top && onDirPost != null) onDirPost(dir);
        }

        // Временные папки с «живыми» файлами: берём только то, что старше часа
        static bool IsLiveFolder(CleanRoot r)
        {
            string p = r.Path.TrimEnd('\\');
            return p.EndsWith("Temp", StringComparison.OrdinalIgnoreCase) || p.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---------- Очистка ----------
        public static Task<CleanResult> CleanAsync(IList<CleanCategory> cats, IProgress<string> progress, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var res = new CleanResult();
                foreach (var c in cats)
                {
                    if (ct.IsCancellationRequested) break;
                    if (progress != null) progress.Report(c.Title);
                    if (c.IsRecycleBin)
                    {
                        long before = c.Size;
                        try
                        {
                            int rc = Native.SHEmptyRecycleBinW(IntPtr.Zero, null, Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
                            if (rc == 0 || unchecked((uint)rc) == 0x8000FFFF || rc == unchecked((int)0x80070490)) { res.Freed += before; res.Deleted += c.Files; }
                        }
                        catch { }
                        continue;
                    }
                    if (c.IsRegistry)
                    {
                        try
                        {
                            string bak;
                            res.RegDeleted += RegCleaner.Clean(c.RegScan(), out bak);   // находим заново: с момента проверки могло измениться
                            if (bak != null) res.Backup = bak;
                        }
                        catch { }
                        continue;
                    }
                    foreach (var r in c.Roots())
                    {
                        Visit(r, ct,
                            f =>
                            {
                                long len = SafeLen(f);
                                try { f.Attributes = FileAttributes.Normal; f.Delete(); res.Freed += len; res.Deleted++; }
                                catch { res.Skipped++; }
                            },
                            d => { try { if (!d.EnumerateFileSystemInfos().Any()) d.Delete(); } catch { } });
                    }
                }
                return res;
            }, ct);
        }
    }
}
