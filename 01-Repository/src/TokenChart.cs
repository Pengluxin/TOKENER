using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TOKENER
{
    internal static class TokenChart
    {
        internal static string Short(decimal n)
        {
            if (n>=1000000000000000m) return n.ToString("0.##E+0", System.Globalization.CultureInfo.InvariantCulture);
            decimal unit = n >= 1000000000000m ? 1000000000000m : n >= 1000000000 ? 1000000000 : n >= 1000000 ? 1000000 : n >= 1000 ? 1000 : 1;
            string suffix = unit == 1 ? "" : unit == 1000 ? "K" : unit == 1000000 ? "M" : unit == 1000000000 ? "B" : "T";
            return (n / unit).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + suffix;
        }

        internal static void Clear(Window panel, bool analysis)
        {
            var plot=panel.Find<Canvas>(analysis ? "AnalysisPlot" : "Plot");
            if (plot.Tag is Chart chart) chart.Detach();
            plot.Children.Clear();
            plot.ShowPart(false);
            plot.Focusable=false;
            plot.Cursor=null;
            AutomationProperties.SetName(plot,"每日 Token 用量");
            AutomationProperties.SetHelpText(plot,"");
            var total=panel.Find<TextBlock>(analysis ? "AnalysisTotal" : "WeekTotal");
            var hint=panel.Find<TextBlock>(analysis ? "AnalysisHint" : "WeekHint");
            hint.Text=total.Text="";
            hint.ToolTip=total.ToolTip=null;
        }

        public static void Draw(Window panel, long?[] days, DateTime end, bool loading, bool error, bool analysis = false)
        {
            var plot=panel.Find<Canvas>(analysis ? "AnalysisPlot" : "Plot");
            var total=panel.Find<TextBlock>(analysis ? "AnalysisTotal" : "WeekTotal");
            var hint=panel.Find<TextBlock>(analysis ? "AnalysisHint" : "WeekHint");
            var prior=plot.Tag as Chart;
            int count=0;
            decimal sum=0;
            long max=0;
            if (days!=null)
                foreach (var n in days)
                    if (n.HasValue) { count++; sum+=n.Value; max=Math.Max(max,n.Value); }
            if (count==0)
            {
                Clear(panel,analysis);
                total.Text=analysis ? "—" : "";
                hint.Text=loading ? "正在获取每日用量…" : error ? "暂时无法获取用量，请稍后刷新。" : "暂无用量记录";
                return;
            }
            prior?.Detach();
            plot.Children.Clear();
            total.Text=(analysis ? "" : count==days.Length ? "合计 " : "已统计 ")+Short(sum);
            total.ToolTip=sum.ToString("N0")+" Tokens · 已统计 "+count+" 天";
            var current=new Chart(plot,hint,days,end.Date,error,count);
            current.Render(max,prior);
            plot.ShowPart(true);
        }

        // A single tab stop covers the whole plot, including days without records.
        sealed class Chart
        {
            readonly Canvas plot;
            readonly TextBlock hint;
            readonly long?[] days;
            readonly DateTime end;
            readonly bool error;
            readonly string summary;
            readonly int last;
            readonly SolidColorBrush ink=Visuals.Brush("Short"), paper=Visuals.Brush("Card");
            readonly Line guide=new Line { StrokeThickness=1 };
            readonly Ellipse halo=new Ellipse { Width=15,Height=15,Opacity=.17 };
            readonly Ellipse point=new Ellipse { Width=9,Height=9,StrokeThickness=1.7 };
            const double Top=10;
            double origin,step,bottom,ceiling;
            int pinned=-1,hover=-1,shown=-2;
            bool locked;

            public Chart(Canvas plot, TextBlock hint, long?[] days, DateTime end, bool error, int count)
            {
                this.plot=plot;
                this.hint=hint;
                this.days=days;
                this.end=end;
                this.error=error;
                last=days.Length-1;
                summary=error ? "更新失败，显示上次数据" :
                    Detail(last)+(count==days.Length ? "" : "  ·  缺 "+(days.Length-count)+" 天");
            }

            string Detail(int i)
            {
                var date=end.AddDays(i-last);
                return (date==DateTime.Today ? "今天" : date.ToString("M 月 d 日"))+
                    "  ·  "+(days[i].HasValue ? days[i].Value.ToString("N0")+" Tokens" : "暂无记录");
            }

            double X(int i) => origin+i*step;
            double Y(int i) => bottom-(bottom-Top)*days[i].GetValueOrDefault()/ceiling;

            void Add(UIElement visual,double x,double y)
            {
                visual.IsHitTestVisible=false;
                Canvas.SetLeft(visual,x);
                Canvas.SetTop(visual,y);
                plot.Children.Add(visual);
            }

            public void Render(long max, Chart prior)
            {
                double power=Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1,max))));
                ceiling=Math.Max(2, Math.Ceiling(max/power*2)*power/2);
                bottom=plot.Height-29;
                origin=34;
                var muted=Visuals.Brush("Muted");
                for (int i=0;i<3;i++)
                {
                    var label=new TextBlock { Text=Short((decimal)(ceiling*(2-i)/2)), Foreground=muted,FontSize=10 };
                    label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    origin=Math.Max(origin,Math.Ceiling(label.DesiredSize.Width)+9);
                    Add(label,0,Top+i*(bottom-Top)/2-label.DesiredSize.Height/2);
                }
                step=(Meter.ContentWidth-origin-20)/Math.Max(1,last);
                for (int i=0;i<3;i++)
                {
                    var grid=new Line { X2=step*last, Stroke=Visuals.Brush("Hairline"),StrokeThickness=1 };
                    if (i<2) grid.StrokeDashArray=new DoubleCollection { 3,3 };
                    Add(grid,origin,Top+i*(bottom-Top)/2);
                }

                DrawLine();
                int tick=days.Length<=7 ? 1 : days.Length<=14 ? 3 : 6;
                for (int i=0;i<=last;i++)
                {
                    if (days[i].HasValue && (days.Length<=14 || i==last ||
                        ((i==0 || !days[i-1].HasValue) && !days[i+1].HasValue)))
                    {
                        double size=i==last ? 6 : days.Length>7 ? 4 : 5.4;
                        Add(new Ellipse { Width=size,Height=size,Fill=i==last ? ink : paper,
                            Stroke=ink,StrokeThickness=1.6 },X(i)-size/2,Y(i)-size/2);
                    }
                    if (i==last || (i%tick==0 && (last-i)*step>=40))
                    {
                        var date=end.AddDays(i-last);
                        var label=new TextBlock { Text=date==DateTime.Today ? "今天" : date.ToString("M'/'d"),
                            Width=40,TextAlignment=TextAlignment.Center,Foreground=i==last ? Visuals.Brush("Text") : muted,
                            FontSize=11,FontWeight=i==last ? FontWeights.SemiBold : FontWeights.Normal };
                        Add(label,X(i)-20,bottom+10);
                    }
                }
                guide.Stroke=halo.Fill=point.Fill=ink;
                point.Stroke=paper;
                guide.Y2=bottom-Top;
                Add(guide,0,Top);
                Add(halo,0,0);
                Add(point,0,0);
                plot.Tag=this;
                plot.Focusable=true;
                plot.Cursor=Cursors.Hand;
                AutomationProperties.SetHelpText(plot,"移动指针查看单日用量。单击锁定或解除，方向键切换日期，Esc 取消选择。");
                plot.MouseMove+=Hover;
                plot.MouseLeave+=Leave;
                plot.MouseLeftButtonDown+=Click;
                plot.KeyDown+=KeyPressed;
                if (prior!=null && prior.last==last && prior.end==end)
                {
                    pinned=prior.pinned;
                    if (plot.IsMouseOver) hover=prior.hover;
                }
                Show();
            }

            // Bounded cubic Hermite tangents avoid invented peaks. Break the path
            // at missing samples so an absent day is never drawn as zero.
            double Tangent(int i)
            {
                if (i==0 || i==last || !days[i-1].HasValue || !days[i+1].HasValue) return 0;
                double a=Y(i)-Y(i-1),b=Y(i+1)-Y(i);
                return a*b<=0 ? 0 : 2*a*b/(a+b);
            }

            void DrawLine()
            {
                var path=new PathGeometry();
                var area=new PathGeometry();
                for (int i=0;i<last;i++)
                {
                    if (!days[i].HasValue || !days[i+1].HasValue) continue;
                    int start=i;
                    var segment=new PathFigure { StartPoint=new Point(X(i),Y(i)) };
                    while (i<last && days[i+1].HasValue)
                    {
                        segment.Segments.Add(new BezierSegment(new Point(X(i)+step/3,Y(i)+Tangent(i)/3),
                            new Point(X(i+1)-step/3,Y(i+1)-Tangent(i+1)/3),new Point(X(i+1),Y(i+1)),true));
                        i++;
                    }
                    path.Figures.Add(segment);
                    var fill=segment.Clone();
                    fill.Segments.Add(new LineSegment(new Point(X(i),bottom),false));
                    fill.Segments.Add(new LineSegment(new Point(X(start),bottom),false));
                    fill.IsClosed=true;
                    area.Figures.Add(fill);
                }
                var c=ink.Color;
                var wash=new LinearGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B),90) {
                    MappingMode=BrushMappingMode.Absolute,StartPoint=new Point(0,Top),EndPoint=new Point(0,bottom),Opacity=.17 };
                Add(new Path { Data=area,Fill=wash },0,0);
                Add(new Path { Data=path,Stroke=ink,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round },0,0);
            }

            void Show()
            {
                int i=pinned>=0 ? pinned : hover;
                if (shown==i && locked==(pinned>=0)) return;
                shown=i;
                locked=pinned>=0;
                string readout=i<0 ? summary : (error ? "上次 · " : "")+Detail(i);
                hint.Text=locked && !error ? "已选 "+end.AddDays(i-last).ToString("M'/'d")+"  ·  "+
                    (days[i].HasValue ? days[i].Value.ToString("N0")+" Tokens" : "暂无记录") : readout;
                hint.ToolTip=readout+(locked ? "\n已固定，单击同一天或按 Esc 取消" : "\n在曲线上移动查看用量，单击可固定日期");
                AutomationProperties.SetName(plot,"每日 Token 用量，"+readout+(locked ? "，已固定" : ""));
                guide.ShowPart(i>=0);
                if (i>=0)
                {
                    Canvas.SetLeft(guide,X(i));
                    guide.Opacity=locked ? .72 : .45;
                    guide.StrokeDashArray=locked ? null : new DoubleCollection { 3,2 };
                }
                int day=i<0 ? last : i;
                halo.ShowPart(days[day].HasValue);
                point.ShowPart(i>=0 && days[day].HasValue);
                Canvas.SetLeft(halo,X(day)-halo.Width/2);
                Canvas.SetTop(halo,Y(day)-halo.Height/2);
                Canvas.SetLeft(point,X(day)-point.Width/2);
                Canvas.SetTop(point,Y(day)-point.Height/2);
            }

            int Nearest(MouseEventArgs e)
            {
                double x=e.GetPosition(plot).X;
                if (x<origin-Math.Min(step/2,10)) return -1;
                return Math.Max(0,Math.Min(last,(int)Math.Round((x-origin)/step)));
            }

            void Hover(object sender,MouseEventArgs e) { hover=Nearest(e); Show(); }
            void Leave(object sender,MouseEventArgs e) { hover=-1; Show(); }

            void Click(object sender,MouseButtonEventArgs e)
            {
                plot.Focus();
                int day=Nearest(e);
                pinned=pinned==day ? -1 : day;
                hover=-1;
                Show();
                e.Handled=true;
            }

            void KeyPressed(object sender,KeyEventArgs e)
            {
                if (Keyboard.Modifiers!=ModifierKeys.None) return;
                e.Handled=Select(e.Key);
                if (e.Handled) Visuals.Announce(hint);
            }

            public bool Select(Key key)
            {
                int i=shown<0 ? last : shown;
                switch (key)
                {
                    case Key.Home: pinned=0; break;
                    case Key.End: pinned=last; break;
                    case Key.Left: pinned=Math.Max(0,i-1); break;
                    case Key.Right: pinned=Math.Min(last,i+1); break;
                    case Key.Space:
                    case Key.Enter: pinned=pinned<0 ? i : -1; break;
                    case Key.Escape:
                        if (pinned<0) return false;
                        pinned=-1;
                        break;
                    default: return false;
                }
                hover=-1;
                Show();
                return true;
            }

            public void Detach()
            {
                plot.MouseMove-=Hover;
                plot.MouseLeave-=Leave;
                plot.MouseLeftButtonDown-=Click;
                plot.KeyDown-=KeyPressed;
                plot.Tag=null;
            }
        }

        internal static bool Select(Canvas plot, Key key) => plot?.Tag is Chart chart && chart.Select(key);
    }
}
