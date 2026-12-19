using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Tidewrench.Core
{
    /// <summary>Узел дерева диска: папка, крупный файл или группа «Мелкие файлы».</summary>
    public sealed class Node
    {
        string _name;
        /// <summary>У сводного узла «Мелкие файлы (N)» подпись строится на лету — чтобы при смене языка не требовался новый скан.</summary>
        public string Name { get { return IsOther ? Loc.L("disk.small", Fmt.Count(FileCount)) : _name; } set { _name = value; } }
        public string Path;
        public bool IsDir;
        public bool IsOther;      // сводный узел «Мелкие файлы»
        public bool Denied;       // нет доступа
        public long Size;
        public long FileCount;
        public DateTime Modified;
        public Node Parent;
        public List<Node> Children;

        public string Ext
        {
            get { if (IsDir || IsOther) return ""; var e = System.IO.Path.GetExtension(Name); return e == null ? "" : e.ToLowerInvariant(); }
        }
    }

    public sealed class LargeFile
    {
        public string Path, Name;
        public long Size;
        public DateTime Modified;
        public string Folder { get { return System.IO.Path.GetDirectoryName(Path); } }
        public string Ext { get { var e = System.IO.Path.GetExtension(Name); return e == null ? "" : e.ToLowerInvariant(); } }
    }

    public sealed class ScanResult
    {
        public Node Root;
        public List<LargeFile> Large;
        public long TotalFiles;
        public TimeSpan Elapsed;
        public bool Cancelled;
        public DateTime Finished = DateTime.Now;
    }

    /// <summary>Быстрое сканирование диска через FindFirstFileEx (как у WizTree-подобных утилит).</summary>
    public sealed class DiskScanner
    {
        /// <summary>Файлы от этого размера хранятся отдельными узлами (видны на карте).</summary>
        const long KeepAsNode = 4L * 1024 * 1024;
        /// <summary>Файлы от этого размера попадают в список «Крупные файлы».</summary>
        const long LargeThreshold = 32L * 1024 * 1024;

        long _files;
        long _bytes;
        string _current = "";
        readonly List<LargeFile> _large = new List<LargeFile>();
        readonly object _lock = new object();
        CancellationToken _ct;

        public long FilesScanned { get { return Interlocked.Read(ref _files); } }
        public long BytesScanned { get { return Interlocked.Read(ref _bytes); } }
        public string Current { get { return _current; } }

        public Task<ScanResult> ScanAsync(string root, CancellationToken ct)
        {
            return Task.Run(() => Scan(root, ct), ct);
        }

        ScanResult Scan(string rootPath, CancellationToken ct)
        {
            _ct = ct;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string full = rootPath;
            if (full.Length == 2 && full[1] == ':') full += "\\";
            var root = new Node
            {
                Name = full.Length <= 3 ? full : (System.IO.Path.GetFileName(full.TrimEnd('\\')) ?? full),
                Path = full,
                IsDir = true
            };
            if (string.IsNullOrEmpty(root.Name)) root.Name = full;
            try { Walk(root, 0); } catch (OperationCanceledException) { }
            var res = new ScanResult
            {
                Root = root,
                Large = _large.OrderByDescending(f => f.Size).Take(500).ToList(),
                TotalFiles = FilesScanned,
                Elapsed = sw.Elapsed,
                Cancelled = ct.IsCancellationRequested
            };
            return res;
        }

        static string Long(string p)
        {
            if (p.StartsWith("\\\\?\\")) return p;
            if (p.StartsWith("\\\\")) return "\\\\?\\UNC\\" + p.Substring(2);
            return "\\\\?\\" + p;
        }

        void Walk(Node node, int depth)
        {
            if (_ct.IsCancellationRequested) throw new OperationCanceledException();
            _current = node.Path;

            string dirPath = node.Path.TrimEnd('\\');
            Native.WIN32_FIND_DATA d;
            IntPtr h = Native.FindFirstFileExW(Long(dirPath) + "\\*", Native.FindExInfoBasic, out d,
                Native.FindExSearchNameMatch, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == Native.InvalidHandle) { node.Denied = true; return; }

            var kids = new List<Node>();
            var subDirs = new List<Node>();
            long small = 0, smallCount = 0, fileCount = 0, sum = 0;
            try
            {
                do
                {
                    string name = d.cFileName;
                    if (name == "." || name == "..") continue;
                    if ((d.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        if ((d.dwFileAttributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue; // ссылки/junction не считаем
                        var sub = new Node { Name = name, Path = dirPath + "\\" + name, IsDir = true, Parent = node };
                        subDirs.Add(sub);
                    }
                    else
                    {
                        long size = ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                        fileCount++; sum += size;
                        Interlocked.Increment(ref _files);
                        Interlocked.Add(ref _bytes, size);
                        if (size >= KeepAsNode)
                        {
                            var fn = new Node
                            {
                                Name = name, Path = dirPath + "\\" + name, Size = size, FileCount = 1, Parent = node,
                                Modified = Native.ToDate(d.ftLastWriteTime)
                            };
                            kids.Add(fn);
                            if (size >= LargeThreshold)
                                lock (_lock) _large.Add(new LargeFile { Path = fn.Path, Name = name, Size = size, Modified = fn.Modified });
                        }
                        else { small += size; smallCount++; }
                    }
                } while (Native.FindNextFileW(h, out d));
            }
            finally { Native.FindClose(h); }

            if (depth < 2 && subDirs.Count > 1)
            {
                var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount), CancellationToken = _ct };
                Parallel.ForEach(subDirs, opt, s => Walk(s, depth + 1));
            }
            else foreach (var s in subDirs) Walk(s, depth + 1);

            foreach (var s in subDirs) { sum += s.Size; fileCount += s.FileCount; kids.Add(s); }
            if (small > 0)
                kids.Add(new Node { Path = node.Path, IsOther = true, Size = small, FileCount = smallCount, Parent = node });
            kids.Sort((a, b) => b.Size.CompareTo(a.Size));
            node.Children = kids;
            node.Size = sum;
            node.FileCount = fileCount;
        }
    }
}
