using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TOKENER
{
    internal sealed class UsageReport
    {
        public readonly long?[] Days;
        public readonly int Known, Active, PeakIndex;
        public readonly decimal Total;
        public readonly decimal? Change;
        public readonly DateTime End;

        public UsageReport(long?[] history, DateTime end, int length)
        {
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
        public string Table(bool ranked) => "日期\tTokens\r\n" + string.Join("\r\n",
            Order(ranked).Select(i=>Date(i).ToString("yyyy-MM-dd") + "\t" + Days[i]));
    }

    internal sealed partial class Meter
    {
        bool analyzing, ranked;
        int span = 7;
        UsageReport report;

        void SetupAnalysis()
        {
            P<Button>("Analyze").Click += (s,e) => {
                analyzing=true;
                P<DockPanel>("Details").ShowPart(false);
                P<DockPanel>("AnalysisPage").ShowPart(true);
                DrawAnalysis();
                P<ScrollViewer>("DayScroll").ScrollToTop();
                panel.UpdateLayout();
                placement.PlacePanel(panel);
                FetchWeek();
            };
            P<Button>("AnalysisBack").Click += (s,e) => ChangePage(false);
            P<Button>("AnalysisRefresh").Click += (s,e) => Refresh();
            foreach (int days in new[]{7,14,30})
                P<RadioButton>("Range"+days).Checked += (s,e) => {
                    span=days;
                    DrawAnalysis();
                    P<ScrollViewer>("DayScroll").ScrollToTop();
                };
            P<Button>("SortDays").Click += (s,e) => {
                ranked=!ranked;
                DrawAnalysis();
                P<ScrollViewer>("DayScroll").ScrollToTop();
            };
            P<Button>("CopyDays").Click += (s,e) => {
                if (report == null || report.Known==0) return;
                try {
                    Clipboard.SetText(report.Table(ranked));
                    P<TextBlock>("AnalysisNote").Text="表格已复制，可直接粘贴到 Excel。";
                }
                catch (System.Runtime.InteropServices.ExternalException) {
                    P<TextBlock>("AnalysisNote").Text="剪贴板正忙，请稍后重试。";
                }
            };
        }

        void DrawAnalysis()
        {
            if (!analyzing) return;
            var r = report = new UsageReport(week,weekEnd,span);

            TokenChart.Draw(panel,r.Days,r.End,loadingWeek,weekError,true);
            string Date(int i) => r.Date(i).ToString("M'/'d");
            string Amount(decimal n) => r.Known==0 ? "—" : TokenChart.Short(n);
            P<TextBlock>("Coverage").Text = Date(0)+" – "+Date(span-1)+"   ·   Tokens   ·   已统计 "+r.Known+"/"+span+" 天";
            P<TextBlock>("Comparison").Text = r.Change.HasValue ?
                "较前 "+span+" 天 "+r.Change.Value.ToString("+0.#;-0.#;0")+"%" : "";
            P<TextBlock>("Mean").Text = Amount(r.Total/Math.Max(1,r.Known));
            P<TextBlock>("PeakLabel").Text = r.Active>0 ? "峰值 "+Date(r.PeakIndex) : "单日峰值";
            long peak = r.Days[r.PeakIndex].GetValueOrDefault();
            P<TextBlock>("Peak").Text=Amount(peak);
            P<TextBlock>("Active").Text = r.Known>0 ? r.Active+" 天" : "—";
            P<TextBlock>("AnalysisNote").Text = weekError ? "更新失败，暂时无法获取最新统计。" :
                r.Known<span ? "缺失日期不计入日均与合计，用量大于零算活跃。" :
                r.Change.HasValue ? "本期含今天，今日用量仍在累计。" :
                "含今天的累计值。上期记录不全或总量为零，暂无环比。";
            P<Button>("SortDays").Content=ranked ? "按日期排序" : "按用量排序";
            P<Button>("CopyDays").IsEnabled=r.Known>0;
            var list=P<StackPanel>("Days");
            list.Children.Clear();
            foreach (int i in r.Order(ranked))
            {
                long? value=r.Days[i];
                var row=new Grid { Height=29, Margin=new Thickness(0,0,6,0) };
                var label=new TextBlock { Text=i==span-1 ? "今天" : Date(i), FontSize=12,
                    VerticalAlignment=VerticalAlignment.Center, Foreground=Visuals.Brush("Muted") };
                row.Children.Add(label);
                if (value.HasValue)
                {
                    var bar=new Border { Height=6,Width=peak==0?0:124.0*value.Value/peak,
                        Background=Visuals.Brush("Short"), CornerRadius=new CornerRadius(3),
                        HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(53,0,0,0) };
                    row.Children.Add(bar);
                }
                row.Children.Add(new TextBlock { Text=value?.ToString("N0") ?? "—", FontSize=12,
                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Center });
                list.Children.Add(row);
            }
        }
    }
}
