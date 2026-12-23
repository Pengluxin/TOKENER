using Microsoft.Win32;
using System;
using System.Reflection;
using System.Windows;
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

        public static void Initialize()
        {
            UpdateTheme();
        }

        const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        // Name, light outer/inner, dark outer/inner.
        internal static readonly string[][] Palettes = {
            new[]{"青竹","#13B69A","#166A52","#42D6B2","#259B75"},
            new[]{"海蓝","#259DE0","#28539D","#60C5FF","#5286E8"},
            new[]{"鸢尾","#9974EA","#5939A4","#C3A5FF","#9167EB"},
            new[]{"琥珀","#DB9223","#945014","#FFC865","#D88732"},
            new[]{"石墨","#788494","#354355","#D4DCE8","#8796AF"}
        };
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
            int current = (light ? 1 : 0) | (barLight ? 2 : 0) | (palette << 2);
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
            Set("WeeklyDanger", "#922139", "#FF7E91");
            Set("BarText", "#18191C", "#FAFAFA", true);
            Set("BarAlert", "#BF2631", "#FF9B98", true);
            Set("WeeklyAlert", "#922139", "#FF7E91", true);
            Set("BarHover", "#11000000", "#20FFFFFF", true);
            Set("BarBorder", "#00000000", "#18FFFFFF", true);
            Set("SwitchOff", "#C9C9C9", "#626262");
            Set("Transparent", "#01000000", "#01000000");
            return true;
        }
    }

    internal static class TokenChart
    {
        internal static string Short(decimal n)
        {
            decimal unit = n >= 1000000000 ? 1000000000 : n >= 1000000 ? 1000000 : n >= 1000 ? 1000 : 1;
            string suffix = unit == 1 ? "" : unit == 1000 ? "K" : unit == 1000000 ? "M" : "B";
            return (n / unit).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + suffix;
        }

        public static void Draw(Window panel, long?[] days, DateTime end, bool loading, bool error, bool analysis = false)
        {
            var canvas = panel.Find<Canvas>(analysis ? "AnalysisPlot" : "Plot");
            var total = panel.Find<TextBlock>(analysis ? "AnalysisTotal" : "WeekTotal");
            var hint = panel.Find<TextBlock>(analysis ? "AnalysisHint" : "WeekHint");
            int size = days?.Length ?? 7, last = size - 1;
            canvas.Children.Clear();
            decimal sum = 0;
            double max = 0;
            int count = 0;
            if (days != null)
                foreach (var n in days)
                    if (n.HasValue) { sum += n.Value; max = Math.Max(max,n.Value); count++; }
            canvas.ShowPart(count > 0);
            total.Text = count > 0 ? (analysis ? "" : count == size ? "合计 " : "已统计 ") + Short(sum) : (analysis ? "—" : "");
            total.ToolTip = count > 0 ? sum.ToString("N0") + " Tokens" : null;
            if (count == 0)
            {
                hint.Text = loading ? "正在获取每日用量…" : error ? "暂时无法获取用量，请稍后刷新。" : "暂无用量记录";
                return;
            }

            string Detail(int i) => (i == last ? "今天" : end.AddDays(i-last).ToString("M 月 d 日")) +
                "  ·  " + (days[i].HasValue ? days[i].Value.ToString("N0") + " Tokens" : "暂无记录");
            string DefaultHint() => error ? "更新失败，显示上次数据" : Detail(last) + (count < size ? "   ·   缺 " + (size-count) + " 天" : "");
            hint.Text = DefaultHint();
            var color = Visuals.Brush("Short");
            var muted = Visuals.Brush("Muted");
            var card = Visuals.Brush("Card");
            var grid = Visuals.Brush("Hairline");
            const double x0 = 38, top = 10, baseY = 78;
            double step = 258.0 / last;
            double power = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1,max))));
            double ceiling = Math.Max(2, Math.Ceiling(max / power * 2) * power / 2);
            void Add(UIElement item,double x,double y)
            {
                Canvas.SetLeft(item,x);
                Canvas.SetTop(item,y);
                canvas.Children.Add(item);
            }
            for (int j=0;j<=2;j++)
            {
                double y = top + j * (baseY-top) / 2;
                Add(new System.Windows.Shapes.Line { X2 = step*last, Stroke = grid, StrokeThickness=1 }, x0,y);
                Add(new TextBlock { Text=Short((decimal)(ceiling*(2-j)/2)), Foreground=muted, FontSize=10,
                    Width=36, TextAlignment=TextAlignment.Left },0,y-7);
            }
            double X(int i) => x0 + step*i;
            double Y(int i) => baseY - (baseY-top)*days[i].GetValueOrDefault()/ceiling;
            // Draw only adjacent reported days. Flat tangents keep the curve between
            // measured values, without inventing spikes or joining missing days.
            for (int i=1;i<size;i++)
            {
                if (!days[i-1].HasValue || !days[i].HasValue) continue;
                double left=X(i-1), right=X(i), middle=(left+right)/2;
                var curve = new PathFigure { StartPoint = new Point(left,Y(i-1)), IsFilled=false };
                curve.Segments.Add(new BezierSegment(new Point(middle,Y(i-1)),new Point(middle,Y(i)),new Point(right,Y(i)),true));
                var area = curve.Clone();
                area.IsFilled = true;
                area.Segments.Add(new LineSegment(new Point(right,baseY),false));
                area.Segments.Add(new LineSegment(new Point(left,baseY),false));
                var wash = new LinearGradientBrush(color.Color,Color.FromArgb(0,color.Color.R,color.Color.G,color.Color.B),90) {
                    MappingMode=BrushMappingMode.Absolute,StartPoint=new Point(0,top),EndPoint=new Point(0,baseY),Opacity=.15 };
                Add(new System.Windows.Shapes.Path { Data=new PathGeometry(new[]{area}),Fill=wash },0,0);
                Add(new System.Windows.Shapes.Path { Data=new PathGeometry(new[]{curve}),Stroke=color,StrokeThickness=2 },0,0);
            }
            for (int i=0;i<size;i++)
            {
                int index=i;
                var dot=new System.Windows.Shapes.Ellipse { Width=6,Height=6,Fill=i==last?color:card,
                    Stroke=color,StrokeThickness=1.8 };
                if (days[i].HasValue) Add(dot,X(i)-3,Y(i)-3);
                if (size==7 || i==last || (i % (size==14 ? 3 : 6)==0 && last-i >= (size==14 ? 2 : 5)))
                    Add(new TextBlock { Text=i==last?"今天":end.AddDays(i-last).ToString("M'/'d"),
                    Width=40,TextAlignment=TextAlignment.Center,Foreground=i==last?color:muted,FontSize=11 },X(i)-20,88);
                var target=new Border { Width=step, Height=107, Background=Brushes.Transparent };
                System.Windows.Automation.AutomationProperties.SetName(target,Detail(i));
                target.MouseEnter += (s,e) => { hint.Text=Detail(index); dot.Fill=color; };
                target.MouseLeave += (s,e) => { hint.Text=DefaultHint(); dot.Fill=index==last?color:card; };
                Add(target,X(i)-step/2,0);
            }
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

        void Resize() { fill.Width = Math.Max(0, row.ActualWidth * fraction); }

        public static string Duration(QuotaWindow item, int n, bool compact)
        {
            int minutes = item?.Minutes ?? (n == 1 ? 300 : 10080);
            if (minutes == 10080) return compact ? "7d" : "每周";
            if (minutes <= 0) return compact ? "#" + n : (n == 1 ? "主要" : "次要");
            if (minutes % 1440 == 0) return (minutes / 1440) + (compact ? "d" : " 天");
            if (minutes % 60 == 0) return (minutes / 60) + (compact ? "h" : " 小时");
            return minutes + (compact ? "m" : " 分钟");
        }

        public static bool Expired(QuotaWindow value) => value?.ResetUtc <= DateTime.UtcNow;

        public static string Percent(QuotaWindow value, bool compact)
        {
            if (value == null || Expired(value)) return "—";
            double remaining = 100 - value.UsedPercent;
            if (remaining > 0 && remaining < (compact ? 1 : 0.1)) return compact ? "<1%" : "<0.1%";
            return remaining.ToString(compact ? "0" : "0.#") + "%";
        }

        static string Relative(TimeSpan delta)
        {
            if (delta.TotalSeconds <= 0) return "";
            delta = TimeSpan.FromSeconds(Math.Ceiling(delta.TotalSeconds));
            string clock = delta.ToString(@"hh\:mm\:ss");
            return "还剩 " + (delta.Days > 0 ? delta.Days + "天 " : "") + clock;
        }

        public void Configure(Preferences prefs)
        {
            bool showTime = prefs.Shows("Time"), countdown = prefs.Shows("Countdown");
            row.Find<Grid>("Bar").ShowPart(prefs.Shows("Bars"));
            row.Find<Grid>("Times").ShowPart(showTime || countdown);
            row.Find<TextBlock>("Time").ShowPart(showTime);
            row.Find<TextBlock>("Interval").ShowPart(countdown);
        }

        public void UpdateTime(QuotaWindow value)
        {
            if (value == null) return;
            var when = row.Find<TextBlock>("Time");
            var interval = row.Find<TextBlock>("Interval");
            if (!value.ResetUtc.HasValue)
            {
                when.Text = "未提供下次恢复时间";
                when.ToolTip = null;
                interval.Text = "";
                return;
            }
            var utc = value.ResetUtc.Value;
            var local = utc.ToLocalTime();
            var remaining = utc - DateTime.UtcNow;
            when.Text = remaining <= TimeSpan.Zero ? "恢复时间已到，正在核对额度" :
                "下次恢复  " + local.ToString("M月d日 HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            when.ToolTip = "本地时间  " + local.ToString("yyyy-MM-dd HH:mm:ss zzz");
            interval.Text = Relative(remaining);
        }

        public void Render(QuotaWindow value)
        {
            if (value == null) return;
            bool late = Expired(value);
            bool weekly = value.Minutes >= 1440 || (value.Minutes == 0 && index == 2);
            fraction = late ? 0 : 1 - value.UsedPercent / 100;
            var tint = Visuals.Brush((weekly ? "Long" : "Short") + (value.IsLow && !late ? "Low" : ""));
            fill.Background = tint;
            row.Find<TextBlock>("Label").Text = Duration(value, index, false) + "剩余额度";
            var text = row.Find<TextBlock>("Value");
            text.Text = Percent(value, false);
            text.Foreground = Visuals.Brush(!late && value.IsLow ? (weekly ? "WeeklyDanger" : "Danger") : "Text");
            UpdateTime(value);
            Resize();
        }
    }
}
