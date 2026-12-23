using Microsoft.Win32;
using System;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

namespace TOKENER
{
    internal sealed class Preferences
    {
        public static readonly int[] Seconds = { 15, 30, 60, 120 };
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Entry = "TOKENER";
        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Entry);
        static readonly string FileName = Path.Combine(Folder, "settings.json");
        public AlertOptions Alerts { get; set; } = new AlertOptions();
        public int Consent { get; set; }
        public bool LocalUsage { get; set; }
        public int Theme { get; set; }
        public int Palette { get; set; }
        public int BadgeSize { get; set; } = 1;
        public int Weight { get; set; } = 1;
        public int Format { get; set; }
        public System.Collections.Generic.List<string> Hidden { get; set; } = new System.Collections.Generic.List<string>();
        public bool Shows(string key) => !Hidden.Contains(key);
        public int Mode { get; set; }
        public int SyncRate { get; set; } = 1;

        public static Preferences Read()
        {
            try
            {
                bool importing = !File.Exists(FileName);
                string path = importing ? Path.Combine(Path.GetDirectoryName(Folder),"CodexMeter","settings.json") : FileName;
                var item = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                if (importing) { item.Consent=0; item.LocalUsage=false; }
                if (item.Alerts?.Valid() != true) item.Alerts = new AlertOptions();
                if (item.Theme < 0 || item.Theme > 2) item.Theme = 0;
                if (item.Palette < 0 || item.Palette >= Visuals.Palettes.Length) item.Palette = 0;
                if (item.BadgeSize < 0 || item.BadgeSize > 2) item.BadgeSize = 1;
                if (item.Weight < 0 || item.Weight > 2) item.Weight = 1;
                if (item.Hidden == null) item.Hidden = new System.Collections.Generic.List<string>();
                if (item.Format >= 0 && item.Format <= 2 && item.Mode >= 0 && item.Mode <= 2 && item.SyncRate >= 0 && item.SyncRate < Seconds.Length) return item;
            }
            catch (Exception) { }
            return new Preferences();
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FileName, new JavaScriptSerializer().Serialize(this));
        }

        public static bool StartOnLogin
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return String.Equals((key?.GetValue(Entry) as string)?.Trim('"'), Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                if (!value && !StartOnLogin) return;
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(Entry, "\"" + Assembly.GetExecutingAssembly().Location + "\"");
                    else key.DeleteValue(Entry, false);
                }
            }
        }
    }
}
