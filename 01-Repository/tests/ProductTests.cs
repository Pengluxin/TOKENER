using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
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
            FocusTests.Run();
            ReplayTests.Run();
            TestInbox();
            TestFiles(path);
            TestShortcuts();
            TestServer();
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            Visuals.Initialize();
            PetTests.Run();
            TestReadingTip();
            TestDesktopBadge();
            var consentPrefs=new Preferences { StoragePath=Path.Combine(path,"consent-test.json") };
            var termsDialog=Privacy.Create(consentPrefs);
            void ConsentClick(string name) => ((System.Windows.Controls.Button)termsDialog.FindName(name))
                .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(termsDialog.Find<StackPanel>("TermsBody").Children.Count>10 &&
                termsDialog.Find<StackPanel>("PolicyBody").Visibility==Visibility.Collapsed,"terms shown first");
            ConsentClick("Accept");
            Check(termsDialog.Find<StackPanel>("PolicyBody").Visibility==Visibility.Visible &&
                termsDialog.Find<CheckBox>("Sessions").IsChecked==false,"privacy follows terms with sessions off");
            ConsentClick("BackTerms");
            Check(consentPrefs.Consent==0 && !File.Exists(Path.Combine(path,"consent-test.json")) &&
                termsDialog.Find<StackPanel>("TermsBody").Visibility==Visibility.Visible,"next and back never save consent");
            ConsentClick("LanguageSwitch");
            Check(Ui.En && termsDialog.Find<TextBlock>("DocumentTitle").Text=="Terms of Use" &&
                (string)termsDialog.Find<Button>("Accept").Content=="Next" && !consentPrefs.English,
                "onboarding English preview is immediate and does not persist consent");
            ConsentClick("Accept");
            Check(termsDialog.Find<TextBlock>("DocumentTitle").Text=="Privacy Policy" &&
                termsDialog.Find<CheckBox>("Sessions").IsChecked==false &&
                termsDialog.Find<StackPanel>("PolicyBody").Children.OfType<TextBlock>()
                    .Any(t=>t.Text.Contains("Codex")),"English privacy text loads without opting into sessions");
            termsDialog.Close();
            Check(!Ui.En && !consentPrefs.English && consentPrefs.Consent==0,"canceling language preview restores default language");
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

    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);

    static void TestDesktopBadge()
    {
        // Inspect existing desktop children without clicking, reparenting or activating them.
        Check(Taskbar.IsDesktop(GetDesktopWindow()),"desktop handle is exempt even without an ancestor");
        var desktop=GetShellWindow();
        if (desktop!=IntPtr.Zero)
        {
            Check(Taskbar.IsDesktop(desktop),"shell desktop is not a fullscreen app");
            bool children=true;
            for (var w=GetTopWindow(desktop);w!=IntPtr.Zero;w=GetWindow(w,2))
            {
                children &= Taskbar.IsDesktop(w);
                var nested=GetTopWindow(w);
                if (nested!=IntPtr.Zero) children &= Taskbar.IsDesktop(nested);
            }
            Check(children,"desktop view, wallpaper and nested icon windows are desktop surfaces");
        }

        // This offscreen taskbar has no Explorer placement subscription.
        var badge=Visuals.Load<Window>("Badge.xaml");
        badge.Left=-9000;
        badge.Top=-6200;
        badge.Opacity=0;
        var taskbar=new Taskbar(badge);
        try
        {
            var handle=new System.Windows.Interop.WindowInteropHelper(badge).Handle;
            Check(!Taskbar.IsDesktop(handle) && !Taskbar.IsDesktop(IntPtr.Zero),"ordinary app windows are not the desktop");
            Check(taskbar.EnsureBadgeVisible() && !taskbar.EnsureBadgeVisible(),"stable badge does not request repeated placement");
            foreach (int command in new[]{0,7}) // SW_HIDE, SW_SHOWMINNOACTIVE
            {
                ShowWindow(handle,command);
                Check((!IsWindowVisible(handle) || IsIconic(handle)) && taskbar.EnsureBadgeVisible() &&
                    IsWindowVisible(handle) && !IsIconic(handle) && !badge.IsActive && !taskbar.EnsureBadgeVisible(),
                    "recover native badge state without activating it, command "+command);
            }
            taskbar.ShowBadge=false;
            taskbar.Update();
            Check(!badge.IsVisible && !IsWindowVisible(handle),"explicit tray-only preference still wins");
        }
        finally { badge.Close(); }
    }

    static void TestReadingTip()
    {
        var quota=new QuotaWindow { Minutes=300,UsedPercent=90, ResetUtc=DateTime.UtcNow.AddHours(2) };
        Check(!quota.IsLow && QuotaRow.Percent(quota,true)=="10%","threshold stays neutral at exactly ten percent");
        quota.UsedPercent=90.01;
        Check(quota.IsLow && QuotaRow.Percent(quota,true)=="<10%" && QuotaRow.Percent(quota,false)=="<10%",
            "rounding never masks a low reading");
        int saved=QuotaWindow.WarningPercent;
        try
        {
            QuotaWindow.WarningPercent=15;
            quota.UsedPercent=85.01;
            Check(QuotaRow.Percent(quota,true)=="<15%" && QuotaRow.Percent(quota,false)=="<15%",
                "warning text follows the configured threshold");
        }
        finally { QuotaWindow.WarningPercent=saved; }
        quota.UsedPercent=99.99;
        Check(QuotaRow.Percent(quota,true)=="<1%" && QuotaRow.Percent(quota,false)=="<0.1%",
            "tiny balance is distinct from an empty balance");
        var weekly=new QuotaWindow { Minutes=10080,UsedPercent=100, ResetUtc=DateTime.UtcNow.AddDays(3.5) };
        var prefs=new Preferences();
        var card=new ReadingTip();
        void Fill() => card.Update(prefs,"Plus","两项读数","\n本地记录",quota,weekly,false,null);
        Fill();
        var popup=card.Popup;
        popup.Measure(new Size(360,480));
        popup.Arrange(new Rect(popup.DesiredSize));
        popup.UpdateLayout();
        var body=(Border)popup.Template.FindName("Body",popup);
        Check(body.ActualHeight>120 && body.ActualWidth==286 && card.Plan=="Plus" && card.Note=="本地记录" &&
            card.Rows[0].Warning=="偏低" && card.Rows[1].Warning=="已用尽" &&
            card.Rows[0].Detail.EndsWith("恢复") && card.Rows[1].Countdown.StartsWith("还剩 3 天") &&
            AutomationProperties.GetName(popup)=="两项读数","two-period tooltip renders local dates, timers and warnings");
        prefs.Hidden.AddRange(new[]{"Time","Plan"});
        Fill();
        Check(card.Plan=="" && card.Rows.All(r=>r.Detail==null && r.Countdown.Length>0),
            "plan and absolute time can be hidden independently of countdowns");
        prefs.Hidden.Add("Countdown");
        Fill();
        Check(card.Rows.All(r=>r.DetailVisible==Visibility.Collapsed),"hiding both clocks removes the time rows");
        prefs.Hidden.Remove("Time");
        Fill();
        Check(card.Rows.All(r=>r.Countdown==null && r.Detail.Contains("恢复")),
            "date only tooltip respects the countdown switch");
        card.Update(prefs,"Pro","单周期","",null,weekly,true,null);
        Check(card.Rows.Count==2 && card.Rows[0].Label=="每周" && card.Rows[1].Label=="本月估算" &&
            card.Rows[1].Value=="—" && card.Rows[1].Detail=="等待用量数据" && card.NoteVisible==Visibility.Collapsed,
            "weekly-only plan uses a separate monthly placeholder");
        prefs.MonthlyGoal=1000;
        card.Update(prefs,"Pro","预算","",null,weekly,true,new QuotaWindow{Minutes=43200,UsedPercent=40});
        Check(card.Rows[1].Label=="本月预算" && card.Rows[1].Value=="60%" &&
            card.Rows[1].Detail.Contains("非官方") && card.Rows[1].Countdown==null,"personal budget is clearly labeled");
        quota.ResetUtc=DateTime.UtcNow.AddSeconds(-2);
        card.Update(prefs,"Pro","核对","",quota,null,false,null);
        Check(card.Rows.Count==1 && card.Rows[0].Warning=="" && card.Rows[0].Value=="—" &&
            card.Rows[0].Detail.Contains("核对"),"stale percentages never appear as depleted");
        card.Clear();
        Check(!popup.IsOpen && popup.Content==null && popup.DataContext==null && card.Rows.Count==0 &&
            card.Note==null && AutomationProperties.GetName(popup)=="","hiding clears tooltip content and accessibility text");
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
        File.WriteAllText(path,"{\"Consent\":2,\"LocalUsage\":true}");
        var oldConsent=Preferences.ReadFrom(path,legacy);
        Check(oldConsent.Consent==0 && !oldConsent.LocalUsage,"privacy alone cannot grant terms consent");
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
        void CheckSessionChanges()
        {
            // Isolate the watcher and the async reader from the user's session directory.
            string home=Environment.GetEnvironmentVariable("CODEX_HOME");
            var context=SynchronizationContext.Current;
            var root=Path.Combine(Path.GetTempPath(),"tokener-sessions-"+Guid.NewGuid().ToString("N"));
            var sessions=Path.Combine(root,"sessions");
            var year=Path.Combine(sessions,"2026");
            var month=Path.Combine(year,"12");
            var day=Path.Combine(month,"25");
            var staging=Path.Combine(day,"staging.tmp");
            var record=Path.Combine(day,"rollout-example.jsonl");
            int consent=prefs.Consent;
            bool read=prefs.LocalUsage;
            void SampleRead()
            {
                ReadUsageEvent();
                var timeout=System.Diagnostics.Stopwatch.StartNew();
                while (readingEvents && timeout.ElapsedMilliseconds<5000)
                {
                    panel.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    if (readingEvents) Thread.Sleep(10);
                }
                if (readingEvents) throw new TimeoutException("local quota update");
            }

            try
            {
                Directory.CreateDirectory(day);
                Environment.SetEnvironmentVariable("CODEX_HOME",root);
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(panel.Dispatcher));
                var reset=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+7000;
                var sample=new { timestamp=DateTime.UtcNow.ToString("o"), type="event_msg",
                    payload=new { type="token_count",rate_limits=new { limit_id="codex",
                        primary=new {used_percent=33,window_minutes=300,resets_at=reset} } } };
                File.WriteAllText(staging,new JavaScriptSerializer().Serialize(sample));
                data=new QuotaSnapshot{ Source="Codex", UpdatedUtc=DateTime.UtcNow.AddMinutes(-1),
                    Primary=new QuotaWindow{ Minutes=300,UsedPercent=20,ResetUtc=DateTimeOffset.FromUnixTimeSeconds(reset).UtcDateTime } };
                prefs.Consent=Privacy.Revision;
                prefs.LocalUsage=false;
                ConfigureSessions();
                ProductTests.Check(watcher==null && !QuotaReader.AllowSessions,"session tracking stays off without opt-in");
                prefs.LocalUsage=true;
                ConfigureSessions();
                File.Move(staging,record);
                ProductTests.Check(SpinWait.SpinUntil(()=>Volatile.Read(ref recordsChanged)!=0,4000),
                    "atomic rename into the session folder is observed");
                using (File.Open(record,FileMode.Open,FileAccess.Read,FileShare.None))
                {
                    SampleRead();
                    ProductTests.Check(retryEvent && data.Primary.UsedPercent==20,"locked session schedules one retry without clearing the reading");
                    SampleRead();
                    ProductTests.Check(!retryEvent && data.Primary.UsedPercent==20,"retry of an idle file is bounded");
                    Interlocked.Exchange(ref recordsChanged,1);
                    SampleRead();
                }
                ProductTests.Check(retryEvent,"a new notification can schedule its own retry");
                SampleRead();
                ProductTests.Check(!retryEvent && data.Source=="会话更新" && data.Primary.UsedPercent==33,
                    "released file supplies the matching window on retry");
                retryEvent=true;
                prefs.LocalUsage=false;
                ConfigureSessions();
                ProductTests.Check(!retryEvent && watcher==null && !QuotaReader.AllowSessions && data==null,
                    "revoking read access clears local values and pending retry");
            }
            finally
            {
                watcher?.Dispose();
                watcher=null;
                QuotaReader.AllowSessions=false;
                prefs.Consent=consent;
                prefs.LocalUsage=read;
                SynchronizationContext.SetSynchronizationContext(context);
                Environment.SetEnvironmentVariable("CODEX_HOME",home);
                File.Delete(record);
                File.Delete(staging);
                foreach (var path in new[]{day,month,year,sessions,root})
                    if (Directory.Exists(path)) Directory.Delete(path,false);
            }
        }

        void CheckLanguages(string directory)
        {
            var originalData=data;
            var originalWeek=week;
            var source=(FrameworkElement)panel.Content;
            int tables=Application.Current.Resources.MergedDictionaries.Count;
            void Check(bool ok,string text)=>ProductTests.Check(ok,text);
            void Layout(double dpi,double height)
            {
                Visual root=source;
                while (VisualTreeHelper.GetParent(root) is Visual ancestor) root=ancestor;
                VisualTreeHelper.SetRootDpi(root,new DpiScale(dpi,dpi));
                var bounds=new Size(panel.Width,height);
                source.Measure(bounds);
                source.Arrange(new Rect(bounds));
                source.UpdateLayout();
            }
            ChangePage(true);
            P<RadioButton>("TabGeneral").IsChecked=true;
            Check(!Ui.En && P<RadioButton>("Chinese").IsChecked==true,"old preferences default to Chinese");
            P<RadioButton>("English").IsChecked=true;
            var saved=Preferences.ReadFrom(System.IO.Path.Combine(directory,"ui.json"),"");
            Check(Ui.En && saved.English && !saved.LocalUsage && saved.PetEnabled==prefs.PetEnabled &&
                saved.SyncRate==prefs.SyncRate && saved.Hidden.Contains("Badge"),"language persists independently of all other preferences");
            Check(panel.Width==496 && ContentWidth==404 && panel.Height==Math.Min(564,panel.MaxHeight) &&
                (string)P<RadioButton>("TabGeneral").Content=="General" && (string)P<Button>("Uninstall").Content=="Uninstall" &&
                (string)P<Button>("PrivacyButton").Content=="Terms and privacy","English has its own frame and labels");
            Check(ReferenceEquals(data,originalData) && ReferenceEquals(week,originalWeek) && page==View.Preferences &&
                P<RadioButton>("TabGeneral").IsChecked==true,"live language switch preserves readings, usage and selected page");
            P<Button>("Coffee").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(1,564);
            Check(page==View.CoffeePage && P<TextBlock>("CoffeePageTitle").Text=="Buy me a coffee" &&
                AutomationProperties.GetName(P<Image>("CoffeeImage")).Contains("WeChat Pay") &&
                P<ScrollViewer>("CoffeeScroll").ScrollableHeight<1,"English Coffee page fits at normal height");
            Layout(2,390);
            Check(P<ScrollViewer>("CoffeeScroll").ScrollableHeight>0,"Coffee page scrolls on a short screen");
            Back();
            bool tabs=true,ringLabels=true,scroll=true;
            foreach (double scale in new[]{1.0,1.25,1.5,2.0})
            {
                Layout(scale,564);
                foreach (RadioButton tab in P<UniformGrid>("Sections").Children)
                {
                    var label=new TextBlock{ Text=(string)tab.Content,FontSize=tab.FontSize,FontFamily=tab.FontFamily };
                    label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    tabs&=label.DesiredSize.Width<=tab.ActualWidth-3;
                }
                Layout(scale,390);
                scroll&=P<ScrollViewer>("SettingsScroll").ScrollableHeight>0;
                P<RadioButton>("TabLook").IsChecked=true;
                Layout(scale,564);
                var direction=P<TextBlock>("RingLabel2");
                var selector=P<Border>("RingControl2");
                var labelEnd=direction.TranslatePoint(new Point(direction.ActualWidth,0),panel).X;
                ringLabels&=direction.Text=="Ring direction" && labelEnd<=selector.TranslatePoint(new Point(),panel).X+1;
                P<RadioButton>("TabGeneral").IsChecked=true;
            }
            Check(tabs && ringLabels && scroll,"English tabs and ring direction fit at 100, 125, 150 and 200 percent with scrolling on short screens");
            Check(PetMoves.Names.Length==35 && PetMoves.Names.All(n=>n.All(c=>c<128)) &&
                P<TextBlock>("PetCaption").Text.Contains("Wave"),"English pet preview and all 35 action names");
            var reading=new QuotaWindow{Minutes=300,UsedPercent=91.5,ResetUtc=DateTime.UtcNow.AddHours(2)};
            string amount=QuotaRow.Percent(reading,false);
            Check(amount=="8.5%" && QuotaRow.QuotaLabel(reading,1)=="5-hour quota" &&
                QuotaRow.Duration(reading,1,true)=="5h" && QuotaRow.Warning(reading)=="Low" &&
                QuotaRow.Relative(TimeSpan.FromHours(25))=="1d 01:00:00 left" &&
                QuotaRow.ResetText(reading.ResetUtc.Value,false).StartsWith("Resets "),"English decimals, warning, timer and compact taskbar labels");
            Check(new PetLine(false,"5 hours",reading).Summary=="Outer · 5 hours, 8.5% left" &&
                Ui.Display("额度重置卡")=="Quota reset card" && Ui.Display("不限")=="Unlimited" &&
                Ui.Display("name supplied by a user")=="name supplied by a user","display values translate without changing external names");
            Check(TokenChart.Exact(124567)=="124,567 tokens" && TokenChart.Exact(1)=="1 token",
                "English token counts use grouping and singular form even on non-English Windows");
            ChangePage(false);
            Layout(1.5,564);
            Check(P<ContentControl>("First").Content is StackPanel row && row.Find<TextBlock>("Label").Text=="5-hour quota left" &&
                row.Find<TextBlock>("Value").FontSize==23 && P<Canvas>("Plot").Height==107 &&
                P<TextBlock>("Status").Text.StartsWith("Updated ") && P<TextBlock>("WeekHint").Text.Contains("Today"),
                "quota rows, latest sync and chart use English after a live switch");
            ChangePage(true);
            P<RadioButton>("Chinese").IsChecked=true;
            Layout(1.5,596);
            Check(Math.Abs(((FrameworkElement)P<ScrollViewer>("SettingsScroll").Content).ActualWidth-372)<2,
                "Chinese settings content returns to its original width");
            P<RadioButton>("TabBar").IsChecked=true;
            ChangePage(false);
            Check(!Ui.En && panel.Width==464 && (string)P<RadioButton>("TabGeneral").Content=="通用" &&
                PetMoves.Names[0]=="挥手" && Application.Current.Resources.MergedDictionaries.Count==tables &&
                !Preferences.ReadFrom(System.IO.Path.Combine(directory,"ui.json"),"").English,
                "switch back restores Chinese, writes preference and does not accumulate dictionaries");
        }

        void CheckChineseOverview()
        {
            var body=(FrameworkElement)panel.Content;
            var scroll=P<ScrollViewer>("DetailScroll");
            var plot=P<Canvas>("Plot");
            var row=(StackPanel)P<ContentControl>("Second").Content;
            var when=row.Find<TextBlock>("Time");
            var clock=row.Find<TextBlock>("Interval");
            var credits=data.Credits;
            var used=data.Secondary.UsedPercent;
            var reset=data.Secondary.ResetUtc;
            data.Secondary.ResetUtc=DateTime.UtcNow.AddDays(6).AddHours(8);
            data.Secondary.UsedPercent=99.99;
            Visual root=body;
            while (VisualTreeHelper.GetParent(root) is Visual parent) root=parent;
            void Layout(double available)
            {
                SizePanel(available);
                Render();
                DrawWeek();
                var bounds=new Size(panel.Width,panel.Height);
                body.Measure(bounds);
                body.Arrange(new Rect(bounds));
                body.UpdateLayout();
            }
            foreach (double factor in new[]{1.0,1.25,1.5,2.0})
            {
                VisualTreeHelper.SetRootDpi(root,new DpiScale(factor,factor));
                data.Credits=credits;
                Layout(800);
                bool fits=scroll.ScrollableHeight<1 && row.Find<TextBlock>("Value").Text=="<0.1%" &&
                    row.Find<TextBlock>("Value").FontSize==26 && when.FontSize==13 && clock.Text.Length>0 &&
                    when.TranslatePoint(new Point(when.ActualWidth,0),row).X+3<=clock.TranslatePoint(new Point(),row).X;
                data.Credits=null;
                Layout(548);
                fits &= panel.Height==548 && scroll.ScrollableHeight<1 && plot.Height==116;
                var dates=plot.Children.OfType<TextBlock>().Where(t=>t.TextAlignment==TextAlignment.Center).ToList();
                fits &= dates.Count==7 && dates.All(t=>t.FontSize==12 && Canvas.GetLeft(t)>=0 &&
                    Canvas.GetLeft(t)+t.ActualWidth<=plot.ActualWidth+1 && Canvas.GetTop(t)+t.ActualHeight<=plot.Height+1);
                ProductTests.Check(fits,"Chinese quota rows and seven dates fit at "+factor+"x");
                Layout(390);
                var footer=P<Grid>("Footer");
                var before=footer.TranslatePoint(new Point(),body);
                scroll.ScrollToEnd();
                body.UpdateLayout();
                ProductTests.Check(scroll.VerticalOffset>0 && footer.TranslatePoint(new Point(),body)==before &&
                    plot.TranslatePoint(new Point(0,plot.ActualHeight),body).Y<=before.Y,
                    "short Chinese overview scrolls clear of the fixed footer at "+factor+"x");
                scroll.ScrollToTop();
                Layout(800);
                ProductTests.Check(panel.Width==464 && panel.Height==596 && plot.Height==116 && scroll.ScrollableHeight<1,
                    "Chinese overview restores the full frame at "+factor+"x");
            }
            data.Credits=credits;
            data.Secondary.UsedPercent=used;
            data.Secondary.ResetUtc=reset;
            Layout(800);
        }

        void CheckRingPreviews()
        {
            var preview=P<System.Windows.Shapes.Rectangle>("BarPreview");
            var other=P<System.Windows.Shapes.Rectangle>("BadgePreview");
            void CheckPixels(string state)
            {
                // Render the actual shared brush before the taskbar window catches up.
                bool centered=preview.Fill==other.Fill && preview.Width==other.Width && preview.Width==badge.Width;
                var visual=new DrawingVisual();
                using (var dc=visual.RenderOpen())
                    dc.DrawRectangle(preview.Fill,null,new Rect(0,0,preview.Width,preview.Height));
                foreach (double scale in new[]{1.0,1.25,1.5,2.0})
                {
                    int w=(int)Math.Ceiling(preview.Width*scale), h=(int)Math.Ceiling(preview.Height*scale);
                    var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,96*scale,96*scale,PixelFormats.Pbgra32);
                    bmp.Render(visual);
                    int[] pixels=new int[w*h];
                    bmp.CopyPixels(pixels,w*4,0);
                    int left=w, right=-1, top=h, bottom=-1;
                    for (int i=0;i<pixels.Length;i++)
                    {
                        // Use coverage so the test also works in high contrast.
                        if ((uint)pixels[i]>>24 < 128) continue;
                        left=Math.Min(left,i%w); right=Math.Max(right,i%w);
                        top=Math.Min(top,i/w); bottom=Math.Max(bottom,i/w);
                    }
                    double diameter=31*Zoom*scale;
                    centered &= Math.Abs(right-left+1-diameter)<2 && Math.Abs(bottom-top+1-diameter)<2 &&
                        Math.Abs(left+right+1-preview.Width*scale)<=2 && Math.Abs(top+bottom+1-h)<=2;
                }
                ProductTests.Check(centered,"complete centered rings in both previews at four DPI scales "+state);
            }
            double used=data.Primary.UsedPercent;
            data.Primary.UsedPercent=0;
            prefs.Format=1;
            Render();
            CheckPixels("with the taskbar hidden at startup");
            foreach (int size in new[]{0,1,2})
            foreach (int from in new[]{0,2})
            {
                prefs.BadgeSize=size;
                prefs.Format=from;
                Render();
                var bounds=new Size(badge.Width,badge.Height);
                surface.Measure(bounds);
                surface.Arrange(new Rect(bounds));
                prefs.Format=1;
                Render();
                CheckPixels("from format "+from+" at badge size "+size);
            }
            data.Primary.UsedPercent=used;
            prefs.BadgeSize=1;
            prefs.Format=0;
            Render();
        }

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
                    foreach (double height in new[]{390d,596d})
                    {
                        body.Measure(new Size(panel.Width,height));
                        body.Arrange(new Rect(0,0,panel.Width,height));
                        body.UpdateLayout();
                        double actualDpi=VisualTreeHelper.GetDpi(body).DpiScaleX;
                        if (Math.Abs(actualDpi-factor)>.001) throw new Exception("DPI mismatch "+actualDpi+" vs "+factor);
                        if (Math.Abs(body.ActualWidth-428)>=2 || Math.Abs(body.ActualHeight-height+36)>=2)
                            throw new Exception("Frame bounds "+body.ActualWidth+"x"+body.ActualHeight);
                        layout &= Math.Abs(body.ActualWidth-428)<2 && Math.Abs(body.ActualHeight-height+36)<2;
                        if (page==View.CoffeePage)
                        {
                            var photo=P<Image>("CoffeeImage");
                            var scroll=P<ScrollViewer>("CoffeeScroll");
                            layout &= Math.Abs(((FrameworkElement)scroll.Content).ActualWidth-ContentWidth)<2.5 &&
                                Math.Abs(photo.ActualWidth-276)<1 && Math.Abs(photo.ActualHeight-375)<1.5 &&
                                (height<400 ? scroll.ScrollableHeight>0 : scroll.ScrollableHeight<1);
                        }
                        foreach (var area in new[]{"DetailScroll","DayScroll","SettingsScroll","BudgetScroll","CardScroll","InboxScroll","SyncScroll","PlannerScroll","GuideScroll","ReplayScroll"})
                        {
                            var scroll=P<ScrollViewer>(area);
                            if (scroll.ActualWidth<1 || !scroll.IsArrangeValid) continue;
                            var inner=(FrameworkElement)scroll.Content;
                            if (inner.ActualWidth>0) layout &= Math.Abs(inner.ActualWidth-ContentWidth)<2.5;
                        }
                    }
                }
                Check(layout && panel.Width==464 && panel.Height==Math.Min(596,panel.MaxHeight) && Visible(page.ToString()) &&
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
            CheckRingPreviews();
            CheckLanguages(directory);
            CheckChineseOverview();
            Shape("restored Chinese overview");
            prefs.Hidden.Remove("Badge");
            prefs.MaskBalance=true;
            Render();
            Check(surface.ToolTip==readingTip.Popup && readingTip.Note.Contains("点数已隐藏") &&
                !AutomationProperties.GetName(surface).Contains(data.Credits) &&
                !AutomationProperties.GetName(readingTip.Popup).Contains(data.Credits),"masked balance stays out of tooltip and automation");
            prefs.MaskBalance=false;
            prefs.Hidden.Add("Credits");
            prefs.Mode=2;
            Render();
            Check(readingTip.Rows.Count==1 && readingTip.Rows[0].Label=="每周" &&
                !readingTip.Note.Contains(data.Credits) && !readingTip.Popup.Content.ToString().Contains(data.Credits),
                "tooltip follows taskbar period and hidden credits");
            prefs.Mode=0;
            prefs.Hidden.Remove("Credits");
            prefs.Hidden.Add("Tooltip");
            Render();
            Check(surface.ToolTip==null && readingTip.Rows.Count==0 && readingTip.Popup.Content==null,
                "disabling tooltip removes cached values");
            prefs.Hidden.Remove("Tooltip");
            prefs.Hidden.Add("Badge");
            Render();
            Check(panel.FindName("OpenReplay") is Button && Visible("OpenReplay"),"quota replay is available in details");
            Click("OpenReplay");
            Shape("quota replay empty");
            Check(Visible("ReplayEmpty") && !Visible("ReplayData") && !P<Button>("ReplayClear").IsEnabled,"replay empty state");
            void Past(int minutes,double? remaining,double? weekly,int reset=60)
            {
                var stamp=now.AddMinutes(minutes);
                var mock=ReplayTests.Mock(stamp,now.AddMinutes(reset),remaining,weekly,"dummy");
                if (mock.Secondary!=null) mock.Secondary.ResetUtc=now.AddDays(4);
                replay.Observe(mock,stamp);
            }
            Past(-80,98,83);
            Past(-12,75,73);
            Past(-9,54,71);
            Past(-6,53,70);
            Past(-3,97,68,300);
            Render();
            Check(page==View.ReplayPage && Visible("ReplayData") && Visible("PeakCard") &&
                P<TextBlock>("ReplayFirstLeft").Text=="97%" && P<TextBlock>("ReplaySecondLeft").Text=="68%",
                "replay shows both verified readings");
            Shape("replay curve");
            Click("JumpFirst");
            Check(peakLane==0 && replayPin==now.AddMinutes(-6) && P<TextBlock>("ReplayHint").Text.Contains("22 个百分点"),
                "replay jump highlights the actual 15-minute peak");
            Click("ReplayLive");
            P<RadioButton>("ReplayHour").IsChecked=true;
            Check(replayView.Frames.Length==4 && !replayPin.HasValue,"replay range changes clear fixed selection");
            SeekReplay(-60,true);
            Check(replayPin==now.AddMinutes(-12) && Visible("ReplayLive"),"replay pointer seeks first actual point");
            Check(panel.FindName("ReplayCompare") is Button && Visible("ReplayCompare"),"replay interval start is available after pinning");
            Click("ReplayCompare");
            ReplayKey(Key.Right);
            Check(P<TextBlock>("ReplayHint").Text.Contains("21") && P<TextBlock>("ReplayHint").Text.Contains("2"),
                "replay keyboard compares arbitrary interval");
            ReplayKey(Key.End);
            Check(P<TextBlock>("ReplayHint").Text.Contains("跨周期") && P<TextBlock>("ReplayHint").Text.Contains("5"),
                "replay interval rejects only the series with a reset");
            Past(-1,88,66,300); Render();
            Check(replayPin==now.AddMinutes(-3) && P<TextBlock>("ReplayHint").Text.Contains("跨周期"),
                "replay selection stays fixed while new readings arrive");
            Check(CancelReplaySelection() && P<TextBlock>("ReplayFirstLeft").Text=="88%" && !Visible("ReplayLive"),
                "replay escape returns to latest without closing");
            Click("ReplayClear");
            Check(Visible("EraseBar") && CancelReplaySelection() && replay.Count==6,"replay cancellation preserves history");
            Click("ReplayClear");
            Click("EraseNow");
            Check(replay.Count==0 && Visible("ReplayEmpty") && P<Canvas>("ReplayPlot").Children.Count==0 &&
                P<StackPanel>("ReplayEventsList").Children.Count==0,"replay clearing removes chart and change labels");
            var rapid=DateTime.UtcNow.AddMinutes(-1);
            rapid=rapid.AddTicks(-(rapid.Ticks%TimeSpan.TicksPerMinute));
            void Burst(int seconds)
            {
                var time=rapid.AddSeconds(seconds);
                data=new QuotaSnapshot { Scope="dummy",Plan="Plus",Source="Codex",UpdatedUtc=time,
                    Primary=new QuotaWindow { UsedPercent=seconds, Minutes=300, ResetUtc=now.AddHours(1) } };
                clock.Start();
                try { CheckAlerts(); }
                finally { clock.Stop(); }
                Render();
            }
            var savedSnapshot=data;
            Burst(1); Burst(2);
            ReplayKey(Key.End); Click("ReplayCompare");
            Burst(3); ReplayKey(Key.End); Burst(4);
            Check(P<TextBlock>("ReplayFirstLeft").Text=="98% → 97%","replay preserves both pinned endpoints during bursts");
            ClearReplay();
            ClearPlanner();
            data=savedSnapshot;
            Past(-1,null,65);
            Render();
            Check(!Visible("ReplayFirst") && Visible("ReplaySecond") && !Visible("PeakCard"),
                "replay weekly-only view has no estimated series");
            Click("ReplayBack");
            prefs.Hidden.Add("Replay");
            Render();
            Check(page==View.Details && !Visible("OpenReplay") && replay.Count==0,"replay disabled erases samples");
            prefs.Hidden.Remove("Replay");
            Render();
            Check(surface.ClickMode==ClickMode.Press && !surface.Focusable,"badge toggles on press without taking focus");
            badge.Height=12;
            Check(placement.BadgeHeight(72,1.5)==60,"restore full badge after a native resize to 18 physical pixels");
            foreach(var scale in new[]{1d,1.25,1.5,2d})
            {
                int thin=(int)Math.Round(32*scale);
                Check(placement.BadgeHeight(thin,scale)==thin-(int)Math.Round(2*scale) &&
                    placement.BadgeHeight((int)(48*scale),scale)==(int)(40*scale),"short taskbar recovers at DPI "+scale);
            }
            badge.Height=40;
            Check(panel.FindName("OpenPlanner") is Button && Visible("OpenPlanner"),"quota planner opens from the overview");
            Click("OpenPlanner");
            Check(page.ToString()=="PlannerPage" && Visible("PlannerPage"),"planner shows the time and reserve controls");
            Shape("quota planner");
            Check(panel.FindName("PlannerHelp") is Button,"guidance is accessible without pushing controls below the fold");
            Click("PlannerHelp");
            Shape("planner guide");
            Back();
            void ObserveAt(double minutes,double left,double weekLeft)
            {
                var at=now.AddMinutes(minutes);
                ObservePlanner(new QuotaSnapshot { Source="Codex", Scope="dummy", Plan="Plus", UpdatedUtc=at,
                    Primary=new QuotaWindow{ Minutes=300, UsedPercent=100-left, ResetUtc=now.AddMinutes(151) },
                    Secondary=new QuotaWindow{ Minutes=10080, UsedPercent=100-weekLeft, ResetUtc=now.AddDays(2) } },at);
            }
            ObserveAt(-20,92,45);
            Render();
            Check(Visible("NoLanes") && !Visible("SpeedOptions"),"no extrapolation on stale readings");
            ObserveAt(-19,91,44);
            planner.Clear();
            ObserveAt(0,76,41);
            Render();
            Check(Visible("PaceBudget") && !Visible("SpeedOptions") && P<TextBlock>("PaceAmounts").Text.Contains("13.2"),
                "immediate ten-minute allowance without a measured pace");
            planner.Clear();
            for(int i=-20;i<=0;i+=2) ObserveAt(i,76-i*.8,41-i*.2);
            Render();
            Check(Visible("SpeedOptions") && !Visible("PaceBudget") && P<TextBlock>("PlannerHeadline").Text.Contains("82"),
                "live pace replaces the initial allowance");
            P<RadioButton>("PlanSpeedHeavy").IsChecked=true;
            Check(Visible("PlannerSecondary") && P<Button>("PlannerSecondary").Content.ToString().Contains("25"),
                "heavy usage offers a shorter viable session");
            Click("PlannerSecondary");
            Check(P<RadioButton>("PlanTime25").IsChecked==true && !Visible("PlannerSecondary"),"apply the safer duration in one click");
            P<RadioButton>("PlanSpeedRecent").IsChecked=P<RadioButton>("PlanTime50").IsChecked=true;
            P<RadioButton>("PlanReserve20").IsChecked=true;
            double beforeWidth=badge.Width;
            Click("PlannerAction");
            Check(planner.Active?.Reserve==20 && planner.Active.Minutes==50 && Visible("RoundPanel") && !Visible("PlanOptions"),
                "starts the chosen focus plan");
            DrawTime(planner.Active,planner.Active.Began.AddMinutes(10));
            Check(P<TextBlock>("DialValue").Text=="20%" && P<TextBlock>("PlannerHeadline").Text=="40:00",
                "exact fifth of a session renders as 20 percent");
            TickPlanner(planner.Active.Began.AddMinutes(25));
            Check(badge.Width==beforeWidth && B<System.Windows.Shapes.Path>("FocusArc").Data!=null &&
                surface.ToolTip.ToString().Contains("专注至"),"taskbar center shows timer without resizing");
            Shape("timer");
            Back();
            Check(page==View.Details && P<TextBlock>("PlannerLabel").Text.Contains("专注"),"timer survives navigation");
            Click("OpenPlanner");
            Click("PlannerSecondary");
            Check(planner.Active==null && Visible("RecentPanel") && !Visible("PlanOptions") &&
                B<System.Windows.Shapes.Path>("FocusArc").Visibility==Visibility.Collapsed,"early completion opens recap and hides timer");
            Shape("recap");
            Click("PlannerSecondary");
            Check(Visible("PlannerHistory") && Visible("PlanOptions"),"reopen a saved recap after adjusting plan");
            Click("PlannerHistory");
            Click("ClearRounds");
            Check(planner.History.Count==0 && P<StackPanel>("RecentList").Tag==null && !Visible("PlannerHistory"),
                "clearing the history discards rendered references");
            planner.Clear();
            ObserveAt(0,8,24);
            Render();
            Click("WatchButton");
            Check(planner.Watching && planner.WatchReserve==20 && Visible("WatchPanel"),"book from the low quota state");
            P<RadioButton>("PlanReserve10").IsChecked=true;
            Check(planner.WatchReserve==20 && P<TextBlock>("WatchHint").Text.Contains("20%"),"booked reserve independent of edits");
            Click("WatchButton");
            Check(!planner.Watching,"cancel recovery in the planner");
            ClearPlanner();
            for(int i=-28;i<=-2;i+=2) ObserveAt(i,56-i,34-i*.25);
            planner.Begin(now.AddMinutes(-2),25,10);
            ObserveAt(0,56,34);
            Render();
            Check(panel.FindName("RoundOutlook") is TextBlock && Visible("RoundOutlook") &&
                P<TextBlock>("RoundOutlook").Text.Contains("预计"),"live end estimate uses actual pace while timing");
            ClearPlanner();
            ObserveAt(-25,70,50);
            planner.Begin(now.AddMinutes(-25),25,10);
            ObserveAt(-0.1,48,44);
            planner.Advance(now);
            recap=true;
            Render();
            Check(Visible("RoundOutlook") && P<TextBlock>("RoundOutlook").Text.Contains("26%") &&
                P<TextBlock>("RoundOutlook").Text.Contains("38%"),"repeat scenario in the completed recap");
            Click("PlannerAction");
            Check(planner.Active?.Minutes==25 && duration==25,"one click repeats the original duration, independent of later edits");
            ClearPlanner();
            P<RadioButton>("PlanTime50").IsChecked=true;
            Back();
            prefs.Hidden.Add("Planner");
            Render();
            Check(!Visible("OpenPlanner") && Visible("ShowCards") && Visible("CardCount"),"full reset card detail when planner is hidden");
            prefs.Hidden.Remove("Planner");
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
            var weekBar=((StackPanel)P<ContentControl>("Second").Content).Find<Border>("Fill");
            Check(weekBar.Background==Visuals.Brush("Short") && P<Border>("MonthFill").Background!=weekBar.Background,
                "monthly estimates keep the single weekly period in the outer color");
            double initial=secondary.UsedPercent;
            secondary.UsedPercent=95;
            Render();
            Check(weekBar.Background==Visuals.Brush("ShortLow") && B<TextBlock>("Value1").Foreground==Visuals.Brush("BarAlert"),
                "weekly-only low reading matches its outer ring");
            secondary.UsedPercent=initial;
            Render();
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
                rail.Stroke==Visuals.Brush("InnerLow") && Visible("MonthLowTag") && P<TextBlock>("MonthLowLabel").Text=="已用尽",
                "exhaustion shows low-color track, clear label and a real zero");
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
            var selectedChart=plot.Tag;
            var firstChild=plot.Children[0];
            TokenChart.Draw(panel,(long?[])daily.Clone(),today,false,false);
            Check(plot.Tag==selectedChart && plot.Children[0]==firstChild && hint.Text.Contains("121"),
                "an identical poll keeps the chart and selected day");
            daily[1]=987;
            TokenChart.Draw(panel,daily,today,false,false);
            Check(plot.Tag!=selectedChart && hint.Text.Contains("987") && AutomationProperties.GetName(plot).Contains("987"),
                "pinned date follows in-place updates to daily totals");
            TokenChart.Select(plot,Key.Right);
            TokenChart.Select(plot,Key.Right);
            Check(hint.Text.Contains("暂无记录") && plot.Children.OfType<System.Windows.Shapes.Path>().All(
                curve=>((PathGeometry)curve.Data).Figures.Count==2),"missing day breaks both fill and stroke");
            var dayTag=plot.Children.OfType<Border>().Single();
            Check(dayTag.Visibility==Visibility.Visible && ((TextBlock)dayTag.Child).Text==today.AddDays(-3).ToString("M'/'d") &&
                Canvas.GetLeft(dayTag)>=0,"missing date still has a visible axis marker");
            Check(TokenChart.Select(plot,Key.Escape) && dayTag.Visibility==Visibility.Collapsed &&
                hint.Text.Contains("567") && !TokenChart.Select(plot,Key.Escape),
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
            planner.Begin(DateTime.UtcNow.AddMinutes(-26),25,10);
            TickPlanner(DateTime.UtcNow);
            TickPlanner(DateTime.UtcNow.AddSeconds(1));
            Check(inbox.Items.Count==1 && inbox.Items[0].Silent && !popup.IsVisible && planner.History.Count==1 && recap,
                "background completion while paused records exactly one quiet recap");
            ClearPlanner();
            inbox.Clear();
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
            var coffeeImage=P<Image>("CoffeeImage");
            Check(Visible("Coffee") && coffeeImage.Source==null,"Coffee is available before any image is decoded");
            Click("Coffee");
            Shape("WeChat support page");
            Check(page==View.CoffeePage && coffeeImage.Source is System.Windows.Media.Imaging.BitmapSource qr &&
                qr.IsFrozen && qr.PixelWidth==828 && qr.PixelHeight==1124 && P<TextBlock>("CoffeePageTitle").Text=="请我喝杯咖啡",
                "Coffee opens the full embedded WeChat image");
            Click("CoffeeBack");
            Check(page==View.Preferences && coffeeImage.Source==null,"back releases the payment image and returns to settings");
            P<RadioButton>("TabGeneral").IsChecked=true;
            Shape("general settings");
            Click("Coffee");
            var source=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(panel).Handle);
            var esc=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Escape) { RoutedEvent=Keyboard.PreviewKeyDownEvent };
            panel.RaiseEvent(esc);
            Check(esc.Handled && page==View.Preferences && P<RadioButton>("TabGeneral").IsChecked==true &&
                coffeeImage.Source==null,"Escape returns from Coffee to the selected settings tab");
            Check(Visible("Uninstall") && Visible("Exit"),"uninstall and quit are separate in general settings");
            string appPath=Path.Combine(directory,"TOKENER.exe");
            string remover=Path.Combine(directory,"Uninstall.exe");
            string cmd="\""+remover+"\" /uninstall";
            Check(Preferences.ResolveRemoval(appPath,null,null,null)==null &&
                Preferences.ResolveRemoval(appPath,directory+"-other","TOKENER",cmd)==null,
                "portable app never launches another installation's remover");
            bool Blocked(string input)
            {
                try { Preferences.ResolveRemoval(appPath,directory,"TOKENER",input); return false; }
                catch (IOException) { return true; }
            }
            Check(Blocked(cmd),"missing remover blocked");
            File.WriteAllText(remover,"test fixture only");
            Check(Blocked(cmd+" /silent"),"silent uninstall cannot be injected");
            var removal=Preferences.ResolveRemoval(appPath,directory,"TOKENER",cmd);
            Check(removal.FileName==remover && removal.Arguments=="/uninstall" && !removal.UseShellExecute &&
                removal.WorkingDirectory==directory,"interactive removal uses the verified install folder");
            File.Delete(remover);
            SwitchSection(1);
            Check(P<RadioButton>("TabBar").IsChecked==true && Visible("BarOptions"),"forward tab wraps to taskbar");
            SwitchSection(-1);
            Check(P<RadioButton>("TabGeneral").IsChecked==true && Visible("GeneralOptions"),"reverse tab wraps to general");
            SwitchSection(-1);
            Check(P<RadioButton>("TabPet").IsChecked==true && Visible("PetOptions"),"switching tabs selects pet settings");
            Shape("desktop pet settings");
            Check(!Visible("Uninstall"),"uninstall hidden outside general settings");
            Check(Visible("PetControls") && P<CheckBox>("PetOuter").IsChecked==true &&
                P<CheckBox>("PetInner").IsChecked==true,"pet settings independent ring defaults");
            var demoLabels=new HashSet<string>();
            Click("PreviousPet");
            Check(P<TextBlock>("PetCaption").Text=="打哈欠  ·  35 / 35" && !P<Button>("PlayPet").IsEnabled,
                "previous wraps to last and a missing actor cannot play");
            for(int i=0;i<PetMoves.Actions.Length;i++)
            {
                Click("CyclePet");
                var caption=P<TextBlock>("PetCaption").Text;
                Check(caption==PetMoves.Names[i]+"  ·  "+(i+1)+" / 35" &&
                    AutomationProperties.GetName(P<Button>("PlayPet")).Contains(PetMoves.Names[i]),
                    "action and accessible performance label "+i);
                demoLabels.Add(caption);
            }
            Check(demoLabels.Count==35,"all pet actions discoverable");
            P<RadioButton>("TabGeneral").IsChecked=true;
            planner.Begin(DateTime.UtcNow.AddMinutes(-12),25,10);
            Render();
            Click("Present");
            Shape("presentation shield");
            Notify(new List<string>{"hidden"});
            Check(surface.ToolTip==null && !placement.ShowBadge && !popup.IsVisible && !Visible("Details") &&
                !AutomationProperties.GetName(surface).Contains(data.Credits),"presentation hides all active surfaces");
            ChangePage(true);
            Check(Visible("ShieldPage") && !Visible("Preferences"),"opening settings cannot bypass presentation");
            Click("Reveal");
            Check(Visible("Details") && Visible("UsageCard") && !placement.ShowBadge && inbox.Unread==1,"leaving presentation restores tray-only preference");
            Check(planner.Active!=null && surface.ToolTip.ToString().Contains("专注至"),"hidden timer is restored only on leaving presentation");
            planner.Finish(DateTime.UtcNow);
            recap=true;
            Click("OpenPlanner");
            Check(P<StackPanel>("RecentList").Children.Count==1,"recap exists before account change");
            Back();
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
            Past(-1,38,43);
            int revision=accountRevision;
            string stale=Path.Combine(directory,"stale.csv");
            ExportTo(name=>{ ForgetAccount(); return stale; });
            Check(!File.Exists(stale) && !dialogOpen,"no export when owner changes while picker open");
            Check(replay.Count==0 && replayView==null && !replayPin.HasValue,"replay history erased on account change");
            Check(planner.History.Count==0 && planner.Active==null && !planner.Watching && P<StackPanel>("RecentList").Tag==null &&
                P<StackPanel>("RecentList").Children.Count==0 && P<TextBlock>("RoundNote").Text=="" &&
                P<TextBlock>("PlannerHeadline").Text=="" && P<TextBlock>("RoundOutlook").Text=="",
                "account switch also removes rendered focus details");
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
            CheckSessionChanges();
        }
    }
}
