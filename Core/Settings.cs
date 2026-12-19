using System;
using System.IO;
using System.Web.Script.Serialization;

namespace Tidewrench.Core
{
    /// <summary>Настройки пользователя в %AppData%\Tidewrench (при обновлении не затрагиваются).</summary>
    public sealed class Settings
    {
        public string Theme = "system";      // system | light | dark
        public string Lang = "";             // "" — как в Windows | ru | en
        public string LastDrive = "";
        public int ReminderDays = 0;          // 0 — напоминание выключено; 7 / 14 / 30 — как часто
        public string LastRemind = "";        // когда напоминание показывали в последний раз (ISO)

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tidewrench"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Settings Load()
        {
            try { if (File.Exists(FilePath)) return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
            catch { }
            return new Settings();
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this)); }
            catch { }
        }
    }
}
