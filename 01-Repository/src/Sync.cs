using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        int accountRevision;
        string accountScope;
        DateTime verifiedUtc, statsSuccess;
        DateTime calendarDay=DateTime.Today;
        bool requireOnline;
        int PollSeconds => panel.IsVisible && !settings && !prefs.Presenting ? Math.Min(15,Interval) : Interval;
        bool CanShowStats => prefs.Shows("Tokens") && data!=null && !data.NeedsLogin &&
            data.Error==null && data.Source!="本地记录";
        bool AnyGoal => prefs.Shows("Tokens") && (prefs.MonthlyGoal>0 || prefs.DailyGoal>0);
        bool BackgroundStats => WantsMonth || (AnyGoal && prefs.GoalAlerts);

        void SetupSync()
        {
            P<Button>("SyncDetails").Click+=(s,e)=>EnterPage(View.SyncPage);
            P<Button>("SyncFromSettings").Click+=(s,e)=>EnterPage(View.SyncPage);
            P<Button>("SyncBack").Click+=(s,e)=>Back();
            P<Button>("SyncNow").Click+=(s,e)=>Refresh();
            P<Button>("CopySupport").Click+=(s,e)=>{
                var note=P<TextBlock>("SupportFeedback");
                try
                {
                    Clipboard.SetText(SupportSummary());
                    note.ShowPart(false);
                    Confirm("诊断摘要已复制");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    note.Text="剪贴板正忙，请稍后重试。";
                    note.ShowPart(true);
                }
            };
        }

        void ResetStats()
        {
            weekGeneration++;
            weekChecked=weekEnd=statsSuccess=default(DateTime);
            week=null;
            weekError=false;
            report=null;
            P<Border>("UsageCard").ShowPart(false);
            TokenChart.Clear(panel,false);
            TokenChart.Clear(panel,true);
            P<StackPanel>("Days").Children.Clear();
            P<System.Windows.Controls.Primitives.UniformGrid>("CalendarDays").Children.Clear();
            monthKey=selectedDay=0;
            Array.Clear(cells,0,cells.Length);
            P<Button>("CopyDays").IsEnabled=P<Button>("ExportDays").IsEnabled=false;
            P<TextBlock>("ReportFeedback").ShowPart(false);
        }

        void ForgetAccount()
        {
            DismissConfirmation();
            accountRevision++;
            accountScope=null;
            verifiedUtc=default(DateTime);
            data=null;
            ResetStats();
            alerts=new Alerts();
            goalAlerts=new GoalAlerts();
            inbox.Clear();
            P<StackPanel>("InboxItems").Children.Clear();
            popup.Hide();
            popup.Find<TextBlock>("AlertMessage").Text="";
            navigation.Clear();
            if (page!=View.Preferences && page!=View.ShieldPage) ChangePage(false);
            else Render();
        }

        void AccountChanged()
        {
            panel.Dispatcher.BeginInvoke(new Action(()=>{
                requireOnline=true;
                ForgetAccount();
                failures=0;
                retryAt=lastPoll=DateTime.MinValue;
                verifyAccount=true;
                if (!busy) Refresh();
            }));
        }

        internal static bool DifferentOwner(string known,QuotaSnapshot incoming) =>
            incoming.NeedsLogin || (known!=null && incoming.Scope!=null && known!=incoming.Scope);

        string ConnectionCode => signingIn ? "login-pending" : data?.NeedsLogin==true ? "login-required" :
            data?.Source=="本地记录" ? "local" : data?.Error!=null ? "unavailable" :
            data==null ? "pending" : data.Source=="会话更新" ? "session" : "online";
        string UsageCode => !prefs.Shows("Tokens") ? "disabled" : weekError ? "delayed" :
            loadingWeek ? "loading" : week==null ? "pending" : Array.Exists(week,n=>n.HasValue) ? "ok" : "empty";

        // Deliberate allowlist. Do not concatenate server strings, machine names or exception text.
        internal string SupportSummary()
        {
            var assembly=Assembly.GetExecutingAssembly();
            var bundle=assembly.GetManifestResourceInfo("codex.gz")!=null ? "bundled" : "external";
            return "TOKENER "+assembly.GetName().Version.ToString(3)+"\r\n"+
                "Runtime: "+bundle+"\r\nConnection: "+ConnectionCode+
                "\r\nUsage: "+UsageCode+"\r\nLocal events: "+(QuotaReader.AllowSessions ? "on" : "off")+
                "\r\nTaskbar: "+(!placement.ShowBadge ? "disabled" : badge.IsVisible ? "visible" : "hidden")+
                "\r\nSync: "+Interval+"s / retry "+failures;
        }

        void DrawSync()
        {
            var now=DateTime.UtcNow;
            string When(DateTime value)=>value.ToLocalTime().ToString("M 月 d 日 HH:mm:ss");
            string code=ConnectionCode;
            string title,hint,source;
            switch (code)
            {
                case "login-required":
                case "login-pending":
                    title=signingIn ? "等待登录" : "需要登录";
                    hint=signingIn ? "请在浏览器完成登录。" : "回到详情页，使用 ChatGPT 登录后重新核对。";
                    source="未登录"; break;
                case "unavailable":
                    title="暂时无法同步";
                    hint=data.Error.TrimEnd('。')+"。可点刷新立即重试。";
                    source="暂不可用"; break;
                case "local":
                    title="正在显示离线快照";
                    hint="记录时间 "+When(data.UpdatedUtc)+"。本地记录可能属于上一个账户，联网核对后再使用。";
                    source="本地记录"; break;
                case "pending":
                    title="正在连接 Codex";
                    hint="首次启动需要准备本机组件，请稍候。";
                    source="待核对"; break;
                default:
                    title=weekError ? "额度已同步，用量有延迟" : "同步正常";
                    hint=weekError ? "当前无法获取新的每日统计，预算提醒会等到数据恢复后再检查。" :
                        data.Notice ?? "已连接 Codex，其他设备的用量可能稍有延迟。";
                    source=code=="session" ? "本机会话事件" : "Codex 账户";
                    break;
            }
            P<Button>("SyncNow").IsEnabled=!busy;
            P<TextBlock>("SyncTitle").Text=title;
            P<TextBlock>("SyncHint").Text=hint;
            P<TextBlock>("SyncSource").Text=source;
            P<TextBlock>("SyncAt").Text=verifiedUtc==default(DateTime) ? "暂无" : When(verifiedUtc);
            var next=lastPoll.AddSeconds(PollSeconds);
            if (verifyAccount) next=lastPoll.AddSeconds(3);
            else if (resetSeen) next=lastPoll.AddSeconds(Math.Min(PollSeconds,10));
            if (retryAt>next) next=retryAt;
            P<TextBlock>("SyncNext").Text=busy ? "正在核对" : next<=now ? "即将核对" :
                Math.Ceiling((next-now).TotalSeconds)+" 秒后"+(failures>0 ? "重试" : "");
            P<TextBlock>("SyncStats").Text=!prefs.Shows("Tokens") ? "已关闭" : loadingWeek ? "正在获取" :
                weekError ? (statsSuccess==default(DateTime) ? "获取失败" : "上次成功 "+statsSuccess.ToLocalTime().ToString("HH:mm:ss")) :
                week==null ? "打开详情时获取" : UsageCode=="empty" ? "暂无记录" : When(statsSuccess);
            P<TextBlock>("SyncSessions").Text=!QuotaReader.AllowSessions ? "已关闭" : watcher==null ? "未启动监听" : "已开启";
            P<TextBlock>("SyncBadge").Text=!prefs.Shows("Badge") ? "已关闭" :
                badge.IsVisible ? "显示中" : "已收起，可从托盘打开";
        }
    }
}
