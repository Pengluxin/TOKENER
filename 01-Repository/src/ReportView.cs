using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        bool monthlyReport;
        int selectedDay;
        int monthKey;
        readonly Button[] cells=new Button[31];

        void SetupReport()
        {
            P<RadioButton>("RangeMonth").Checked+=(s,e)=>{
                monthlyReport=true;
                selectedDay=0;
                DrawAnalysis();
                Motion.Top(P<ScrollViewer>("DayScroll"));
                Motion.Enter(P<StackPanel>("CalendarBox"));
            };
            for (int i=0;i<7;i++)
            {
                var label=new TextBlock{ FontSize=12,HorizontalAlignment=HorizontalAlignment.Center };
                label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                P<UniformGrid>("Weekdays").Children.Add(label);
            }
            P<Button>("ExportDays").Click+=(s,e)=>ExportReport();
        }

        void Feedback(string text)
        {
            var label=P<TextBlock>("ReportFeedback");
            label.Text=text;
            label.ShowPart(text.Length>0);
        }

        void ExportReport()
        {
            ExportTo(name=>{
                var picker=new SaveFileDialog
                {
                    AddExtension=true, DefaultExt=".csv", Filter=Ui.T("CSV 表格 (*.csv)|*.csv","CSV file (*.csv)|*.csv"),OverwritePrompt=true,
                    FileName=name, Title=Ui.T("导出日期与 Token 用量","Export daily token usage"), RestoreDirectory=true
                };
                return picker.ShowDialog(panel)==true ? picker.FileName : null;
            });
        }

        void ExportTo(Func<string,string> choose)
        {
            if (dialogOpen || !analyzing || report==null || report.Known==0 || prefs.Presenting || !CanShowStats) return;
            var snapshot=report;
            int version=accountRevision;
            int generation=weekGeneration;
            bool order=ranked;
            try
            {
                dialogOpen=true;
                string file=choose("TOKENER-"+snapshot.Date(0).ToString("yyyyMMdd",CultureInfo.InvariantCulture)+"-"+
                    snapshot.End.ToString("yyyyMMdd",CultureInfo.InvariantCulture)+".csv");
                if (file==null) return;
                // A native picker pumps messages, including account changes and midnight rollover.
                if (version!=accountRevision || generation!=weekGeneration || !CanShowStats || !analyzing || prefs.Presenting)
                {
                    Feedback(Ui.T("账户或日期已变化，未导出。","Export canceled because the account or date changed."));
                    return;
                }
                if (!string.Equals(Path.GetExtension(file),".csv",StringComparison.OrdinalIgnoreCase))
                {
                    Feedback(Ui.T("请使用 .csv 扩展名。","Use the .csv file extension."));
                    return;
                }
                AtomicFile.Write(file,snapshot.Table(order,true),true,true);
                Feedback("");
                int days=snapshot.Days.Length;
                Confirm(Ui.T("已导出 "+days+" 天用量","Exported "+days+(days==1 ? " day" : " days")));
            }
            catch (Exception) { Feedback(Ui.T("未能保存，请检查写入权限，或关闭已打开的表格再试。","Couldn't save. Check folder permissions and close the spreadsheet if it's open.")); }
            finally { dialogOpen=false; }
        }

        static SolidColorBrush TileColor(int level)
        {
            var baseColor=Visuals.Brush("Surface").Color;
            var accent=Visuals.Brush("Short").Color;
            double weight=new[]{0d,.13,.33,.57,.79,1d}[level];
            byte Blend(byte a,byte b)=>(byte)Math.Round(a+(b-a)*weight);
            var brush=new SolidColorBrush(Color.FromRgb(Blend(baseColor.R,accent.R),Blend(baseColor.G,accent.G),Blend(baseColor.B,accent.B)));
            brush.Freeze();
            return brush;
        }

        internal static double Brightness(Color color)
        {
            double Linear(double c)=>c<=.04045 ? c/12.92 : Math.Pow((c+.055)/1.055,2.4);
            return .2126*Linear(color.R/255d)+.7152*Linear(color.G/255d)+.0722*Linear(color.B/255d);
        }

        internal static int WeekOffset(DateTime day) => ((int)new DateTime(day.Year,day.Month,1).DayOfWeek+6)%7;

        void BuildMonth(DateTime day)
        {
            int key=day.Year*100+day.Month;
            if (monthKey==key) return;
            selectedDay=0;
            monthKey=key;
            var grid=P<UniformGrid>("CalendarDays");
            grid.Children.Clear();
            Array.Clear(cells,0,cells.Length);
            for (int i=0;i<WeekOffset(day);i++) grid.Children.Add(new Border());
            for (int i=0;i<DateTime.DaysInMonth(day.Year,day.Month);i++)
            {
                int index=i;
                var button=cells[i]=new Button {
                    Content=(i+1).ToString(), Height=30, Padding=new Thickness(0), FontSize=12,
                    Margin=new Thickness(2), Style=(Style)panel.FindResource("DayCell")
                };
                button.Click+=(s,e)=>PickDay(index);
                button.GotKeyboardFocus+=(s,e)=>PickDay(index);
                button.PreviewKeyDown+=(s,e)=>{
                    int delta=e.Key==Key.Left ? -1 : e.Key==Key.Right ? 1 :
                        e.Key==Key.Up ? -7 : e.Key==Key.Down ? 7 : 0;
                    if (delta==0 || report==null) return;
                    cells[Math.Max(0,Math.Min(index+delta,report.Days.Length-1))].Focus();
                    e.Handled=true;
                };
                grid.Children.Add(button);
                Motion.Wire(button);
            }
        }

        void PickDay(int index)
        {
            if (!monthlyReport || report==null || index>=report.Days.Length) return;
            selectedDay=index+1;
            for (int i=0;i<report.Days.Length;i++)
            {
                cells[i].IsTabStop=i==index;
                cells[i].BorderBrush=i==index ? Visuals.Brush("Text") : Brushes.Transparent;
                cells[i].FontWeight=i==index ? FontWeights.Bold : FontWeights.Normal;
            }
            P<TextBlock>("AnalysisHint").Text=(weekError ? Ui.T("上次记录  ·  ","Last sync  ·  ") : "")+
                report.Date(index).ToString(Ui.T("M 月 d 日","MMM d"),Ui.Culture)+"   ·   "+
                (report.Days[index].HasValue ? TokenChart.Exact(report.Days[index].Value) : Ui.T("暂无记录","No data"));
        }

        void DrawCalendar(UsageReport r)
        {
            BuildMonth(r.End);
            var days=P<UniformGrid>("Weekdays");
            for (int i=0;i<7;i++)
            {
                var day=(DayOfWeek)((i+1)%7);
                var label=(TextBlock)days.Children[i];
                label.Text=Ui.En ? Ui.Culture.DateTimeFormat.GetAbbreviatedDayName(day) : "一二三四五六日"[i].ToString();
                AutomationProperties.SetName(label,Ui.Culture.DateTimeFormat.GetDayName(day));
            }
            var scale=P<StackPanel>("Scale");
            scale.Children.Clear();
            for (int i=1;i<=5;i++) scale.Children.Add(new Border{ Background=TileColor(i), CornerRadius=new CornerRadius(3),
                Width=12,Height=12,Margin=new Thickness(1,0,1,0) });
            long peak=r.Days.Max() ?? 0;
            for (int i=0;i<cells.Length && cells[i]!=null;i++)
            {
                var cell=cells[i];
                bool future=i>=r.Days.Length;
                long? n=future ? null : r.Days[i];
                int level=n>0 && peak>0 ? (int)Math.Ceiling(5m*n.Value/peak) : 0;
                string desc=future ? Ui.T("尚未到来","Future date") : n.HasValue ? TokenChart.Exact(n.Value) : Ui.T("暂无记录","No data");
                cell.IsEnabled=!future;
                if (future) cell.IsTabStop=false;
                cell.Content=!future && !n.HasValue ? "—" : (i+1).ToString();
                cell.Background=future ? Brushes.Transparent : n.HasValue && n==0 ? Visuals.Brush("Tint") : TileColor(level);
                cell.Foreground=level==0 ? Visuals.Brush("Muted") :
                    Brightness(((SolidColorBrush)cell.Background).Color)>.179 ? Brushes.Black : Brushes.White;
                cell.ToolTip=r.End.AddDays(i+1-r.End.Day).ToString(Ui.T("M 月 d 日","MMM d"),Ui.Culture)+"  ·  "+desc;
                AutomationProperties.SetName(cell,cell.ToolTip.ToString());
            }
            PickDay(selectedDay<1 || selectedDay>r.Days.Length ? r.Days.Length-1 : selectedDay-1);
        }
    }
}
