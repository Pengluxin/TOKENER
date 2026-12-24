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
            const string format="请输入不超过 15 位的整数，也可以使用 K、M 或万。";
            Visuals.FieldError(P<TextBox>("DailyInput"),a ? null : format);
            Visuals.FieldError(P<TextBox>("MonthInput"),b ? null : format);
            error.Text=a && b ? "" : (!a && !b ? "两项" : a ? "每月" : "每日")+"预算格式有误。"+format;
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
                error.Text="预算未保存，请检查本地设置目录的写入权限。";
                error.ShowPart(true);
                return;
            }
            if (clock.IsEnabled && prefs.GoalAlerts) Notify(goalAlerts.Observe(CurrentBudget()));
            Back();
            Confirm(daily>0 || monthly>0 ? "个人预算已保存" : "个人预算已关闭");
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
            today.ToolTip=current.Today?.ToString("N0");
            month.ToolTip=current.Known>0 ? current.Recorded.ToString("N0") : null;
            P<TextBlock>("BudgetPeriod").Text=current.Known>0 && !current.Spent.HasValue ?
                "本月已统计 "+current.Known+"/"+current.Day.Day+" 天" : "本月已用";
            string State(long goal,decimal? used)=>goal<=0 ? "未设目标" : !used.HasValue ? "数据不足" :
                used>goal ? "已超 "+TokenChart.Short(used.Value-goal) :
                used==goal ? "已达预算" : "剩余 "+TokenChart.Short(goal-used.Value);
            void Describe(string name,long goal,decimal? spent)
            {
                var line=P<TextBlock>(name);
                line.Text=State(goal,spent);
                line.Foreground=Visuals.Brush(goal>0 && spent>=goal ? "Danger" : "Muted");
            }
            Describe("DailyState",daily,current.Today);
            Describe("MonthState",monthly,current.Spent);
            P<TextBlock>("Forecast").Text=!prefs.Shows("Tokens") ? "在「设置 → 详情页」开启 Token 曲线后开始计算。" :
                !CanShowStats ? "等待在线同步每日用量。" :
                weekError ? "用量更新失败，预算提醒已暂停。" :
                loadingWeek && current.Known==0 ? "正在获取每日用量…" :
                !current.Spent.HasValue ? "本月记录不完整，暂不预测或发送月度提醒。" :
                !current.Projection.HasValue ? "本月有 7 个完整日后提供月末预测。" :
                "预计月底 "+TokenChart.Short(current.Projection.Value)+" Tokens"+
                (monthly>0 && current.Projection>monthly ? "，可能超出预算" : "，仅供参考");
            var allowance=P<TextBlock>("Allowance");
            allowance.ShowPart(current.Spent.HasValue && current.DaysLeft>0 && monthly>0);
            if (allowance.Visibility==Visibility.Visible)
            {
                var draft=daily==current.Daily && monthly==current.Monthly ? current :
                    new Budget(week,current.Day,daily,monthly);
                allowance.Text="从明天起日均可用 "+TokenChart.Short(draft.PerDay.Value)+" Tokens";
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
            P<TextBlock>("GoalNote").Text="个人目标在本机各账号间共用，不影响官方额度。"+
                (prefs.Shows("Tokens") ? "开启提醒后，后台会随额度同步查询每日用量。" : "Token 曲线已关闭，预算统计和提醒已暂停。");
        }

        void DrawGoals()
        {
            if (page==View.BudgetPage) PreviewGoals();
            P<CheckBox>("OptGoals").IsEnabled=prefs.Shows("Tokens");
            var strip=P<Button>("GoalStrip");
            strip.ShowPart(AnyGoal && prefs.Shows("Goals") && CanShowStats);
            bool compact=strip.Visibility==Visibility.Visible;
            var chart=P<Border>("UsageCard");
            chart.Padding=compact ? new Thickness(0,7,0,0) : new Thickness(0,12,0,5);
            chart.Margin=new Thickness(0,compact ? 1 : 6,0,0);
            if (!compact) return;
            var b=CurrentBudget();
            var both=b.Daily>0 && b.Monthly>0;
            string desc="个人预算已用";
            void MeterValue(string name,string title,long goal,decimal? spent,string color)
            {
                P<StackPanel>(name+"Meter").ShowPart(goal>0);
                if (goal==0) return;
                decimal? pct=100m*spent/goal;
                var text=P<TextBlock>(name+"Pct");
                text.Text=!pct.HasValue ? "—" : pct>999 ? ">999%" :
                    pct>0 && pct<1 ? "<1%" : decimal.Floor(pct.Value)+"%";
                text.Foreground=Visuals.Brush(pct>=100 ? "Danger" : "Text");
                desc+="，"+title+" "+(pct.HasValue ? text.Text : "暂无数据");
                var track=P<Grid>(name+"Track");
                track.ShowPart(prefs.Shows("Bars"));
                var fill=P<Border>(name+"Fill");
                fill.Background=Visuals.Brush(pct>=100 ? "Danger" : color);
                double target=(both ? 103.5 : 217)*Math.Min(100,(double)pct.GetValueOrDefault())/100;
                Motion.Fill(fill,target);
            }
            MeterValue("Daily","今日",b.Daily,b.Today,"Short");
            MeterValue("Monthly","本月",b.Monthly,b.Spent,"Long");
            strip.ToolTip=desc+"。点击调整个人预算。";
            System.Windows.Automation.AutomationProperties.SetName(strip,desc);
        }
    }
}
