using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        GoalAlerts goalAlerts=new GoalAlerts();
        bool editingGoals;
        long suggestedDaily;

        Budget CurrentBudget() => new Budget(CanShowStats && weekEnd==DateTime.Today && !weekError ? week : null,
            DateTime.Today,prefs.DailyGoal,prefs.MonthlyGoal);

        void SetupGoals()
        {
            foreach (var name in new[]{"GoalStrip","GoalFromAnalysis","GoalFromSettings"})
                P<Button>(name).Click+=(s,e)=>EnterPage(View.BudgetPage);
            P<Button>("BudgetBack").Click+=(s,e)=>Back();
            P<Button>("SaveBudget").Click+=(s,e)=>SaveGoals();
            P<Button>("BudgetClear").Click+=(s,e)=>FillGoals(0,0);
            P<Button>("UseAverage").Click+=(s,e)=>{
                if (suggestedDaily>0) FillGoals(suggestedDaily,suggestedDaily*DateTime.DaysInMonth(DateTime.Today.Year,DateTime.Today.Month));
            };
            foreach (var input in new[]{P<TextBox>("DailyInput"),P<TextBox>("MonthInput")})
            {
                input.TextChanged+=(s,e)=>{ if (!editingGoals && page==View.BudgetPage) PreviewGoals(); };
                input.KeyDown+=(s,e)=>{ if (e.Key==Key.Enter) { e.Handled=true; SaveGoals(); } };
            }
        }

        void FillGoals(long daily,long monthly)
        {
            editingGoals=true;
            string Text(long n)=>n==0 ? "" : n.ToString(CultureInfo.InvariantCulture);
            P<TextBox>("DailyInput").Text=Text(daily);
            P<TextBox>("MonthInput").Text=Text(monthly);
            editingGoals=false;
            PreviewGoals();
        }

        void LoadGoals()
        {
            FillGoals(prefs.DailyGoal,prefs.MonthlyGoal);
            P<CheckBox>("GoalNotify").IsChecked=prefs.GoalAlerts;
        }

        bool ReadGoals(out long daily,out long monthly)
        {
            bool a=Budget.TryAmount(P<TextBox>("DailyInput").Text,out daily);
            bool b=Budget.TryAmount(P<TextBox>("MonthInput").Text,out monthly);
            var error=P<TextBlock>("BudgetError");
            string format=Ui.T("请输入不超过 15 位的整数，也可以使用 K、M 或万。",
                "Enter a whole number up to 15 digits. You can use K, M or B.");
            Visuals.FieldError(P<TextBox>("DailyInput"),a ? null : format);
            Visuals.FieldError(P<TextBox>("MonthInput"),b ? null : format);
            error.Text=a && b ? "" : Ui.T((!a && !b ? "两项" : a ? "每月" : "每日")+"预算格式有误。",
                !a && !b ? "Check both budgets. " : a ? "Check the monthly budget. " : "Check the daily budget. ")+format;
            error.ShowPart(!a || !b);
            P<Button>("SaveBudget").IsEnabled=a && b;
            return a && b;
        }

        void SaveGoals()
        {
            if (!ReadGoals(out long daily,out long monthly)) return;
            var oldDaily=prefs.DailyGoal;
            var oldMonth=prefs.MonthlyGoal;
            var oldAlerts=prefs.GoalAlerts;
            prefs.DailyGoal=daily;
            prefs.MonthlyGoal=monthly;
            prefs.GoalAlerts=P<CheckBox>("GoalNotify").IsChecked==true;
            try { prefs.Save(); }
            catch (Exception)
            {
                prefs.DailyGoal=oldDaily; prefs.MonthlyGoal=oldMonth; prefs.GoalAlerts=oldAlerts;
                var error=P<TextBlock>("BudgetError");
                error.Text=Ui.T("预算未保存，请检查本地设置目录的写入权限。","Couldn't save the budget. Check write access to the settings folder.");
                error.ShowPart(true);
                return;
            }
            if (clock.IsEnabled && prefs.GoalAlerts) Notify(goalAlerts.Observe(CurrentBudget()));
            Back();
            Confirm(daily>0 || monthly>0 ? Ui.T("个人预算已保存","Budget saved") : Ui.T("个人预算已关闭","Budget turned off"));
            if (clock.IsEnabled && BackgroundStats) FetchWeek();
        }

        void PreviewGoals()
        {
            var current=CurrentBudget();
            ReadGoals(out long daily,out long monthly);
            var today=P<TextBlock>("TodaySpent");
            var month=P<TextBlock>("MonthSpent");
            today.Text=current.Today.HasValue ? TokenChart.Short(current.Today.Value) : "—";
            month.Text=current.Known==0 ? "—" : TokenChart.Short(current.Recorded);
            today.ToolTip=current.Today?.ToString("N0",Ui.Numbers);
            month.ToolTip=current.Known>0 ? current.Recorded.ToString("N0",Ui.Numbers) : null;
            P<TextBlock>("BudgetPeriod").Text=current.Known>0 && !current.Spent.HasValue ?
                Ui.T("本月已统计 "+current.Known+"/"+current.Day.Day+" 天",
                    "Month · "+current.Known+"/"+current.Day.Day+" days") : Ui.T("本月已用","Used this month");
            string State(long goal,decimal? used)=>goal<=0 ? Ui.T("未设目标","No budget") : !used.HasValue ? Ui.T("数据不足","Not enough data") :
                used>goal ? Ui.T("已超 ","Over by ")+TokenChart.Short(used.Value-goal) :
                used==goal ? Ui.T("已达预算","Budget reached") : Ui.T("剩余 ","Left · ")+TokenChart.Short(goal-used.Value);
            void Describe(string name,long goal,decimal? spent)
            {
                var line=P<TextBlock>(name);
                line.Text=State(goal,spent);
                line.Foreground=Visuals.Brush(goal>0 && spent>=goal ? "Danger" : "Muted");
            }
            Describe("DailyState",daily,current.Today);
            Describe("MonthState",monthly,current.Spent);
            P<TextBlock>("Forecast").Text=!prefs.Shows("Tokens") ? Ui.T("在「设置 → 详情页」开启 Token 曲线后开始计算。","Turn on Token usage and analytics in Settings → Details to track your budget.") :
                !CanShowStats ? Ui.T("等待在线同步每日用量。","Waiting for daily usage to sync.") :
                weekError ? Ui.T("用量更新失败，预算提醒已暂停。","Usage sync failed. Budget alerts are paused.") :
                loadingWeek && current.Known==0 ? Ui.T("正在获取每日用量…","Loading daily usage…") :
                !current.Spent.HasValue ? Ui.T("本月记录不完整，暂不预测或发送月度提醒。","Some days are missing. Monthly forecasts and alerts are paused.") :
                !current.Projection.HasValue ? Ui.T("本月有 7 个完整日后提供月末预测。","Forecasts start after seven full days this month.") :
                Ui.T("预计月底 ","Projected month-end usage · ")+TokenChart.Short(current.Projection.Value)+
                Ui.T(" Tokens",current.Projection==1 ? " token" : " tokens")+
                (monthly>0 && current.Projection>monthly ? Ui.T("，可能超出预算"," (over budget)") : Ui.T("，仅供参考",""));
            var allowance=P<TextBlock>("Allowance");
            allowance.ShowPart(current.Spent.HasValue && current.DaysLeft>0 && monthly>0);
            if (allowance.Visibility==Visibility.Visible)
            {
                var draft=daily==current.Daily && monthly==current.Monthly ? current :
                    new Budget(week,current.Day,daily,monthly);
                allowance.Text=Ui.T("从明天起日均可用 ","From tomorrow · ")+TokenChart.Short(draft.PerDay.Value)+
                    Ui.T(" Tokens",draft.PerDay.Value==1 ? " token per day" : " tokens per day");
            }
            suggestedDaily=0;
            if (CanShowStats && !weekError && weekEnd==DateTime.Today && week?.Length>=8)
            {
                var recent=week.Skip(week.Length-8).Take(7).ToArray();
                if (recent.All(n=>n.HasValue))
                {
                    decimal avg=decimal.Ceiling(recent.Sum(n=>(decimal)n.Value)/7);
                    if (avg*current.DaysInMonth<=Budget.Limit) suggestedDaily=(long)avg;
                }
            }
            P<Button>("UseAverage").IsEnabled=suggestedDaily>0;
            P<TextBlock>("GoalNote").Text=Ui.T("个人目标在本机各账号间共用，不影响官方额度。","Budgets apply to all accounts on this device and don't affect your Codex limits. ")+
                (prefs.Shows("Tokens") ? Ui.T("开启提醒后，后台会随额度同步查询每日用量。","With alerts on, daily usage syncs in the background with your limits.") : Ui.T("Token 曲线已关闭，预算统计和提醒已暂停。","Enable Token usage and analytics to resume tracking and alerts."));
        }

        void DrawGoals()
        {
            if (page==View.BudgetPage) PreviewGoals();
            P<CheckBox>("OptGoals").IsEnabled=prefs.Shows("Tokens");
            var strip=P<Button>("GoalStrip");
            strip.ShowPart(ShowGoalStrip);
            bool compact=CompactOverview;
            var chart=P<Border>("UsageCard");
            chart.Padding=compact ? new Thickness(0,7,0,0) : new Thickness(0,12,0,5);
            chart.Margin=new Thickness(0,compact ? 1 : 6,0,0);
            if (strip.Visibility!=Visibility.Visible) return;
            var b=CurrentBudget();
            var both=b.Daily>0 && b.Monthly>0;
            // Allocate space for the wider English title without shrinking the percentages.
            var row=(Grid)strip.Content;
            row.Width=ContentWidth-26;
            row.ColumnDefinitions[0].Width=new GridLength(Ui.En ? 92 : 70);
            double meters=row.Width-row.ColumnDefinitions[0].Width.Value-row.ColumnDefinitions[2].Width.Value;
            double trackWidth=meters/(both ? 2 : 1)-10;
            string desc=Ui.T("个人预算已用","Budget used");
            void MeterValue(string name,string title,long goal,decimal? spent,string color)
            {
                P<StackPanel>(name+"Meter").ShowPart(goal>0);
                if (goal==0) return;
                decimal? pct=100m*spent/goal;
                var text=P<TextBlock>(name+"Pct");
                text.Text=!pct.HasValue ? "—" : pct>999 ? ">999%" :
                    pct>0 && pct<1 ? "<1%" : decimal.Floor(pct.Value)+"%";
                text.Foreground=Visuals.Brush(pct>=100 ? "Danger" : "Text");
                desc+=Ui.T("，",", ")+title+" "+(pct.HasValue ? text.Text : Ui.T("暂无数据","No data"));
                var track=P<Grid>(name+"Track");
                track.ShowPart(prefs.Shows("Bars"));
                var fill=P<Border>(name+"Fill");
                fill.Background=Visuals.Brush(pct>=100 ? "Danger" : color);
                double target=trackWidth*Math.Min(100,(double)pct.GetValueOrDefault())/100;
                Motion.Fill(fill,target);
            }
            MeterValue("Daily",Ui.T("今日","Daily"),b.Daily,b.Today,"Short");
            MeterValue("Monthly",Ui.T("本月","Monthly"),b.Monthly,b.Spent,"Long");
            strip.ToolTip=desc+Ui.T("。点击调整个人预算。",". Click to change your budget.");
            System.Windows.Automation.AutomationProperties.SetName(strip,desc);
        }
    }
}
