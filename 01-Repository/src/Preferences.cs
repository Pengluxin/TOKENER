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

        internal static System.Diagnostics.ProcessStartInfo RemovalCommand()
        {
            using (var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TOKENER"))
                return ResolveRemoval(Assembly.GetExecutingAssembly().Location,key?.GetValue("InstallLocation") as string,
                    key?.GetValue("DisplayName") as string,key?.GetValue("UninstallString") as string);
        }

        internal static System.Diagnostics.ProcessStartInfo ResolveRemoval(string app,string folder,string name,string command)
        {
            var comparison=StringComparison.OrdinalIgnoreCase;
            if (string.IsNullOrWhiteSpace(folder) || !string.Equals(app,Path.Combine(folder,"TOKENER.exe"),comparison))
                return null;
            // Launch only the known sibling, never a command line supplied by the registry.
            string path=Path.Combine(Path.GetDirectoryName(app),"Uninstall.exe");
            if (name!=Entry || !string.Equals(command,"\""+path+"\" /uninstall",comparison) ||
                !File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("无法核实卸载程序。");
            return new System.Diagnostics.ProcessStartInfo(path,"/uninstall") { UseShellExecute=false,WorkingDirectory=folder };
        }

        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Entry);
        static readonly string FileName = Path.Combine(Folder, "settings.json");
        public AlertOptions Alerts { get; set; } = new AlertOptions();
        public int Consent { get; set; }
        public bool English { get; set; }
        public bool LocalUsage { get; set; }
        public bool Animations { get; set; } = true;
        public bool PetEnabled { get; set; } = true;
        public bool PetRoam { get; set; } = true;
        public bool PetOuter { get; set; } = true;
        public bool PetInner { get; set; } = true;
        public int PetSize { get; set; } = 1;
        public int Theme { get; set; }
        public int Palette { get; set; }
        public int PaletteVersion { get; set; } = 2;
        public int BadgeSize { get; set; } = 1;
        public bool Counterclockwise { get; set; }
        public int Weight { get; set; } = 1;
        public bool MaskBalance { get; set; }
        public bool Hotkeys { get; set; }
        public bool Presenting { get; set; }
        public long DailyGoal { get; set; }
        public long MonthlyGoal { get; set; }
        public bool GoalAlerts { get; set; } = true;
        public int Format { get; set; }
        public System.Collections.Generic.List<string> Hidden { get; set; } = new System.Collections.Generic.List<string>();
        public bool Shows(string key) => !Hidden.Contains(key);
        public int Mode { get; set; }
        public int SyncRate { get; set; } = 1;

        public static Preferences Read() => ReadFrom(FileName,
            Path.Combine(Path.GetDirectoryName(Folder),"CodexMeter","settings.json"));

        internal static Preferences ReadFrom(string fileName,string legacy)
        {
            try
            {
                bool importing = !File.Exists(fileName);
                string path = importing ? legacy : fileName;
                if (!File.Exists(path) || new FileInfo(path).Length > 65536) return new Preferences();
                var json = new JavaScriptSerializer();
                var raw = json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(path));
                // v2.3.0 stored green at index 5 and the previous default at 0.
                if (!raw.ContainsKey("PaletteVersion") && raw.TryGetValue("Palette",out var old) && old is int i && i==5)
                    raw["Palette"]=0;
                var item = json.ConvertToType<Preferences>(raw);
                if (importing || item.Consent!=Privacy.Revision) { item.Consent=0; item.LocalUsage=false; }
                if (item.DailyGoal<0 || item.DailyGoal>Budget.Limit) item.DailyGoal=0;
                if (item.MonthlyGoal<0 || item.MonthlyGoal>Budget.Limit) item.MonthlyGoal=0;
                if (item.Alerts?.Valid() != true) item.Alerts = new AlertOptions();
                if (item.Theme < 0 || item.Theme > 2) item.Theme = 0;
                if (item.Palette < 0 || item.Palette >= Visuals.Palettes.Length) item.Palette = 0;
                if (item.PetSize<0 || item.PetSize>2) item.PetSize=1;
                if (item.BadgeSize < 0 || item.BadgeSize > 2) item.BadgeSize = 1;
                if (item.Weight < 0 || item.Weight > 2) item.Weight = 1;
                if (item.Hidden == null) item.Hidden = new System.Collections.Generic.List<string>();
                if (item.Format<0 || item.Format>2) item.Format=0;
                if (item.Mode<0 || item.Mode>2) item.Mode=0;
                if (item.SyncRate<0 || item.SyncRate>=Seconds.Length) item.SyncRate=1;
                return item;
            }
            catch (Exception) { }
            return new Preferences();
        }

        internal string StoragePath { private get; set; } = FileName;
        public void Save() => SaveTo(StoragePath);
        internal void SaveTo(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicFile.Write(path,new JavaScriptSerializer().Serialize(this),false, true);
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
