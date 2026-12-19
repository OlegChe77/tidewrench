using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    /// <summary>Общее состояние между экранами.</summary>
    public static class AppState
    {
        public static List<CleanCategory> Categories = Cleaner.CreateCategories();
        public static List<StartupItem> Startup = new List<StartupItem>();
        public static HealthReport Report;        // последний отчёт «Обзора» (диски, загрузка)
        public static ScanResult Scan;
        public static string ScanRoot;
        public static string PendingScanRoot;   // другой экран просит просканировать диск
        public static event Action ScanChanged;

        public static void SetScan(ScanResult r, string root)
        {
            Scan = r; ScanRoot = root;
            var h = ScanChanged; if (h != null) h();
        }

        public static string DefaultDrive()
        {
            try
            {
                string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
                return sys.Substring(0, 3);
            }
            catch { return "C:\\"; }
        }
    }

    public static class Dialogs
    {
        /// <summary>Подтверждение с понятным текстом. Возвращает true по основной кнопке.</summary>
        public static bool Confirm(string title, string text, string okText, bool danger)
        {
            var w = new ConfirmDialog(title, text, okText, danger, true) { Owner = Application.Current.MainWindow };
            return w.ShowDialog() == true;
        }

        public static void Info(string title, string text)
        {
            var w = new ConfirmDialog(title, text, Loc.L("c.gotit"), false, false) { Owner = Application.Current.MainWindow };
            w.ShowDialog();
        }
    }
}
