using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        readonly FocusPlanner planner=new FocusPlanner();
        readonly int[] durations={25,50,90,120};
        readonly double[] intensities={.5,1,2};
        readonly FocusStrip[] strips=new FocusStrip[2];
        int duration=50,reserve=10,suggested;
        double intensity=1;
        bool recap,recentEnglish;
        DateTime nextPlanDraw;

        sealed class FocusStrip
        {
            readonly StackPanel root=Visuals.Load<StackPanel>("FocusLane.xaml");
            readonly Border before,after,mark;
            double high,low,line;
            internal FocusStrip(ContentControl host)
            {
                host.Content=root;
                before=root.Find<Border>("Start");
                after=root.Find<Border>("End");
                mark=root.Find<Border>("Reserve");
                root.SizeChanged+=(s,e)=>Layout();
            }
            void Layout()
            {
                double w=root.ActualWidth;
                Motion.Fill(before,w*high/100);
                Motion.Fill(after,w*low/100);
                mark.Margin=new Thickness(Math.Max(0,w*line/100-1),0,0,0);
            }
            internal void Reset()
            {
                root.ShowPart(false);
                high=low=line=0;
                before.BeginAnimation(FrameworkElement.WidthProperty,null);
                after.BeginAnimation(FrameworkElement.WidthProperty,null);
                before.Width=after.Width=0;
                mark.Margin=new Thickness(0);
                root.Find<TextBlock>("Title").Text=root.Find<TextBlock>("Values").Text="";
                root.ToolTip=null;
            }
            internal void Show(bool visible)=>root.ShowPart(visible);
            internal void Draw(FocusReading item,string text,string hint,int reserve,double? remaining,bool warn)
            {
                root.ToolTip=hint;
                root.Find<TextBlock>("Title").Text=item.Name;
                var label=root.Find<TextBlock>("Values");
                label.Text=text;
                bool weekly=item.Minutes==10080 || item.Index==1;
                label.Foreground=Visuals.Brush(warn ? (weekly ? "WeeklyDanger" : "Danger") : "Text");
                before.Background=after.Background=Visuals.Brush((weekly ? "Long" : "Short")+(warn ? "Low" : ""));
                high=item.Left;
                low=remaining ?? high;
                line=reserve;
                mark.ShowPart(reserve>0);
                Layout();
            }
        }

        void SetupPlanner()
        {
            strips[0]=new FocusStrip(P<ContentControl>("FirstLane"));
            strips[1]=new FocusStrip(P<ContentControl>("LastLane"));
            P<Path>("DialTicks").Data=ClockMarks();
            P<Button>("OpenPlanner").Click+=(s,e)=>EnterPage(View.PlannerPage);
            P<Button>("PlannerBack").Click+=(s,e)=>Back();
            P<Button>("PlannerRefresh").Click+=(s,e)=>Refresh();
            P<Button>("PlannerHelp").Click+=(s,e)=>EnterPage(View.GuidePage);
            P<Button>("GuideBack").Click+=(s,e)=>Back();
            P<Button>("PlannerHistory").Click+=(s,e)=>SwitchPlanner(true);
            P<Button>("PlannerAction").Click+=(s,e)=>{
                if (planner.Active!=null) { ClosePanel(); return; }
                if (recap && planner.History.Count>0)
                {
                    var prior=planner.History[0];
                    P<RadioButton>("PlanTime"+prior.Minutes).IsChecked=true;
                    P<RadioButton>("PlanReserve"+prior.Reserve).IsChecked=true;
                }
                planner.Begin(DateTime.UtcNow,duration,reserve);
                SwitchPlanner(false);
            };
            P<Button>("PlannerSecondary").Click+=(s,e)=>{
                if (suggested>0)
                {
                    P<RadioButton>("PlanTime"+suggested).IsChecked=true;
                    P<Button>("PlannerAction").Focus();
                    Visuals.Announce(P<TextBlock>("PlannerCaption"));
                    return;
                }
                bool stop=planner.Active!=null;
                if (stop) planner.Finish(DateTime.UtcNow);
                SwitchPlanner(stop);
            };
            P<Button>("ClearRounds").Click+=(s,e)=>{
                planner.ClearHistory();
                ClearRecent();
                SwitchPlanner(false);
                Confirm(Ui.T("专注复盘已清空","Session history cleared"));
            };
            P<Button>("WatchButton").Click+=(s,e)=>{
                if (planner.Watching) planner.CancelWatch();
                else if (!planner.Watch(DateTime.UtcNow,reserve)) { Render(); return; }
                Render();
                Confirm(planner.Watching ? Ui.T("已预约开工提醒","Alert set") : Ui.T("已取消开工提醒","Alert canceled"));
            };
            void Choice(string name,Action<int> change)
            {
                var options=P<UniformGrid>(name);
                ((RadioButton)options.Children[1]).IsChecked=true;
                foreach (RadioButton item in options.Children)
                    item.Checked+=(s,e)=>{
                        change(options.Children.IndexOf(item));
                        if (page==View.PlannerPage) DrawPlanner(DateTime.UtcNow);
                    };
            }
            Choice("PlanTime",i=>duration=durations[i]);
            Choice("PlanReserve",i=>reserve=i*10);
            Choice("PlanSpeed",i=>intensity=intensities[i]);
        }

        static Geometry ClockMarks()
        {
            var ticks=new StreamGeometry();
            using (var pen=ticks.Open())
            {
                for (int i=0;i<60;i++)
                {
                    double a=i*Math.PI/30;
                    Point At(double r)=>new Point(16+r*Math.Sin(a),16-r*Math.Cos(a));
                    pen.BeginFigure(At(i%5==0 ? 11.2 : 12.1),false,false);
                    pen.LineTo(At(13),true,false);
                }
            }
            ticks.Freeze();
            return ticks;
        }

        void SwitchPlanner(bool showRecap)
        {
            recap=showRecap && planner.History.Count!=0;
            Motion.Top(P<ScrollViewer>("PlannerScroll"));
            Render();
            Motion.Enter(P<StackPanel>("PlannerBody"),0,5,170);
            if (panel.IsActive) P<Button>("PlannerBack").Focus();
            Visuals.Announce(P<TextBlock>("PlannerPageTitle"));
        }

        void ClearRecent()
        {
            var list=P<StackPanel>("RecentList");
            list.Children.Clear();
            list.Tag=null;
            foreach (string field in new[]{"RoundNote","RoundTarget","RoundOutlook","RecentHeading"})
                P<TextBlock>(field).Text="";
        }

        void ClearPlanner()
        {
            planner.Clear();
            recap=false;
            ClearRecent();
            foreach (var strip in strips) strip.Reset();
            foreach (string field in new[]{"PlannerHeadline","PlannerKicker","PlannerCaption","WatchHint","PlannerNote",
                "DialValue","PlanTimeInfo","PlannerLabel","NoLanes","PaceAmounts","PlanSpeedInfo"})
                P<TextBlock>(field).Text="";
            FocusBadge(DateTime.UtcNow);
        }

        List<string> ObservePlanner(QuotaSnapshot snapshot,DateTime now)
        {
            bool timing=planner.Active!=null;
            var lines=planner.Observe(snapshot,now);
            if (timing && planner.Active==null) recap=planner.History.Count!=0;
            if (planner.History.Count==0)
            {
                recap=false;
                if (P<StackPanel>("RecentList").Tag!=null) ClearRecent();
            }
            return lines;
        }

        static string ClockTime(DateTime utc)=>utc.ToLocalTime().ToString("HH:mm",CultureInfo.InvariantCulture);
        static string TimerText(TimeSpan time)
        {
            int seconds=(int)Math.Max(0,Math.Ceiling(time.TotalSeconds));
            return (seconds/60).ToString("00")+":"+(seconds%60).ToString("00");
        }
        static string Num(double amount)=>amount>0 && amount<.1 ? "<0.1" : amount.ToString("0.#",CultureInfo.InvariantCulture);
        static string Pct(double amount)=>Num(amount)+"%";
        static int CompletedPercent(FocusRound round,DateTime now)
        {
            long total=(round.Deadline-round.Began).Ticks;
            long elapsed=Math.Max(0,Math.Min(total,(now-round.Began).Ticks));
            return (int)(100*elapsed/total);
        }

        void FocusBadge(DateTime now)
        {
            var round=planner.Active;
            bool visible=round!=null && prefs.Shows("Planner") && !prefs.Presenting;
            var arc=B<Path>("FocusArc");
            var track=B<Ellipse>("FocusTrack");
            arc.ShowPart(visible);
            track.ShowPart(visible);
            if (visible) Motion.Ring(arc,4,Math.Max(1,CompletedPercent(round,now))/100d,true,prefs.Counterclockwise);
            else if (arc.Data!=null) Motion.Ring(arc,4,0,false,prefs.Counterclockwise);
            var label=P<TextBlock>("PlannerLabel");
            label.Text=visible ? Ui.T("专注 ","Focus ")+TimerText(round.Deadline-now) : recap ? Ui.T("查看复盘","View recap") :
                planner.Watching ? Ui.T("等待恢复","Waiting for quota") : Ui.T("任务规划","Focus");
            P<Path>("PlannerGlyph").Stroke=Visuals.Brush(visible || planner.Watching ? "Ok" : "Text");
            AutomationProperties.SetName(P<Button>("OpenPlanner"),visible ? Ui.T("专注至 ","Focusing until ")+ClockTime(round.Deadline) : label.Text);
        }

        void TickPlanner(DateTime now)
        {
            if (planner.Active!=null)
            {
                if (now>=planner.Active.Deadline)
                {
                    var lines=planner.Advance(now);
                    recap=true;
                    Notify(lines);
                    if (page==View.PlannerPage) Motion.Top(P<ScrollViewer>("PlannerScroll"));
                    Render();
                    return;
                }
                if (prefs.Presenting) return;
                FocusBadge(now);
            }
            if (page!=View.PlannerPage || !panel.IsVisible || prefs.Presenting) return;
            if (now>=nextPlanDraw) DrawPlanner(now);
            else if (planner.Active!=null) DrawTime(planner.Active,now);
        }

        void DrawTime(FocusRound round,DateTime now)
        {
            int percent=CompletedPercent(round,now);
            P<TextBlock>("PlannerHeadline").Text=TimerText(round.Deadline-now);
            P<TextBlock>("DialValue").Text=percent+"%";
            Motion.Ring(P<Path>("DialArc"),15,percent/100d,true,prefs.Counterclockwise);
        }

        void DrawPlanner(DateTime now)
        {
            FocusBadge(now);
            if (page!=View.PlannerPage) return;
            nextPlanDraw=now.AddSeconds(10);
            var active=planner.Active;
            bool running=active!=null;
            bool reviewing=recap && !running && planner.History.Count>0;
            bool preview=!running && !reviewing;
            P<TextBlock>("PlannerPageTitle").Text=running ? Ui.T("正在专注","Focusing") : reviewing ? Ui.T("专注复盘","Session recap") : Ui.T("任务规划","Focus");
            P<Button>("PlannerRefresh").IsEnabled=!busy;
            P<Button>("PlannerHistory").ShowPart(preview && planner.History.Count>0);
            P<StackPanel>("PlanOptions").ShowPart(preview);
            P<StackPanel>("RoundPanel").ShowPart(!preview);
            P<StackPanel>("RecentPanel").ShowPart(reviewing);
            P<Path>("DialDone").ShowPart(reviewing);
            P<StackPanel>("DialLabel").ShowPart(!reviewing);
            P<TextBlock>("PlannerHeadline").FontSize=running ? 38 : Ui.En ? 22 : 23;
            P<TextBlock>("PlannerHeadline").TextWrapping=Ui.En ? TextWrapping.Wrap : TextWrapping.NoWrap;
            P<Button>("PlannerSecondary").Width=Ui.En ? 132 : 112;
            P<TextBlock>("PlannerHeadline").Foreground=Visuals.Brush("Text");
            AutomationProperties.SetLiveSetting(P<TextBlock>("PlannerHeadline"),running ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);
            P<Path>("DialArc").Stroke=Visuals.Brush("Short");
            P<Grid>("PlanDial").Width=P<Grid>("PlanDial").Height=running ? 94 : 70;
            suggested=0;
            var second=P<Button>("PlannerSecondary");
            second.ShowPart(!preview);
            second.Content=running ? Ui.T("提前结束","End early") : Ui.T("调整计划","Edit plan");
            var action=P<Button>("PlannerAction");
            action.Content=running ? Ui.T("收起面板","Hide panel") : reviewing ? Ui.T("再来一轮","Repeat session") : Ui.T("开始 "+duration+" 分钟专注","Start "+duration+" min");
            var state=preview ? planner.Preview(now,duration,reserve,intensity) : null;
            DrawWatch(state);
            if (preview) DrawPreview(state,now);
            else DrawRound(active ?? planner.History[0],now,running);
        }

        void DrawWatch(FocusPreview state)
        {
            bool booked=planner.Watching;
            bool show=booked || state?.Blocked==true && !state.Incomplete;
            P<StackPanel>("WatchPanel").ShowPart(show);
            if (!show) return;
            P<TextBlock>("WatchHint").Text=booked ?
                Ui.T("所有周期都超过 "+planner.WatchReserve+"% 时提醒一次。退出后取消。",
                    "You'll get one alert when all limits are above "+planner.WatchReserve+"%. Quitting cancels it.") :
                state.CheckAgain.HasValue ? Ui.T("建议","Check again after ")+
                QuotaRow.LocalReset(state.CheckAgain.Value,false)+Ui.T(" 后复查。可预约恢复提醒。",". You can also set an alert.") :
                Ui.T("恢复时间未知。可在所有周期超过预留线时提醒。","Reset time unknown. Set an alert for when all limits are above your reserve.");
            P<Button>("WatchButton").Content=booked ? Ui.T("取消开工提醒","Cancel alert") : Ui.T("超过 "+reserve+"% 时提醒我","Alert me above "+reserve+"%");
        }

        void DrawPreview(FocusPreview state,DateTime now)
        {
            var headline=P<TextBlock>("PlannerHeadline");
            var caption=P<TextBlock>("PlannerCaption");
            var kicker=P<TextBlock>("PlannerKicker");
            var note=P<TextBlock>("PlannerNote");
            var dial=P<Path>("DialArc");
            string end=ClockTime(now.AddMinutes(duration));
            string pace=intensity==1 ? Ui.T("近期速度","Recent pace") : intensity==.5 ? Ui.T("半速模拟","Half speed") : Ui.T("双倍模拟","Double speed");
            string checkedAt=state.Lanes.Count==0 ? "" : ClockTime(state.Lanes[0].Reading.At);
            string at=checkedAt.Length==0 ? "" : Ui.T(checkedAt+" 核实","Checked at "+checkedAt);
            bool empty=state.Lanes.Count==0;
            bool rates=state.Lanes.Any(l=>l.Rate.HasValue);
            bool budget=!empty && !rates && !state.Blocked && !state.Incomplete && !state.CrossesReset;
            P<StackPanel>("SpeedOptions").ShowPart(rates && !state.Blocked);
            P<StackPanel>("PaceBudget").ShowPart(budget);
            P<TextBlock>("PaceAmounts").Text=budget ? String.Join("   ·   ",state.Lanes.Select(l=>
                l.Reading.Name+" "+Num(l.Available*10/duration)+Ui.T(" 个百分点"," pp"))) : "";
            P<TextBlock>("PlanTimeInfo").Text=Ui.T(end+" 结束","Ends at "+end);
            P<TextBlock>("PlanReserveInfo").Text=empty ? Ui.T("等待周期额度","Waiting for limits") : Ui.T("触线时提醒一次","Alert once at the threshold");
            P<TextBlock>("PlanSpeedInfo").Text=at.Length==0 ? Ui.T("仅用于试算","For estimates only") : at;
            P<TextBlock>("DialValue").Text=duration.ToString();
            P<TextBlock>("DialUnit").Text=Ui.T("分钟","min");
            Motion.Ring(dial,15,duration/120.0,true,prefs.Counterclockwise);
            P<TextBlock>("NoLanes").ShowPart(empty);
            kicker.Text=(rates && !state.Blocked ? pace : Ui.T("当前余量","Remaining"))+Ui.T("  ·  预留 ","  ·  Reserve ")+reserve+"%";
            headline.Text=Ui.T("预计 "+end+" 结束","Ends at "+end);
            caption.Text=Ui.T("正在了解你的用量","Learning your pace");
            note.Text="";
            note.ShowPart(false);
            if (empty)
            {
                kicker.Text=Ui.T("本轮计划","Session plan");
                headline.Text=Ui.T(duration+" 分钟专注",duration+" min of focus");
                caption.Text=Ui.T("可直接开始计时","You can start the timer now");
                P<TextBlock>("NoLanes").Text=data?.Source=="Codex" && !data.HasWindows ?
                    Ui.T("账户暂未提供周期额度。点数余额无法换算成百分比。","This account has no usage limits to display. Credits can't be converted to percentages.") :
                    Ui.T("等待在线核实额度。离线记录和本月估算不参与试算。","Waiting for online limits. Forecasts exclude offline data and monthly estimates.");
                note.Text=Ui.T("没有起始读数时，复盘只记录时长。","Without a starting reading, the recap only shows duration.");
                note.ShowPart(true);
            }
            else if (state.Blocked)
            {
                headline.Text=Ui.T("已到预留线","Reserve reached");
                headline.Foreground=dial.Stroke=Visuals.Brush("Danger");
                caption.Text=String.Join(Ui.T("、",", "),state.Lanes.Where(l=>l.Left<=reserve).Select(l=>l.Reading.Name))+Ui.T("额度偏低"," · low quota");
                P<Button>("PlannerAction").Content=Ui.T("仍然开始 "+duration+" 分钟计时","Start "+duration+" min anyway");
            }
            else if (state.Incomplete)
            {
                headline.Text=Ui.T("等待核实新周期","Waiting for a reset");
                caption.Text=Ui.T("本轮仍可计时","The timer is still available");
                note.Text=Ui.T("有额度已到重置时间，等待下一次同步。","A limit is due to reset. Waiting for the next sync.");
                note.ShowPart(true);
            }
            else if (state.CrossesReset)
            {
                var first=state.Lanes.Where(l=>l.CrossesReset).OrderBy(l=>l.Reading.Reset).First();
                headline.Text=Ui.T("途中有额度重置","Reset during session");
                string reset=ClockTime(first.Reading.Reset.Value);
                caption.Text=first.Reading.Name+Ui.T("额度 · "+reset+" 重置"," · resets at "+reset);
            }
            else if (state.SafeMinutes.HasValue)
            {
                int safe=(int)Math.Floor(state.SafeMinutes.Value+1e-8);
                headline.Text=safe>=120 ? Ui.T("预计可用 2 小时","About 2 hours left") : safe==0 ? Ui.T("预计不足 1 分钟","Under 1 min left") : Ui.T("预计可用 "+safe+" 分钟","About "+safe+" min left");
                caption.Text=state.Rounds>0 ? Ui.T("可安排 "+state.Rounds+" 轮 × "+duration+" 分钟",
                    state.Rounds+(state.Rounds==1 ? " session" : " sessions")+" × "+duration+" min") : Ui.T("建议缩短时长或降低强度","Try a shorter session or a slower pace");
                if (state.Rounds==0) dial.Stroke=Visuals.Brush("Danger");
            }
            else
            {
                var known=state.Lanes.FirstOrDefault(l=>l.After<reserve);
                if (known!=null)
                {
                    headline.Text=Ui.T("预计会触及预留线","Reserve at risk");
                    caption.Text=known.Reading.Name+Ui.T("额度约 "," · reserve in about ")+(int)Math.Ceiling(known.ToReserve.Value)+Ui.T(" 分钟后触线"," min");
                    dial.Stroke=Visuals.Brush("Danger");
                }
                else if (state.Lanes.Any(l=>l.Rate.HasValue)) caption.Text=Ui.T("部分周期可试算","Some limits lack a forecast");
                else if (state.Lanes.Any(l=>!l.Reading.Reset.HasValue)) caption.Text=Ui.T("重置时间未知，暂不推算","Forecast needs a reset time");
                else if (state.Lanes.All(l=>l.ObservedMinutes>=10)) caption.Text=Ui.T("最近用量变化较少","Not enough recent usage changes");
                else caption.Text=Ui.T("至少再观察 ","Needs at least ")+Math.Ceiling(10-state.Lanes.Min(l=>l.ObservedMinutes))+
                    Ui.T(" 分钟，积累用量"," more min of data");
                P<TextBlock>("PlanTimeInfo").Text=at;
            }
            if (state.SafeMinutes.HasValue && state.SafeMinutes.Value<duration && !state.Blocked)
            {
                suggested=durations.LastOrDefault(t=>t<duration && t<=state.SafeMinutes.Value &&
                    !state.Lanes.Any(l=>l.Reading.Reset<=now.AddMinutes(t)));
                if (suggested>0)
                {
                    var button=P<Button>("PlannerSecondary");
                    button.Content=Ui.T("改为 ","Try ")+suggested+Ui.T(" 分钟"," min");
                    button.ShowPart(true);
                }
            }
            for(int i=0;i<strips.Length;i++) strips[i].Show(state.Lanes.Any(l=>l.Index==i));
            foreach (var lane in state.Lanes)
            {
                var point=lane.Reading;
                var after=state.Blocked ? null : lane.After;
                string text=Pct(point.Left)+(lane.CrossesReset ?
                    Ui.T("  ·  "+ClockTime(point.Reset.Value)+" 重置","  ·  Resets at "+ClockTime(point.Reset.Value)) :
                    after.HasValue ? Ui.T("   →   预计 ","   →   Est. ")+Pct(after.Value) : Ui.T("  ·  可用 ","  ·  Available ")+Num(lane.Available)+Ui.T(" 个百分点"," pp"));
                string hint=after.HasValue ? Ui.T("按最近 "+(int)lane.ObservedMinutes+" 分钟的变化，"+pace+"每小时约用 "+
                    Num(lane.Rate.Value*60)+" 个百分点。",pace+" · About "+Num(lane.Rate.Value*60)+
                    " pp/hour based on the last "+(int)lane.ObservedMinutes+" min.") :
                    Ui.T("可用量为当前剩余扣除预留额度。","Available quota excludes your reserve. One pp is one percentage point.");
                strips[lane.Index].Draw(point,text,hint,reserve,after,point.Left<=reserve || after<reserve);
            }
        }

        static string ElapsedLabel(TimeSpan span)
        {
            int minutes=(int)span.TotalMinutes;
            return (minutes==0 ? "" : minutes+Ui.T(" 分钟"," min"))+
                (span.Seconds==0 && minutes>0 ? "" : (minutes>0 ? " " : "")+span.Seconds+Ui.T(" 秒"," sec"));
        }

        static string PeriodLabel(FocusRound round)=>ClockTime(round.Began)+" – "+ClockTime(round.End);

        void DrawRound(FocusRound round,DateTime now,bool running)
        {
            var headline=P<TextBlock>("PlannerHeadline");
            var caption=P<TextBlock>("PlannerCaption");
            var kicker=P<TextBlock>("PlannerKicker");
            var note=P<TextBlock>("RoundNote");
            var at=running ? now : round.End;
            if (running)
            {
                DrawTime(round,now);
                kicker.Text=Ui.T("剩余时间","Time left");
                caption.Text=Ui.T(ClockTime(round.Deadline)+" 结束  ·  预留 ","Ends at "+ClockTime(round.Deadline)+"  ·  Reserve ")+round.Reserve+"%";
                P<TextBlock>("DialUnit").Text=Ui.T("已完成","done");
            }
            else
            {
                kicker.Text=round.Early ? Ui.T("提前结束","Ended early") : Ui.T("本轮已完成","Session complete");
                caption.Text=PeriodLabel(round)+Ui.T("  ·  预留 ","  ·  Reserve ")+round.Reserve+"%";
                headline.Text=ElapsedLabel(round.End-round.Began);
                Motion.Ring(P<Path>("DialArc"),15,1,true,prefs.Counterclockwise);
                DrawRecent();
            }
            P<TextBlock>("RoundHeading").Text=Ui.T("本轮用量","Session usage");
            P<TextBlock>("RoundTarget").Text=Ui.T("计划 "+round.Minutes+" 分钟","Planned · "+round.Minutes+" min");
            P<TextBlock>("NoLanes").ShowPart(round.Start.Count==0);
            P<TextBlock>("NoLanes").Text=Ui.T("开始时没有已核实的周期额度，本轮只记录时长。","No verified reading was available at the start. Only duration is tracked.");
            for(int i=0;i<strips.Length;i++) strips[i].Show(round.Start.Any(l=>l.Index==i));
            var sentences=new List<string>();
            foreach(var first in round.Start)
            {
                int i=first.Index;
                var last=round.Last(i);
                double? delta=round.Delta(i,at);
                string value;
                if (delta.HasValue)
                {
                    value=Pct(first.Left)+"   →   "+Pct(last.Left);
                    sentences.Add(first.Name+Ui.T("额度减少 "," · Down ")+Num(delta.Value)+
                        Ui.T(" 个百分点",delta.Value==1 ? " percentage point" : " percentage points")+
                        (last.Left<=round.Reserve ? Ui.T("，已到预留线。",". Reserve reached.") : Ui.T("。",".")));
                }
                else if (round.Changed(i,at))
                {
                    value=Ui.T("周期或读数已变化","Period or reading changed");
                    sentences.Add(first.Name+Ui.T("额度已重置或回升，不跨段比较。"," · Quota reset or increased. No comparison available."));
                }
                else if (!first.Reset.HasValue)
                {
                    value=Ui.T("重置时间未知","Reset time unknown");
                    sentences.Add(first.Name+Ui.T("额度缺少周期标识，暂不比较。"," · No comparison without a reset time."));
                }
                else
                {
                    value=running ? Ui.T("起始 ","Started at ")+Pct(first.Left)+Ui.T("  ·  等待更新","  ·  Waiting for sync") : Ui.T("缺少结束读数","No final reading");
                    sentences.Add(first.Name+(running ? Ui.T("额度正在等待新读数。"," · Waiting for a new reading.") : Ui.T("额度缺少临近结束时的读数，未计算变化。"," · No reading near the end of the session.")));
                }
                strips[i].Draw(first,value,Ui.T("起始读数 ","Starting reading at ")+ClockTime(first.At)+Ui.T("，最后核实 ",", last checked at ")+ClockTime(last.At),
                    round.Reserve,delta.HasValue ? last.Left : (double?)null,delta.HasValue && last.Left<=round.Reserve);
            }
            note.Text=sentences.Count>0 ? String.Join(" ",sentences) :
                running ? Ui.T("收起面板后继续计时，结束时会收到提醒。","The timer keeps running when you hide the panel. You'll get an alert when it ends.") : Ui.T("本轮只统计了专注时长。","Only time was tracked for this session.");
            DrawOutlook(round,now,running);
            P<TextBlock>("PlannerNote").ShowPart(running && sentences.Count>0);
            P<TextBlock>("PlannerNote").Text=Ui.T("收起后继续计时，到时提醒。用量包含其他设备。","The timer runs in the background and alerts you when it ends. Usage includes other devices.");
        }

        void DrawOutlook(FocusRound round,DateTime now,bool running)
        {
            var text=P<TextBlock>("RoundOutlook");
            text.Text="";
            text.ShowPart(false);
            if (round.Start.Count==0) return;
            var next=running ? planner.Preview(now,Math.Max(.01,(round.Deadline-now).TotalMinutes),round.Reserve,1) :
                planner.Replay(now,round);
            if (next==null || next.Incomplete || next.Lanes.Count!=round.Start.Count ||
                next.Lanes.Any(l=>!l.After.HasValue || round.Changed(l.Index,now))) return;
            bool atRisk=next.Lanes.Any(l=>l.After<round.Reserve || l.After<=0);
            text.Foreground=Visuals.Brush(atRisk ? "Danger" : "Ok");
            string amounts=String.Join("  ·  ",next.Lanes.Select(l=>l.Reading.Name+" "+Pct(l.After.Value)));
            text.Text=(running ? Ui.T("预计结束时剩余   ","Expected at the end   ") : Ui.T("再用一轮后约剩   ","Estimated after another session   "))+amounts;
            if (running && atRisk && !next.Blocked && next.SafeMinutes.HasValue)
            {
                double left=Math.Max(.01,(round.Deadline-now).TotalMinutes);
                int percent=(int)Math.Ceiling(100*(1-next.SafeMinutes.Value/left));
                if (percent>0 && percent<100)
                    text.Text+=Ui.T("\n若要留足 "+round.Reserve+"%，建议将用量速度降低约 "+percent+"%。",
                        "\nTo keep "+round.Reserve+"% in reserve, reduce usage by about "+percent+"%.");
            }
            text.ShowPart(true);
        }

        void DrawRecent()
        {
            var list=P<StackPanel>("RecentList");
            if (list.Tag==planner.History[0] && list.Children.Count==planner.History.Count && recentEnglish==Ui.En) return;
            recentEnglish=Ui.En;
            list.Children.Clear();
            list.Tag=planner.History[0];
            P<TextBlock>("RecentHeading").Text=Ui.T("最近 "+planner.History.Count+" 轮",
                planner.History.Count==1 ? "Latest session" : "Last "+planner.History.Count+" sessions");
            foreach(var round in planner.History)
            {
                var when=round.Began.ToLocalTime();
                string stamp=when.ToString(when.Date==DateTime.Today ? "HH:mm" : Ui.T("M'/'d HH:mm","MMM d HH:mm"),Ui.Culture);
                var changes=round.Start.Where(r=>round.Delta(r.Index).HasValue)
                    .Select(r=>r.Name+" −"+Num(round.Delta(r.Index).Value)).ToList();
                var row=new DockPanel { Margin=new Thickness(0,6,0,6) };
                var time=new TextBlock { Text=stamp+"   "+TimerText(round.End-round.Began),FontSize=12,
                    FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center };
                DockPanel.SetDock(time,Dock.Left);
                row.Children.Add(time);
                var summary=new TextBlock { Text=changes.Count>0 ? String.Join("   ",changes) : Ui.T("仅计时","Timer only"),FontSize=12,
                    Margin=new Thickness(6,0,0,0),TextAlignment=TextAlignment.Right,TextWrapping=TextWrapping.Wrap,
                    VerticalAlignment=VerticalAlignment.Center };
                summary.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                row.Children.Add(summary);
                string description=Ui.T(stamp+" 开始，专注 ","Started at "+stamp+", focused for ")+
                    ElapsedLabel(round.End-round.Began)+Ui.T("。",". ")+
                    (changes.Count>0 ? String.Join(Ui.T("，",", "),changes)+Ui.T(" 个百分点。"," percentage points.") :
                    Ui.T("无可比读数。","No comparable readings."));
                row.ToolTip=description;
                AutomationProperties.SetName(row,description);
                var border=new Border { Child=row,BorderThickness=new Thickness(0,0,0,1) };
                border.SetResourceReference(Border.BorderBrushProperty,"Hairline");
                list.Children.Add(border);
            }
        }
    }
}
