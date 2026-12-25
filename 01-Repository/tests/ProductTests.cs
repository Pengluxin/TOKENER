using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TOKENER;
using Json=System.Collections.Generic.Dictionary<string,object>;

internal static class ProductTests
{
    static int checks;
    internal static void Check(bool ok,string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);
        checks++;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("app-server")) { FakeCodex(); return 0; }
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"isolated-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("de-DE");
            TestBudgets();
            TestInbox();
            TestFiles(path);
            TestShortcuts();
            TestServer();
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            Visuals.Initialize();
            Motion.Enabled=false;
            var options=new Preferences { StoragePath=Path.Combine(path,"ui.json"), Hidden=new List<string>{"Badge"} };
            new Meter(options).CheckProduct(path);
            app.Shutdown();
            Console.WriteLine("Passed "+checks+" product checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            QuotaReader.Stop();
            foreach (var file in Directory.GetFiles(path)) File.Delete(file);
            Directory.Delete(path,false);
        }
    }

    static void TestBudgets()
    {
        bool Is(string s,long expected)=>Budget.TryAmount(s,out long n) && n==expected;
        Check(Is("0",0) && Is("",0) && Is("  ",0),"empty goal disables tracking");
        Check(Is("1.25M",1250000) && Is("2.35k",2350) && Is("1 B",1000000000),"K M B input");
        Check(Is("20 万",200000) && Is("1.5亿",150000000),"Chinese token units");
        Check(Is("999999999999999",Budget.Limit),"goal upper bound");
        foreach (var value in new[]{"-1","0.5","1000000000000000","1e5","3,5m","NaN","1+1","9.75x","0.0001K","∞",new string('9',23)+"B"})
            Check(!Budget.TryAmount(value,out _),"reject invalid amount "+value);
        var day=new DateTime(2024,2,8);
        var history=Enumerable.Repeat<long?>(100,60).ToArray();
        history[59]=20;
        var b=new Budget(history,day,100,3000);
        Check(b.Spent==720 && b.Today==20 && b.Known==8 && b.DaysLeft==21,"natural month ignores prior days");
        Check(b.Projection==2900 && b.PerDay==108,"partial day projection and allowance");
        Check(!new Budget(history,day.AddDays(-1),100,3000).Projection.HasValue,"no forecast before seven closed days");
        history[59]=200;
        Check(new Budget(history,day,100,3000).Projection==3000,"forecast includes high usage today");
        history[54]=null;
        b=new Budget(history,day,100,3000);
        Check(b.Known==7 && b.Today==200 && b.Recorded==800 && !b.Spent.HasValue && !b.Projection.HasValue &&
            !b.PerDay.HasValue,"missing date suppresses monthly budget, not daily");
        history[54]=0;
        b=new Budget(history,new DateTime(2024,2,29),100,3000);
        Check(b.Known==29 && b.Spent==2900 && b.DaysLeft==0 && !b.PerDay.HasValue,"zero date counts on leap day");
        Check(!new Budget(new long?[]{50},day,10,200).Spent.HasValue,"insufficient history not padded with zero");
        Check(new Budget(null,day,0,0).Known==0,"unavailable usage");
        var large=new Budget(Enumerable.Repeat<long?>(long.MaxValue,31).ToArray(),new DateTime(2026,12,31),1,1);
        Check(large.Spent==31m*long.MaxValue,"large total remains exact");
        Check(Meter.WeekOffset(new DateTime(2024,9,20))==6 && Meter.WeekOffset(new DateTime(2024,1,31))==0,"Monday first calendar");
        var alarm=new GoalAlerts();
        List<string> Track(DateTime d,long? n,long daily=100,long monthly=100)
            =>alarm.Observe(new Budget(new[]{n},d,daily,monthly));
        var date=new DateTime(2026,12,1);
        Check(Track(date,79).Count==0,"goal below threshold");
        Check(Track(date,80).Count==2,"two goals at eighty");
        Check(Track(date,80).Count==0 && Track(date,null).Count==0,"same threshold and gaps silent");
        Check(Track(date,100).Count==2 && Track(date,81).Count==0 && Track(date,101).Count==0,"goal dedup after data correction");
        Check(Track(date,100,50).Count==1,"target change only resets affected threshold");
        Check(Track(date.AddDays(1),150,50).Count==1,"daily resets and monthly data incomplete");
        Check(Track(date.AddMonths(1),150,50).Count==2,"year rollover, highest threshold only");
        Check(Track(date.AddMonths(2),100,0,0).Count==0,"disabled goals");
    }

    static void TestShortcuts()
    {
        var registered=new HashSet<int>();
        bool conflict=true;
        using (var keys=new ShortcutPair((id,key)=>!(key=='P' && conflict) && registered.Add(id), id=>registered.Remove(id)))
        {
            Check(!keys.Enable() && registered.Count==0 && !keys.Active,"partial hotkey registration rolls back");
            conflict=false;
            Check(keys.Enable() && keys.Enable() && registered.Count==2,"register shortcuts only once");
            keys.Disable();
            Check(!keys.Active && registered.Count==0,"release shortcuts immediately");
            keys.Enable();
        }
        Check(registered.Count==0,"release shortcuts on exit");
    }

    static void TestInbox()
    {
        var box=new AlertInbox();
        var now=new DateTime(2026,12,31,23,40,0,DateTimeKind.Utc);
        box.Pause(now,30);
        Check(box.Paused(now.AddMinutes(29)) && !box.Paused(now.AddMinutes(30)),"pause ends exactly across midnight");
        for (int i=0;i<37;i++) box.Add("test"+i,now,true);
        Check(box.Items.Count==30 && box.Unread==30 && box.Items.Last().Message=="test7" && box.Items[0].Silent,"inbox rolls over at thirty");
        box.MarkRead();
        Check(box.Unread==0 && box.Items.Count==30,"read does not delete entries");
        box.ClearForUndo(now);
        Check(box.PendingUndo && box.Items.Count==0,"clear is immediate and reversible");
        box.Add("new",now.AddSeconds(1),true);
        box.Undo(now.AddSeconds(7));
        Check(!box.PendingUndo && box.Items.Count==30 && box.Items[0].Message=="new" &&
            box.Items[1].Message=="test36" && box.Unread==1,"undo keeps new arrivals, order and limit");
        box.ClearForUndo(now);
        box.Undo(now.AddSeconds(8));
        Check(!box.PendingUndo && box.Items.Count==0,"undo expires at eight seconds");
        box.Add("old",now,true);
        box.ClearForUndo(now);
        box.Clear();
        box.Undo(now.AddSeconds(1));
        Check(!box.PendingUndo && box.Items.Count==0,"account clear discards recovery buffer");
        Check(box.Items.Count==0 && box.Paused(now),"clear preserves snooze");
        box.Pause(now,0);
        Check(!box.Paused(now),"resume immediately");
    }

    static void TestFiles(string dir)
    {
        var path=Path.Combine(dir,"settings.json");
        var legacy=Path.Combine(dir,"old.json");
        File.WriteAllText(legacy,"{\"Consent\":2,\"LocalUsage\":true,\"Palette\":5,\"Theme\":2}");
        var prefs=Preferences.ReadFrom(path,legacy);
        Check(prefs.Consent==0 && !prefs.LocalUsage && prefs.Palette==0 && prefs.Theme==2,"migration excludes privacy permission");
        File.WriteAllText(path,"{\"Consent\":1,\"LocalUsage\":true,\"Theme\":2,\"Format\":7,\"DailyGoal\":-6,\"SyncRate\":100}");
        prefs=Preferences.ReadFrom(path,legacy);
        Check(prefs.Consent==0 && !prefs.LocalUsage && prefs.Theme==2 && prefs.Format==0 && prefs.SyncRate==1 && prefs.DailyGoal==0,
            "new consent required, invalid fields reset independently");
        prefs.Consent=Privacy.Revision;
        prefs.DailyGoal=555;
        prefs.MonthlyGoal=12345;
        prefs.Presenting=true;
        prefs.SaveTo(path);
        var copy=Preferences.ReadFrom(path,legacy);
        Check(copy.Presenting && copy.DailyGoal==555 && copy.MonthlyGoal==12345 && copy.Consent==Privacy.Revision,"preferences round trip");
        Check(!File.ReadAllText(path).Contains("StoragePath"),"no storage path in settings");
        string saved=File.ReadAllText(path);
        bool failed=false;
        using (File.OpenRead(path))
        {
            try { AtomicFile.Write(path,"discard",false,true); }
            catch (IOException) { failed=true; }
            catch (UnauthorizedAccessException) { failed=true; }
        }
        Check(failed && File.ReadAllText(path)==saved && Directory.GetFiles(dir,"*.tmp").Length==0,"locked target retains working settings and cleans temp");
        File.WriteAllText(path,"{");
        Check(Preferences.ReadFrom(path,legacy).Consent==0,"corrupt file never grants permission");
        var report=new UsageReport(new long?[]{0,null,125000},new DateTime(2026,1,1),3);
        string table=report.Table(false,true);
        Check(table=="日期,Tokens\r\n2026-01-01,125000\r\n2025-12-31,\r\n2025-12-30,0","CSV locale independent, missing vs zero");
        Check(report.Table(true,true).EndsWith("2025-12-31,"),"CSV follows sort");
        var csv=Path.Combine(dir,"report.csv");
        AtomicFile.Write(csv,table,true,false);
        Check(File.ReadAllBytes(csv).Take(3).SequenceEqual(new byte[]{239,187,191}) && File.ReadAllText(csv)==table,"UTF8 BOM and exact CSV content");
        AtomicFile.Write(csv,report.Table(true,true),true,true);
        Check(File.ReadAllText(csv)==report.Table(true,true),"replace existing export");
    }

    // Run this executable as a simulated child. Never discover or contact a real Codex process.
    static void FakeCodex()
    {
        var json=new JavaScriptSerializer();
        int poll=0;
        string line;
        while ((line=Console.ReadLine())!=null)
        {
            var req=(Json)json.DeserializeObject(line);
            if (!req.TryGetValue("id",out var id)) continue;
            object result;
            switch ((string)req["method"])
            {
                case "initialize": result=new { }; break;
                case "account/read":
                    poll++;
                    result=poll==4 ? (object)new { account=(object)null } :
                        new { userId=poll<3 ? "mock-a" : "mock-b",account=new { type="chatgpt",planType="plus",workspaceName="sample" } }; break;
                case "account/rateLimits/read":
                    result=new { rateLimits=new { primary=new { usedPercent=poll,windowDurationMins=300 } } }; break;
                case "account/usage/read":
                    result=new { dailyUsageBuckets=new[]{new { startDate="2026-01-01",tokens=43 }} }; break;
                default: throw new InvalidOperationException("Unexpected method");
            }
            Console.WriteLine(json.Serialize(new { id,result }));
        }
    }

    static void TestServer()
    {
        string exe=Assembly.GetExecutingAssembly().Location;
        int changed=0;
        QuotaReader.AccountChanged+=()=>changed++;
        QuotaReader.Updated+=notice=>{};
        var a=QuotaReader.ReadUsing(exe);
        var b=QuotaReader.ReadUsing(exe);
        Check(a.Plan=="Plus" && a.Scope!=null && a.Scope==b.Scope && b.Primary.UsedPercent==2,"repeated RPC rechecks account, stable scope");
        var c=QuotaReader.ReadUsing(exe);
        Check(c.Plan==a.Plan && Meter.DifferentOwner(a.Scope,c) && !c.Scope.Contains("mock-b"),"same plan different user invalidates data");
        Check(changed==1,"account switch invalidates old UI before polling new limit");
        var date=new DateTime(2026,1,1);
        Check(QuotaReader.ReadWeek(date,7,a.Scope)==null && QuotaReader.ReadWeek(date,7,c.Scope)[6]==43,"prior owner cannot read new stats");
        Check(QuotaReader.ReadUsing(exe).NeedsLogin && QuotaReader.ReadWeek(date,7,c.Scope)==null,"logout closes channel");
        string Account(string space) => QuotaReader.AccountScope(new Json { ["account"]=new Json { ["email"]="sample@example.com",["workspaceName"]=space } },"fallback");
        Check(Account("x")!=Account("y") && Account("x")==Account("x"),"workspace change with same login");
        Check(QuotaReader.AccountScope(new Json(),"one")=="one","unidentified account scoped to connection");
    }
}

namespace TOKENER
{
    internal sealed partial class Meter
    {
        internal void CheckProduct(string directory)
        {
            void Check(bool ok,string text)=>ProductTests.Check(ok,text);
            void Click(string name)=>P<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            bool Visible(string name)=>P<FrameworkElement>(name).Visibility==Visibility.Visible;
            void Shape(string title)
            {
                var body=(FrameworkElement)panel.Content;
                bool layout=true;
                foreach (double factor in new[]{1.0,1.25,1.5,2.0})
                {
                    Visual root=body;
                    while (VisualTreeHelper.GetParent(root) is Visual ancestor) root=ancestor;
                    VisualTreeHelper.SetRootDpi(root,new DpiScale(factor,factor));
                    foreach (double height in new[]{390d,564d})
                    {
                        body.Measure(new Size(428,height));
                        body.Arrange(new Rect(0,0,428,height));
                        body.UpdateLayout();
                        double actualDpi=VisualTreeHelper.GetDpi(body).DpiScaleX;
                        if (Math.Abs(actualDpi-factor)>.001) throw new Exception("DPI mismatch "+actualDpi+" vs "+factor);
                        if (Math.Abs(body.ActualWidth-392)>=2 || Math.Abs(body.ActualHeight-height+36)>=2)
                            throw new Exception("Frame bounds "+body.ActualWidth+"x"+body.ActualHeight);
                        layout &= Math.Abs(body.ActualWidth-392)<2 && Math.Abs(body.ActualHeight-height+36)<2;
                        foreach (var area in new[]{"DetailScroll","DayScroll","SettingsScroll","BudgetScroll","CardScroll","InboxScroll","SyncScroll"})
                        {
                            var scroll=P<ScrollViewer>(area);
                            if (scroll.ActualWidth<1 || !scroll.IsArrangeValid) continue;
                            var inner=(FrameworkElement)scroll.Content;
                            if (inner.ActualWidth>0) layout &= Math.Abs(inner.ActualWidth-ContentWidth)<2.5;
                        }
                    }
                }
                Check(layout && panel.Width==428 && panel.Height==564 && Visible(page.ToString()) &&
                    Enum.GetNames(typeof(View)).Count(Visible)==1,title+" with four DPI scales and constrained height");
            }
            var now=DateTime.UtcNow;
            var today=DateTime.Today;
            data=new QuotaSnapshot { Source="Codex", UpdatedUtc=now, Plan="Plus", Credits="123456.78", Scope="dummy",
                Primary=new QuotaWindow { Minutes=300, UsedPercent=30 },Secondary=new QuotaWindow { Minutes=10080,UsedPercent=45 }};
            accountScope=data.Scope;
            lastPoll=verifiedUtc=statsSuccess=weekChecked=now;
            weekEnd=today;
            week=Enumerable.Repeat<long?>(100,60).ToArray();
            DrawWeek();
            Render();
            Shape("fixed overview");
            var primary=data.Primary;
            var secondary=data.Secondary;
            var arc=B<System.Windows.Shapes.Path>("Inner");
            var rail=B<System.Windows.Shapes.Ellipse>("InnerTrack");
            var outer=B<System.Windows.Shapes.Path>("Outer");
            var line=B<Grid>("Line2");
            bool MonthlyPair() => line.Visibility==Visibility.Visible && B<TextBlock>("Tag2").Text=="月估" &&
                ((Tuple<double,bool>)outer.Tag).Item1==13.5 && ((Tuple<double,bool>)arc.Tag).Item1==8.5 &&
                rail.Visibility==Visibility.Visible && outer.Data!=null;
            data.Primary=null;
            data.Plan="Pro";
            week=Enumerable.Repeat<long?>(100,7).ToArray();
            week[6]=50;
            Render();
            Check(MonthlyPair() && arc.Data!=null && B<TextBlock>("Tag1").Text=="7d" &&
                P<TextBlock>("MonthLeft").Text!="—","weekly-only Pro draws a real inner arc with seven days of history");
            var stableWidth=badge.Width;
            week=null;
            loadingWeek=true;
            Render();
            Check(MonthlyPair() && arc.Data==null && B<TextBlock>("Value2").Text=="—" && badge.Width==stableWidth,
                "loading preserves inner track, line and badge width without a fake percentage");
            loadingWeek=false;
            week=new long?[60];
            Render();
            Check(MonthlyPair() && arc.Data==null && P<TextBlock>("MonthLeft").Text=="—" && rail.StrokeDashArray?.Count>0,
                "empty history has a distinct placeholder");
            data.Primary=primary;
            data.Secondary=null;
            week=Enumerable.Repeat<long?>(100,60).ToArray();
            week[59]=0;
            Render();
            Check(MonthlyPair() && arc.Data!=null && B<TextBlock>("Tag1").Text=="5h" && !(rail.StrokeDashArray?.Count>0),
                "primary-only restores solid month ring");
            week[59]=10000;
            Render();
            Check(MonthlyPair() && arc.Data==null && B<TextBlock>("Value2").Text=="0%" &&
                rail.Stroke==Visuals.Brush("InnerLow"),"exhaustion shows low-color track and a real zero");
            prefs.Hidden.Add("Month");
            Render();
            Check(rail.Visibility==Visibility.Collapsed && line.Visibility==Visibility.Collapsed && !Visible("MonthBox"),
                "monthly opt-out hides the placeholder too");
            prefs.Hidden.Remove("Month");
            data.Plan="Plus";
            data.Secondary=secondary;
            Render();
            Check(B<TextBlock>("Tag2").Text=="7d" && arc.Data!=null && !Visible("MonthBox"),"dual account always restores official inner ring");
            var signedIn=data;
            data=new QuotaSnapshot { NeedsLogin=true, Error="登录后，即可在任务栏查看 Codex 剩余额度。" };
            Render();
            Shape("sign in");
            Check(Visible("WelcomeGuide") && !Visible("QuotaBox") && Visible("Login"),"first launch shows login guide and hides readings");
            data=signedIn;
            weekEnd=today;
            week=Enumerable.Repeat<long?>(100,60).ToArray();
            Render();
            DrawWeek();
            Check(!Visible("GoalStrip") && Visible("OpenInbox"),"goals opt in");
            var plot=P<Canvas>("Plot");
            var hint=P<TextBlock>("WeekHint");
            var daily=new long?[]{0,121,234,null,345,456,567};
            TokenChart.Draw(panel,daily,today,false,false);
            Check(plot.Focusable && TokenChart.Select(plot,Key.Home) && hint.Text.Contains("0 Tokens"),"zero day is keyboard reachable");
            Check(TokenChart.Select(plot,Key.Left) && hint.Text.Contains("0 Tokens"),"left arrow stays at first day");
            Check(TokenChart.Select(plot,Key.Right) && hint.Text.Contains("121"),"right arrow selects next day");
            daily[1]=987;
            TokenChart.Draw(panel,daily,today,false,false);
            Check(hint.Text.Contains("987") && AutomationProperties.GetName(plot).Contains("987"),"pinned date follows refreshed values");
            TokenChart.Select(plot,Key.Right);
            TokenChart.Select(plot,Key.Right);
            Check(hint.Text.Contains("暂无记录") && plot.Children.OfType<System.Windows.Shapes.Path>().All(
                curve=>((PathGeometry)curve.Data).Figures.Count==2),"missing day breaks both fill and stroke");
            Check(TokenChart.Select(plot,Key.Escape) && hint.Text.Contains("567") && !TokenChart.Select(plot,Key.Escape),
                "first Escape releases pin and next one is free to dismiss");
            TokenChart.Select(plot,Key.Home);
            TokenChart.Draw(panel,daily,today.AddDays(-1),false,false);
            Check(hint.Text.Contains("567") && !hint.Text.Contains("今天"),"different date range drops pinned day");
            TokenChart.Draw(panel,new long?[7],today,true,false);
            Check(!plot.Focusable && plot.Tag==null && plot.Children.Count==0 && hint.ToolTip==null && !Visible("Plot"),
                "empty chart clears hover data and tab stop");
            TokenChart.Draw(panel,Enumerable.Repeat<long?>(long.MaxValue,30).ToArray(),today,false,false);
            Check(TokenChart.Select(plot,Key.End) && hint.Text.Contains(long.MaxValue.ToString("N0")) &&
                !string.IsNullOrEmpty(P<TextBlock>("WeekTotal").Text),"large chart values retain exact tooltip precision");
            DrawWeek();
            var preview=P<System.Windows.Shapes.Rectangle>("BarPreview");
            Check(preview.Fill==P<System.Windows.Shapes.Rectangle>("BadgePreview").Fill && preview.Width==badge.Width &&
                preview.Opacity<1,"hidden taskbar preview reuses live visual at actual width");
            data.Resets=new ResetSummary { Count=3 };
            data.Resets.Cards.Add(new ResetCard { Title="expired",Expires=now.AddMinutes(-1) });
            data.Resets.Cards.Add(new ResetCard { Title="soon",Expires=now.AddHours(5),Scope="test" });
            data.Resets.Cards.Add(new ResetCard { Title="permanent",NoExpiry=true });
            Render();
            Check(P<TextBlock>("CardCount").Text=="2 张可用  ·  1 张即将到期","card count excludes expired and identifies expiring cards");
            Click("ShowCards");
            Shape("reset card rows");
            Check(P<StackPanel>("CardList").Children.Count==2 && P<TextBlock>("CardsTotal").Text=="可用 2 张","card list agrees with summary");
            Click("CardsBack");
            data.Resets=null;
            Check(!SupportSummary().Contains(data.Credits) && !SupportSummary().Contains(data.Scope) &&
                !SupportSummary().Contains(data.Plan),"support report excludes account fields");
            Click("Analyze");
            var analysisPlot=P<Canvas>("AnalysisPlot");
            Check(TokenChart.Select(analysisPlot,Key.Home) && TokenChart.Select(analysisPlot,Key.Right),"analysis chart keyboard inspection");
            P<RadioButton>("Range14").IsChecked=true;
            Check(!TokenChart.Select(analysisPlot,Key.Escape) && P<TextBlock>("AnalysisHint").Text.Contains("今天"),"range change clears old chart selection");
            P<RadioButton>("RangeMonth").IsChecked=true;
            Check(analysisPlot.Tag==null && !analysisPlot.Focusable && analysisPlot.Children.Count==0,"calendar removes interactive chart state");
            Shape("monthly view");
            Check(Visible("CalendarBox") && !Visible("AnalysisPlot") && report.Total==100*today.Day,"calendar uses month to date");
            Check(cells[today.Day-1].IsTabStop && cells.Where(c=>c!=null).Count(c=>c.IsTabStop)==1,"calendar has one keyboard tab stop");
            PickDay(0);
            Check(P<TextBlock>("AnalysisHint").Text.Contains("100") && cells[0].IsTabStop,"select precise day");
            foreach (int theme in new[]{1,2})
            {
                bool contrast=true;
                for (int i=0;i<Visuals.Palettes.Length;i++)
                {
                    prefs.Theme=theme; prefs.Palette=i;
                    Visuals.ApplyAppearance(prefs);
                    for (int level=1;level<=5;level++)
                    {
                        double y=Brightness(TileColor(level).Color);
                        contrast&=Math.Max((y+.05)/.05,1.05/(y+.05))>=4.5;
                    }
                }
                Check(contrast,"calendar contrast for theme "+theme);
            }
            Visuals.ApplyContrast(Colors.Black,Colors.Yellow);
            Check(Visuals.Brush("Text").Color==Colors.Yellow && Visuals.Brush("Card").Color==Colors.Black &&
                Visuals.Brush("OnAccent").Color==Colors.Black && Visuals.Brush("FocusStroke").Color==Colors.Yellow,
                "high contrast palette covers controls, content and focus");
            prefs.Theme=prefs.Palette=0;
            Visuals.ApplyAppearance(prefs);
            Click("GoalFromAnalysis");
            Shape("budget page");
            P<TextBox>("DailyInput").Text="bad";
            Check(Visible("BudgetError") && !P<Button>("SaveBudget").IsEnabled,"invalid input blocks save");
            Check((string)P<TextBox>("DailyInput").Tag=="Invalid" && P<TextBox>("MonthInput").Tag==null &&
                AutomationProperties.GetHelpText(P<TextBox>("DailyInput")).Length>0,"only invalid budget input marked and explained");
            Click("UseAverage");
            Check(P<TextBox>("DailyInput").Tag==null && P<TextBox>("DailyInput").ToolTip==null,"correcting budget clears warning");
            Check(P<TextBox>("DailyInput").Text=="100" && P<TextBox>("MonthInput").Text==(DateTime.DaysInMonth(today.Year,today.Month)*100).ToString(),"seven closed days suggestion");
            P<TextBox>("DailyInput").Text="1K";
            P<TextBox>("MonthInput").Text="1.5M";
            Click("SaveBudget");
            Check(prefs.DailyGoal==1000 && prefs.MonthlyGoal==1500000 && analyzing && Visible("CalendarBox"),"saved goals return to correct tab");
            Click("AnalysisBack");
            Check(Visible("GoalStrip") && P<TextBlock>("DailyPct").Text=="10%" && P<TextBlock>("MonthlyPct").Text=="<1%","independent daily and monthly bars");
            data.Primary=null;
            Render();
            Check(B<TextBlock>("Tag2").Text=="预算" && P<TextBlock>("MonthTitle").Text.Contains("个人"),"manual goal overrides estimate");
            weekError=true;
            Render();
            Check(P<TextBlock>("DailyPct").Text=="—" && B<TextBlock>("Value2").Text=="—" && arc.Data==null,
                "no budget based on failed data");
            weekError=false;
            Notify(new List<string>());
            Click("OpenInbox");
            Shape("inbox page");
            Click("Mute30");
            Notify(new List<string>{"muted"});
            Check(inbox.Items.Count==1 && inbox.Items[0].Silent && !popup.IsVisible,"muted alert recorded without banner");
            Click("ClearInbox");
            Check(inbox.PendingUndo && inbox.Items.Count==0 && P<Button>("ClearInbox").IsEnabled &&
                (string)P<Button>("ClearInbox").Content=="撤销清空","cleared inbox offers undo");
            Click("ClearInbox");
            Check(!inbox.PendingUndo && inbox.Items.Count==1,"undo restores cleared reminder");
            Click("ClearInbox");
            Click("Unmute");
            Click("InboxBack");
            Check(inbox.Items.Count==0 && !inbox.Paused(now) && !inbox.PendingUndo,"leaving discards inbox undo and unmute resumes");
            Click("Settings");
            P<RadioButton>("TabGeneral").IsChecked=true;
            Shape("general settings");
            Click("Present");
            Shape("presentation shield");
            Notify(new List<string>{"hidden"});
            Check(surface.ToolTip==null && !placement.ShowBadge && !popup.IsVisible && !Visible("Details") &&
                !AutomationProperties.GetName(surface).Contains(data.Credits),"presentation hides all active surfaces");
            ChangePage(true);
            Check(Visible("ShieldPage") && !Visible("Preferences"),"opening settings cannot bypass presentation");
            Click("Reveal");
            Check(Visible("Details") && Visible("UsageCard") && !placement.ShowBadge && inbox.Unread==1,"leaving presentation restores tray-only preference");
            Click("SyncDetails");
            Shape("sync page");
            Check(P<TextBlock>("SyncTitle").Text=="同步正常","healthy status");
            Click("SyncBack");
            Click("Analyze");
            string chosen=Path.Combine(directory,"saved.csv");
            ExportTo(name=>null);
            Check(!File.Exists(chosen) && !dialogOpen,"cancel export closes native dialog state");
            ExportTo(name=>Path.Combine(directory,"unsafe.txt"));
            Check(!File.Exists(Path.Combine(directory,"unsafe.txt")) && Visible("ReportFeedback"),"reject wrong export extension");
            ExportTo(name=>chosen);
            Check(File.ReadAllText(chosen)==report.Table(ranked,true) && !dialogOpen,"save selected period through export UI");
            int revision=accountRevision;
            string stale=Path.Combine(directory,"stale.csv");
            ExportTo(name=>{ ForgetAccount(); return stale; });
            Check(!File.Exists(stale) && !dialogOpen,"no export when owner changes while picker open");
            Check(plot.Tag==null && analysisPlot.Tag==null && hint.Text=="" && hint.ToolTip==null &&
                P<TextBlock>("AnalysisTotal").ToolTip==null && !inbox.PendingUndo,"account change clears chart and pending undo data");
            Check(accountRevision!=revision && week==null && report==null && inbox.Items.Count==0 &&
                P<StackPanel>("Days").Children.Count==0 && !Visible("AnalysisPage"),"account change clears reports, reminders and active page");
            data=new QuotaSnapshot {Source="Codex",Plan="Plus",UpdatedUtc=now};
            weekEnd=today;
            week=Enumerable.Repeat<long?>(300,60).ToArray();
            DrawWeek();
            Click("Analyze");
            Check(cells[0]!=null && report.Total==300*today.Day,"same month new account creates fresh calendar");
            prefs.Hidden.Add("Tokens");
            Render();
            Check(!analyzing && week==null && !Visible("GoalStrip") && !BackgroundStats,"turning off data analysis stops goal requests");
        }
    }
}
