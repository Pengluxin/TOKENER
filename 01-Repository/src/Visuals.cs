using Microsoft.Win32;
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace TOKENER
{
    internal static class Visuals
    {
        public static T Load<T>(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return (T)XamlReader.Load(stream);
        }

        public static T Find<T>(this FrameworkElement e, string name) where T : class
            => (T)e.FindName(name);

        public static void ShowPart(this FrameworkElement e, bool visible)
            => e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        public static SolidColorBrush Brush(string name) => (SolidColorBrush)Application.Current.Resources[name];

        internal static void Announce(TextBlock label)
        {
            if (label.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(label)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        internal static void FieldError(TextBox field,string message)
        {
            field.Tag=string.IsNullOrEmpty(message) ? null : "Invalid";
            field.ToolTip=string.IsNullOrEmpty(message) ? null : message;
            System.Windows.Automation.AutomationProperties.SetHelpText(field,message ?? "");
        }

        public static void Initialize()
        {
            Ui.Install();
            UpdateTheme();
            Application.Current.Resources.MergedDictionaries.Add(Load<ResourceDictionary>("Theme.xaml"));
        }

        const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        // Name, light outer/inner, dark outer/inner.
        internal static readonly string[][] Palettes = {
            new[]{"青竹","#13B69A","#166A52","#42D6B2","#259B75"},
            new[]{"海蓝","#259DE0","#28539D","#60C5FF","#5286E8"},
            new[]{"鸢尾","#9974EA","#5939A4","#C3A5FF","#9167EB"},
            new[]{"琥珀","#DB9223","#945014","#FFC865","#D88732"},
            new[]{"石墨","#788494","#354355","#D4DCE8","#8796AF"},
            new[]{"黑白","#151515","#727272","#FFFFFF","#ABABAB"}
        };
        static readonly string[] EnglishPalettes={"Bamboo","Ocean","Iris","Amber","Graphite","Monochrome"};
        internal static string PaletteName(int index) => Ui.En ? EnglishPalettes[index] : Palettes[index][0];
        static int state = -1, theme, palette;
        public static bool ApplyAppearance(Preferences prefs)
        {
            theme = prefs.Theme;
            palette = prefs.Palette;
            return UpdateTheme();
        }
        public static bool UpdateTheme()
        {
            bool light = true, barLight = true;
            try
            {
                light = (int)Registry.GetValue(Personalize, "AppsUseLightTheme", 1) != 0;
                barLight = (int)Registry.GetValue(Personalize, "SystemUsesLightTheme", 1) != 0;
            }
            catch (Exception) { }
            if (theme != 0) light = theme == 1;
            bool contrast=SystemParameters.HighContrast;
            int current = (light ? 1 : 0) | (barLight ? 2 : 0) | (palette << 2);
            if (contrast) current |= 256;
            if (contrast && (Brush("Surface")?.Color!=SystemColors.WindowColor ||
                Brush("Text")?.Color!=SystemColors.WindowTextColor)) state=-1;
            if (current == state) return false;
            state = current;
            void Set(string name, string normal, string dark, bool taskbar = false)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString((taskbar ? barLight : light) ? normal : dark));
                brush.Freeze();
                Application.Current.Resources[name] = brush;
            }
            Set("Text", "#171717", "#F3F3F3");
            Set("Muted", "#676767", "#B4B4B4");
            Set("PetSleep", "#7665B9", "#CCBAFF");
            Set("Surface", "#FFFFFF", "#212121");
            Set("Card", "#FFFFFF", "#212121");
            Set("Stroke", "#17000000", "#26FFFFFF");
            Set("Hairline", "#1B000000", "#22FFFFFF");
            Set("Track", "#EBEBEB", "#424242");
            Set("Tint", "#F3F3F3", "#303030");
            Set("Hover", "#0F000000", "#18FFFFFF");
            Set("Accent", "#171717", "#F9F9F9");
            Set("OnAccent", "#FFFFFF", "#171717");
            var colors = Palettes[palette];
            Set("Short", palette == 0 ? "#10A37F" : colors[1], colors[3]);
            Set("Outer", colors[1], colors[3], true);
            Set("Long", colors[2], colors[4]);
            Set("Inner", colors[2], colors[4], true);
            Set("PreviewBar", "#EBEDF0", "#28292C", true);
            for(int i=0;i<Palettes.Length;i++)
            {
                Set("SwatchA"+i,Palettes[i][1],Palettes[i][3]);
                Set("SwatchB"+i,Palettes[i][2],Palettes[i][4]);
            }
            Set("ShortLow", "#E34C51", "#FF7475");
            Set("OuterLow", "#E7474E", "#FF7475", true);
            Set("LongLow", "#A6253D", "#D13C57");
            Set("InnerLow", "#A6253D", "#D13C57", true);
            Set("Ok", "#128154", "#62D99D");
            Set("Danger", "#BF2631", "#FF9B98");
            Set("OnDanger", "#FFFFFF", "#241416");
            Set("WeeklyDanger", "#922139", "#FF7E91");
            Set("BarText", "#18191C", "#FAFAFA", true);
            Set("BarAlert", "#BF2631", "#FF9B98", true);
            Set("WeeklyAlert", "#922139", "#FF7E91", true);
            Set("BarHover", "#11000000", "#20FFFFFF", true);
            Set("BarBorder", "#00000000", "#18FFFFFF", true);
            Set("SwitchOff", "#858585", "#787878");
            Set("SwitchHandle", "#FFFFFF", "#FFFFFF");
            Set("FocusStroke", "#006F59", "#73ECD1");
            Set("Transparent", "#01000000", "#01000000");
            if (contrast) ApplyContrast(SystemColors.WindowColor,SystemColors.WindowTextColor);
            return true;
        }

        internal static void ApplyContrast(Color paper,Color ink)
        {
            void Use(Color color,params string[] keys)
            {
                var brush=new SolidColorBrush(color);
                brush.Freeze();
                foreach (var key in keys) Application.Current.Resources[key]=brush;
            }
            Color Blend(double ratio)
            {
                byte Value(byte a,byte b)=>(byte)Math.Round(a+(b-a)*ratio);
                return Color.FromRgb(Value(paper.R,ink.R),Value(paper.G,ink.G),Value(paper.B,ink.B));
            }
            Use(paper,"Surface","Card","OnAccent","OnDanger","PreviewBar","SwitchHandle");
            Use(ink,"Text","Muted","PetSleep","Stroke","Accent","Short","Long","Outer","Inner","ShortLow","LongLow",
                "OuterLow","InnerLow","Ok","Danger","WeeklyDanger","BarText","BarAlert","WeeklyAlert","BarBorder","FocusStroke");
            Use(Blend(.12),"Tint","BarHover","Hover");
            Use(Blend(.32),"Track","Hairline");
            Use(Blend(.58),"SwitchOff");
        }
    }

    internal sealed class QuotaRow
    {
        readonly StackPanel row = Visuals.Load<StackPanel>("Row.xaml");
        readonly Border fill;
        readonly int index;
        double fraction;
        public QuotaRow(ContentControl parent, int n)
        {
            index = n;
            parent.Content = row;
            fill = row.Find<Border>("Fill");
            row.SizeChanged += (s,e) => Resize();
        }

        void Resize() { Motion.Fill(fill,Math.Max(0,row.ActualWidth*fraction)); }

        public static string Duration(QuotaWindow item, int n, bool compact)
        {
            int minutes = item?.Minutes ?? (n == 1 ? 300 : 10080);
            if (Ui.En && !compact)
            {
                if (minutes==10080) return "Weekly";
                if (minutes<=0) return n==1 ? "Primary" : "Secondary";
                if (minutes%1440==0) return minutes==1440 ? "Daily" : minutes/1440+" days";
                if (minutes%60==0) return minutes==60 ? "1 hour" : minutes/60+" hours";
                return minutes+" min";
            }
            if (minutes == 10080) return compact ? "7d" : "每周";
            if (minutes <= 0) return compact ? "#" + n : (n == 1 ? "主要" : "次要");
            if (minutes % 1440 == 0) return (minutes / 1440) + (compact ? "d" : " 天");
            if (minutes % 60 == 0) return (minutes / 60) + (compact ? "h" : " 小时");
            return minutes + (compact ? "m" : " 分钟");
        }

        internal static string QuotaLabel(QuotaWindow w,int index)
        {
            if (!Ui.En) return QuotaRow.Duration(w,index,false)+"额度";
            if (w.Minutes<=0) return index==1 ? "Primary quota" : "Secondary quota";
            if (w.Minutes==10080) return "Weekly quota";
            if (w.Minutes==1440) return "Daily quota";
            if (w.Minutes%1440==0) return w.Minutes/1440+"-day quota";
            if (w.Minutes%60==0) return w.Minutes/60+"-hour quota";
            return w.Minutes+"-minute quota";
        }

        public static bool Expired(QuotaWindow value) => value?.ResetUtc <= DateTime.UtcNow;

        // With a monthly inner ring the single official period moves to the outer ring.
        internal static bool UsesInner(QuotaWindow value,int index,bool pair,bool monthly) =>
            !monthly && (pair ? index==2 : value?.Minutes>=1440);

        internal static string Warning(QuotaWindow value) =>
            value?.IsLow!=true || Expired(value) ? "" : value.UsedPercent>=100 ? Ui.T("已用尽","Depleted") : Ui.T("偏低","Low");

        public static string Percent(QuotaWindow value, bool compact)
        {
            if (value == null || Expired(value)) return "—";
            double remaining = 100 - value.UsedPercent;
            if (remaining > 0 && remaining < (compact ? 1 : 0.1)) return compact ? "<1%" : "<0.1%";
            string shown=remaining.ToString(compact ? "0" : "0.#",Ui.Numbers);
            // A red 10% must not imply the reading is still at the threshold.
            if (value.IsLow && shown==QuotaWindow.WarningPercent.ToString()) return "<"+shown+"%";
            return shown+"%";
        }

        internal static string Relative(TimeSpan delta)
        {
            if (delta.TotalSeconds <= 0) return "";
            delta = TimeSpan.FromSeconds(Math.Ceiling(delta.TotalSeconds));
            string clock = delta.ToString(@"hh\:mm\:ss");
            if (Ui.En) return (delta.Days>0 ? delta.Days+"d " : "")+clock+" left";
            return "还剩 " + (delta.Days > 0 ? delta.Days + " 天 " : "") + clock;
        }

        public void Configure(Preferences prefs,bool compact)
        {
            row.Margin=compact ? new Thickness(0,3,0,5) : new Thickness(0,7,0,10);
            row.Find<Grid>("Bar").Margin=compact ? new Thickness(0,4,0,5) : new Thickness(0,6,0,8);
            bool showTime = prefs.Shows("Time"), countdown = prefs.Shows("Countdown");
            row.Find<Grid>("Bar").ShowPart(prefs.Shows("Bars"));
            row.Find<Grid>("Times").ShowPart(showTime || countdown);
            row.Find<TextBlock>("Time").ShowPart(showTime);
            row.Find<TextBlock>("Interval").ShowPart(countdown);
        }

        internal static string LocalReset(DateTime utc,bool seconds)
        {
            var local=utc.ToLocalTime();
            if (Ui.En)
            {
                string date=local.Date==DateTime.Today ? "today" : local.Date==DateTime.Today.AddDays(1) ?
                    "tomorrow" : local.ToString("MMM d",Ui.Culture);
                return date+" at "+local.ToString(seconds ? "HH:mm:ss" : "HH:mm",Ui.Culture);
            }
            string day=local.Date==DateTime.Today ? "今天" : local.Date==DateTime.Today.AddDays(1) ? "明天" :
                local.ToString("M 月 d 日", System.Globalization.CultureInfo.InvariantCulture);
            return day+" "+local.ToString(seconds ? "HH:mm:ss" : "HH:mm");
        }

        internal static string ResetText(DateTime utc,bool seconds) =>
            Ui.En ? "Resets "+LocalReset(utc,seconds) : LocalReset(utc,seconds)+" 恢复";

        public void UpdateTime(QuotaWindow value)
        {
            if (value == null) return;
            var when = row.Find<TextBlock>("Time");
            var interval = row.Find<TextBlock>("Interval");
            if (!value.ResetUtc.HasValue)
            {
                when.Text = Ui.T("未提供下次恢复时间","Reset time unavailable");
                when.ToolTip = null;
                System.Windows.Automation.AutomationProperties.SetHelpText(when,"");
                interval.Text = "";
                return;
            }
            var utc = value.ResetUtc.Value;
            var local = utc.ToLocalTime();
            var remaining = utc - DateTime.UtcNow;
            when.Text = remaining <= TimeSpan.Zero ? Ui.T("恢复时间已到，正在核对额度","Checking new quota…") :
                ResetText(utc,interval.Visibility!=Visibility.Visible);
            when.ToolTip = Ui.T("下次恢复（本地时间）  ","Next reset (local time)  ") + local.ToString("yyyy-MM-dd HH:mm:ss zzz");
            System.Windows.Automation.AutomationProperties.SetHelpText(when,(string)when.ToolTip);
            interval.Text = Relative(remaining);
        }

        public void Render(QuotaWindow value,bool pair,bool monthly)
        {
            if (value == null) return;
            bool late = Expired(value);
            bool inner=UsesInner(value,index,pair,monthly);
            fraction = late ? 0 : 1 - value.UsedPercent / 100;
            var tint = Visuals.Brush((inner ? "Long" : "Short") + (value.IsLow && !late ? "Low" : ""));
            fill.Background = tint;
            row.Find<TextBlock>("Label").Text = Ui.En ? QuotaLabel(value,index)+" left" :
                Duration(value,index,false)+"剩余额度";
            var rail=row.Find<Border>("Rail");
            rail.Background=Visuals.Brush("Track");
            double used=value.UsedPercent;
            string amount=used>0 && used<.1 ? "<0.1" : used>99.9 && used<100 ? ">99.9" : used.ToString("0.#",Ui.Numbers);
            rail.ToolTip=late ? Ui.T("正在核对新周期","Checking for a new window") : Ui.En ? amount+"% used" : "已用 "+amount+"%";
            fill.ToolTip=rail.ToolTip;
            var text = row.Find<TextBlock>("Value");
            text.Text = Percent(value, false);
            var warning=row.Find<TextBlock>("LowLabel");
            warning.Text=Warning(value);
            bool low=warning.Text.Length>0;
            text.Foreground = Visuals.Brush(low ? (inner ? "WeeklyDanger" : "Danger") : "Text");
            warning.Foreground=text.Foreground;
            row.Find<Border>("LowTag").ShowPart(low);
            UpdateTime(value);
            Resize();
        }
    }
}
