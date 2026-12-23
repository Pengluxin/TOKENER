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
using System.Windows.Media.Animation;

[assembly: AssemblyTitle("TOKENER")]
[assembly: AssemblyProduct("TOKENER")]
[assembly: AssemblyDescription("TOKENER 任务栏用量工具")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: AssemblyFileVersion("2.1.0.0")]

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
                        Visuals.ApplyAppearance(options);
                        if (options.Consent != Privacy.Revision && Privacy.Create(options).ShowDialog()!=true)
                        {
                            app.Shutdown();
                            return;
                        }
                        meter = new Meter(options);
                        meter.Start(open);
                    };
                    var a = ThreadPool.RegisterWaitForSingleObject(stop, (s,t) => app.Dispatcher.BeginInvoke(new Action(app.Shutdown)), null, -1, true);
                    var b = ThreadPool.RegisterWaitForSingleObject(activate, (s,t) => app.Dispatcher.BeginInvoke(new Action(() => meter?.Open(false))), null, -1, false);
                    try { return app.Run(); }
                    catch (Exception ex)
                    {
                        MessageBox.Show("无法打开 TOKENER。\n" + ex.GetBaseException().Message, "TOKENER", MessageBoxButton.OK, MessageBoxImage.Error);
                        return 1;
                    }
                    finally { a.Unregister(null); b.Unregister(null); }
                }
            }
        }
    }

    internal sealed partial class Meter
    {
        readonly Preferences prefs;
        readonly Window badge = Visuals.Load<Window>("Badge.xaml");
        readonly Window panel = Visuals.Load<Window>("Panel.xaml");
        readonly QuotaRow first, second;
        readonly Taskbar placement;
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly Button surface;
        DateTime lastPoll = DateTime.MinValue, nextUi, nextTheme, retryAt;
        int failures;
        bool resetSeen, verifyAccount;
        int Interval => Preferences.Seconds[prefs.SyncRate];
        QuotaSnapshot data;
        long?[] week;
        DateTime weekEnd, weekChecked;
        bool loadingWeek, weekError;
        int weekGeneration;
        bool busy, settings, viewingCards;
        bool signingIn;
        bool readingEvents;
        int recordsChanged;
        DateTime nextRead;
        System.IO.FileSystemWatcher watcher;
        T P<T>(string name) where T : class => panel.Find<T>(name);
        T B<T>(string name) where T : class => badge.Find<T>(name);

        public Meter(Preferences options = null)
        {
            prefs = options ?? Preferences.Read();
            first = new QuotaRow(P<ContentControl>("First"), 1);
            second = new QuotaRow(P<ContentControl>("Second"), 2);
            surface = B<Button>("Surface");
            placement = new Taskbar(badge);
            panel.MaxHeight = SystemParameters.WorkArea.Height;
            Taskbar.Prepare(panel, false);
            badge.MouseEnter += (s,e) => Highlight();
            badge.MouseLeave += (s,e) => Highlight();
            surface.Click += (s,e) => Toggle(false);
            badge.MouseRightButtonUp += (s,e) => Toggle(true);
            panel.Deactivated += (s,e) => ClosePanel();
            panel.SizeChanged += (s,e) => { if (panel.IsVisible) placement.PlacePanel(panel); };
            panel.PreviewKeyDown += (s,e) => {
                if (e.Key == Key.Escape) ClosePanel();
                if (e.Key == Key.F5) Refresh();
                if (e.Key == Key.Back && !(e.OriginalSource is TextBox) && (settings || viewingCards || analyzing)) ChangePage(false);
            };
            P<Button>("Refresh").Click += (s,e) => Refresh();
            P<Button>("Login").Click += (s,e) => SignIn();
            P<Button>("Settings").Click += (s,e) => ChangePage(true);
            P<Button>("ShowCards").Click += (s,e) => {
                P<ScrollViewer>("CardScroll").ScrollToTop();
                viewingCards = true;
                P<DockPanel>("Details").ShowPart(false);
                P<DockPanel>("CardsPage").ShowPart(true);
                RenderCards();
                panel.UpdateLayout();
                placement.PlacePanel(panel);
                if ((DateTime.UtcNow - lastPoll).TotalSeconds >= 5) Refresh();
            };
            P<Button>("CardsBack").Click += (s,e) => ChangePage(false);
            P<Button>("CardsRefresh").Click += (s,e) => Refresh();
            P<Button>("Back").Click += (s,e) => ChangePage(false);
            P<Button>("Exit").Click += (s,e) => Application.Current.Shutdown();
            P<Button>("Dismiss").Click += (s,e) => ClosePanel();
            P<Button>("Usage").Click += (s,e) => {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://chatgpt.com/codex/settings/usage") { UseShellExecute = true }); }
                catch (Exception) { MessageBox.Show("无法打开浏览器，请检查默认浏览器设置。", "TOKENER"); }
            };
            var tabs = P<UniformGrid>("Sections");
            foreach (RadioButton tab in tabs.Children)
                tab.Checked += (s,e) => {
                    P<ScrollViewer>("SettingsScroll").ScrollToTop();
                    P<StackPanel>("BarOptions").ShowPart(tab.Name == "TabBar");
                    P<StackPanel>("DetailOptions").ShowPart(tab.Name == "TabDetail");
                    P<StackPanel>("AlertOptions").ShowPart(tab.Name == "TabAlerts");
                    bool look = tab.Name == "TabLook";
                    P<StackPanel>("LookOptions").ShowPart(look);
                    P<Button>("Defaults").Content = look ? "恢复默认外观" : "恢复默认显示";
                    P<StackPanel>("GeneralOptions").ShowPart(tab.Name == "TabGeneral");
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
                    return;
                }
                prefs.Hidden.Clear();
                foreach (var toggle in switches) toggle.IsChecked = true;
                ((RadioButton)P<UniformGrid>("Format").Children[0]).IsChecked = true;
                ((RadioButton)P<UniformGrid>("Mode").Children[0]).IsChecked = true;
                SaveOptions();
            };
            P<Button>("PrivacyButton").Click += (s,e) => {
                ClosePanel();
                var result=Privacy.Create(prefs).ShowDialog();
                if (prefs.Consent != Privacy.Revision) { Application.Current.Shutdown(); return; }
                if (result==true) ConfigureSessions();
                Open(true);
            };
            SetupAppearance();
            SetupAnalysis();
            SetupAlerts();
            SetupOptions("Format", prefs.Format, i => prefs.Format = i);
            SetupOptions("Mode", prefs.Mode, i => prefs.Mode = i);
            SetupOptions("Delay", prefs.SyncRate, i => prefs.SyncRate = i);
            var start = P<CheckBox>("AutoStart");
            start.Click += (s,e) => {
                try { Preferences.StartOnLogin = start.IsChecked == true; }
                catch (Exception)
                {
                    start.IsChecked = start.IsChecked != true;
                    MessageBox.Show("无法更改登录启动选项，请检查 Windows 启动应用设置。", "TOKENER");
                }
            };
            clock.Tick += (s,e) => Tick();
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
                    var dot=new System.Windows.Shapes.Ellipse { Width=17, Height=17, Margin=new Thickness(1,0,1,0) };
                    dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,key+i);
                    pair.Children.Add(dot);
                }
                var swatch = new RadioButton { GroupName="Palette", Content=pair, ToolTip=Visuals.Palettes[i][0] };
                AutomationProperties.SetName(swatch,Visuals.Palettes[i][0]);
                group.Children.Add(swatch);
            }
            SetupOptions("Theme",prefs.Theme,i=>prefs.Theme=i);
            SetupOptions("Palette",prefs.Palette,i=>prefs.Palette=i);
            SetupOptions("BadgeSize",prefs.BadgeSize,i=>prefs.BadgeSize=i);
            SetupOptions("Weight",prefs.Weight,i=>prefs.Weight=i);
            P<System.Windows.Shapes.Rectangle>("BadgePreview").Fill = new VisualBrush(surface) { Stretch=Stretch.None };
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
            popup.Find<Button>("DismissAlert").Click += (s,e) => popup.Hide();
            popup.MouseLeftButtonUp += (s,e) => { popup.Hide(); Open(false); };
            P<Button>("TryAlert").Click += (s,e) => ShowAlert("5 小时额度剩余 " + a.Levels[1] +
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
            void Populate()
            {
                for (int i=0;i<3;i++) boxes[i].Text = a.Levels[i].ToString();
                boxes[3].Text = a.Red.ToString();
                boxes[4].Text = a.Start;
                boxes[5].Text = a.End;
                P<TextBlock>("AlertError").ShowPart(false);
            }
            Populate();
            void Commit()
            {
                var numbers = boxes.Take(4).Select(b => int.TryParse(b.Text,out int n) ? n : 0).ToArray();
                string start = boxes[4].Text, end = boxes[5].Text;
                var error = P<TextBlock>("AlertError");
                bool valid = numbers.All(n => n > 0 && n < 100) && numbers[0] > numbers[1] && numbers[1] > numbers[2];
                error.Text = !valid ? "百分比填 1–99，三档从大到小排列" :
                    (!AlertOptions.Time(start,out _) || !AlertOptions.Time(end,out _) || start == end) ?
                    "请用 24 小时制 HH:mm，起止时间需不同" : "";
                error.ShowPart(error.Text.Length != 0);
                if (error.Text.Length != 0) return;
                var levels = numbers.Take(3).ToArray();
                if (a.Levels.SequenceEqual(levels) && numbers[3]==a.Red && start==a.Start && end==a.End) return;
                a.Levels=levels;
                QuotaWindow.WarningPercent = a.Red = numbers[3];
                a.Start=start;
                a.End=end;
                SaveOptions();
            }
            foreach (var box in boxes)
            {
                box.LostKeyboardFocus += (s,e) => Commit();
                box.KeyDown += (s,e) => { if (e.Key == Key.Enter) { Commit(); e.Handled=true; } };
            }
            panel.IsVisibleChanged += (s,e) => { if (!panel.IsVisible) { Commit(); Populate(); } };
        }

        void ShowAlert(string message, bool sample)
        {
            preview = sample;
            popup.Find<TextBlock>("Heading").Text = sample ? "TOKENER 提醒 · 预览" : "TOKENER 提醒";
            popup.Find<TextBlock>("AlertMessage").Text = message;
            hideAt = DateTime.UtcNow.AddSeconds(8);
            popup.Show();
            popup.UpdateLayout();
            placement.PlaceAlert(popup,panel);
        }

        void CheckAlerts()
        {
            if (!clock.IsEnabled) return;
            if (data?.NeedsLogin == true) { alerts = new Alerts(); popup.Hide(); return; }
            var lines = alerts.Observe(data,prefs.Alerts,DateTime.UtcNow);
            if (lines.Count > 0 && !prefs.Alerts.Muted(DateTime.Now,placement.Fullscreen))
                ShowAlert(string.Join(Environment.NewLine,lines),false);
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

        void SaveOptions()
        {
            if (Visuals.ApplyAppearance(prefs)) DrawWeek();
            try { prefs.Save(); }
            catch (Exception) { MessageBox.Show("无法保存偏好，此更改仅本次有效。", "TOKENER"); }
            Render();
            placement.Update();
        }

        public void Start(bool open)
        {
            Render();
            placement.Update();
            QuotaReader.Updated += OnNotice;
            Application.Current.Exit += (s,e) => {
                watcher?.Dispose();
                QuotaReader.Updated -= OnNotice;
                QuotaReader.Stop();
            };
            ConfigureSessions();
            clock.Start();
            Refresh();
            if (open) Open(false);
        }

        void OnNotice(QuotaSnapshot update)
        {
            badge.Dispatcher.BeginInvoke(new Action(() => {
                if (data?.UpdatedUtc >= update.UpdatedUtc) return;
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
            Interlocked.Exchange(ref recordsChanged,0);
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
            try
            {
                watcher = new System.IO.FileSystemWatcher(QuotaReader.SessionFolder(), "rollout-*.jsonl") {
                    IncludeSubdirectories = true,
                    NotifyFilter = System.IO.NotifyFilters.LastWrite | System.IO.NotifyFilters.Size
                };
                watcher.Created += (s,e) => Interlocked.Exchange(ref recordsChanged, 1);
                watcher.Changed += (s,e) => Interlocked.Exchange(ref recordsChanged, 1);
                watcher.EnableRaisingEvents = true;

            }
            catch (Exception) { watcher?.Dispose(); } // Periodic account queries remain available.
        }

        async void ReadUsageEvent()
        {
            readingEvents = true;
            nextRead = DateTime.UtcNow.AddMilliseconds(750);
            try
            {
                var previous = data;
                var update = await Task.Run(() => QuotaReader.ReadLocal(previous.UpdatedUtc));
                if (!QuotaReader.AllowSessions) return;
                if (busy || data != previous) { Interlocked.Exchange(ref recordsChanged,1); return; }
                if (update.Error != null || update.UpdatedUtc <= previous.UpdatedUtc ||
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
                data = update;
                CheckAlerts();
                Render();
            }
            finally { readingEvents = false; }
        }

        void Tick()
        {
            var now = DateTime.UtcNow;
            if (popup.IsVisible && (now >= hideAt || (!preview && prefs.Alerts.Muted(now.ToLocalTime(),placement.Fullscreen))))
                popup.Hide();
            if (now >= nextTheme)
            {
                if (Visuals.UpdateTheme()) { Render(); DrawWeek(); }
                nextTheme = now.AddSeconds(5);
            }
            placement.Update();
            if (panel.IsVisible) placement.PlacePanel(panel);
            if (now >= nextUi && panel.IsVisible && !settings)
            {
                nextUi = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc).AddSeconds(1);
                first.UpdateTime(data?.Primary);
                second.UpdateTime(data?.Secondary);
            }
            var age = now - lastPoll;
            bool reset = QuotaRow.Expired(data?.Primary) || QuotaRow.Expired(data?.Secondary);
            if (reset && !resetSeen) { verifyAccount = true; Render(); }
            resetSeen = reset;
            int seconds = panel.IsVisible && !settings ? Math.Min(15, Interval) : Interval;
            if (!busy && (age.TotalSeconds < -1 || (now >= retryAt &&
                (age.TotalSeconds >= seconds || (verifyAccount && age.TotalSeconds >= 3) ||
                 (reset && age.TotalSeconds >= 10))))) Refresh();
            else if (QuotaReader.AllowSessions && !busy && !readingEvents && data != null && data.Error == null && now >= nextRead &&
                     Interlocked.Exchange(ref recordsChanged, 0) != 0) ReadUsageEvent();
        }

        void Highlight()
        {
            bool on = badge.IsMouseOver || panel.IsVisible;
            surface.Background = Visuals.Brush(on ? "BarHover" : "Transparent");
            surface.BorderBrush = Visuals.Brush(on ? "BarBorder" : "Transparent");
        }

        void Toggle(bool preferences)
        {
            if (panel.IsVisible && settings == preferences) ClosePanel();
            else Open(preferences);
        }

        public void Open(bool preferences)
        {
            placement.Update();
            panel.MaxHeight = SystemParameters.WorkArea.Height;
            P<ScrollViewer>(preferences ? "SettingsScroll" : "DetailScroll").ScrollToTop();
            ChangePage(preferences);
            if (!panel.IsVisible) panel.Show();
            if (!preferences) FetchWeek();
            panel.UpdateLayout();
            placement.PlacePanel(panel);
            Taskbar.SetForegroundWindow(new WindowInteropHelper(panel).Handle);
            panel.Activate();
            Highlight();
            if (!preferences && (DateTime.UtcNow - lastPoll).TotalSeconds >= 5) Refresh();
        }

        void ChangePage(bool preferences)
        {
            analyzing = false;
            report = null;
            P<DockPanel>("AnalysisPage").ShowPart(false);
            viewingCards = false;
            P<DockPanel>("CardsPage").ShowPart(false);
            settings = preferences;
            P<DockPanel>("Details").ShowPart(!preferences);
            P<DockPanel>("Preferences").ShowPart(preferences);
            if (preferences)
            {
                var check = P<CheckBox>("AutoStart");
                try { check.IsChecked = Preferences.StartOnLogin; }
                catch (Exception) { check.IsEnabled = false; }
            }
            Render();
            if (!preferences && panel.IsVisible) FetchWeek();
            if (panel.IsVisible) { panel.UpdateLayout(); placement.PlacePanel(panel); }
        }

        void ClosePanel()
        {
            if (panel.IsVisible) panel.Hide();
            Highlight();
        }

        async void SignIn()
        {
            if (busy || data?.NeedsLogin != true) return;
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
                data.Error = "登录未完成。请检查网络和默认浏览器，然后重试。";
                Render();
            }
        }

        async void Refresh()
        {
            if (busy) return;
            busy = true;
            verifyAccount = false;
            P<Button>("Refresh").IsEnabled = false;
            if (SystemParameters.ClientAreaAnimation)
                P<RotateTransform>("Spin").BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });

            Render();
            try
            {
                var before = data;
                var result = await Task.Run(() => QuotaReader.Read());
                if (!QuotaReader.AllowSessions && result.Source=="本地记录")
                    result=new QuotaSnapshot { Error="无法在线获取额度，请稍后重试。" };
                if (result.Source == "Codex")
                {
                    if (data == before || result.UpdatedUtc >= data.UpdatedUtc) data = result;
                    else if (data != null && data.Plan == result.Plan) data.Resets = result.Resets;
                    failures = 0;
                    retryAt = DateTime.MinValue;
                }
                else if (data == before)
                {
                    if (result.NeedsLogin && before == null && !panel.IsVisible) Open(false);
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
                lastPoll = DateTime.UtcNow;
                P<RotateTransform>("Spin").BeginAnimation(RotateTransform.AngleProperty, null);
                P<Button>("Refresh").IsEnabled = true;
                Render();
                if (data?.Source == "Codex") FetchWeek(true);
            }
        }

        async void FetchWeek(bool force = false)
        {
            if (!prefs.Shows("Tokens") || loadingWeek || busy || !panel.IsVisible || settings || viewingCards || data == null || data.NeedsLogin ||
                data.Error != null || data.Source == "本地记录") return;
            DateTime day = DateTime.Today;
            if (!force && day == weekEnd && (DateTime.UtcNow-weekChecked).TotalSeconds < 10) return;
            int generation = weekGeneration;
            if (day != weekEnd) week = null;
            weekEnd = day;
            loadingWeek = true;
            P<Button>("AnalysisRefresh").IsEnabled=false;
            if (week == null) DrawWeek();
            var result = await Task.Run(() => QuotaReader.ReadWeek(day,60));
            loadingWeek = false;
            P<Button>("AnalysisRefresh").IsEnabled=!busy;
            if (generation != weekGeneration || day != DateTime.Today) return;
            weekChecked = DateTime.UtcNow;
            weekError = result == null;
            if (!weekError) week = result;
            DrawWeek();
        }

        void DrawWeek()
        {
            if (!prefs.Shows("Tokens") || data == null || data.NeedsLogin || data.Error != null || weekEnd == default(DateTime)) return;
            P<Border>("UsageCard").ShowPart(true);
            TokenChart.Draw(panel, week?.Skip(Math.Max(0,week.Length-7)).ToArray(), weekEnd, loadingWeek, weekError);
            DrawAnalysis();
        }

        void RenderCards()
        {
            var info = data?.Source == "本地记录" ? null : data?.Resets;
            P<Button>("ShowCards").ShowPart(prefs.Shows("Cards") && data != null && !data.NeedsLogin && data.Error == null);
            P<TextBlock>("CardCount").Text = info == null ? "暂无数据" : info.Count + " 张可用";
            if (!viewingCards) return;
            var refresh = P<Button>("CardsRefresh");
            refresh.IsEnabled = !busy;
            refresh.Content = busy ? "刷新中" : "刷新";
            P<TextBlock>("CardsTotal").Text = info == null ? "暂无重置卡数据" : "可用 " + info.Count + " 张";
            P<TextBlock>("CardsNote").Text = info == null ? "未获取到重置卡数量，请稍后刷新。" :
                info.Count == 0 ? "当前账户没有可用的额度重置卡。" :
                info.Cards.Count == 0 ? "账户只返回了可用数量，暂无单张卡片信息。" :
                info.Count > info.Cards.Count ? "仅返回了 " + info.Cards.Count + " 张明细，按到期时间排序。" :
                "按到期时间排序，日期均为本地时间。";
            P<TextBlock>("CardsStatus").Text = "仅供查看，不会使用重置卡";
            var list = P<StackPanel>("CardList");
            list.Children.Clear();
            if (info == null) return;
            foreach (var card in info.Cards)
            {
                var group = new StackPanel { Margin = new Thickness(2,13,6,12) };
                void Line(string text, bool title = false)
                {
                    group.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
                        FontSize = title ? 14 : 12, FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = Visuals.Brush(title ? "Text" : "Muted"), Margin = new Thickness(0, title ? 0 : 5, 0,0) });
                }
                Line(card.Title, true);
                Line("适用范围   " + card.Scope);
                if (card.Granted.HasValue) Line("获得时间   " + card.Granted.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                Line("到期时间   " + (card.Expires?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ??
                    (card.NoExpiry ? "长期有效" : "未提供")));
                if (!string.IsNullOrWhiteSpace(card.Description)) Line(card.Description);
                list.Children.Add(new Border { BorderThickness = new Thickness(0,0,0,1),
                    BorderBrush = Visuals.Brush("Hairline"), Child = group });
            }
        }

        void Render()
        {
            if (viewingCards && data?.NeedsLogin == true) { ChangePage(false); return; }
            P<Button>("AnalysisRefresh").IsEnabled = !busy && !loadingWeek;
            RenderCards();
            if (!prefs.Shows("Tokens") || data == null || data.NeedsLogin || data.Error != null || data.Source == "本地记录")
            {
                if (analyzing) { ChangePage(false); return; }
                weekGeneration++;
                weekEnd = default(DateTime);
                week = null;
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
            bool weeklyOnly = !pair && only?.Minutes >= 1440;
            DrawRing("Outer", pair ? p : weeklyOnly ? null : only, 13.5);
            DrawRing("Inner", pair ? s : weeklyOnly ? only : null, pair ? 8.5 : 13.5);
            B<Canvas>("Rings").Opacity = local ? .7 : 1;
            var box = B<Viewbox>("RingBox");
            box.ShowPart(windows && prefs.Format != 2);
            box.Margin = new Thickness(0,0,prefs.Format == 1 ? 0 : 7,0);
            P<CheckBox>("OptLabels").IsEnabled = prefs.Format != 1;
            B<StackPanel>("Percentages").ShowPart(windows && prefs.Format != 1);
            var balance = B<TextBlock>("Balance");
            balance.ShowPart(!windows);
            balance.Text = credits ? "点数 " + data.Credits : data == null || signingIn ? "同步中" : data.NeedsLogin ? "登录" : "—";
            balance.Opacity = local ? .7 : 1;
            bool two = prefs.Mode == 0 && pair;
            bool preferSecond = s != null && (prefs.Mode == 2 || p == null);
            P<TextBlock>("PaletteName").Text=Visuals.Palettes[prefs.Palette][0];
            var zoom = B<ScaleTransform>("BadgeZoom");
            zoom.ScaleX = zoom.ScaleY = Zoom;
            double baseWidth = !windows ? (credits ? 112 : 68) : prefs.Format == 1 ? 44 :
                (two ? 106 : 110) - (prefs.Format == 2 ? 39 : 0) - (prefs.Shows("Labels") ? 0 : 20);
            badge.Width = Math.Ceiling(baseWidth * Zoom);
            P<System.Windows.Shapes.Rectangle>("BadgePreview").Width=badge.Width;
            SetLine(1, preferSecond ? s : p, preferSecond ? 2 : 1, !two);
            B<Grid>("Line2").ShowPart(two);
            if (two) SetLine(2, s, 2, false);
            string summary = "剩余额度";
            if (barP != null) summary += "\n" + QuotaRow.Duration(p, 1, false) + "剩余  " + QuotaRow.Percent(p, false);
            if (barS != null) summary += "\n" + QuotaRow.Duration(s, 2, false) + "剩余  " + QuotaRow.Percent(s, false);
            if (credits && (!windows || prefs.Shows("Credits"))) summary += "\n点数  " + data.Credits;
            if (data?.Notice != null) summary += "\n" + data.Notice;
            if (!ok) summary += "\n" + (data?.Error ?? "正在获取额度…");
            string timestamp = ok ? data.UpdatedUtc.ToLocalTime().ToString(
                data.UpdatedUtc.ToLocalTime().Date == DateTime.Today ? "HH:mm:ss" : "M/d HH:mm") : "";
            if (local) summary += "\n本地记录  " + timestamp;
            if (!Equals(AutomationProperties.GetName(surface), summary))
            {

                AutomationProperties.SetName(surface, summary);
            }
            surface.ToolTip = prefs.Shows("Tooltip") ? summary : null;
            P<Border>("PlanBox").ShowPart(prefs.Shows("Plan") && !String.IsNullOrEmpty(data?.Plan));
            P<TextBlock>("Plan").Text = data?.Plan ?? "";
            P<TextBlock>("Plan").ToolTip = data?.Plan;
            P<Border>("MessageBox").ShowPart(!ok || data?.Notice != null);
            P<TextBlock>("Message").Text = signingIn ? "请在浏览器中完成登录，完成后额度会自动更新。" :
                data?.Notice ?? (busy ? "正在连接 Codex，首次启动需要准备组件…" : data?.Error ?? "正在连接 Codex…");
            P<Button>("Login").ShowPart(data?.NeedsLogin == true && !signingIn);
            P<Button>("Login").IsEnabled = !busy;
            bool showUsage = prefs.Shows("Usage") && data?.NeedsLogin != true;
            P<Button>("Usage").ShowPart(showUsage);
            P<TextBlock>("Status").ShowPart(prefs.Shows("Status"));
            P<Grid>("Footer").ShowPart(prefs.Shows("Status") || showUsage);
            bool Visible(QuotaWindow w,int index) => w != null && prefs.Shows(
                (w.Minutes >= 1440 || (w.Minutes == 0 && index == 2)) ? "Week" : "Short");
            bool showP = Visible(p,1), showS = Visible(s,2);
            bool showBalance = prefs.Shows("Credits") && credits;
            P<Border>("QuotaBox").ShowPart(showP || showS || showBalance);
            P<ContentControl>("First").ShowPart(showP);
            P<ContentControl>("Second").ShowPart(showS);
            P<Border>("Divider").ShowPart(showP && showS);
            first.Configure(prefs);
            second.Configure(prefs);
            first.Render(p);
            second.Render(s);
            P<Border>("CreditBox").ShowPart(showBalance);
            P<Border>("CreditBox").BorderThickness = new Thickness(0, showP || showS ? 1 : 0, 0, 0);
            P<TextBlock>("Credits").Text = data?.Credits ?? "";
            var status = P<TextBlock>("Status");
            status.Text = signingIn ? "等待浏览器登录" : data?.NeedsLogin == true ? "尚未登录 ChatGPT" :
                          busy ? (local ? "本地记录 · 正在同步…" : "正在更新…") :
                          !ok ? "暂时无法更新" : local ? "本地记录 · " + timestamp : timestamp + " 已更新";
            status.ToolTip = local ? "实时查询不可用，显示最近一次本地记录，可能属于之前登录的账户。" :
                            data?.Source == "会话更新" ? "来自本机 Codex 最新会话额度记录" :
                            "收到新数据时自动更新，详情打开时每 15 秒核对账户额度";
            P<TextBlock>("ModeTitle").ShowPart(both);
            P<Border>("ModeGroup").ShowPart(both);
            P<RadioButton>("Mode1").Content = QuotaRow.Duration(p, 1, false);
            P<RadioButton>("Mode2").Content = QuotaRow.Duration(s, 2, false);
            P<RadioButton>("Mode1").IsEnabled = !ok || p != null;
            P<RadioButton>("Mode2").IsEnabled = !ok || s != null;
            Highlight();
        }

        void DrawRing(string name, QuotaWindow window, double radius)
        {
            var path = B<System.Windows.Shapes.Path>(name);
            bool available = window != null && !QuotaRow.Expired(window);
            var track = B<System.Windows.Shapes.Ellipse>(name + "Track");
            track.ShowPart(window != null);
            track.StrokeThickness = path.StrokeThickness = RingStroke;
            track.Width = track.Height = 2*radius + RingStroke;
            Canvas.SetLeft(track,16-track.Width/2);
            Canvas.SetTop(track,16-track.Height/2);
            bool low = available && window.IsLow;
            path.Stroke = track.Stroke = Visuals.Brush(name + (low ? "Low" : ""));
            track.Opacity = !available ? .07 : low ? .40 : .21;
            double fraction = available ? 1 - window.UsedPercent / 100 : 0;
            if (fraction <= 0) { path.Data = null; return; }
            if (fraction >= 1)
            {
                path.Data = new EllipseGeometry(new Point(16,16), radius, radius);
                return;
            }
            double angle = fraction * 2 * Math.PI;
            var end = new Point(16 + radius * Math.Sin(angle), 16 - radius * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var context = arc.Open())
            {
                context.BeginFigure(new Point(16,16-radius), false, false);
                context.ArcTo(end, new Size(radius,radius), 0, fraction > .5, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            path.Data = arc;
        }

        void SetLine(int line, QuotaWindow value, int index, bool large)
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
                ? (value.Minutes >= 1440 ? "WeeklyAlert" : "BarAlert") : "BarText");
        }
    }
}

