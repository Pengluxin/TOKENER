using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;

[assembly: AssemblyTitle("TOKENER")]
[assembly: AssemblyProduct("TOKENER")]
[assembly: AssemblyDescription("TOKENER 任务栏用量工具")]
[assembly: AssemblyVersion("3.5.6.0")]
[assembly: AssemblyFileVersion("3.5.6.0")]

namespace TOKENER
{
    internal sealed class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            const string exit = @"Local\TOKENER.Exit.v1", show = @"Local\TOKENER.Show.v1";
            bool quit = args.Any(x => x.Equals("/exit", StringComparison.OrdinalIgnoreCase));
            bool open = args.Any(x => x.Equals("/open", StringComparison.OrdinalIgnoreCase));
            using (var mutex = new Mutex(true, @"Local\TOKENER.Instance.v1", out bool first))
            {
                if (!first || quit)
                {
                    if (EventWaitHandle.TryOpenExisting(quit ? exit : show, out EventWaitHandle ev))
                        using (ev) ev.Set();
                    return 0;
                }
                using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, exit))
                using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, show))
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    Meter meter = null;
                    app.Startup += (s,e) => {
                        Visuals.Initialize();
                        var options=Preferences.Read();
                        if (options.Consent!=Privacy.Revision &&
                            args.Any(x=>x.Equals("/english",StringComparison.OrdinalIgnoreCase))) options.English=true;
                        Ui.En=options.English;
                        Motion.Enabled=options.Animations;
                        Visuals.ApplyAppearance(options);
                        bool onboarding=options.Consent!=Privacy.Revision;
                        if (onboarding && Privacy.Create(options).ShowDialog()!=true)
                        {
                            app.Shutdown();
                            return;
                        }
                        meter = new Meter(options);
                        meter.Start(open || onboarding);
                    };
                    var a = ThreadPool.RegisterWaitForSingleObject(stop, (s,t) => app.Dispatcher.BeginInvoke(new Action(app.Shutdown)), null, -1, true);
                    var b = ThreadPool.RegisterWaitForSingleObject(activate, (s,t) => app.Dispatcher.BeginInvoke(new Action(() => meter?.Open(false))), null, -1, false);
                    try { return app.Run(); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(Ui.T("无法打开 TOKENER。\n","Unable to open TOKENER.\n") + ex.GetBaseException().Message, "TOKENER", MessageBoxButton.OK, MessageBoxImage.Error);
                        return 1;
                    }
                    finally { a.Unregister(null); b.Unregister(null); }
                }
            }
        }
    }

    internal sealed partial class Meter
    {
        readonly Motion.Flyout panelMotion = new Motion.Flyout(), alertMotion = new Motion.Flyout();
        internal static double ContentWidth => Ui.En ? 404 : 372; // Exclude shadow, border and padding.
        bool ShowGoalStrip => AnyGoal && prefs.Shows("Goals") && CanShowStats;
        bool CompactOverview => ShowGoalStrip || (!Ui.En &&
            (panel.MaxHeight<584 || (prefs.Shows("Credits") && !string.IsNullOrEmpty(data?.Credits))));
        readonly Preferences prefs;
        readonly Window badge = Visuals.Load<Window>("Badge.xaml");
        readonly ReadingTip readingTip = new ReadingTip();
        readonly Window panel = Visuals.Load<Window>("Panel.xaml");
        readonly QuotaRow first, second;
        readonly Taskbar placement;
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly Button surface;
        readonly VisualBrush badgePreview, ringsPreview;
        DateTime lastPoll = DateTime.MinValue, nextUi, nextTheme, retryAt;
        int failures;
        bool resetSeen, verifyAccount;
        int Interval => Preferences.Seconds[prefs.SyncRate];
        QuotaSnapshot data;
        long?[] week;
        DateTime weekEnd, weekChecked;
        bool loadingWeek, weekError;
        int weekGeneration;
        bool busy;
        bool signingIn;
        bool readingEvents, retryEvent;
        int recordsChanged, watcherFailed;
        DateTime retryWatcher;
        DateTime nextRead;
        System.IO.FileSystemWatcher watcher;
        T P<T>(string name) where T : class => panel.Find<T>(name);
        T B<T>(string name) where T : class => badge.Find<T>(name);

        public Meter(Preferences options = null)
        {
            prefs = options ?? Preferences.Read();
            Ui.En=prefs.English;
            ApplyLanguageLayout();
            first = new QuotaRow(P<ContentControl>("First"), 1);
            second = new QuotaRow(P<ContentControl>("Second"), 2);
            surface = B<Button>("Surface");
            badgePreview=new VisualBrush(surface) {
                Stretch=Stretch.None, ViewboxUnits=BrushMappingMode.Absolute, Viewbox=new Rect(surface.RenderSize)
            };
            surface.SizeChanged+=(s,e)=>badgePreview.Viewbox=new Rect(e.NewSize);
            var rings=B<Canvas>("Rings");
            ringsPreview=new VisualBrush(rings) {
                ViewboxUnits=BrushMappingMode.Absolute, Viewbox=new Rect(0,0,rings.Width,rings.Height),
                ViewportUnits=BrushMappingMode.Absolute, Stretch=Stretch.Uniform
            };
            placement = new Taskbar(badge);
            Taskbar.Prepare(panel, false);
            badge.MouseEnter += (s,e) => Highlight();
            badge.MouseLeave += (s,e) => Highlight();
            badge.IsVisibleChanged += (s,e) => { if (!badge.IsVisible) readingTip.Popup.IsOpen=false; };
            surface.ToolTipOpening += (s,e) => {
                if (panel.IsVisible || prefs.Presenting || !prefs.Shows("Badge")) e.Handled=true;
            };
            surface.Click += (s,e) => Toggle(false);
            badge.MouseRightButtonUp += (s,e) => Toggle(true);
            panel.Deactivated += (s,e) => { if (!dialogOpen) ClosePanel(); };
            panel.SizeChanged += (s,e) => {
                if (!panel.IsVisible) return;
                placement.PlacePanel(panel);
                pet?.AvoidWindows(panel,popup);
            };
            panel.IsVisibleChanged += (s,e) => {
                if (panel.IsVisible) return;
                if (page==View.CoffeePage) P<Image>("CoffeeImage").Source=null;
                pet?.AvoidWindows(panel,popup);
            };
            popup.IsVisibleChanged += (s,e) => { if (!popup.IsVisible) pet?.AvoidWindows(panel,popup); };
            SetupConfirmation();
            panel.PreviewKeyDown += PanelKey;
            P<Button>("Refresh").Click += (s,e) => Refresh();
            P<Button>("Login").Click += (s,e) => SignIn();
            P<Button>("WelcomeSettings").Click += (s,e) => {
                P<RadioButton>("TabGeneral").IsChecked=true;
                EnterPage(View.Preferences);
            };
            P<Button>("Settings").Click += (s,e) => EnterPage(View.Preferences);
            P<Button>("Coffee").Click += (s,e) => EnterPage(View.CoffeePage);
            P<Button>("CoffeeBack").Click += (s,e) => Back();
            P<Button>("CoffeeClose").Click += (s,e) => ClosePanel();
            P<Button>("ShowCards").Click += (s,e) => {
                EnterPage(View.CardsPage);
                if ((DateTime.UtcNow - lastPoll).TotalSeconds >= 5) Refresh();
            };
            P<Button>("CardsBack").Click += (s,e) => Back();
            P<Button>("CardsRefresh").Click += (s,e) => Refresh();
            P<Button>("Back").Click += (s,e) => Back();
            P<Button>("Exit").Click += (s,e) => Application.Current.Shutdown();
            P<Button>("Uninstall").Click += (s,e) => RequestRemoval();
            P<Button>("Dismiss").Click += (s,e) => ClosePanel();
            P<Button>("Usage").Click += (s,e) => {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://chatgpt.com/codex/settings/usage") { UseShellExecute = true }); }
                catch (Exception) { MessageBox.Show(Ui.T("无法打开浏览器，请检查默认浏览器设置。","Unable to open your browser. Check the default browser in Windows settings."), "TOKENER"); }
            };
            var tabs = P<UniformGrid>("Sections");
            int section=0;
            foreach (RadioButton tab in tabs.Children)
                tab.Checked += (s,e) => {
                    Motion.Top(P<ScrollViewer>("SettingsScroll"));
                    P<StackPanel>("BarOptions").ShowPart(tab.Name == "TabBar");
                    P<StackPanel>("DetailOptions").ShowPart(tab.Name == "TabDetail");
                    P<StackPanel>("AlertOptions").ShowPart(tab.Name == "TabAlerts");
                    P<StackPanel>("PetOptions").ShowPart(tab.Name=="TabPet");
                    bool look = tab.Name == "TabLook";
                    P<StackPanel>("LookOptions").ShowPart(look);
                    P<Button>("Defaults").ShowPart(look || tab.Name=="TabBar" || tab.Name=="TabDetail");
                    P<TextBlock>("Version").ShowPart(tab.Name=="TabGeneral");
                    P<Button>("Uninstall").ShowPart(tab.Name=="TabGeneral");
                    P<Button>("Defaults").Content = look ? Ui.T("恢复默认外观","Reset style") : Ui.T("恢复默认显示","Reset display");
                    P<StackPanel>("GeneralOptions").ShowPart(tab.Name == "TabGeneral");
                    int next=tabs.Children.IndexOf(tab);
                    Motion.Enter(P<ScrollViewer>("SettingsScroll"),Math.Sign(next-section)*9,0,150);
                    section=next;
                };
            var switches = P<StackPanel>("BarOptions").Children.OfType<CheckBox>()
                .Concat(P<StackPanel>("DetailOptions").Children.OfType<CheckBox>()).ToList();
            foreach (var toggle in switches)
            {
                var key = toggle.Name.Substring(3);
                toggle.IsChecked = prefs.Shows(key);
                toggle.Click += (s,e) => {
                    if (toggle.IsChecked == true) prefs.Hidden.Remove(key);
                    else if (prefs.Shows(key)) prefs.Hidden.Add(key);
                    SaveOptions();
                };
            }
            P<Button>("Defaults").Click += (s,e) => {
                if (P<RadioButton>("TabLook").IsChecked == true)
                {
                    void Select(string group,int index) => ((RadioButton)P<UniformGrid>(group).Children[index]).IsChecked=true;
                    Select("Theme",0);
                    Select("Palette",0);
                    Select("BadgeSize",1);
                    Select("Weight",1);
                    Select("Direction",0);
                    Confirm(Ui.T("已恢复默认外观","Style reset"));
                    return;
                }
                prefs.Hidden.Clear();
                foreach (var toggle in switches) toggle.IsChecked = true;
                ((RadioButton)P<UniformGrid>("Format").Children[0]).IsChecked = true;
                ((RadioButton)P<UniformGrid>("Mode").Children[0]).IsChecked = true;
                SaveOptions();
                Confirm(Ui.T("已恢复默认显示","Display reset"));
            };
            P<Button>("PrivacyButton").Click += (s,e) => {
                ClosePanel();
                bool? result;
                dialogOpen=true;
                try { result=Privacy.Create(prefs).ShowDialog(); }
                finally { dialogOpen=false; }
                if (prefs.Consent != Privacy.Revision) { Application.Current.Shutdown(); return; }
                if (result==true) ConfigureSessions();
                Open(true);
            };
            SetupAppearance();
            SetupAnalysis();
            SetupAlerts();
            SetupGoals();
            SetupInbox();
            SetupSync();
            SetupPlanner();
            SetupReplay();
            SetupShortcuts();
            SetupPet();
            SetupOptions("Format", prefs.Format, i => prefs.Format = i);
            SetupOptions("Mode", prefs.Mode, i => prefs.Mode = i);
            SetupOptions("Delay", prefs.SyncRate, i => prefs.SyncRate = i);
            SetupOptions("Languages",prefs.English ? 1 : 0,i=>SwitchLanguage(i==1));
            var animations=P<CheckBox>("AnimateUI");
            animations.IsChecked=prefs.Animations;
            animations.Click+=(s,e)=>{
                Motion.Enabled=prefs.Animations=animations.IsChecked==true;
                SaveOptions();
                if (Motion.Active) Motion.Enter(P<StackPanel>("GeneralOptions"));
            };
            var start = P<CheckBox>("AutoStart");
            start.Click += (s,e) => {
                try { Preferences.StartOnLogin = start.IsChecked == true; }
                catch (Exception)
                {
                    start.IsChecked = start.IsChecked != true;
                    MessageBox.Show(Ui.T("无法更改登录启动选项，请检查 Windows 启动应用设置。","Couldn’t change launch at sign-in. Check Startup Apps in Windows settings."), "TOKENER");
                }
            };
            Motion.Wire(panel);
            Motion.Wire(popup);
            Motion.Wire(badge);
            clock.Tick += (s,e) => Tick();
        }

        void SizePanel(double workHeight)
        {
            // WPF can retain a native resize after a short display constrains the
            // window. Restore the preferred frame on open, independent of the data.
            panel.MaxHeight=workHeight;
            panel.Width=ContentWidth+92;
            panel.Height=Math.Min(workHeight,Ui.En ? 564 : 596);
            P<Canvas>("Plot").Height=Ui.En ? 107 : workHeight<540 ? 100 : 116;
        }

        void ApplyLanguageLayout()
        {
            SizePanel(SystemParameters.WorkArea.Height);
            popup.Width=Ui.En ? 396 : 348;
            var language=System.Windows.Markup.XmlLanguage.GetLanguage(Ui.Culture.Name);
            panel.Language=badge.Language=popup.Language=readingTip.Popup.Language=language;
            P<TextBlock>("Version").Text=Ui.T("版本 ","v")+Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            P<Button>("PlannerSecondary").Width=Ui.En ? 136 : 112;
            B<TextBlock>("Balance").MaxWidth=Ui.En ? 132 : 100;
        }

        Action validateAlerts;
        void SwitchLanguage(bool english)
        {
            if (prefs.English==english) return;
            DismissConfirmation();
            readingTip.Clear();
            if (popup.IsVisible) alertMotion.Hide(popup);
            Ui.En=prefs.English=english;
            ApplyLanguageLayout();
            var choices=P<UniformGrid>("Palette").Children;
            for(int i=0;i<choices.Count;i++)
            {
                var swatch=(RadioButton)choices[i];
                swatch.ToolTip=Visuals.PaletteName(i);
                AutomationProperties.SetName(swatch,Visuals.PaletteName(i));
            }
            validateAlerts?.Invoke();
            ResetPetReading();
            pet?.ChangeLanguage();
            ShowPetPreview();
            DrawWeek();
            if (panel.IsVisible)
            {
                panel.UpdateLayout();
                placement.PlacePanel(panel);
            }
            // SetupOptions saves once and re-renders all live readings.
        }

        void SetupAppearance()
        {
            Visuals.ApplyAppearance(prefs);
            var group = P<UniformGrid>("Palette");
            for(int i=0;i<Visuals.Palettes.Length;i++)
            {
                var pair = new StackPanel { Orientation=Orientation.Horizontal };
                foreach (string key in new[]{"SwatchA","SwatchB"})
                {
                    var dot=new System.Windows.Shapes.Ellipse { Width=14, Height=14, Margin=new Thickness(1,0,1,0) };
                    dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,key+i);
                    pair.Children.Add(dot);
                }
                var swatch = new RadioButton { GroupName="Palette", Content=pair, ToolTip=Visuals.PaletteName(i) };
                AutomationProperties.SetName(swatch,Visuals.PaletteName(i));
                group.Children.Add(swatch);
            }
            var quick=P<UniformGrid>("QuickView");
            foreach (RadioButton choice in quick.Children)
                choice.Click+=(s,e)=>{
                    var target=P<UniformGrid>(quick.Tag as string ?? "Format");
                    ((RadioButton)target.Children[quick.Children.IndexOf(choice)]).IsChecked=true;
                };
            void Link(string alias,string original)
            {
                var toggle=P<CheckBox>(alias);
                toggle.Click+=(s,e)=>{
                    var option=P<CheckBox>(original);
                    option.IsChecked=toggle.IsChecked;
                    option.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                };
            }
            Link("QuickMonth","OptMonth");
            Link("QuickPlan","OptPlan");
            P<CheckBox>("QuickCredits").Click+=(s,e)=>{
                prefs.MaskBalance=P<CheckBox>("QuickCredits").IsChecked!=true;
                SaveOptions();
            };
            SetupOptions("Theme",prefs.Theme,i=>prefs.Theme=i);
            SetupOptions("Palette",prefs.Palette,i=>prefs.Palette=i);
            SetupOptions("BadgeSize",prefs.BadgeSize,i=>prefs.BadgeSize=i);
            SetupOptions("Weight",prefs.Weight,i=>prefs.Weight=i);
            SetupOptions("Direction",prefs.Counterclockwise ? 1 : 0,i=>prefs.Counterclockwise=i==1);
        }

        void UpdateBadgePreviews(bool ringsOnly)
        {
            var bar=P<System.Windows.Shapes.Rectangle>("BarPreview");
            var appearance=P<System.Windows.Shapes.Rectangle>("BadgePreview");
            bar.Width=appearance.Width=badge.Width;
            if (ringsOnly)
            {
                // The native badge may still have its wider layout or be hidden. Sample only
                // the live ring canvas, centered in the preview independently of that window.
                double side=ringsPreview.Viewbox.Width*Zoom;
                ringsPreview.Viewport=new Rect((bar.Width-side)/2,(bar.Height-side)/2,side,side);
            }
            bar.Fill=appearance.Fill=ringsOnly ? ringsPreview : badgePreview;
        }

        void RenderMembership(QuotaWindow p,QuotaWindow s,bool credits,bool estimated)
        {
            var single=p ?? s;
            bool has=single!=null, dual=p!=null && s!=null;
            bool canEstimate=has && !dual && single.Minutes<28*1440;
            string plan=Ui.Display(data?.Plan) ?? "";
            string key=plan.ToLowerInvariant();
            bool workspace=key.Contains("business") || key.Contains("enterprise") || key=="team" || key.StartsWith("edu") || key=="ent26";
            bool basic=key=="free" || key=="go";
            bool showMode=dual && !basic && !key.StartsWith("pro");
            bool amount=credits && data.Credits!="不限" && data.Credits!="可用";
            var title=P<TextBlock>("LookPlan");
            title.Text=plan.Length>0 ? plan : data?.NeedsLogin==true ? Ui.T("尚未登录","Signed out") : data==null ? Ui.T("正在同步","Syncing") : Ui.T("当前账户","Current account");
            title.ToolTip=title.Text;
            string a=QuotaRow.Duration(single,p!=null ? 1 : 2,false);
            string b=QuotaRow.Duration(s,2,false);
            P<TextBlock>("LookKind").Text=dual ? a+" · "+b :
                has ? a+(estimated ? (prefs.MonthlyGoal>0 ? Ui.T(" · 月预算"," · Budget") : Ui.T(" · 月估"," · Estimate")) : Ui.T(" · 单周期"," · Single limit")) :
                credits ? (amount ? Ui.T("点数余额","Credit balance") : Ui.En ? Ui.Display(data.Credits)+" credits" : "点数"+data.Credits) :
                data?.NeedsLogin==true ? Ui.T("登录后自动匹配","Sign in to detect your plan") : Ui.T("暂无额度数据","Quota unavailable");
            var quick=P<UniformGrid>("QuickView");
            quick.Tag=showMode ? "Mode" : "Format";
            P<RadioButton>("QuickAll").Content=showMode ? Ui.T("双周期","Both") : Ui.T("圆环和数字","Rings & numbers");
            P<RadioButton>("QuickFirst").Content=showMode ? a : Ui.T("仅圆环","Rings only");
            P<RadioButton>("QuickSecond").Content=showMode ? b : Ui.T("仅数字","Numbers only");
            ((RadioButton)quick.Children[showMode ? prefs.Mode : prefs.Format]).IsChecked=true;
            P<Border>("QuickGroup").ShowPart(has && (!canEstimate || basic || workspace));
            var month=P<CheckBox>("QuickMonth");
            month.ShowPart(canEstimate);
            month.IsChecked=prefs.Shows("Month") && prefs.Shows("Tokens");
            month.IsEnabled=prefs.Shows("Tokens");
            month.Content=Ui.En ? (prefs.MonthlyGoal>0 ? "Monthly budget" : "Monthly estimate")+
                (prefs.Format==2 ? " in readings" : " on inner ring") :
                (prefs.Format==2 ? "显示" : "内环显示")+(prefs.MonthlyGoal>0 ? "每月个人预算" : "本月估算");
            P<CheckBox>("QuickCredits").ShowPart(amount);
            P<CheckBox>("QuickCredits").Content=has ? Ui.T("悬停提示显示具体余额","Credit balance on hover") : Ui.T("任务栏显示具体余额","Credit balance on taskbar");
            P<CheckBox>("QuickCredits").IsChecked=!prefs.MaskBalance;
            P<CheckBox>("QuickPlan").ShowPart(workspace);
            P<CheckBox>("QuickPlan").IsChecked=prefs.Shows("Plan");
            var note=P<TextBlock>("LookNote");
            note.Text=canEstimate && !prefs.Shows("Tokens") ? Ui.T("在详情页开启 Token 曲线后可使用月度读数。","Enable token usage in Details to see monthly readings.") :
                canEstimate && prefs.Shows("Month") && !estimated ? Ui.T("每日数据充足后会显示月度读数。","Monthly readings appear once enough daily data is available.") :
                !has && credits ? Ui.T("点数账户使用文字读数，配色应用于 Token 图表。","Credits appear as text. Your color choice applies to usage charts.") :
                !has && data!=null && !data.NeedsLogin ? Ui.T("获取到周期或点数后会显示对应选项。","More options appear when a quota or credit balance is available.") : "";
            note.ShowPart(note.Text.Length>0);
            P<TextBlock>("PaletteTitle").Text=has ? (prefs.Format==2 ? Ui.T("进度条与图表配色","Bar and chart colors") : Ui.T("圆环与图表配色","Ring and chart colors")) : Ui.T("图表配色","Chart colors");
            for (int i=1;i<=2;i++)
            {
                P<TextBlock>("RingLabel"+i).ShowPart(has && prefs.Format!=2);
                P<Border>("RingControl"+i).ShowPart(has && prefs.Format!=2);
            }
            P<TextBlock>("FormatTitle").ShowPart(has);
            ((Border)P<UniformGrid>("Format").Parent).ShowPart(has);
            P<CheckBox>("OptLabels").ShowPart(has);
            P<CheckBox>("OptMonth").ShowPart(canEstimate);
        }

        double Zoom => prefs.BadgeSize==0 ? .875 : prefs.BadgeSize==2 ? 1.125 : 1;
        double RingStroke => prefs.Weight==0 ? 2.5 : prefs.Weight==2 ? 4.6 : 4;

        Alerts alerts = new Alerts();
        readonly Window popup = Visuals.Load<Window>("Alert.xaml");
        DateTime hideAt;
        bool preview;

        void SetupAlerts()
        {
            var a = prefs.Alerts;
            QuotaWindow.WarningPercent = a.Red;
            Taskbar.Prepare(popup,true);
            popup.Find<Button>("DismissAlert").Click += (s,e) => alertMotion.Hide(popup);
            popup.MouseLeftButtonUp += (s,e) => { alertMotion.Hide(popup); Open(false); };
            P<Button>("TryAlert").Click += (s,e) => ShowAlert(Ui.En ? "5-hour quota · "+a.Levels[1]+"% left. Resets at "+DateTime.Now.AddMinutes(50).ToString("HH:mm") :
                "5 小时额度剩余 " + a.Levels[1] +
                "%，" + DateTime.Now.AddMinutes(50).ToString("HH:mm") + " 重置",true);
            void ToggleAlert(string name, bool value, Action<bool> setter)
            {
                var box = P<CheckBox>(name);
                box.IsChecked = value;
                box.Click += (s,e) => {
                    setter(box.IsChecked == true);
                    SaveOptions();
                };
            }
            ToggleAlert("AlertLow",a.Low,x => a.Low=x);
            ToggleAlert("AlertRecovery",a.Recovery,x => a.Recovery=x);
            ToggleAlert("AlertNew",a.NewCards,x => a.NewCards=x);
            ToggleAlert("AlertExpiry",a.Expiry,x => a.Expiry=x);
            ToggleAlert("AlertFullscreen",a.Fullscreen,x => a.Fullscreen=x);
            ToggleAlert("AlertQuiet",a.Quiet,x => a.Quiet=x);
            var boxes = new[]{"Level1","Level2","Level3","WarnRed","QuietStart","QuietEnd"}.Select(P<TextBox>).ToArray();
            var error=P<TextBlock>("AlertError");
            var hoursError=P<TextBlock>("QuietError");
            bool filling=false;
            void Populate()
            {
                filling=true;
                for (int i=0;i<3;i++) boxes[i].Text=a.Levels[i].ToString();
                boxes[3].Text=a.Red.ToString();
                boxes[4].Text=a.Start;
                boxes[5].Text=a.End;
                foreach (var box in boxes) Visuals.FieldError(box,null);
                error.ShowPart(false);
                hoursError.ShowPart(false);
                filling=false;
            }
            Populate();
            void Commit(bool save=true)
            {
                int[] numbers=boxes.Take(4).Select(b=>int.TryParse(b.Text,out int n) ? n : 0).ToArray();
                bool Valid(int i)=>numbers[i]>0 && numbers[i]<100;
                string range=Ui.T("百分比应为 1 至 99 之间的整数。","Enter a whole number from 1 to 99.");
                string order=Ui.T("三个提醒阈值应从大到小排列，例如 20、10、5。","Use descending thresholds, such as 20, 10 and 5.");
                bool levelsValid=Valid(0) && Valid(1) && Valid(2);
                bool left=levelsValid && numbers[0]<=numbers[1];
                bool right=levelsValid && numbers[1]<=numbers[2];
                for (int i=0;i<4;i++)
                {
                    bool conflict=(i<=1 && left) || ((i==1 || i==2) && right);
                    Visuals.FieldError(boxes[i],!Valid(i) ? range : conflict ? order : null);
                }
                error.Text=!levelsValid || !Valid(3) ? range : left || right ? order : "";
                error.ShowPart(error.Text.Length>0);

                string start=boxes[4].Text, end=boxes[5].Text;
                bool from=AlertOptions.Time(start,out _),to=AlertOptions.Time(end,out _);
                string time=Ui.T("请使用 24 小时制，例如 22:00。","Use 24-hour time, such as 22:00.");
                string equal=Ui.T("勿扰的开始和结束时间不能相同。","Start and end times must be different.");
                string same=from && to && start==end ? equal : null;
                Visuals.FieldError(boxes[4],from ? same : time);
                Visuals.FieldError(boxes[5],to ? same : time);
                hoursError.Text=from && to ? same ?? "" : time;
                hoursError.ShowPart(hoursError.Text.Length>0);
                if (!save) return;

                // A partially edited time must not discard a valid threshold (or vice versa).
                bool changed=false;
                if (levelsValid && !left && !right && !a.Levels.SequenceEqual(numbers.Take(3)))
                {
                    a.Levels=numbers.Take(3).ToArray();
                    changed=true;
                }
                if (Valid(3) && numbers[3]!=a.Red)
                {
                    QuotaWindow.WarningPercent=a.Red=numbers[3];
                    changed=true;
                }
                if (hoursError.Text.Length==0 && (a.Start!=start || a.End!=end))
                {
                    a.Start=start;
                    a.End=end;
                    changed=true;
                }
                if (changed) SaveOptions();
            }
            foreach (var box in boxes)
            {
                box.LostKeyboardFocus+=(s,e)=>Commit();
                box.KeyDown+=(s,e)=>{ if (e.Key==Key.Enter) { Commit(); e.Handled=true; } };
                box.TextChanged+=(s,e)=>{
                    if (!filling && (error.Visibility==Visibility.Visible || hoursError.Visibility==Visibility.Visible))
                        Commit(false);
                };
            }
            validateAlerts=()=>Commit(false);
            panel.IsVisibleChanged += (s,e) => { if (!panel.IsVisible) { Commit(); Populate(); } };
        }

        void ShowAlert(string message, bool sample)
        {
            if (prefs.Presenting) return;
            preview = sample;
            popup.Find<TextBlock>("Heading").Text = sample ? Ui.T("TOKENER 提醒 · 预览","TOKENER alert · Preview") : Ui.T("TOKENER 提醒","TOKENER alert");
            popup.Find<TextBlock>("AlertMessage").Text = message;
            hideAt = DateTime.UtcNow.AddSeconds(8);
            alertMotion.Show(popup);
            popup.UpdateLayout();
            placement.PlaceAlert(popup,panel);
            pet?.AvoidWindows(panel,popup);
        }

        void CheckAlerts()
        {
            if (!clock.IsEnabled) return;
            var now=DateTime.UtcNow;
            if (prefs.Shows("Replay")) replay.Observe(data,now,replayPin,replayAnchor);
            var lines=ObservePlanner(data,now);
            if (data?.NeedsLogin == true) { alerts = new Alerts(); alertMotion.Hide(popup); return; }
            lines.AddRange(alerts.Observe(data,prefs.Alerts,now));
            Notify(lines);
        }

        void SetupOptions(string name, int selected, Action<int> change)
        {
            var options = P<UniformGrid>(name);
            ((RadioButton)options.Children[selected]).IsChecked = true;
            foreach (RadioButton item in options.Children)
                item.Checked += (s,e) => {
                    change(options.Children.IndexOf(item));
                    SaveOptions();
                };
        }

        void RequestRemoval()
        {
            if (dialogOpen || prefs.Presenting) return;
            dialogOpen=true;
            try
            {
                var removal=Preferences.RemovalCommand();
                if (removal==null)
                {
                    MessageBox.Show(panel,Ui.T("未找到当前程序的安装记录。请运行 TOKENERSetup.exe 修复安装后再卸载。","Installation not found. Run TOKENERSetup.exe to repair it before uninstalling."),
                        Ui.T("移除 TOKENER","Remove TOKENER"),MessageBoxButton.OK,MessageBoxImage.Information);
                    return;
                }
                // The installer asks for confirmation before signaling the app to exit.
                using (System.Diagnostics.Process.Start(removal)) { }
                ClosePanel();
            }
            catch (Exception)
            {
                MessageBox.Show(panel,Ui.T("无法启动卸载程序。请在 Windows「设置 → 应用 → 已安装的应用」中查找 TOKENER，或重新安装后再卸载。","Can’t start the uninstaller. Find TOKENER in Windows Settings → Apps → Installed apps or reinstall it before uninstalling."),
                    Ui.T("无法卸载 TOKENER","Can’t uninstall TOKENER"),MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally { dialogOpen=false; }
        }

        void SaveOptions()
        {
            if (Visuals.ApplyAppearance(prefs)) DrawWeek();
            if (clock.IsEnabled && BackgroundStats) FetchWeek();
            try { prefs.Save(); }
            catch (Exception) { MessageBox.Show(Ui.T("无法保存偏好，此更改仅本次有效。","Unable to save settings. This change applies only to the current session."), "TOKENER"); }
            Render();
            placement.Update();
            SyncPet();
        }

        Tray tray;
        internal Tray CreateTray()
        {
            void Dispatch(Action action) => panel.Dispatcher.BeginInvoke(action);
            return new Tray(()=>Dispatch(()=>Open(false)),()=>Dispatch(Refresh),
                ()=>Dispatch(()=>Open(true)),()=>Dispatch(()=>{
                    var option=P<CheckBox>("OptBadge");
                    option.IsChecked=!prefs.Shows("Badge");
                    option.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }),()=>Dispatch(()=>SetPresentation(!prefs.Presenting)),
                ()=>Dispatch(()=>PauseAlerts(inbox.Paused(DateTime.UtcNow) ? 0 : 60)),
                ()=>Dispatch(()=>Application.Current.Shutdown()));
        }

        public void Start(bool open)
        {
            tray=CreateTray();
            tray.Show();
            Render();
            placement.Update();
            QuotaReader.Updated += OnNotice;
            QuotaReader.AccountChanged += AccountChanged;
            Application.Current.Exit += (s,e) => {
                clock.Stop();
                StopPet();
                shortcuts.Dispose();
                tray.Dispose();
                watcher?.Dispose();
                QuotaReader.Updated -= OnNotice;
                QuotaReader.AccountChanged -= AccountChanged;
                QuotaReader.Stop();
            };
            Motion.Enabled=prefs.Animations;
            ConfigureSessions();
            clock.Start();
            petStarted=true;
            SyncPet();
            Refresh();
            if (prefs.Presenting) ChangePage(false);
            if (open) Open(false);
        }

        void OnNotice(QuotaSnapshot update)
        {
            badge.Dispatcher.BeginInvoke(new Action(() => {
                if (data?.UpdatedUtc >= update.UpdatedUtc || requireOnline || data==null ||
                    update.Scope==null || update.Scope!=accountScope || data.Scope!=update.Scope) return;
                if (update.Plan==null) update.Plan=data.Plan;
                if (update.Resets == null && (update.Plan == null || data?.Plan == update.Plan))
                    update.Resets = data?.Resets;
                data = update;
                CheckAlerts();
                failures = 0;
                retryAt = DateTime.MinValue;
                Render();
            }));
        }

        void ConfigureSessions()
        {
            QuotaReader.AllowSessions=prefs.LocalUsage && prefs.Consent==Privacy.Revision;
            watcher?.Dispose();
            watcher=null;
            retryEvent=false;
            Interlocked.Exchange(ref recordsChanged,0);
            Interlocked.Exchange(ref watcherFailed,0);
            if (QuotaReader.AllowSessions) WatchUsage();
            else if (data?.Source=="本地记录" || data?.Source=="会话更新")
            {
                data=null;
                verifyAccount=true;
                Render();
            }
        }

        void WatchUsage()
        {
            retryWatcher=DateTime.UtcNow.AddMinutes(1);
            watcher?.Dispose();
            watcher=null;
            try
            {
                watcher = new System.IO.FileSystemWatcher(QuotaReader.SessionFolder(), "rollout-*.jsonl") {
                    IncludeSubdirectories = true,
                    NotifyFilter = System.IO.NotifyFilters.LastWrite | System.IO.NotifyFilters.Size | System.IO.NotifyFilters.FileName
                };
                watcher.Created += (s,e) => Interlocked.Exchange(ref recordsChanged, 1);
                watcher.Changed += (s,e) => Interlocked.Exchange(ref recordsChanged, 1);
                watcher.Renamed += (s,e) => Interlocked.Exchange(ref recordsChanged, 1);
                watcher.Error += (s,e) => Interlocked.Exchange(ref watcherFailed,1);
                watcher.EnableRaisingEvents = true;

            }
            catch (Exception) { watcher?.Dispose(); watcher=null; } // Periodic account queries remain available.
        }

        async void ReadUsageEvent()
        {
            bool changed=Interlocked.Exchange(ref recordsChanged,0)!=0;
            retryEvent=false;
            readingEvents = true;
            nextRead = DateTime.UtcNow.AddMilliseconds(750);
            try
            {
                var previous = data;
                var update = await Task.Run(() => QuotaReader.ReadLocal(previous.UpdatedUtc));
                if (!QuotaReader.AllowSessions) return;
                if (busy || data != previous) { Interlocked.Exchange(ref recordsChanged,1); return; }
                // A creation notice can arrive while a writer still owns the file.
                // Allow one more read at the next interval, never poll an idle folder.
                if (update.Error!=null) { retryEvent=changed; return; }
                if (update.UpdatedUtc <= previous.UpdatedUtc ||
                    update.UpdatedUtc > DateTime.UtcNow.AddSeconds(2)) return;
                // Only use counters from matching active quota windows.
                bool Same(QuotaWindow a, QuotaWindow b) => a == null ? b == null :
                    b != null && a.Minutes == b.Minutes && a.ResetUtc.HasValue && a.ResetUtc == b.ResetUtc;
                if (!previous.HasWindows)
                {
                    if (previous.Credits != update.Credits || previous.Plan != update.Plan || update.HasWindows)
                        verifyAccount = true;
                    return;
                }
                if (!Same(previous.Primary,update.Primary) || !Same(previous.Secondary,update.Secondary) ||
                    (previous.Plan != null && update.Plan != null && previous.Plan != update.Plan))
                {
                    verifyAccount = true;
                    return;
                }
                if (previous.Primary?.UsedPercent == update.Primary?.UsedPercent &&
                    previous.Secondary?.UsedPercent == update.Secondary?.UsedPercent &&
                    (update.Credits == null || update.Credits == previous.Credits) &&
                    (update.Plan == null || update.Plan == previous.Plan)) return;
                update.Plan = update.Plan ?? previous.Plan;
                update.Credits = update.Credits ?? previous.Credits;
                update.Resets = previous.Resets;
                update.Source = "会话更新";
                update.Scope=previous.Scope;
                data = update;
                CheckAlerts();
                Render();
            }
            finally { readingEvents = false; }
        }

        void Tick()
        {
            var now = DateTime.UtcNow;
            if (popup.IsVisible && (now >= hideAt || (!preview && Muted(now))))
                alertMotion.Hide(popup);
            if (QuotaReader.AllowSessions && now>=retryWatcher && (watcher==null || Interlocked.Exchange(ref watcherFailed,0)!=0))
                WatchUsage();
            if (now>=nextInboxTick || nextInboxTick>now.AddSeconds(2))
            {
                nextInboxTick=new DateTime(now.Ticks-now.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc).AddSeconds(1);
                readingTip.Tick();
                TickPlanner(now);
                TickReplay(now);
                if (inbox.ExpireUndo(now)) DrawInbox();
                else UpdateMuteState(now);
                if (panel.IsVisible && page==View.SyncPage) DrawSync();
            }
            if (calendarDay!=DateTime.Today)
            {
                calendarDay=DateTime.Today;
                ResetStats();
                weekEnd=calendarDay;
                Render();
                DrawWeek();
                FetchWeek(true);
            }
            if (now >= nextTheme)
            {
                if (Visuals.UpdateTheme()) { Render(); DrawWeek(); }
                nextTheme = now.AddSeconds(5);
            }
            placement.Update();
            if (panel.IsVisible) placement.PlacePanel(panel);
            SyncPet();
            if (now >= nextUi && panel.IsVisible && page==View.Details)
            {
                nextUi = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc).AddSeconds(1);
                first.UpdateTime(data?.Primary);
                second.UpdateTime(data?.Secondary);
            }
            var age = now - lastPoll;
            bool reset = QuotaRow.Expired(data?.Primary) || QuotaRow.Expired(data?.Secondary);
            if (reset && !resetSeen) { verifyAccount = true; Render(); }
            resetSeen = reset;
            int seconds = PollSeconds;
            if (!busy && (age.TotalSeconds < -1 || (now >= retryAt &&
                (age.TotalSeconds >= seconds || (verifyAccount && age.TotalSeconds >= 3) ||
                 (reset && age.TotalSeconds >= 10))))) Refresh();
            else if (QuotaReader.AllowSessions && data?.Source!="本地记录" && !busy && !readingEvents && data != null && data.Error == null && now >= nextRead &&
                     (retryEvent || Volatile.Read(ref recordsChanged)!=0)) ReadUsageEvent();
        }

        void Highlight()
        {
            if (panel.IsVisible && readingTip.Popup.IsOpen) readingTip.Popup.IsOpen=false;
            bool on = badge.IsMouseOver || panel.IsVisible;
            surface.Background = Visuals.Brush(on ? "BarHover" : "Transparent");
            surface.BorderBrush = Visuals.Brush(on ? "BarBorder" : "Transparent");
        }

        void Toggle(bool preferences)
        {
            // A left press dismisses any open page, including a flyout already losing focus.
            if (panel.IsVisible && (!preferences || settings)) ClosePanel();
            else Open(preferences);
        }

        public void Open(bool preferences)
        {
            if (dialogOpen) return;
            placement.Update();
            var plot=P<Canvas>("Plot");
            double previousHeight=plot.Height;
            SizePanel(SystemParameters.WorkArea.Height);
            if (plot.Height!=previousHeight) DrawWeek();
            Motion.Top(P<ScrollViewer>(preferences ? "SettingsScroll" : "DetailScroll"));
            // Quota and history share a single connection. Start the account check
            // before navigation can request history for the previous reading.
            if (!preferences && !prefs.Presenting && (DateTime.UtcNow-lastPoll).TotalSeconds>=5) Refresh();
            ChangePage(preferences);
            if (!panel.IsVisible || panelMotion.Closing)
            {
                panelMotion.Show(panel);
                if (page==View.Details) Motion.Reveal(P<Canvas>("Plot"));
            }
            if (readingStats && !busy) FetchWeek();
            panel.UpdateLayout();
            placement.PlacePanel(panel);
            pet?.AvoidWindows(panel,popup);
            Taskbar.SetForegroundWindow(new WindowInteropHelper(panel).Handle);
            panel.Activate();
            Highlight();
        }

        void ClosePanel()
        {
            panelMotion.Hide(panel,Highlight);
        }

        async void SignIn()
        {
            if (busy || data?.NeedsLogin != true || prefs.Presenting) return;
            busy = signingIn = true;
            P<Button>("Refresh").IsEnabled = false;
            Render();
            bool success = await Task.Run(() => QuotaReader.Login());
            busy = signingIn = false;
            P<Button>("Refresh").IsEnabled = true;
            if (success)
            {
                data = null;
                Refresh();
            }
            else
            {
                data = new QuotaSnapshot { NeedsLogin=true, Error="登录未完成。请检查网络和默认浏览器，然后重试。" };
                Render();
            }
        }

        async void Refresh()
        {
            if (busy) return;
            busy = true;
            verifyAccount = false;
            P<Button>("Refresh").IsEnabled = false;
            // With a valid reading the hidden panel has no busy indicator to draw.
            if (panel.IsVisible || data==null || data.Error!=null) Render();
            try
            {
                var before = data;
                int revision=accountRevision;
                string owner=accountScope;
                bool allowFallback=!requireOnline && QuotaReader.AllowSessions;
                var result=await Task.Run(()=>QuotaReader.ReadUsing(null,owner,allowFallback));
                if (revision!=accountRevision) return;
                if ((!QuotaReader.AllowSessions || requireOnline) && result.Source=="本地记录")
                    result=new QuotaSnapshot { Error="无法在线获取额度，请稍后重试。" };
                if (DifferentOwner(accountScope,result))
                {
                    requireOnline=true;
                    if (accountScope!=null || data!=null && !data.NeedsLogin)
                    {
                        ForgetAccount();
                        before=null;
                    }
                }
                if (result.Source == "Codex")
                {
                    accountScope=result.Scope;
                    requireOnline=false;
                    verifiedUtc=DateTime.UtcNow;
                    if (data == before || result.UpdatedUtc >= data.UpdatedUtc) data = result;
                    else if (data != null && data.Plan == result.Plan) data.Resets = result.Resets;
                    failures = 0;
                    retryAt = DateTime.MinValue;
                }
                else if (data == before)
                {
                    if (result.NeedsLogin && before == null && !panel.IsVisible && !prefs.Presenting) Open(false);
                    failures = Math.Min(failures + 1, 5);
                    retryAt = DateTime.UtcNow.AddSeconds(Math.Min(300, 10 * (1 << failures)));
                    if (result.Source == "本地记录" && before?.UpdatedUtc > result.UpdatedUtc)
                        before.Source = "本地记录";
                    else data = result;
                }
            }
            catch (Exception) { data = new QuotaSnapshot { Error = "读取失败，请稍后重试。" }; }
            finally
            {
                busy = false;
                CheckAlerts();
                lastPoll = verifyAccount && requireOnline ? DateTime.MinValue : DateTime.UtcNow;
                P<Button>("Refresh").IsEnabled = true;
                Render();
                if (data?.Source == "Codex") FetchWeek(true);
                else if (panel.IsVisible && readingStats) FetchWeek();
            }
        }

        bool WantsMonth => prefs.Shows("Month") && prefs.Shows("Tokens") && data!=null &&
            ((data.Primary==null) != (data.Secondary==null)) &&
            (data.Primary ?? data.Secondary).Minutes < 28*1440;

        async void FetchWeek(bool force = false)
        {
            if (!CanShowStats || loadingWeek || busy ||
                (!BackgroundStats && (!panel.IsVisible || !readingStats))) return;
            DateTime day = DateTime.Today;
            if (!force && day == weekEnd && (DateTime.UtcNow-weekChecked).TotalSeconds < 10) return;
            int generation = weekGeneration;
            if (day != weekEnd) week = null;
            weekEnd = day;
            loadingWeek = true;
            P<Button>("AnalysisRefresh").IsEnabled=false;
            if (week == null) DrawWeek();
            string scope=data.Scope;
            var result = await Task.Run(() => QuotaReader.ReadWeek(day,60,scope));
            loadingWeek = false;
            P<Button>("AnalysisRefresh").IsEnabled=!busy;
            if (generation!=weekGeneration || day!=DateTime.Today || scope!=data?.Scope)
            {
                FetchWeek();
                return;
            }
            weekChecked = DateTime.UtcNow;
            weekError = result == null;
            bool firstPlot=week==null;
            if (!weekError)
            {
                week=result;
                statsSuccess=weekChecked;
                if (AnyGoal && prefs.GoalAlerts && clock.IsEnabled) Notify(goalAlerts.Observe(CurrentBudget()));
            }
            if (WantsMonth || AnyGoal || page==View.BudgetPage || page==View.SyncPage) Render();
            DrawWeek();
            if(firstPlot && week!=null) Motion.Reveal(P<Canvas>(analyzing ? "AnalysisPlot" : "Plot"));
        }

        void DrawWeek()
        {
            if (prefs.Presenting || !CanShowStats || weekEnd == default(DateTime)) return;
            P<Border>("UsageCard").ShowPart(true);
            TokenChart.Draw(panel, week?.Skip(Math.Max(0,week.Length-7)).ToArray(), weekEnd, loadingWeek, weekError);
            DrawAnalysis();
        }

        void RenderCards()
        {
            var info = data?.Source == "本地记录" ? null : data?.Resets;
            bool ready=data!=null && !data.NeedsLogin && data.Error==null;
            bool plan=prefs.Shows("Planner") && (ready || planner.Active!=null || planner.Watching || planner.History.Count>0);
            bool cards=prefs.Shows("Cards") && ready;
            var open=P<Button>("OpenPlanner");
            var show=P<Button>("ShowCards");
            open.ShowPart(plan);
            show.ShowPart(cards);
            open.Margin=new Thickness(0,5,cards ? 4 : 0,6);
            show.Margin=new Thickness(plan ? 4 : 0,5,0,6);
            var now=DateTime.UtcNow;
            int soon=info?.Cards.Count(c=>c.Expires>now && c.Expires<=now.AddHours(24)) ?? 0;
            long usable=info==null ? 0 : Math.Max(0,info.Count-info.Cards.Count(c=>c.Expires<=now));
            var count=P<TextBlock>("CardCount");
            count.Text=info==null ? Ui.T("暂无数据","No data") : Ui.En ? usable+" available"+(soon>0 ? " · "+soon+" expiring" : "") : usable+" 张可用"+(soon>0 ? "  ·  "+soon+" 张即将到期" : "");
            count.Foreground=Visuals.Brush(soon>0 ? "Danger" : "Muted");
            count.ShowPart(!plan);
            var brief=P<TextBlock>("CardBrief");
            brief.ShowPart(plan);
            brief.Text=info==null ? "—" : usable>999 ? "999+" : usable+Ui.T(" 张","");
            brief.Foreground=count.Foreground;
            show.ToolTip=count.Text;
            AutomationProperties.SetName(show,Ui.T("查看重置卡，","View reset cards, ")+count.Text);
            if (!viewingCards) return;
            P<Button>("CardsRefresh").IsEnabled=!busy;
            P<TextBlock>("CardsTotal").Text=info==null ? Ui.T("暂无重置卡数据","No reset card data") : Ui.En ? usable+" available" : "可用 "+usable+" 张";
            P<TextBlock>("CardsNote").Text=info==null ? Ui.T("暂未获取到重置卡数量，请稍后刷新。","Card count unavailable. Refresh to try again.") :
                usable==0 ? Ui.T("当前账户没有可用的额度重置卡。","No reset cards available for this account.") :
                info.Cards.Count==0 ? Ui.T("账户只返回了可用数量，暂无单张卡片信息。","Only the card count is available.") :
                info.Count>info.Cards.Count ? Ui.T("仅显示已提供的明细，按到期时间排序。","Available details are sorted by expiration.") :
                Ui.T("按到期时间排序，日期均为本地时间。","Sorted by expiration. Times are local.");
            P<TextBlock>("CardsStatus").Text=Ui.T("仅供查看，不会使用重置卡","View only. Cards are never redeemed here.");
            var list=P<StackPanel>("CardList");
            list.Children.Clear();
            if (info==null) return;
            foreach (var card in info.Cards)
            {
                if (card.Expires<=now) continue;
                var group=new StackPanel { Margin=new Thickness(0,13,0,13) };
                var header=new DockPanel { Margin=new Thickness(0,0,0,3) };
                bool urgent=card.Expires<=now.AddHours(24);
                if (card.Expires.HasValue || card.NoExpiry)
                {
                    string label=card.NoExpiry ? Ui.T("长期有效","No expiration") : urgent ? Ui.T("24 小时内到期","Expires within 24h") :
                        Ui.T("余 ","")+Math.Ceiling((card.Expires.Value-now).TotalDays)+Ui.T(" 天"," days left");
                    var tag=new Border { Background=Visuals.Brush("Tint"),CornerRadius=new CornerRadius(10),
                        Padding=new Thickness(9,3,9,3),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Top,
                        Child=new TextBlock { Text=label,FontSize=11,Foreground=Visuals.Brush(urgent ? "Danger" : "Muted") } };
                    DockPanel.SetDock(tag,Dock.Right);
                    header.Children.Add(tag);
                }
                header.Children.Add(new TextBlock { Text=Ui.Display(card.Title), FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,
                    VerticalAlignment=VerticalAlignment.Center });
                group.Children.Add(header);
                void Line(string caption,string value)
                {
                    var row=new DockPanel { Margin=new Thickness(0,5,0,0) };
                    row.Children.Add(new TextBlock { Text=caption,Width=76,Foreground=Visuals.Brush("Muted"),FontSize=12 });
                    row.Children.Add(new TextBlock { Text=value,TextAlignment=TextAlignment.Right,TextWrapping=TextWrapping.Wrap,FontSize=12 });
                    group.Children.Add(row);
                }
                Line(Ui.T("适用范围","Scope"),Ui.Display(card.Scope));
                if (card.Granted.HasValue) Line(Ui.T("获得时间","Issued"),card.Granted.Value.ToLocalTime().ToString(Ui.T("yyyy-MM-dd HH:mm","MMM d, yyyy HH:mm"),Ui.Culture));
                if (!card.NoExpiry) Line(Ui.T("到期时间","Expires"),card.Expires?.ToLocalTime().ToString(Ui.T("yyyy-MM-dd HH:mm","MMM d, yyyy HH:mm"),Ui.Culture) ?? Ui.T("未提供","Unavailable"));
                if (!string.IsNullOrWhiteSpace(card.Description))
                    group.Children.Add(new TextBlock { Text=card.Description,FontSize=12,Foreground=Visuals.Brush("Muted"),
                        TextWrapping=TextWrapping.Wrap,LineHeight=19,Margin=new Thickness(0,6,0,0) });
                list.Children.Add(new Border { BorderThickness=new Thickness(0,0,0,1),
                    BorderBrush=Visuals.Brush("Hairline"),Child=group });
            }
        }

        void Render()
        {
            if (prefs.Presenting)
            {
                if (!CanShowStats && (weekEnd!=default(DateTime) || week!=null)) ResetStats();
                UpdateTray();
                return;
            }
            if (page==View.SyncPage) DrawSync();
            if (viewingCards && data?.NeedsLogin == true) { ChangePage(false); return; }
            P<Button>("AnalysisRefresh").IsEnabled = !busy && !loadingWeek;
            RenderCards();
            DrawPlanner(DateTime.UtcNow);
            RenderReplay(DateTime.UtcNow);
            if (!CanShowStats)
            {
                if (analyzing) { ChangePage(false); return; }
                if (weekEnd!=default(DateTime) || week!=null) ResetStats();
                P<Border>("UsageCard").ShowPart(false);
            }

            QuotaWindow p = data?.Primary, s = data?.Secondary;
            bool windows = p != null || s != null;
            bool credits = !String.IsNullOrEmpty(data?.Credits);
            bool ok = windows || credits || data?.Notice != null;
            bool local = data?.Source == "本地记录";
            bool both = p != null && s != null;
            var barP = both && prefs.Mode == 2 ? null : p;
            var barS = both && prefs.Mode == 1 ? null : s;
            var only = barP ?? barS;
            bool pair = barP != null && barS != null;
            bool monthly=WantsMonth && !local && data.Error==null && !data.NeedsLogin;
            bool customMonth=monthly && prefs.MonthlyGoal>0;
            MonthEstimate estimate=null;
            if (monthly && weekEnd==DateTime.Today && !weekError)
            {
                if (!customMonth) estimate=MonthEstimate.Calculate(week,weekEnd);
                else if (CurrentBudget().Spent is decimal spent)
                    estimate=new MonthEstimate{ Budget=prefs.MonthlyGoal,Spent=spent };
            }
            var budget=estimate==null ? null : new QuotaWindow { UsedPercent=estimate.Used, Minutes=43200 };
            bool weeklyOnly = !monthly && !pair && only?.Minutes >= 1440;
            var outer=pair ? p : weeklyOnly ? null : only;
            var inner=monthly ? budget : pair ? s : weeklyOnly ? only : null;
            ObservePet(outer,inner,monthly);
            DrawRing("Outer",outer,13.5);
            DrawRing("Inner",inner,pair || monthly ? 8.5 : 13.5,
                placeholder: monthly && budget==null);
            RenderMonth(monthly,customMonth,estimate,budget);
            B<Canvas>("Rings").Opacity = local ? .7 : 1;
            var box = B<Viewbox>("RingBox");
            box.ShowPart(windows && prefs.Format != 2);
            box.Margin = new Thickness(0,0,prefs.Format == 1 ? 0 : 7,0);
            P<CheckBox>("OptLabels").IsEnabled = prefs.Format != 1;
            B<StackPanel>("Percentages").ShowPart(windows && prefs.Format != 1);
            var balance = B<TextBlock>("Balance");
            balance.ShowPart(!windows);
            bool masked=credits && prefs.MaskBalance && data.Credits!="不限" && data.Credits!="可用";
            RenderMembership(p,s,credits,budget!=null);
            balance.Text = credits ? (masked ? Ui.T("点数 •••","Credits •••") : Ui.En ? Ui.Display(data.Credits)+" credits" : "点数 " + data.Credits) : data == null || signingIn ? Ui.T("同步中","Syncing") : data.NeedsLogin ? Ui.T("登录","Sign in") : "—";
            balance.Opacity = local ? .7 : 1;
            bool two = pair || monthly;
            bool preferSecond = s != null && (prefs.Mode == 2 || p == null);
            P<TextBlock>("PaletteName").Text=Visuals.PaletteName(prefs.Palette);
            var zoom = B<ScaleTransform>("BadgeZoom");
            zoom.ScaleX = zoom.ScaleY = Zoom;
            double baseWidth = !windows ? (credits ? (Ui.En ? 144 : 112) : 68) : prefs.Format == 1 ? 44 :
                (two ? 106 : 110) - (prefs.Format == 2 ? 39 : 0) - (prefs.Shows("Labels") ? 0 : 20);
            badge.Width = Math.Ceiling(baseWidth * Zoom);
            UpdateBadgePreviews(windows && prefs.Format==1);
            bool showReading=prefs.Shows("Badge");
            P<TextBlock>("BarPreviewHint").Text=!showReading ? Ui.T("已隐藏，可从系统托盘打开","Hidden · open from the system tray") :
                windows && prefs.Format==1 ? Ui.T("仅显示额度圆环","Quota rings only") : windows && prefs.Format==2 ? Ui.T("仅显示剩余数字","Percentages only") :
                windows ? (monthly ? Ui.T("外环为额度，内环为月预算","Outer · quota, inner · monthly budget") : pair ? Ui.T("双环与剩余百分比","Both rings and percentages") : Ui.T("显示当前周期剩余额度","Current quota remaining")) :
                credits ? Ui.T("显示点数余额","Credit balance") : Ui.T("随账号状态更新","Reflects account status");
            P<System.Windows.Shapes.Rectangle>("BarPreview").Opacity=showReading ? 1 : .45;
            SetLine(1, preferSecond ? s : p, preferSecond ? 2 : 1, !two,weeklyOnly);
            B<Grid>("Line2").ShowPart(two);
            if (two) SetLine(2, monthly ? budget : s, 2, false,true);
            if (monthly)
            {
                B<TextBlock>("Tag2").Text=customMonth ? Ui.T("预算","Mo") : Ui.T("月估","Est");
                B<TextBlock>("Tag2").FontSize=10;
                if (!prefs.Shows("Labels"))
                {
                    B<TextBlock>("Value2").Text=(customMonth ? Ui.T("标","M") : "≈")+QuotaRow.Percent(budget,true);
                    B<TextBlock>("Value2").FontSize=10;
                }
            }
            string WindowLine(QuotaWindow value,int n,bool times)
            {
                string line="\n"+QuotaRow.Duration(value,n,false)+Ui.T("剩余  ","  ")+QuotaRow.Percent(value,false);
                if (!times || !value.ResetUtc.HasValue || QuotaRow.Expired(value)) return line;
                return line+"   ·   "+QuotaRow.ResetText(value.ResetUtc.Value,false);
            }
            string Periods(bool times) => Ui.T("剩余额度","Quota left")+(barP==null ? "" : WindowLine(barP,1,times))+
                (barS==null ? "" : WindowLine(barS,2,times));
            string notes="";
            string monthNote=monthly ? (customMonth ? Ui.T("\n本月个人预算剩余 ","\nMonthly budget left ") : Ui.T("\n本月估算剩余 ","\nMonthly estimate left "))+QuotaRow.Percent(budget,false)+Ui.T("（非官方）"," (unofficial)") : "";
            if (masked && (!windows || prefs.Shows("Credits"))) notes +=Ui.T("\n点数已隐藏","\nCredit balance hidden");
            else if (credits && (!windows || prefs.Shows("Credits"))) notes += Ui.T("\n点数  ","\nCredits  ") + Ui.Display(data.Credits);
            if (data?.Notice != null) notes += "\n" + Ui.Display(data.Notice);
            if (!ok) notes += "\n" + (Ui.Display(data?.Error) ?? Ui.T("正在获取额度…","Checking quota…"));
            string timestamp = ok ? data.UpdatedUtc.ToLocalTime().ToString(
                data.UpdatedUtc.ToLocalTime().Date == DateTime.Today ? "HH:mm:ss" : "M/d HH:mm") : "";
            if (local) notes += Ui.T("\n本地记录  ","\nLocal reading  ") + timestamp;
            if (planner.Active!=null && prefs.Shows("Planner")) notes+=Ui.T("\n专注至 ","\nFocus until ")+ClockTime(planner.Active.Deadline);
            string summary=Periods(prefs.Shows("Time"))+monthNote+notes;
            if (!Equals(AutomationProperties.GetName(surface), summary)) AutomationProperties.SetName(surface,summary);
            bool tips=prefs.Shows("Tooltip");
            if (tips && windows && showReading)
            {
                readingTip.Update(prefs,Ui.Display(data.Plan),summary,notes,barP,barS,monthly,budget);
                surface.ToolTip=readingTip.Popup;
            }
            else
            {
                readingTip.Clear();
                surface.ToolTip=tips ? summary : null;
            }
            // NotifyIcon accepts at most 63 characters. Preserve both readings there.
            UpdateTray(tips ? Periods(false)+monthNote+notes : null);
            P<Border>("PlanBox").ShowPart(prefs.Shows("Plan") && !String.IsNullOrEmpty(data?.Plan));
            P<TextBlock>("Plan").Text = Ui.Display(data?.Plan) ?? "";
            P<TextBlock>("Plan").MaxWidth=ContentWidth-(prefs.Shows("Inbox") ? 259 : 221);
            P<TextBlock>("Plan").ToolTip = Ui.Display(data?.Plan);
            P<Border>("MessageBox").ShowPart(!ok || local || data?.Notice != null);
            P<TextBlock>("Message").Text = signingIn ? Ui.T("请在浏览器中完成登录，完成后额度会自动更新。","Complete sign-in in your browser. Your quota will update automatically.") :
                local ? Ui.T("离线读数来自本地记录，可能属于上一个账户。请联网核对。","Offline readings may be from a previous account. Go online to verify.") :
                Ui.Display(data?.Notice) ?? (busy ? Ui.T("正在连接 Codex，首次启动需要准备组件…","Connecting to Codex. Setting up local components for first use…") : Ui.Display(data?.Error) ?? Ui.T("正在连接 Codex…","Connecting to Codex…"));
            P<TextBlock>("WelcomeTitle").ShowPart(data?.NeedsLogin==true);
            P<TextBlock>("WelcomeTitle").Text=signingIn ? Ui.T("等待登录","Waiting for sign-in") : Ui.T("连接 Codex 账户","Connect your Codex account");
            P<StackPanel>("WelcomeGuide").ShowPart(data?.NeedsLogin==true);
            P<Button>("Login").ShowPart(data?.NeedsLogin == true && !signingIn);
            P<Button>("Login").IsEnabled = !busy;
            bool showUsage = prefs.Shows("Usage") && data?.NeedsLogin != true;
            P<Button>("Usage").ShowPart(showUsage);
            P<Button>("SyncDetails").ShowPart(prefs.Shows("Status"));
            P<Grid>("Footer").ShowPart(prefs.Shows("Status") || showUsage);
            bool Visible(QuotaWindow w,int index) => w != null && prefs.Shows(
                (w.Minutes >= 1440 || (w.Minutes == 0 && index == 2)) ? "Week" : "Short");
            bool showP = Visible(p,1), showS = Visible(s,2);
            bool showBalance = prefs.Shows("Credits") && credits;
            P<Border>("QuotaBox").ShowPart(showP || showS || showBalance);
            P<ContentControl>("First").ShowPart(showP);
            P<ContentControl>("Second").ShowPart(showS);
            P<Border>("Divider").ShowPart(showP && showS);
            bool compact=CompactOverview;
            first.Configure(prefs,compact);
            second.Configure(prefs,compact);
            first.Render(p,both,monthly);
            second.Render(s,both,monthly);
            P<Border>("CreditBox").ShowPart(showBalance);
            P<Border>("CreditBox").BorderThickness = new Thickness(0, showP || showS ? 1 : 0, 0, 0);
            P<TextBlock>("Credits").Text = data?.Credits ?? "";
            var status = P<TextBlock>("Status");
            status.Text = signingIn ? Ui.T("等待浏览器登录","Waiting for sign-in") : data?.NeedsLogin == true ? Ui.T("尚未登录 ChatGPT","Signed out of ChatGPT") :
                          busy && !ok ? Ui.T("正在更新…","Refreshing…") :
                          !ok ? Ui.T("暂时无法更新","Update unavailable") : local ? Ui.T("本地记录 · ","Offline · ") + timestamp : Ui.En ? "Updated "+timestamp : timestamp + " 已更新";
            status.ToolTip = local ? Ui.T("实时查询不可用，显示最近一次本地记录，可能属于之前登录的账户。","Live checks unavailable. This local reading may belong to a previous account.") :
                            data?.Source == "会话更新" ? Ui.T("来自本机 Codex 最新会话额度记录","Latest quota reading from a local Codex session") :
                            Ui.T("收到新数据时自动更新，详情打开时每 15 秒核对账户额度","Updates as readings arrive. Quota is checked every 15 seconds while details are open.");
            P<TextBlock>("ModeTitle").ShowPart(both);
            P<Border>("ModeGroup").ShowPart(both);
            P<RadioButton>("Mode1").Content = QuotaRow.Duration(p, 1, false);
            P<RadioButton>("Mode2").Content = QuotaRow.Duration(s, 2, false);
            P<RadioButton>("Mode1").IsEnabled = !ok || p != null;
            P<RadioButton>("Mode2").IsEnabled = !ok || s != null;
            P<System.Windows.Shapes.Ellipse>("StatusDot").Fill=Visuals.Brush(
                !ok || local ? "Muted" : "Ok");
            if (page==View.Details) DrawInbox();
            DrawGoals();
            Highlight();
        }

        void RenderMonth(bool enabled,bool custom,MonthEstimate estimate,QuotaWindow budget)
        {
            var box=P<StackPanel>("MonthBox");
            box.ShowPart(enabled);
            var option=P<CheckBox>("OptMonth");
            option.IsEnabled=prefs.Shows("Tokens");
            option.Content=prefs.MonthlyGoal>0 ? Ui.T("单周期时显示月预算内环","Monthly budget ring for single limits") : Ui.T("单周期时显示月估内环","Monthly estimate ring for single limits");
            if (!enabled) return;

            P<TextBlock>("MonthTitle").Text=custom ? Ui.T("本月个人预算剩余","Monthly budget left") : Ui.T("本月 Token 预算（估算）","Estimated monthly token budget");
            var fill=P<Border>("MonthFill");
            P<Grid>("MonthBar").ShowPart(budget!=null && prefs.Shows("Bars"));
            fill.Background=Visuals.Brush(budget?.IsLow==true ? "LongLow" : "Long");
            Motion.Fill(fill,ContentWidth*(1-(budget?.UsedPercent ?? 100)/100));
            var monthLeft=P<TextBlock>("MonthLeft");
            monthLeft.Text=QuotaRow.Percent(budget,false);
            monthLeft.Foreground=Visuals.Brush(budget?.IsLow==true ? "WeeklyDanger" : "Text");
            var warning=P<TextBlock>("MonthLowLabel");
            warning.Text=QuotaRow.Warning(budget);
            warning.Foreground=monthLeft.Foreground;
            P<Border>("MonthLowTag").ShowPart(warning.Text.Length>0);
            var note=P<TextBlock>("MonthInfo");
            if (estimate==null)
            {
                note.Text=loadingWeek || weekEnd==default(DateTime) ? Ui.T("正在读取每日用量…","Loading daily usage…") :
                    weekError ? Ui.T("用量更新失败，稍后会自动重试。","Usage unavailable. Retrying automatically.") :
                    custom ? Ui.T("本月记录不完整，暂时无法计算预算剩余量。","Incomplete monthly records. Remaining budget unavailable.") :
                    Ui.T("本月需有记录，且过去 28 天内至少有一天使用过 Token（不含今天）。","Requires data this month and some token usage in the past 28 full days.");
            }
            else
            {
                string source=custom ? "" : Ui.En ? (estimate.Recent ? "Recent average · " : "Prior average · ")+estimate.Samples+" days" : (estimate.Recent ? "按近期 " : "按月初前 ")+estimate.Samples+" 天日均估算";
                if (estimate.Missing>0) source+=" · "+estimate.Missing+Ui.T(" 天缺失，按日均补估",estimate.Missing==1 ? " missing day estimated" : " missing days estimated");
                note.Text=(estimate.Missing>0 ? Ui.T("估计已用 ","Est. usage ") : Ui.T("已用 ","Used "))+TokenChart.Short(estimate.Spent)+
                    Ui.T(" / 预算 "," of ")+TokenChart.Short(estimate.Budget)+Ui.T(" · 非官方额度"," · unofficial")+(source.Length>0 ? "\n"+source : "");
            }
            box.ToolTip=custom ? Ui.T("使用自定义每月 Token 预算。预算用完不影响官方额度。","This personal monthly budget has no effect on your actual quota.") :
                Ui.T("预算 = 日均 Token 用量 × 本月天数。\n优先使用月初前 28 天的记录。记录少于 7 天或均值为零时，\n使用截至昨天的近 28 天记录。补估用量不计入实际统计。","Average daily usage × days in this month.\nUses the 28 days before this month, or the last 28 full days\nif fewer than 7 days are available or the average is zero.\nEstimated usage is excluded from actual totals.");
        }

        static readonly DoubleCollection PendingDashes = new DoubleCollection { 1, 1 };
        void DrawRing(string name, QuotaWindow window, double radius, bool placeholder=false)
        {
            var path = B<System.Windows.Shapes.Path>(name);
            bool available = window != null && !QuotaRow.Expired(window);
            var track = B<System.Windows.Shapes.Ellipse>(name + "Track");
            track.ShowPart(window != null || placeholder);
            track.StrokeDashArray = placeholder ? PendingDashes : null;
            track.StrokeThickness = path.StrokeThickness = RingStroke;
            track.Width = track.Height = 2*radius + RingStroke;
            Canvas.SetLeft(track,16-track.Width/2);
            Canvas.SetTop(track,16-track.Height/2);
            bool low = available && window.IsLow;
            path.Stroke = track.Stroke = Visuals.Brush(placeholder ? "BarText" : name + (low ? "Low" : ""));
            track.Opacity = placeholder ? .35 : !available ? .07 : low ? .40 : .21;
            double fraction = available ? 1 - window.UsedPercent / 100 : 0;
            Motion.Ring(path,radius,fraction,available,prefs.Counterclockwise);
        }

        internal static void PaintArc(System.Windows.Shapes.Path path,double fraction)
        {
            var shape=(Tuple<double,bool>)path.Tag;
            double radius=shape.Item1;
            bool reverse=shape.Item2;
            if (fraction <= 0) { path.Data = null; return; }
            if (fraction >= 1)
            {
                path.Data = new EllipseGeometry(new Point(16,16), radius, radius);
                return;
            }
            double angle = fraction * 2 * Math.PI;
            var end = new Point(16 + (reverse ? -radius : radius) * Math.Sin(angle), 16 - radius * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var context = arc.Open())
            {
                context.BeginFigure(new Point(16,16-radius), false, false);
                context.ArcTo(end, new Size(radius,radius), 0, fraction > .5, reverse ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            path.Data = arc;
        }

        void SetLine(int line, QuotaWindow value, int index, bool large,bool inner)
        {
            var tag = B<TextBlock>("Tag" + line);
            var percent = B<TextBlock>("Value" + line);
            tag.Text = value == null && large ? "" : QuotaRow.Duration(value, index, true);
            tag.ShowPart(prefs.Shows("Labels"));
            tag.FontSize = large ? 12 : 11;
            percent.FontSize = large ? 14 : 12;
            percent.Width = large ? 38 : 34;
            percent.Margin = new Thickness(!prefs.Shows("Labels") || (large && value == null) ? 0 : 20,0,0,0);
            percent.Text = QuotaRow.Percent(value, true);
            percent.Opacity = data?.Source == "本地记录" ? .7 : 1;
            percent.Foreground = Visuals.Brush(value != null && value.IsLow && !QuotaRow.Expired(value)
                ? (inner ? "WeeklyAlert" : "BarAlert") : "BarText");
        }
    }
}

