using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Tidewrench.Core
{
    /// <summary>
    /// Напоминание о чистке. Это задача планировщика Windows, которая раз в N дней запускает «Tidewrench --remind»:
    /// тот тихо проверяет, много ли мусора, и если да — показывает уведомление. Сам ничего не удаляет.
    /// </summary>
    public static class Reminder
    {
        public const string TaskName = "Tidewrench-Reminder";
        const long NotifyAbove = 300L * 1024 * 1024;   // напоминаем, если мусора больше 300 МБ

        static string Exe { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        static int RunTool(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        public static bool IsOn(string name = TaskName) { return RunTool("/query /tn \"" + name + "\"") == 0; }

        public static bool Enable(int days, string name = TaskName)
        {
            string xml = BuildXml(days, Exe);
            string tmp = Path.Combine(Path.GetTempPath(), "pkd-remind-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".xml");
            try
            {
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                return RunTool("/create /tn \"" + name + "\" /xml \"" + tmp + "\" /f") == 0;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static bool Disable(string name = TaskName)
        {
            if (!IsOn(name)) return true;
            return RunTool("/delete /tn \"" + name + "\" /f") == 0;
        }

        public static string BuildXml(int days, string exe)
        {
            string start = DateTime.Now.Date.AddHours(12).ToString("yyyy-MM-ddTHH:mm:ss");
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>" + System.Security.SecurityElement.Escape(Loc.L("rem.taskdesc")) + "</Description></RegistrationInfo>\r\n" +
                "  <Triggers><CalendarTrigger><StartBoundary>" + start + "</StartBoundary><Enabled>true</Enabled>" +
                "<ScheduleByDay><DaysInterval>" + days + "</DaysInterval></ScheduleByDay></CalendarTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable>" +
                "<ExecutionTimeLimit>PT10M</ExecutionTimeLimit><Enabled>true</Enabled></Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(exe) + "</Command><Arguments>--remind</Arguments></Exec></Actions>\r\n" +
                "</Task>";
        }

        /// <summary>Запуск с ключом --remind: тихая проверка и уведомление. Возвращает, когда можно закрываться.</summary>
        public static async Task RunRemindAsync()
        {
            // если программа уже открыта — напоминать незачем
            try { Mutex m; if (Mutex.TryOpenExisting("Tidewrench-single-instance", out m)) { m.Dispose(); return; } } catch { }

            var cats = Cleaner.CreateCategories().Where(c => c.DefaultOn && !c.Locked && !c.IsRecycleBin).ToList();
            await Task.WhenAll(cats.Select(c => Cleaner.ScanAsync(c, CancellationToken.None)));
            long junk = cats.Sum(c => c.Size);
            if (junk < NotifyAbove) return;

            using (var icon = new NotifyIcon())
            {
                bool clicked = false;
                try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Exe); } catch { icon.Icon = System.Drawing.SystemIcons.Information; }
                icon.Visible = true;
                icon.BalloonTipTitle = Loc.L("rem.title");
                icon.BalloonTipText = Loc.L("rem.text", Fmt.Size(junk));
                icon.BalloonTipIcon = ToolTipIcon.Info;
                icon.BalloonTipClicked += (s, e) => { clicked = true; };
                icon.ShowBalloonTip(20000);
                for (int i = 0; i < 240 && !clicked; i++) await Task.Delay(100);   // ждём до ~24 секунд
                icon.Visible = false;
                if (clicked) { try { Process.Start(Exe); } catch { } }
            }
        }
    }
}
