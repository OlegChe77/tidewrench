using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;
using static Tidewrench.Core.Loc;

namespace Tidewrench.Core
{
    public enum Level { Ok, Warn, Bad }

    /// <summary>Одна проверка здоровья: понятный заголовок, значение и совет.</summary>
    public sealed class Check
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Value { get; set; }
        public string Detail { get; set; }
        public string Icon { get; set; }
        public Level Level { get; set; }
        public string ActionPage { get; set; }     // куда перейти для исправления
        public string ActionText { get; set; }     // «Очистить», «Открыть»…
        public double Fraction { get; set; }       // 0..1 для полоски, если нужна
        public Check() { Fraction = -1; }
        public bool HasAction { get { return ActionPage != null && Level != Level.Ok; } }
    }

    public sealed class HealthReport
    {
        public List<Check> Checks = new List<Check>();
        public int Score;
        public Level Level;
        public string Headline, SubLine;
        public long JunkBytes;
        public int StartupEnabled;
        public List<DiskCard> Disks = new List<DiskCard>();
        public BootInfo Boot = new BootInfo();
    }

    public static class Health
    {
        public static Task<HealthReport> RunAsync(long junkBytes, int startupEnabled)
        {
            return Task.Run(() => Run(junkBytes, startupEnabled));
        }

        static HealthReport Run(long junkBytes, int startupEnabled)
        {
            var r = new HealthReport { JunkBytes = junkBytes, StartupEnabled = startupEnabled };
            var c = r.Checks;

            // ---- Место на дисках ----
            try
            {
                var worst = Level.Ok; string val = "—"; double frac = 0, minFree = 2; string detail;
                var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0).ToList();
                foreach (var d in drives)
                {
                    double free = (double)d.AvailableFreeSpace / d.TotalSize;
                    var lv = free < 0.08 ? Level.Bad : free < 0.15 ? Level.Warn : Level.Ok;
                    if (lv > worst) worst = lv;
                    if (free < minFree) { minFree = free; frac = 1 - free; val = L("hl.space.val", d.Name.TrimEnd('\\'), Fmt.Size(d.AvailableFreeSpace)); }
                }
                detail = worst == Level.Ok ? L("hl.space.ok")
                    : worst == Level.Warn ? L("hl.space.warn")
                    : L("hl.space.bad");
                c.Add(new Check { Id = "space", Icon = "", Title = L("hl.space.title"), Value = val, Detail = detail, Level = worst, Fraction = frac, ActionPage = "disk", ActionText = L("hl.space.act") });
            }
            catch { }

            // ---- Здоровье самого диска ----
            try { r.Disks = DiskHealth.Read(); } catch { }
            if (r.Disks.Count > 0)
            {
                var worstD = r.Disks.OrderByDescending(d => d.Level).First();
                string val = r.Disks.Count == 1 ? L("hl.smart.one", worstD.Model, worstD.Verdict.ToLower(Loc.Culture))
                    : worstD.Level == Level.Ok ? L("hl.smart.all", r.Disks.Count) : L("hl.smart.one", worstD.Model, worstD.Verdict.ToLower(Loc.Culture));
                c.Add(new Check
                {
                    Id = "smart", Icon = "", Title = L("hl.smart.title"), Value = val,
                    Detail = worstD.Level == Level.Ok ? (r.Disks.Any(d => d.Temp > 0 || d.Wear >= 0) ? L("hl.smart.ok1") : L("hl.smart.ok2")) : worstD.Detail,
                    Level = worstD.Level, ActionPage = "disks", ActionText = L("hl.more")
                });
            }
            else
            try
            {
                var bad = new List<string>(); int n = 0;
                using (var s = new ManagementObjectSearcher("SELECT Model, Status FROM Win32_DiskDrive"))
                    foreach (ManagementObject o in s.Get())
                    {
                        n++;
                        string st = Convert.ToString(o["Status"]);
                        if (!string.IsNullOrEmpty(st) && !st.Equals("OK", StringComparison.OrdinalIgnoreCase) && !st.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                            bad.Add(Convert.ToString(o["Model"]));
                    }
                if (n > 0)
                    c.Add(new Check
                    {
                        Id = "smart", Icon = "", Title = L("hl.smart.title"),
                        Value = bad.Count == 0 ? L("hl.smart.fine") : L("hl.smart.warnv"),
                        Detail = bad.Count == 0 ? L("hl.smart.d.ok") : L("hl.smart.d.bad", bad[0]),
                        Level = bad.Count == 0 ? Level.Ok : Level.Bad
                    });
            }
            catch { }

            // ---- Память ----
            try
            {
                var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
                if (Native.GlobalMemoryStatusEx(ref m))
                {
                    double used = m.dwMemoryLoad / 100.0;
                    var lv = used > 0.9 ? Level.Bad : used > 0.8 ? Level.Warn : Level.Ok;
                    c.Add(new Check
                    {
                        Id = "ram", Icon = "", Title = L("hl.ram.title"),
                        Value = L("hl.ram.val", m.dwMemoryLoad, Fmt.Size((long)m.ullTotalPhys)),
                        Detail = lv == Level.Ok ? L("hl.ram.ok") : L("hl.ram.bad"),
                        Level = lv, Fraction = used, ActionPage = "startup", ActionText = L("t.startup")
                    });
                }
            }
            catch { }

            // ---- Процессор ----
            try
            {
                float cpu = -1;
                using (var pc = new PerformanceCounter("Processor", "% Processor Time", "_Total"))
                {
                    pc.NextValue(); System.Threading.Thread.Sleep(450);
                    var vals = new List<float>();
                    for (int i = 0; i < 3; i++) { vals.Add(pc.NextValue()); System.Threading.Thread.Sleep(150); }
                    cpu = vals.Average();
                }
                if (cpu >= 0)
                {
                    var lv = cpu > 90 ? Level.Bad : cpu > 70 ? Level.Warn : Level.Ok;
                    c.Add(new Check
                    {
                        Id = "cpu", Icon = "", Title = L("hl.cpu.title"), Value = L("hl.cpu.val", Math.Round(cpu)),
                        Detail = lv == Level.Ok ? L("hl.cpu.ok") : L("hl.cpu.bad"),
                        Level = lv, Fraction = cpu / 100.0
                    });
                }
            }
            catch { }

            // ---- Время работы и перезагрузка ----
            try
            {
                var up = TimeSpan.FromMilliseconds(Native.GetTickCount64());
                bool pending = PendingReboot();
                var lv = pending ? Level.Warn : up.TotalDays > 21 ? Level.Warn : Level.Ok;
                c.Add(new Check
                {
                    Id = "uptime", Icon = "", Title = L("hl.up.title"),
                    Value = L("hl.up.val", Fmt.Uptime(up)),
                    Detail = pending ? L("hl.up.pending")
                        : up.TotalDays > 21 ? L("hl.up.long") : L("hl.up.ok"),
                    Level = lv
                });
            }
            catch { }

            // ---- Скорость включения (нужны права администратора, иначе пропускаем) ----
            try
            {
                r.Boot = BootInfo.Read();
                if (r.Boot.HasData)
                {
                    var worstApp = r.Boot.Slow.FirstOrDefault();
                    c.Add(new Check
                    {
                        Id = "boot", Icon = "", Title = L("hl.boot.title"),
                        Value = L("hl.boot.val", Fmt.Num(r.Boot.LastSeconds, "0"), r.Boot.Verdict),
                        Detail = r.Boot.Level == Level.Ok ? L("hl.boot.ok")
                            : worstApp != null ? L("hl.boot.app", string.IsNullOrEmpty(worstApp.Friendly) ? worstApp.Exe : worstApp.Friendly)
                            : L("hl.boot.slow"),
                        Level = r.Boot.Level, ActionPage = "startup", ActionText = L("t.startup")
                    });
                }
            }
            catch { }

            // ---- Автозагрузка ----
            {
                var lv = startupEnabled > 25 ? Level.Bad : startupEnabled > 12 ? Level.Warn : Level.Ok;
                c.Add(new Check
                {
                    Id = "startup", Icon = "", Title = L("t.startup"),
                    Value = L("hl.start.val", Fmt.Plural(startupEnabled, "p.program")),
                    Detail = lv == Level.Ok ? L("hl.start.ok") : L("hl.start.bad"),
                    Level = lv, ActionPage = "startup", ActionText = L("hl.start.act")
                });
            }

            // ---- Мусор ----
            {
                var lv = junkBytes > 8L << 30 ? Level.Bad : junkBytes > 1L << 30 ? Level.Warn : Level.Ok;
                c.Add(new Check
                {
                    Id = "junk", Icon = "", Title = L("hl.junk.title"), Value = L("hl.junk.val", Fmt.Size(junkBytes)),
                    Detail = lv == Level.Ok ? L("hl.junk.ok") : L("hl.junk.bad"),
                    Level = lv, ActionPage = "clean", ActionText = L("hl.junk.act")
                });
            }

            int score = 100;
            foreach (var k in c) score -= k.Level == Level.Bad ? 28 : k.Level == Level.Warn ? 11 : 0;
            r.Score = Math.Max(0, Math.Min(100, score));
            int bad2 = c.Count(k => k.Level == Level.Bad), warn = c.Count(k => k.Level == Level.Warn);
            r.Level = r.Score >= 85 ? Level.Ok : r.Score >= 55 ? Level.Warn : Level.Bad;
            r.Headline = r.Level == Level.Ok ? L("hl.head.ok") : r.Level == Level.Warn ? L("hl.head.warn") : L("hl.head.bad");
            r.SubLine = bad2 + warn == 0 ? L("hl.sub.none") :
                r.Level == Level.Ok ? L("hl.sub.ok", Fmt.Plural(bad2 + warn, "p.item")) :
                L("hl.sub.attn", Fmt.Plural(bad2 + warn, "p.item"));
            return r;
        }

        static bool PendingReboot()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) if (k != null) return true;
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) if (k != null) return true;
            }
            catch { }
            return false;
        }
    }
}
