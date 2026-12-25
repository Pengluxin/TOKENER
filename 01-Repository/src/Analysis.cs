using System;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace TOKENER
{
    internal sealed class MonthEstimate
    {
        public decimal Budget, Spent;
        public int Samples, Missing;
        public bool Recent;
        public double Used => (double)Math.Min(100m,100m*Spent/Budget);
        public static MonthEstimate Calculate(long?[] days, DateTime end)
        {
            if (days==null || days.Length==0) return null;
            int start=Math.Max(0,days.Length-end.Day);
            var month=days.Skip(start).Where(n=>n.HasValue).ToArray();
            if (month.Length==0) return null;

            // Usage may cover a rolling period shorter than the month. Prefer a
            // fixed baseline, then use completed days only (today is still growing).
            long?[] Before(int stop) => days.Take(stop).Skip(Math.Max(0,stop-28)).Where(n=>n.HasValue).ToArray();
            var baseline=Before(start);
            bool recent=baseline.Length<7 || !baseline.Any(n=>n>0);
            if (recent) baseline=Before(days.Length-1);
            if (!baseline.Any(n=>n>0)) return null;
            decimal daily=baseline.Average(n=>(decimal)n.Value);
            int missing=end.Day-month.Length;
            // Imputation is confined to this estimate. Reports, manual budgets
            // and notifications must never count inferred usage as reported data.
            return new MonthEstimate {
                Budget=daily*DateTime.DaysInMonth(end.Year,end.Month),
                Spent=month.Sum(n=>(decimal)n.Value)+daily*missing,
                Samples=baseline.Length, Missing=missing, Recent=recent
            };
        }
    }

    internal sealed class UsageReport
    {
        public readonly long?[] Days;
        public readonly int Known, Active, PeakIndex;
        public readonly decimal Total;
        public readonly decimal? Change;
        public readonly DateTime End;

        public UsageReport(long?[] history, DateTime end, int length)
        {
            if (length<1 || length>62) throw new ArgumentOutOfRangeException(nameof(length));
            End=end.Date;
            var padded = new long?[2*length];
            if (history != null)
            {
                int take = Math.Min(history.Length,padded.Length);
                Array.Copy(history,history.Length-take,padded,padded.Length-take,take);
            }
            Days = padded.Skip(length).ToArray();
            Known = Days.Count(x=>x.HasValue);
            Active = Days.Count(x=>x>0);
            Total = Days.Sum(x=>(decimal)x.GetValueOrDefault());
            PeakIndex = Array.LastIndexOf(Days,Days.Max());
            if (padded.All(x=>x.HasValue))
            {
                decimal prior = padded.Take(length).Sum(x=>(decimal)x.Value);
                if (prior > 0) Change = (Total-prior)*100/prior;
            }
        }

        public DateTime Date(int i) => End.AddDays(1-Days.Length+i);
        public int[] Order(bool ranked)
        {
            var order=Enumerable.Range(0,Days.Length).Reverse();
            return (ranked ? order.OrderByDescending(i=>Days[i]) : order).ToArray();
        }
        public string Table(bool ranked,bool csv=false)
        {
            string separator=csv ? "," : "\t";
            return Ui.T("日期","Date")+separator+"Tokens\r\n"+string.Join("\r\n",
                Order(ranked).Select(i=>Date(i).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) + separator +
                    (Days[i]?.ToString(CultureInfo.InvariantCulture) ?? "")));
        }
    }

    internal sealed partial class Meter
    {
        bool ranked;
        int span = 7;
        UsageReport report;

        void SetupAnalysis()
        {
            SetupReport();
            P<Button>("Analyze").Click += (s,e) => EnterPage(View.AnalysisPage);
            P<Button>("AnalysisBack").Click += (s,e) => Back();
            P<Button>("AnalysisRefresh").Click += (s,e) => Refresh();
            foreach (int days in new[]{7,14,30})
                P<RadioButton>("Range"+days).Checked += (s,e) => {
                    monthlyReport=false;
                    span=days;
                    DrawAnalysis();
                    Motion.Reveal(P<Canvas>("AnalysisPlot"));
                    Motion.Top(P<ScrollViewer>("DayScroll"));
                };
            P<Button>("SortDays").Click += (s,e) => {
                ranked=!ranked;
                DrawAnalysis();
                Motion.Enter(P<StackPanel>("Days"));
                Motion.Top(P<ScrollViewer>("DayScroll"));
            };
            P<Button>("CopyDays").Click += (s,e) => {
                if (report == null || report.Known==0) return;
                try {
                    Clipboard.SetText(report.Table(ranked));
                    Feedback("");
                    Confirm(Ui.T("表格已复制","Table copied"));
                }
                catch (System.Runtime.InteropServices.ExternalException) {
                    Feedback(Ui.T("剪贴板正忙，请稍后重试。","Clipboard busy. Try again in a moment."));
                }
            };
        }

        void DrawAnalysis()
        {
            if (!analyzing) return;
            Feedback("");
            var end=weekEnd==default(DateTime) ? DateTime.Today : weekEnd;
            if (monthlyReport) span=end.Day;
            var r = report = new UsageReport(week,end,span);
            P<StackPanel>("CalendarBox").ShowPart(monthlyReport);
            if (monthlyReport)
            {
                TokenChart.Clear(panel,true);
                var total=P<TextBlock>("AnalysisTotal");
                total.Text=r.Known==0 ? "—" : TokenChart.Short(r.Total);
                total.ToolTip=r.Known>0 ? TokenChart.Exact(r.Total) : null;
                DrawCalendar(r);
            }
            else TokenChart.Draw(panel,r.Days,r.End,loadingWeek,weekError,true);
            string Date(int i) => r.Date(i).ToString(Ui.T("M'/'d","MMM d"),Ui.Culture);
            string Amount(decimal n) => r.Known==0 ? "—" : TokenChart.Short(n);
            P<TextBlock>("Coverage").Text = Date(0)+" – "+Date(span-1)+
                Ui.T("   ·   Tokens   ·   已统计 "+r.Known+"/"+span+" 天",
                    "   ·   Tokens   ·   "+r.Known+(r.Known==span ? "" : " of "+span)+(span==1 ? " day" : " days")+" recorded");
            P<TextBlock>("Comparison").Text = monthlyReport ? Ui.T("选择日期查看用量","Select a day to see usage") : r.Change.HasValue ?
                (Ui.En ? r.Change.Value.ToString("+0.#;-0.#;0",Ui.Culture)+"% vs. previous "+span+" days" :
                    "较前 "+span+" 天 "+r.Change.Value.ToString("+0.#;-0.#;0")+"%") : "";
            P<TextBlock>("Mean").Text = Amount(r.Total/Math.Max(1,r.Known));
            P<TextBlock>("PeakLabel").Text = r.Active>0 ? Ui.T("峰值 ","Peak · ")+Date(r.PeakIndex) : Ui.T("单日峰值","Peak day");
            long peak = r.Days[r.PeakIndex].GetValueOrDefault();
            P<TextBlock>("Peak").Text=Amount(peak);
            P<TextBlock>("Active").Text = r.Known>0 ? r.Active+Ui.T(" 天",r.Active==1 ? " day" : " days") : "—";
            P<TextBlock>("AnalysisNote").Text = weekError ? Ui.T("更新失败，暂时无法获取最新统计。","Couldn't refresh usage. Try again later.") :
                monthlyReport ? Ui.T("颜色越深或越亮代表用量越高。无记录的日期不计入日均与合计。","Stronger colors mean higher usage. Totals and averages exclude missing days.") :
                r.Known<span ? Ui.T("缺失日期不计入日均与合计，用量大于零算活跃。","Missing days are excluded. Days with any usage count as active.") :
                r.Change.HasValue ? Ui.T("本期含今天，今日用量仍在累计。","Includes today's usage so far.") :
                Ui.T("含今天的累计值。上期记录不全或总量为零，暂无环比。","Includes today. The prior period has missing data or no usage.");
            P<Button>("SortDays").Content=ranked ? Ui.T("按日期排序","Sort by date") : Ui.T("按用量排序","Sort by usage");
            P<Button>("ExportDays").IsEnabled=P<Button>("CopyDays").IsEnabled=r.Known>0;
            var list=P<StackPanel>("Days");
            list.Children.Clear();
            double labelWidth=Ui.En ? 60 : 53;
            foreach (int i in r.Order(ranked))
            {
                long? value=r.Days[i];
                var row=new Grid { Height=29, Margin=new Thickness(0,0,6,0) };
                var label=new TextBlock { Text=i==span-1 ? Ui.T("今天","Today") : Date(i), FontSize=12,
                    VerticalAlignment=VerticalAlignment.Center, Foreground=Visuals.Brush("Muted") };
                row.Children.Add(label);
                if (value.HasValue)
                {
                    var bar=new Border { Height=6,Width=peak==0?0:(ContentWidth-labelWidth-139)*value.Value/peak,
                        Background=Visuals.Brush("Short"), CornerRadius=new CornerRadius(3),
                        HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(labelWidth,0,0,0) };
                    row.Children.Add(bar);
                }
                string exact=value?.ToString("N0",Ui.Numbers) ?? "—";
                row.Children.Add(new TextBlock { Text=exact, FontSize=12,MaxWidth=128,TextTrimming=TextTrimming.CharacterEllipsis,
                    ToolTip=exact.Length>15 ? TokenChart.Exact(value.Value) : null,
                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Center });
                list.Children.Add(row);
            }
        }
    }
}
