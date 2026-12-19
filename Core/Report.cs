using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace Tidewrench.Core
{
    /// <summary>Отчёт о состоянии компьютера одним HTML-файлом — чтобы показать мастеру или родственнику.</summary>
    public static class Report
    {
        static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        static string Mark(Level l) { return l == Level.Ok ? "ok" : l == Level.Warn ? "warn" : "bad"; }
        static string Word(Level l) { return Loc.L(l == Level.Ok ? "rp.ok" : l == Level.Warn ? "rp.warn" : "rp.bad"); }

        public static string Build(HealthReport r, IList<StartupItem> startup, string version)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"" + Loc.Lang + "\"><head><meta charset=\"utf-8\"><title>" + E(Loc.L("rp.title")) + "</title><style>")
              .Append("body{font:15px/1.5 'Segoe UI',Arial,sans-serif;color:#1f2937;max-width:860px;margin:32px auto;padding:0 20px}")
              .Append("h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:30px 0 10px;border-bottom:1px solid #e5e7eb;padding-bottom:6px}")
              .Append(".muted{color:#6b7280;font-size:13px}.score{display:flex;align-items:center;gap:22px;margin:18px 0}")
              .Append(".ring{width:92px;height:92px;border-radius:50%;display:flex;align-items:center;justify-content:center;font-size:32px;font-weight:700;color:#fff}")
              .Append(".ok{background:#16a34a}.warn{background:#d97706}.bad{background:#dc2626}")
              .Append("table{width:100%;border-collapse:collapse}td,th{text-align:left;padding:8px 10px;border-bottom:1px solid #f0f1f3;vertical-align:top}")
              .Append("th{font-size:12px;color:#6b7280;text-transform:uppercase}.tag{display:inline-block;padding:1px 9px;border-radius:10px;font-size:12px;font-weight:600;color:#fff}")
              .Append("</style></head><body>");
            sb.Append("<h1>" + E(Loc.L("rp.title")) + "</h1><div class=\"muted\">")
              .Append(E(Environment.MachineName)).Append(" • ").Append(E(Environment.OSVersion.VersionString)).Append(" • ")
              .Append(E(Fmt.DateTimeText(DateTime.Now))).Append(" • ").Append(E(Loc.L("rp.version", version))).Append("</div>");

            sb.Append("<div class=\"score\"><div class=\"ring ").Append(Mark(r.Level)).Append("\">").Append(r.Score).Append("</div><div><div style=\"font-size:21px;font-weight:600\">")
              .Append(E(r.Headline)).Append("</div><div class=\"muted\">").Append(E(r.SubLine)).Append("</div></div></div>");

            sb.Append("<h2>" + E(Loc.L("rp.checked")) + "</h2><table><tr><th>" + E(Loc.L("rp.item")) + "</th><th>" + E(Loc.L("rp.state")) + "</th><th>" + E(Loc.L("rp.details")) + "</th></tr>");
            foreach (var c in r.Checks.OrderByDescending(x => x.Level))
                sb.Append("<tr><td><b>").Append(E(c.Title)).Append("</b></td><td><span class=\"tag ").Append(Mark(c.Level)).Append("\">").Append(Word(c.Level))
                  .Append("</span><br>").Append(E(c.Value)).Append("</td><td>").Append(E(c.Detail)).Append("</td></tr>");
            sb.Append("</table>");

            if (r.Disks != null && r.Disks.Count > 0)
            {
                sb.Append("<h2>" + E(Loc.L("rp.disks")) + "</h2><table><tr><th>" + E(Loc.L("rp.disk")) + "</th><th>" + E(Loc.L("rp.verdict")) + "</th><th>" + E(Loc.L("rp.details")) + "</th></tr>");
                foreach (var d in r.Disks)
                    sb.Append("<tr><td><b>").Append(E(d.Title)).Append("</b><br><span class=\"muted\">").Append(E(d.Facts)).Append("</span></td><td><span class=\"tag ")
                      .Append(Mark(d.Level)).Append("\">").Append(E(d.Verdict)).Append("</span></td><td>").Append(E(d.Detail)).Append("</td></tr>");
                sb.Append("</table>");
            }

            if (r.Boot != null && r.Boot.HasData)
            {
                sb.Append("<h2>" + E(Loc.L("rp.boot")) + "</h2><p>" + Loc.L("rp.bootlast", "<b>" + E(Loc.L("t.sec", Fmt.Num(r.Boot.LastSeconds, "0.#"))) + "</b>", E(r.Boot.Verdict)) + "</p>");
                if (r.Boot.Slow.Count > 0)
                {
                    sb.Append("<table><tr><th>" + E(Loc.L("rp.program")) + "</th><th>" + E(Loc.L("rp.slowby")) + "</th></tr>");
                    foreach (var s in r.Boot.Slow.Take(8))
                        sb.Append("<tr><td>").Append(E(string.IsNullOrEmpty(s.Friendly) ? s.Exe : s.Friendly)).Append("</td><td>").Append(E(Loc.L("t.sec", Fmt.Num(s.Seconds, "0.#")))).Append("</td></tr>");
                    sb.Append("</table>");
                }
            }

            if (startup != null && startup.Count > 0)
            {
                sb.Append("<h2>" + E(Loc.L("t.startup")) + "</h2><table><tr><th>" + E(Loc.L("rp.program")) + "</th><th>" + E(Loc.L("rp.runs")) + "</th><th>" + E(Loc.L("rp.advice")) + "</th></tr>");
                foreach (var s in startup)
                    sb.Append("<tr><td>").Append(E(s.Title)).Append("</td><td>").Append(E(Loc.L(s.Enabled ? "rp.yes" : "rp.no"))).Append("</td><td>").Append(E(s.AdviceText)).Append("</td></tr>");
                sb.Append("</table>");
            }

            sb.Append("<p class=\"muted\" style=\"margin-top:34px\">" + E(Loc.L("rp.footer")) + "</p></body></html>");
            return sb.ToString();
        }
    }
}
