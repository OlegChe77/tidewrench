using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Tidewrench.Core
{
    public sealed class DupFile
    {
        public string Path, Name;
        public long Size;
        public DateTime Modified;
        public string Folder { get { return System.IO.Path.GetDirectoryName(Path); } }
    }

    public sealed class DupGroup
    {
        public long Size;
        public List<DupFile> Files = new List<DupFile>();
        /// <summary>Сколько места занимают «лишние» копии (все, кроме одной).</summary>
        public long Wasted { get { return Size * (Files.Count - 1); } }
    }

    public sealed class DupResult
    {
        public List<DupGroup> Groups = new List<DupGroup>();
        public long FilesSeen;
        public TimeSpan Elapsed;
        public bool Cancelled;
        public long Wasted { get { return Groups.Sum(g => g.Wasted); } }
    }

    /// <summary>Поиск одинаковых файлов: сначала по размеру, потом по началу файла, в конце — по полному содержимому (SHA-256).</summary>
    public sealed class DuplicateFinder
    {
        public long MinSize = 1L * 1024 * 1024;

        static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information",
            "WinSxS", "Recovery", "$WinREAgent", "AppData", "node_modules", ".git"
        };

        long _files, _hashTotal, _hashDone;
        volatile string _phase = "find";      // find | compare (не текст: подпись берёт страница)
        volatile string _current = "";

        public string Phase { get { return _phase; } }
        public string Current { get { return _current; } }
        public long FilesSeen { get { return Interlocked.Read(ref _files); } }
        public double HashProgress { get { long t = Interlocked.Read(ref _hashTotal); return t <= 0 ? 0 : Math.Min(1.0, (double)Interlocked.Read(ref _hashDone) / t); } }

        public static List<string> DefaultRoots()
        {
            var r = new List<string>();
            string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Action<string> add = p => { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !r.Contains(p, StringComparer.OrdinalIgnoreCase)) r.Add(p); };
            add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            add(Path.Combine(prof, "Downloads"));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            return r;
        }

        public Task<DupResult> RunAsync(IEnumerable<string> roots, CancellationToken ct)
        {
            var list = roots.ToList();
            return Task.Run(() => Run(list, ct));
        }

        DupResult Run(List<string> roots, CancellationToken ct)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new DupResult();
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var all = new List<DupFile>();
                foreach (var root in roots) Enumerate(root, all, seen, ct);
                res.FilesSeen = all.Count;

                var cands = all.GroupBy(f => f.Size).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
                _phase = "compare";
                Interlocked.Exchange(ref _hashTotal, cands.Sum(g => g.Sum(f => f.Size)));
                var found = new List<DupGroup>(); var lk = new object();
                var opt = new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct };
                Parallel.ForEach(cands, opt, grp =>
                {
                    long size = grp[0].Size;
                    // 1) быстрый отсев по первым 64 КБ
                    var byHead = new Dictionary<string, List<DupFile>>();
                    foreach (var f in grp)
                    {
                        ct.ThrowIfCancellationRequested();
                        string h = HashFile(f.Path, 64 * 1024, ct);
                        if (h == null) { Interlocked.Add(ref _hashDone, f.Size); continue; }
                        List<DupFile> l; if (!byHead.TryGetValue(h, out l)) byHead[h] = l = new List<DupFile>();
                        l.Add(f);
                    }
                    foreach (var head in byHead.Values)
                    {
                        if (head.Count < 2) { foreach (var f in head) Interlocked.Add(ref _hashDone, f.Size); continue; }
                        // 2) полное сравнение
                        var byFull = new Dictionary<string, List<DupFile>>();
                        foreach (var f in head)
                        {
                            _current = f.Path;
                            string h = HashFile(f.Path, long.MaxValue, ct);
                            Interlocked.Add(ref _hashDone, f.Size);
                            if (h == null) continue;
                            List<DupFile> l; if (!byFull.TryGetValue(h, out l)) byFull[h] = l = new List<DupFile>();
                            l.Add(f);
                        }
                        foreach (var same in byFull.Values.Where(v => v.Count > 1))
                        {
                            var g = new DupGroup { Size = size, Files = same.OrderBy(f => f.Modified).ThenBy(f => f.Path.Length).ToList() };
                            lock (lk) found.Add(g);
                        }
                    }
                });
                res.Groups = found.OrderByDescending(g => g.Wasted).ToList();
            }
            catch (OperationCanceledException) { res.Cancelled = true; }
            res.Elapsed = sw.Elapsed;
            return res;
        }

        void Enumerate(string root, List<DupFile> list, HashSet<string> seen, CancellationToken ct)
        {
            var stack = new Stack<string>();
            stack.Push(root.TrimEnd('\\'));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                _current = dir;
                Native.WIN32_FIND_DATA d;
                IntPtr h = Native.FindFirstFileExW(Native.LongPath(dir) + "\\*", Native.FindExInfoBasic, out d,
                    Native.FindExSearchNameMatch, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
                if (h == Native.InvalidHandle) continue;
                try
                {
                    do
                    {
                        string name = d.cFileName;
                        if (name == "." || name == "..") continue;
                        if ((d.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if ((d.dwFileAttributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                            if (SkipDirs.Contains(name)) continue;
                            stack.Push(dir + "\\" + name);
                        }
                        else
                        {
                            Interlocked.Increment(ref _files);
                            if ((d.dwFileAttributes & 0x4) != 0) continue;           // системные файлы не трогаем
                            long size = ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                            if (size < MinSize) continue;
                            string p = dir + "\\" + name;
                            if (!seen.Add(p)) continue;
                            list.Add(new DupFile { Path = p, Name = name, Size = size, Modified = Native.ToDate(d.ftLastWriteTime) });
                        }
                    } while (Native.FindNextFileW(h, out d));
                }
                finally { Native.FindClose(h); }
            }
        }

        /// <summary>SHA-256 первых limit байт файла; null, если файл не открылся.</summary>
        public static string HashFile(string path, long limit, CancellationToken ct)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[1 << 20]; long left = limit;
                    while (left > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) break;
                        sha.TransformBlock(buf, 0, n, null, 0);
                        left -= n;
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { return null; }
        }
    }
}
