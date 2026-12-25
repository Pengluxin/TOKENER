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
        int PollSeconds => panel.IsVisible && !settings && page!=View.CoffeePage && !prefs.Presenting ? Math.Min(15,Interval) : Interval;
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
                    Confirm(Ui.T("诊断摘要已复制","Diagnostics copied"));
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    note.Text=Ui.T("剪贴板正忙，请稍后重试。","The clipboard is busy. Try again in a moment.");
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
            ClearPlanner();
            ClearReplay();
            ResetPetReading();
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
            string When(DateTime value)=>value.ToLocalTime().ToString(Ui.T("M 月 d 日 HH:mm:ss","MMM d, HH:mm:ss"),Ui.Culture);
            string code=ConnectionCode;
            string title,hint,source;
            switch (code)
            {
                case "login-required":
                case "login-pending":
                    title=signingIn ? Ui.T("等待登录","Waiting for sign-in") : Ui.T("需要登录","Sign-in required");
                    hint=signingIn ? Ui.T("请在浏览器完成登录。","Finish signing in through your browser.") :
                        Ui.T("回到详情页，使用 ChatGPT 登录后重新核对。","Go back to the main panel and sign in with ChatGPT to sync your quota.");
                    source=Ui.T("未登录","Signed out"); break;
                case "unavailable":
                    title=Ui.T("暂时无法同步","Sync unavailable");
                    hint=Ui.En ? Ui.Display(data.Error).TrimEnd('.','。')+". Refresh to try again." :
                        data.Error.TrimEnd('。')+"。可点刷新立即重试。";
                    source=Ui.T("暂不可用","Unavailable"); break;
                case "local":
                    title=Ui.T("正在显示离线快照","Showing an offline snapshot");
                    hint=Ui.T("记录时间 "+When(data.UpdatedUtc)+"。本地记录可能属于上一个账户，联网核对后再使用。",
                        "Saved "+When(data.UpdatedUtc)+". This snapshot could belong to a previous account. Go online to verify it.");
                    source=Ui.T("本地记录","Local snapshot"); break;
                case "pending":
                    title=Ui.T("正在连接 Codex","Connecting to Codex");
                    hint=Ui.T("首次启动需要准备本机组件，请稍候。","Setting up local components for the first time. This may take a moment.");
                    source=Ui.T("待核对","Pending"); break;
                default:
                    title=weekError ? Ui.T("额度已同步，用量有延迟","Quota synced, usage delayed") : Ui.T("同步正常","Up to date");
                    hint=weekError ? Ui.T("当前无法获取新的每日统计，预算提醒会等到数据恢复后再检查。",
                        "Daily usage is unavailable. Budget alerts will resume when the data is back.") :
                        Ui.Display(data.Notice) ?? Ui.T("已连接 Codex，其他设备的用量可能稍有延迟。",
                            "Connected to Codex. Usage from other devices may take a moment to appear.");
                    source=code=="session" ? Ui.T("本机会话事件","Local session events") : Ui.T("Codex 账户","Codex account");
                    break;
            }
            P<Button>("SyncNow").IsEnabled=!busy;
            P<TextBlock>("SyncTitle").Text=title;
            P<TextBlock>("SyncHint").Text=hint;
            P<TextBlock>("SyncSource").Text=source;
            P<TextBlock>("SyncAt").Text=verifiedUtc==default(DateTime) ? Ui.T("暂无","Not yet") : When(verifiedUtc);
            var next=lastPoll.AddSeconds(PollSeconds);
            if (verifyAccount) next=lastPoll.AddSeconds(3);
            else if (resetSeen) next=lastPoll.AddSeconds(Math.Min(PollSeconds,10));
            if (retryAt>next) next=retryAt;
            string seconds=Math.Ceiling((next-now).TotalSeconds).ToString("0",Ui.Culture);
            P<TextBlock>("SyncNext").Text=busy ? Ui.T("正在核对","Syncing…") : next<=now ? Ui.T("即将核对","Soon") :
                Ui.T(seconds+" 秒后"+(failures>0 ? "重试" : ""),(failures>0 ? "Retry in " : "In ")+seconds+"s");
            string off=Ui.T("已关闭","Off");
            P<TextBlock>("SyncStats").Text=!prefs.Shows("Tokens") ? off : loadingWeek ? Ui.T("正在获取","Loading…") :
                weekError ? (statsSuccess==default(DateTime) ? Ui.T("获取失败","Unavailable") :
                    Ui.T("上次成功 ","Last synced ")+statsSuccess.ToLocalTime().ToString("HH:mm:ss",Ui.Culture)) :
                week==null ? Ui.T("打开详情时获取","On opening the main panel") :
                    UsageCode=="empty" ? Ui.T("暂无记录","No data yet") : statsSuccess==default(DateTime) ? Ui.T("已获取","Available") : When(statsSuccess);
            P<TextBlock>("SyncSessions").Text=!QuotaReader.AllowSessions ? off :
                watcher==null ? Ui.T("未启动监听","Not running") : Ui.T("已开启","On");
            P<TextBlock>("SyncBadge").Text=!prefs.Shows("Badge") ? off :
                badge.IsVisible ? Ui.T("显示中","Visible") : Ui.T("已收起，可从托盘打开","Hidden · Open from tray");
        }
    }
}
