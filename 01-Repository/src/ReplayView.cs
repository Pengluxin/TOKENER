using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        readonly ReplayHistory replay=new ReplayHistory();
        readonly string[] laneIds={"First","Second"};
        ReplayView replayView;
        int replayHours=5,peakLane=-1;
        DateTime? replayPin,replayAnchor;
        DateTime replayTrimAt;
        bool replayDrag;

        void SetupReplay()
        {
            P<Button>("OpenReplay").Click+=(s,e)=>EnterPage(View.ReplayPage);
            P<Button>("ReplayBack").Click+=(s,e)=>Back();
            P<Button>("ReplayLive").Click+=(s,e)=>FollowReplay();
            P<Button>("ReplayCompare").Click+=(s,e)=>{
                if (!HasReplay || !replayPin.HasValue) return;
                peakLane=-1;
                replayAnchor=replayAnchor.HasValue ? null : replayPin;
                ShowReplayPoint(replayView.Nearest(replayPin.Value));
                P<Canvas>("ReplayPlot").Focus();
            };
            P<Button>("ReplayClear").Click+=(s,e)=>{
                P<Border>("EraseBar").ShowPart(true);
                P<Button>("KeepReplay").Focus();
            };
            P<Button>("KeepReplay").Click+=(s,e)=>DismissErase();
            P<Button>("EraseNow").Click+=(s,e)=>{
                ClearReplay();
                RenderReplay(DateTime.UtcNow);
                P<Button>("ReplayBack").Focus();
                Confirm(Ui.T("回放记录已清空","Replay cleared"));
            };
            void Range(string name,int hours)
            {
                P<RadioButton>(name).Checked+=(s,e)=>{
                    replayHours=hours;
                    ResetReplayView();
                    Motion.Top(P<ScrollViewer>("ReplayScroll"));
                    RenderReplay(DateTime.UtcNow);
                    Motion.Enter(P<StackPanel>("ReplayData"),0,3,130);
                    Motion.Reveal(P<Canvas>("ReplayPlot"));
                };
            }
            Range("ReplayHour",1);
            Range("ReplayFive",5);
            Range("ReplayDay",24);
            P<Button>("JumpFirst").Click+=(s,e)=>ShowPeak(0);
            P<Button>("JumpSecond").Click+=(s,e)=>ShowPeak(1);
            var plot=P<Canvas>("ReplayPlot");
            plot.MouseLeftButtonDown+=(s,e)=>{
                if (!HasReplay) return;
                plot.Focus();
                replayDrag=plot.CaptureMouse();
                SeekReplay(e.GetPosition(plot).X,true);
                e.Handled=true;
            };
            plot.MouseMove+=(s,e)=>{
                if (HasReplay && (replayDrag || !replayPin.HasValue)) SeekReplay(e.GetPosition(plot).X,replayDrag);
            };
            plot.MouseLeftButtonUp+=(s,e)=>{
                if (!replayDrag) return;
                SeekReplay(e.GetPosition(plot).X,true);
                plot.ReleaseMouseCapture();
                e.Handled=true;
            };
            plot.LostMouseCapture+=(s,e)=>replayDrag=false;
            plot.MouseLeave+=(s,e)=>{ if (!replayPin.HasValue && HasReplay) ShowReplayPoint(replayView.Frames.Length-1); };
            plot.PreviewKeyDown+=(s,e)=>{ if (ReplayKey(e.Key)) e.Handled=true; };
            panel.IsVisibleChanged+=(s,e)=>{
                if (!panel.IsVisible && page==View.ReplayPage) ResetReplayView();
            };
        }

        bool HasReplay=>replayView!=null && replayView.Frames.Length>0;

        void DismissErase()
        {
            P<Border>("EraseBar").ShowPart(false);
            P<Button>("ReplayClear").Focus();
        }
        bool CancelReplaySelection()
        {
            if (P<Border>("EraseBar").Visibility==Visibility.Visible) { DismissErase(); return true; }
            if (!replayPin.HasValue) return false;
            FollowReplay();
            return true;
        }

        void ResetReplayView()
        {
            var plot=P<Canvas>("ReplayPlot");
            if (plot.IsMouseCaptured) plot.ReleaseMouseCapture();
            replayView=null;
            replayAnchor=replayPin=null;
            peakLane=-1;
            replayDrag=false;
            plot.Children.Clear();
            AutomationProperties.SetName(plot,Ui.T("历史剩余额度","Quota remaining over time"));
            P<Canvas>("ReplayCursor").Children.Clear();
            P<StackPanel>("ReplayEventsList").Children.Clear();
            P<Border>("EraseBar").ShowPart(false);
            foreach (string field in new[]{"ReplayMoment","ReplayHint","ReplayState","ReplayFirstName","ReplayFirstLeft",
                "ReplaySecondName","ReplaySecondLeft","JumpFirstTime","JumpFirstDelta","JumpSecondTime","JumpSecondDelta"})
                P<TextBlock>(field).Text="";
            foreach(string id in laneIds) AutomationProperties.SetName(P<Button>("Jump"+id),Ui.T("查看最大降幅","Show largest drop"));
        }
        void ClearReplay()
        {
            replay.Clear();
            ResetReplayView();
        }

        void TickReplay(DateTime now)
        {
            if (now<replayTrimAt && replayTrimAt<=now.AddMinutes(1)) return;
            replayTrimAt=now.AddSeconds(30);
            replay.Trim(now);
            if (page==View.ReplayPage && panel.IsVisible && !prefs.Presenting) RenderReplay(now);
        }

        void RenderReplay(DateTime now)
        {
            bool enabled=prefs.Shows("Replay");
            P<Button>("OpenReplay").ShowPart(enabled && (data?.HasWindows==true || replay.Count>0) && data?.NeedsLogin!=true);
            if (!enabled)
            {
                replay.Clear();
                if (replayView!=null) ResetReplayView();
            }
            if (page!=View.ReplayPage || clock.IsEnabled && !panel.IsVisible) return;
            if (!enabled || data?.NeedsLogin==true) { ChangePage(false); return; }
            replayView=replay.View(now,replayHours);
            P<Button>("ReplayClear").IsEnabled=replay.Count>0;
            P<StackPanel>("ReplayEmpty").ShowPart(!HasReplay);
            P<StackPanel>("ReplayData").ShowPart(HasReplay);
            if (!HasReplay)
            {
                ResetReplayView();
                P<TextBlock>("ReplayEmptyTitle").Text=replay.Count>0 ? Ui.T("这段时间没有读数","No readings in this range") : Ui.T("等待下一次在线读数","Waiting for the next sync");
                P<TextBlock>("ReplayEmptyNote").Text=replay.Count>0 ? Ui.T("切换到更长的时间范围查看之前的记录。","Choose a longer time range to see earlier readings.") :
                    Ui.T("核实周期额度后，这里会开始记录。点数、月估和离线记录不参与回放。","Replay starts after your limits sync. It excludes credits, monthly estimates and offline readings.");
                return;
            }
            var frames=replayView.Frames;
            if (replayPin<frames[0].At || replayPin>frames.Last().At) { replayAnchor=replayPin=null; peakLane=-1; }
            if (replayAnchor<frames[0].At || replayAnchor>frames.Last().At) replayAnchor=null;
            if (peakLane>=0 && replayView.Peaks[peakLane]?.End.At!=replayPin) peakLane=-1;
            P<TextBlock>("ReplayState").Text=data?.Source=="本地记录" || data?.Error!=null ||
                (now-frames.Last().At).TotalMinutes>4 ? Ui.T("上次在线","Last sync") : Ui.T("最新读数","Latest reading");
            for (int i=0;i<2;i++)
            {
                string id=laneIds[i];
                P<StackPanel>("Replay"+id).ShowPart(replayView.Present[i]);
                var peak=replayView.Peaks[i];
                var jump=P<Button>("Jump"+id);
                jump.ShowPart(peak!=null);
                if (peak==null) continue;
                string label=peak.End.Values[i].Name;
                string when=ClockTime(peak.Begin.At)+" – "+ClockTime(peak.End.At);
                if (peak.Begin.At.ToLocalTime().Date!=peak.End.At.ToLocalTime().Date)
                    when=ClockTime(peak.Begin.At)+Ui.T(" – 次日 "," – next day ")+ClockTime(peak.End.At);
                string drop=Num(peak.Drop)+Ui.T(" 个百分点"," pp");
                P<TextBlock>("Jump"+id+"Time").Text=label+"   "+when;
                P<TextBlock>("Jump"+id+"Delta").Text=drop;
                AutomationProperties.SetName(jump,Ui.T("定位"+label+"额度最大降幅，"+when+"，下降 "+drop,
                    "Largest drop for "+label+", "+when+", down "+Num(peak.Drop)+" percentage points"));
            }
            P<Border>("PeakCard").ShowPart(replayView.Peaks.Any(p=>p!=null));
            ReplayChart.Draw(P<Canvas>("ReplayPlot"),frames);
            DrawReplayEvents(frames);
            ShowReplayPoint(replayPin.HasValue ? replayView.Nearest(replayPin.Value) : frames.Length-1);
        }

        static string ReplayTime(DateTime utc)
        {
            var t=utc.ToLocalTime();
            return (t.Date==DateTime.Today ? Ui.T("今天 ","Today ") : t.Date==DateTime.Today.AddDays(-1) ? Ui.T("昨天 ","Yesterday ") :
                t.ToString(Ui.T("M 月 d 日 ","MMM d "),Ui.Culture))+t.ToString("HH:mm:ss",Ui.Culture);
        }

        void FollowReplay()
        {
            replayAnchor=replayPin=null;
            peakLane=-1;
            if (HasReplay) ShowReplayPoint(replayView.Frames.Length-1);
            P<Canvas>("ReplayPlot").Focus();
        }

        void ShowPeak(int index)
        {
            var peak=replayView?.Peaks[index];
            if (peak==null) return;
            replayAnchor=null;
            PinReplay(replayView.Nearest(peak.End.At),index);
            Motion.Top(P<ScrollViewer>("ReplayScroll"));
            P<Canvas>("ReplayPlot").Focus();
        }

        void PinReplay(int index,int lane=-1)
        {
            if (!HasReplay) return;
            index=Math.Max(0,Math.Min(index,replayView.Frames.Length-1));
            replayPin=replayView.Frames[index].At;
            peakLane=lane;
            ShowReplayPoint(index);
        }

        void SeekReplay(double x,bool pin)
        {
            if (!HasReplay) return;
            int index=replayView.Nearest(ReplayChart.TimeAt(replayView.Frames,x));
            if (pin) PinReplay(index);
            else ShowReplayPoint(index);
        }

        bool ReplayKey(Key key)
        {
            if (!HasReplay) return false;
            int last=replayView.Frames.Length-1;
            int index=replayPin.HasValue ? replayView.Nearest(replayPin.Value) : last;
            switch(key)
            {
                case Key.Left: PinReplay(index-1); break;
                case Key.Right: PinReplay(index+1); break;
                case Key.Home: PinReplay(0); break;
                case Key.End: PinReplay(last); break;
                case Key.Enter: case Key.Space: FollowReplay(); break;
                default: return false;
            }
            return true;
        }

        void ShowReplayPoint(int index)
        {
            var frames=replayView.Frames;
            var f=frames[index];
            var peak=peakLane>=0 ? replayView.Peaks[peakLane] : null;
            bool latest=index==frames.Length-1 && !replayPin.HasValue;
            int anchor=replayAnchor.HasValue ? replayView.Nearest(replayAnchor.Value) : index;
            int begin=Math.Min(anchor,index),end=Math.Max(anchor,index);
            bool comparing=begin!=end;
            var from=frames[begin];
            var to=frames[end];
            var compare=P<Button>("ReplayCompare");
            compare.ShowPart(replayPin.HasValue && frames.Length>1);
            compare.Content=replayAnchor.HasValue ? Ui.T("取消对比","Stop comparing") : Ui.T("设为起点","Set start");
            compare.Background=Visuals.Brush(replayAnchor.HasValue ? "Accent" : "Tint");
            compare.Foreground=Visuals.Brush(replayAnchor.HasValue ? "OnAccent" : "Text");
            bool shortRange=(to.At-from.At).TotalMinutes<2;
            string Stamp(DateTime at)=>shortRange ? at.ToLocalTime().ToString("HH:mm:ss",Ui.Culture) : ClockTime(at);
            P<TextBlock>("ReplayMoment").Text=comparing ? Stamp(from.At)+" – "+
                (from.At.ToLocalTime().Date!=to.At.ToLocalTime().Date ? Ui.T("次日 ","next day ") : "")+Stamp(to.At) : ReplayTime(f.At);
            P<Button>("ReplayLive").ShowPart(replayPin.HasValue);
            P<TextBlock>("ReplayState").ShowPart(latest);
            string description=comparing ? ReplayTime(from.At)+Ui.T(" 至 "," to ")+ReplayTime(to.At) : ReplayTime(f.At);
            var comparisons=new List<string>();
            for (int i=0;i<2;i++)
            {
                if (!replayView.Present[i]) continue;
                var point=f.Values[i];
                string name=(point ?? frames.Last(v=>v.Values[i]!=null).Values[i]).Name;
                string label=name+Ui.T("剩余"," remaining");
                string amount=point==null ? "—" : Pct(point.Left);
                if (comparing)
                {
                    var left=from.Values[i]?.Left;
                    var right=to.Values[i]?.Left;
                    amount=(left.HasValue ? Pct(left.Value) : "—")+" → "+(right.HasValue ? Pct(right.Value) : "—");
                    var reason=replayView.BreakReason(begin,end,i);
                    comparisons.Add(name+(Ui.En ? " · " : " ")+(reason ??
                        (left==right ? Ui.T("无变化","unchanged") :
                        Ui.T("减少 ","down ")+Num(left.Value-right.Value)+Ui.T(" 个百分点"," pp"))));
                }
                P<TextBlock>("Replay"+laneIds[i]+"Name").Text=label;
                var number=P<TextBlock>("Replay"+laneIds[i]+"Left");
                number.FontSize=comparing ? 18 : 24;
                number.Height=34;
                number.Text=amount;
                description+=Ui.T("，",", ")+label+" "+amount;
            }
            var plot=P<Canvas>("ReplayPlot");
            AutomationProperties.SetName(plot,description);
            ReplayChart.Mark(P<Canvas>("ReplayCursor"),frames,index,peak?.Begin ?? (comparing ? frames[anchor] : null));
            string detail=index==0 ? "" : ChangeLabel(f);
            var hint=P<TextBlock>("ReplayHint");
            hint.Text=comparing ? String.Join("  ·  ",comparisons) :
                replayAnchor.HasValue ? Ui.T("已设起点，点击或拖到另一时刻对比用量。","Start set. Click or drag to another time to compare.") :
                peak!=null ? peak.End.Values[peakLane].Name+Ui.T("额度   ","   ")+Pct(peak.Begin.Values[peakLane].Left)+" → "+
                Pct(peak.End.Values[peakLane].Left)+Ui.T("，下降 "," · down ")+Num(peak.Drop)+Ui.T(" 个百分点"," pp") :
                detail.Length>0 ? detail : frames.Length==1 ? Ui.T("已有首条读数，下次更新后可对照查看。","First reading saved. Compare after the next sync.") :
                replayPin.HasValue ? Ui.T("已固定时间，按 ← → 逐条查看，Esc 回到最新。","Pinned. Use ← → to browse or Esc for the latest reading.") :
                Ui.T("拖动曲线查看历史，单击固定时间。","Drag to explore. Click to pin a time.");
        }

        static string ChangeLabel(ReplayFrame f)
        {
            if (f.Changes[0]==ReplayChange.Gap && f.Changes[1]==ReplayChange.Gap) return Ui.T("中断后恢复同步","Sync resumed");
            var labels=new List<string>();
            for (int i=0;i<2;i++)
            {
                if (f.Changes[i]==ReplayChange.None || f.Values[i]==null) continue;
                labels.Add(f.Values[i].Name+(f.Changes[i]==ReplayChange.Gap ? Ui.T("恢复同步"," · sync resumed") :
                    f.Changes[i]==ReplayChange.Rise ? Ui.T("额度回升"," · quota increased") : Ui.T("周期变化"," · period changed")));
            }
            return String.Join(Ui.T("、",", "),labels);
        }

        void DrawReplayEvents(ReplayFrame[] frames)
        {
            var list=P<StackPanel>("ReplayEventsList");
            if (list.IsKeyboardFocusWithin) return;
            list.Children.Clear();
            for (int k=frames.Length-1;k>0 && list.Children.Count<5;k--)
            {
                var f=frames[k];
                if (f.Changes[0]==ReplayChange.None && f.Changes[1]==ReplayChange.None) continue;
                string label=ChangeLabel(f);
                if (label.Length==0) continue;
                var time=f.At;
                var row=new DockPanel();
                var when=new TextBlock { Text=ReplayTime(time), FontSize=12, VerticalAlignment=VerticalAlignment.Center };
                when.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                DockPanel.SetDock(when,Dock.Right);
                row.Children.Add(when);
                row.Children.Add(new TextBlock { Text=label, FontSize=13, VerticalAlignment=VerticalAlignment.Center,
                    Margin=new Thickness(0,0,6,0), TextWrapping=Ui.En ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming=Ui.En ? TextTrimming.None : TextTrimming.CharacterEllipsis });
                var button=new Button { Content=row,Padding=new Thickness(3,0,3,0),ToolTip=label+" · "+ReplayTime(time),
                    HorizontalContentAlignment=HorizontalAlignment.Stretch };
                if (Ui.En)
                {
                    button.Height=Double.NaN;
                    button.MinHeight=32;
                    button.Padding=new Thickness(3,5,3,5);
                }
                AutomationProperties.SetName(button,Ui.T("定位","Jump to ")+label+Ui.T("，",", ")+ReplayTime(time));
                button.Click+=(s,e)=>{
                    if (!HasReplay) return;
                    replayAnchor=null;
                    PinReplay(replayView.Nearest(time));
                    Motion.Top(P<ScrollViewer>("ReplayScroll"));
                    P<Canvas>("ReplayPlot").Focus();
                };
                Motion.Wire(button);
                list.Children.Add(button);
            }
            P<StackPanel>("ReplayEvents").ShowPart(list.Children.Count>0);
        }
    }

    internal static class ReplayChart
    {
        const double left=36,top=9,bottom=114;
        static double right=>Meter.ContentWidth-7;

        static double X(ReplayFrame[] frames,DateTime at)
        {
            double length=(frames.Last().At-frames[0].At).Ticks;
            return length==0 ? right : left+(right-left)*(at-frames[0].At).Ticks/length;
        }
        static double Y(double value)=>bottom-(bottom-top)*value/100;
        static Brush Ink(int i)=>Visuals.Brush(i==0 ? "Short" : "Long");
        internal static DateTime TimeAt(ReplayFrame[] frames,double x)
        {
            double u=Math.Max(0,Math.Min(1,(x-left)/(right-left)));
            return frames[0].At.AddTicks((long)((frames.Last().At-frames[0].At).Ticks*u));
        }
        static void Add(Canvas panel,FrameworkElement item,double x,double y)
        {
            item.IsHitTestVisible=false;
            Canvas.SetLeft(item,x);
            Canvas.SetTop(item,y);
            panel.Children.Add(item);
        }
        static void Label(Canvas panel,string text,double x,double y,double width,TextAlignment align)
        {
            Add(panel,new TextBlock { Text=text,FontSize=11,Width=width,TextAlignment=align,
                Foreground=Visuals.Brush("Muted") },x,y);
        }

        internal static void Draw(Canvas plot,ReplayFrame[] frames)
        {
            plot.Children.Clear();
            foreach(int value in new[]{0,25,50,75,100})
            {
                double y=Y(value);
                Label(plot,value+"%",0,y-8,30,TextAlignment.Right);
                Add(plot,new Line { X2=right-left,Stroke=Visuals.Brush("Hairline"),StrokeThickness=1,
                    StrokeDashArray=value==0 ? null : new DoubleCollection{3,4} },left,y);
            }
            bool seconds=(frames.Last().At-frames[0].At).TotalMinutes<3;
            string Format(DateTime t)=>t.ToLocalTime().ToString(seconds ? "HH:mm:ss" : "HH:mm",Ui.Culture);
            if (frames.Length>1)
            {
                Label(plot,Format(frames[0].At),left,122,66,TextAlignment.Left);
                Label(plot,Format(TimeAt(frames,(left+right)/2)),(left+right)/2-33,122,66,TextAlignment.Center);
            }
            Label(plot,Format(frames.Last().At),right-66,122,66,TextAlignment.Right);

            // Indicate breaks without drawing a connecting line or inventing data in the gap.
            var boundaries=new StreamGeometry();
            using(var pen=boundaries.Open())
            {
                for (int k=1;k<frames.Length;k++)
                {
                    var changes=frames[k].Changes;
                    if (changes[0]==ReplayChange.None && changes[1]==ReplayChange.None) continue;
                    double x=X(frames,frames[k].At);
                    pen.BeginFigure(new Point(x,top),false,false);
                    pen.LineTo(new Point(x,bottom),true,false);
                }
            }
            boundaries.Freeze();
            Add(plot,new Path { Data=boundaries, Stroke=Visuals.Brush("Muted"), StrokeDashArray=new DoubleCollection{2,4},
                StrokeThickness=1, Opacity=.46 },0,0);
            for(int i=0;i<2;i++)
            {
                var lines=new StreamGeometry();
                var isolated=new StreamGeometry();
                using(var pen=lines.Open())
                using(var dots=isolated.Open())
                {
                    for (int j=0;j<frames.Length;j++)
                    {
                        var f=frames[j];
                        var reading=f.Values[i];
                        if (reading==null) continue;
                        var pt=new Point(X(frames,f.At),Y(reading.Left));
                        if (j==0 || !f.Joins(frames[j-1],i))
                        {
                            pen.BeginFigure(pt,false,false);
                            dots.BeginFigure(new Point(pt.X-.2,pt.Y),false,false);
                            dots.LineTo(new Point(pt.X+.2,pt.Y),true,false);
                        }
                        else
                        {
                            // An observed step at each sample, without smoothing across changes.
                            pen.LineTo(new Point(pt.X,Y(frames[j-1].Values[i].Left)),true,false);
                            pen.LineTo(pt,true,false);
                        }
                    }
                }
                lines.Freeze(); isolated.Freeze();
                Add(plot,new Path { Data=lines,Stroke=Ink(i),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round,
                    StrokeDashArray=i==0 ? null : new DoubleCollection{3,2} },0,0);
                Add(plot,new Path { Data=isolated,Stroke=Ink(i),StrokeThickness=3.6,StrokeStartLineCap=PenLineCap.Round,
                    StrokeEndLineCap=PenLineCap.Round },0,0);
            }
        }

        internal static void Mark(Canvas cursor,ReplayFrame[] frames,int index,ReplayFrame anchor)
        {
            cursor.Children.Clear();
            var f=frames[index];
            double x=X(frames,f.At);
            if (anchor!=null)
            {
                double from=X(frames,anchor.At);
                Add(cursor,new Rectangle { Height=bottom-top,Width=Math.Max(1,Math.Abs(x-from)),
                    Fill=Visuals.Brush("Text"),Opacity=.075 },Math.Min(from,x),top);
                for (int i=0;i<2;i++)
                {
                    if (anchor.Values[i]==null) continue;
                    Add(cursor,new Ellipse { Width=7,Height=7,Fill=Visuals.Brush("Surface"),Stroke=Ink(i),
                        StrokeThickness=1.7 },from-3.5,Y(anchor.Values[i].Left)-3.5);
                }
                Add(cursor,new Line { Y2=bottom-top,Stroke=Visuals.Brush("Muted"),Opacity=.6,StrokeDashArray=new DoubleCollection{2,3} },from,top);
            }
            Add(cursor,new Line { Y2=bottom-top,Stroke=Visuals.Brush("Muted"),Opacity=.65 },x,top);
            for (int i=0;i<2;i++)
            {
                if (f.Values[i]==null) continue;
                double r=i==0 && f.Values[1]!=null && Math.Abs(f.Values[i].Left-f.Values[1].Left)<5 ? 6 : 4;
                Add(cursor,new Ellipse { Width=r*2,Height=r*2,Fill=Ink(i),Stroke=Visuals.Brush("Surface"),
                    StrokeThickness=1.5 },x-r,Y(f.Values[i].Left)-r);
            }
        }
    }
}
