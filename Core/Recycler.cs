using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.VisualBasic.FileIO;

namespace Tidewrench.Core
{
    /// <summary>Удаление в Корзину и возврат оттуда (для кнопки «Вернуть»).</summary>
    public static class Recycler
    {
        /// <summary>На обычных дисках файл уйдёт в Корзину; на флешках и сетевых — удалится насовсем.</summary>
        public static bool IsRecyclable(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Fixed; }
            catch { return false; }
        }

        public static bool Delete(string path)
        {
            try
            {
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                return !File.Exists(path);
            }
            catch { return false; }
        }

        /// <summary>Папку целиком в Корзину. AllDialogs — чтобы Windows спросила, если папка в Корзину не помещается.</summary>
        public static bool DeleteDirectory(string path)
        {
            try
            {
                FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
                return !Directory.Exists(path);
            }
            catch { return false; }
        }

        /// <summary>Возвращает файлы из Корзины на прежнее место. Результат — сколько удалось вернуть.</summary>
        public static int Restore(IList<string> paths)
        {
            if (paths == null || paths.Count == 0) return 0;
            int n = 0;
            var th = new Thread(() => { try { n = RestoreInner(paths); } catch { } });
            th.SetApartmentState(ApartmentState.STA);
            th.Start(); th.Join();
            return n;
        }

        static object Call(object o, string name, params object[] a)
        { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }
        static object Prop(object o, string name)
        { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }

        static string Clean(string s)
        { return (s ?? "").Replace("‎", "").Replace("‏", "").Trim().TrimEnd('\\'); }

        static int RestoreInner(IList<string> paths)
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return 0;
            object shell = Activator.CreateInstance(t);
            object bin = Call(shell, "NameSpace", 10);           // 10 = Корзина
            if (bin == null) return 0;
            object items = Call(bin, "Items");
            int count = Convert.ToInt32(Prop(items, "Count"));

            var wanted = paths.Select(p => new { Path = p, Dir = Clean(Path.GetDirectoryName(p)), Name = Path.GetFileName(p), Bare = Path.GetFileNameWithoutExtension(p) }).ToList();
            var toRestore = new List<object>(); var done = new List<string>();
            for (int i = 0; i < count; i++)
            {
                object item = Call(items, "Item", i);
                string name = Convert.ToString(Prop(item, "Name"));
                string dir = Clean(Convert.ToString(Call(bin, "GetDetailsOf", item, 1)));
                var m = wanted.FirstOrDefault(w => !done.Contains(w.Path) &&
                    string.Equals(w.Dir, dir, StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(w.Bare, name, StringComparison.OrdinalIgnoreCase)));
                if (m != null) { toRestore.Add(item); done.Add(m.Path); }
            }
            foreach (var item in toRestore)
            {
                try { Call(item, "InvokeVerb", "undelete"); } catch { }
            }
            return paths.Count(p => File.Exists(p) || Directory.Exists(p));
        }
    }
}
