using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Xml.Linq;

namespace Tidewrench.Core
{
    public sealed class BootRecord { public DateTime When; public double Seconds; }

    public sealed class SlowProgram
    {
        public string Exe, Friendly;
        public double Seconds;        // на сколько программа замедлила последнюю загрузку
    }

    /// <summary>Время загрузки Windows и программы, которые её тормозят. Берётся из журнала Windows (нужны права администратора).</summary>
    public sealed class BootInfo
    {
        const string Log = "Microsoft-Windows-Diagnostics-Performance/Operational";

        public List<BootRecord> Boots = new List<BootRecord>();   // новые первыми
        public List<SlowProgram> Slow = new List<SlowProgram>();
        public bool NoAccess;

        public bool HasData { get { return Boots.Count > 0; } }
        public double LastSeconds { get { return Boots.Count > 0 ? Boots[0].Seconds : 0; } }

        public Level Level { get { double s = LastSeconds; return s > 120 ? Level.Bad : s > 60 ? Level.Warn : Level.Ok; } }
        public string Verdict { get { double s = LastSeconds; return s <= 30 ? Loc.L("bv.fast") : s <= 60 ? Loc.L("bv.ok") : s <= 120 ? Loc.L("bv.slow") : Loc.L("bv.vslow"); } }

        public static BootInfo Read()
        {
            var b = new BootInfo();
            try
            {
                using (var rd = new EventLogReader(new EventLogQuery(Log, PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true }))
                {
                    EventRecord ev;
                    while (b.Boots.Count < 8 && (ev = rd.ReadEvent()) != null)
                        using (ev)
                        {
                            var d = Fields(ev);
                            string ms;
                            if (d.TryGetValue("BootTime", out ms))
                            {
                                double v; if (double.TryParse(ms, out v) && v > 0)
                                    b.Boots.Add(new BootRecord { When = ev.TimeCreated ?? DateTime.Now, Seconds = Math.Round(v / 1000.0, 1) });
                            }
                        }
                }
                // программы, замедлившие загрузку (событие 101) — берём самые свежие по каждой
                using (var rd = new EventLogReader(new EventLogQuery(Log, PathType.LogName, "*[System[(EventID=101)]]") { ReverseDirection = true }))
                {
                    EventRecord ev; int n = 0;
                    var seen = new Dictionary<string, SlowProgram>(StringComparer.OrdinalIgnoreCase);
                    while (n++ < 80 && (ev = rd.ReadEvent()) != null)
                        using (ev)
                        {
                            var d = Fields(ev);
                            string name, deg, fr;
                            if (!d.TryGetValue("Name", out name) || !d.TryGetValue("DegradationTime", out deg)) continue;
                            d.TryGetValue("FriendlyName", out fr);
                            double ms; if (!double.TryParse(deg, out ms) || ms < 2000) continue;
                            if (!seen.ContainsKey(name)) seen[name] = new SlowProgram { Exe = name, Friendly = fr, Seconds = Math.Round(ms / 1000.0, 1) };
                        }
                    b.Slow = seen.Values.OrderByDescending(s => s.Seconds).ToList();
                }
            }
            catch (EventLogNotFoundException) { }
            catch (UnauthorizedAccessException) { b.NoAccess = true; }
            catch (EventLogException) { b.NoAccess = !Cleaner.IsAdmin; }
            catch { }
            if (!b.HasData && !Cleaner.IsAdmin) b.NoAccess = true;
            return b;
        }

        static Dictionary<string, string> Fields(EventRecord ev)
        {
            var map = new Dictionary<string, string>();
            var x = XDocument.Parse(ev.ToXml());
            foreach (var e in x.Descendants().Where(e => e.Name.LocalName == "Data"))
            {
                var a = e.Attribute("Name");
                if (a != null) map[a.Value] = e.Value;
            }
            return map;
        }

        /// <summary>Сколько секунд программа добавила к загрузке (по имени exe), или 0.</summary>
        public double SlowFor(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return 0;
            string file = System.IO.Path.GetFileName(exePath);
            var s = Slow.FirstOrDefault(x => string.Equals(x.Exe, file, StringComparison.OrdinalIgnoreCase));
            return s == null ? 0 : s.Seconds;
        }
    }
}
