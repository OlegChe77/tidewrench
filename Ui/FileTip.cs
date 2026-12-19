using System;
using System.IO;
using Tidewrench.Core;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Ui
{
    /// <summary>Текст всплывающей подсказки для файла или папки: полный путь, размер, дата и простое пояснение.</summary>
    public static class FileTip
    {
        public static string ForFile(string path, long size, DateTime modified)
        {
            string name = Path.GetFileName(path);
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(name);
            sb.AppendLine(L("ft.where", Path.GetDirectoryName(path)));
            sb.AppendLine(size >= 1024 ? L("ft.size.b", Fmt.Size(size), size.ToString("N0", Loc.Culture)) : L("ft.size", Fmt.Size(size)));
            if (modified.Year > 1700) sb.AppendLine(L("ft.modified", Fmt.Date(modified), Fmt.Age(modified)));
            sb.AppendLine(L("ft.type", TreemapView.KindName(ext)));
            string hint = Hint(path, ext);
            if (hint != null) { sb.AppendLine(); sb.Append(hint); }
            return sb.ToString().TrimEnd();
        }

        public static string ForFolder(string path, long size, long files)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Path.GetFileName(path.TrimEnd('\\')) is string n && n.Length > 0 ? n : path);
            sb.AppendLine(L("ft.where", path));
            if (size > 0) sb.AppendLine(L("ft.foldersize", Fmt.Size(size), Fmt.Plural(files, "p.file")));
            string hint = PlaceHint(path);
            if (hint != null) { sb.AppendLine(); sb.Append(hint); }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Что это за файл и можно ли его удалять — простыми словами.</summary>
        public static string Hint(string path, string ext)
        {
            switch (ext)
            {
                case ".iso": case ".img": return L("ft.h.iso");
                case ".zip": case ".rar": case ".7z": return L("ft.h.zip");
                case ".exe": case ".msi":
                    return IsDownloads(path) ? L("ft.h.setup.dl") : L("ft.h.setup");
                case ".mp4": case ".mkv": case ".avi": case ".mov": case ".wmv": case ".webm": case ".m4v":
                    return L("ft.h.video");
                case ".jpg": case ".jpeg": case ".png": case ".heic": case ".raw": case ".cr2": case ".nef": case ".psd":
                    return L("ft.h.photo");
                case ".vhd": case ".vhdx": return L("ft.h.vm");
                case ".dmp": case ".mdmp": return L("ft.h.dmp");
                case ".log": case ".tmp": case ".bak": case ".old": return L("ft.h.log");
                case ".pst": case ".ost": return L("ft.h.pst");
                case ".sys": case ".dll": return L("ft.h.sys");
            }
            return PlaceHint(path);
        }

        static bool IsDownloads(string p)
        {
            return p.IndexOf("\\Downloads\\", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("\\Загрузки\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string PlaceHint(string p)
        {
            if (p == null) return null;
            if (p.IndexOf("\\Windows\\", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("\\Program Files", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("ft.p.win");
            if (p.IndexOf("\\AppData\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("ft.p.appdata");
            if (p.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("ft.p.temp");
            if (IsDownloads(p + "\\")) return L("ft.p.dl");
            return null;
        }
    }
}
