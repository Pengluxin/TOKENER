// Read only the shipped WPF resources. No Program.Main, Meter, preferences or data source.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

class SlideProbe
{
    static Window panel;
    static UniformGrid bar;
    static RadioButton[] buttons;
    static FieldInfo enabled;
    static int failed;
    static bool dark;
    static void Assert(bool ok,string name) {
        Console.WriteLine((ok?"PASS ":"FAIL ")+name);
        if (!ok) failed++;
    }
    static void Pick(int i) { buttons[i].IsChecked=true; }
    static bool Selected(int i) => buttons[i].IsChecked==true && buttons.Count(b=>b.IsChecked==true)==1;
    class Frame {
        public int ms;
        public double center;
        public int span;
        public BitmapSource image;
        public bool At(int i) => Math.Abs(center-i)<.065;
        public override string ToString() => ms+"ms="+center.ToString("0.00");
    }
    // Analyze central filled columns instead of private animation objects or element names.
    static Frame Snap(int ms=0) {
        panel.UpdateLayout();
        const double k=1.5;
        var p=bar.TranslatePoint(new Point(0,0),panel);
        int w=(int)Math.Round(k*bar.ActualWidth),h=(int)Math.Round(k*bar.ActualHeight);
        var tex=new RenderTargetBitmap((int)Math.Ceiling(k*panel.ActualWidth),(int)Math.Ceiling(k*panel.ActualHeight),96*k,96*k,PixelFormats.Pbgra32);
        tex.Render(panel);
        var img=new CroppedBitmap(tex,new Int32Rect((int)Math.Round(k*p.X),(int)Math.Round(k*p.Y),w,h));
        var buffer=new byte[w*h*4]; img.CopyPixels(buffer,w*4,0);
        int sum=0,count=0;
        for(int x=0;x<w;x++){
            int n=0;
            for(int y=h/5;y<h*4/5;y++) {
                if(y>=h*.29 && y<h*.71) continue;
                int offset=4*(x+y*w);
                if(buffer[offset+3]>150 && (dark?buffer[offset]>165:buffer[offset]<96)) n++;
            }
            if(n>h*.11){sum+=x;count++;}
        }
        return new Frame{image=img,ms=ms,span=count,center=count==0?-99:(sum/(double)count+.5)*buttons.Length/w-.5};
    }
    static void RunFor(int ms, Action<int> act=null) {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromMilliseconds(11)};
        var clock=Stopwatch.StartNew();
        timer.Tick+=(s,e)=>{
            int now=(int)clock.ElapsedMilliseconds;
            act?.Invoke(now);
            if(now>=ms) {timer.Stop();frame.Continue=false;}
        };
        timer.Start(); Dispatcher.PushFrame(frame);
    }
    static void Save(List<Frame> frames,string suffix) {
        var picks=Enumerable.Range(0,7).Select(i=>frames.OrderBy(f=>Math.Abs(f.center-i*4d/6)).First()).ToList();
        if (picks.Distinct().Count()<4) picks=Enumerable.Range(0,7).Select(i=>frames[i*(frames.Count-1)/6]).ToList();
        int w=picks[0].image.PixelWidth,h=picks[0].image.PixelHeight;
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()) {
            dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,w,(h+8)*picks.Count));
            for(int i=0;i<picks.Count;i++) dc.DrawImage(picks[i].image,new Rect(0,i*(h+8),w,h));
        }
        var target=new RenderTargetBitmap(w,(h+8)*picks.Count,96,96,PixelFormats.Pbgra32);target.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
        using(var file=File.Create(".dev/SlideProbe-"+suffix+".png")) png.Save(file);
    }
    static void Exercise(bool night) {
        dark=night;
        var resources=Application.Current.Resources;
        resources["Text"]=resources["Accent"]=dark?Brushes.White:Brushes.Black;
        resources["Surface"]=resources["OnAccent"]=dark?Brushes.Black:Brushes.White;
        resources["Hover"]=dark?Brushes.DarkSlateGray:Brushes.WhiteSmoke;
        enabled.SetValue(null,false); Pick(0); RunFor(100);
        var first=Snap();
        var label=dark?"dark":"light";
        Assert(first.At(0) && Selected(0),label+" initial position "+first);
        enabled.SetValue(null,true);
        var path=new List<Frame>{first};
        Pick(4);
        RunFor(440,t=>path.Add(Snap(t)));
        Save(path,label);
        Console.WriteLine("Centers "+string.Join(" ",path.Where((f,i)=>i==0 || i==path.Count-1 || Math.Abs(path[i-1].center-f.center)>.015)));
        Assert(path.Count(f=>f.center>.28 && f.center<3.72)>=2,label+" genuine intermediate frames");
        Assert(path.Zip(path.Skip(1),(a,b)=>a.center<=b.center+.09).All(x=>x),label+" forward movement");
        Assert(path.All(f=>f.span>=first.span*.70 && f.span<=first.span*1.32),label+" continuous filled area");
        Assert(path.Last().At(4) && Selected(4),label+" selected tab at destination");
        Pick(0); RunFor(50); var before=Snap(); Pick(3); var after=Snap();
        Console.WriteLine("Retarget "+before+" -> "+after);
        Assert(Math.Abs(before.center-after.center)<.4,label+" reverse motion retargeted without a jump");
        RunFor(42); Pick(1); RunFor(25); Pick(2); RunFor(440);
        Assert(Snap().At(2) && Selected(2),label+" rapid switches settle at last selection");
        enabled.SetValue(null,false); Pick(0);
        Assert(Snap().At(0) && Selected(0),label+" no-motion selection immediate");
    }
    static void CheckControls() {
        // Exercise a tab whose controls had no template at startup.
        var primary=(StackPanel)panel.FindName("BarOptions");
        var alerts=(StackPanel)panel.FindName("AlertOptions");
        var toggle=(CheckBox)panel.FindName("AlertLow");
        enabled.SetValue(null,false);
        toggle.IsChecked=true;
        primary.Visibility=Visibility.Collapsed;
        alerts.Visibility=Visibility.Visible;
        panel.UpdateLayout();
        RunFor(60);
        var rail=(FrameworkElement)toggle.Template.FindName("Rail",toggle);
        var knob=(FrameworkElement)toggle.Template.FindName("Handle",toggle);
        double X() => knob.TranslatePoint(new Point(0,0),rail).X;
        double right=rail.ActualWidth-knob.ActualWidth-3;
        Assert(Math.Abs(X()-right)<1,"newly visible checked switch starts on the right");
        toggle.IsChecked=false;
        panel.UpdateLayout();
        Assert(Math.Abs(X()-3)<1,"switch off without animation is immediate");
        enabled.SetValue(null,true);
        toggle.IsChecked=true;
        RunFor(36);
        double before=X();
        toggle.IsChecked=false;
        panel.UpdateLayout();
        Assert(!SystemParameters.ClientAreaAnimation || Math.Abs(before-X())<=2,"switch reverses from current position");
        RunFor(245);
        Assert(Math.Abs(X()-3)<1 && knob.Opacity==1,"switch settles without fading");
        alerts.Visibility=Visibility.Collapsed;
        primary.Visibility=Visibility.Visible;

        var sync=(FrameworkElement)panel.FindName("SyncPage");
        var refresh=(Button)panel.FindName("SyncNow");
        sync.Visibility=Visibility.Visible;
        panel.UpdateLayout();
        refresh.IsEnabled=false;
        RunFor(75);
        var rotation=(RotateTransform)refresh.RenderTransform;
        Assert(rotation.HasAnimatedProperties==SystemParameters.ClientAreaAnimation,"visible refresh follows Windows animation setting");
        sync.Visibility=Visibility.Collapsed;
        Assert(!rotation.HasAnimatedProperties,"hidden refresh stops animating");
        refresh.IsEnabled=true;
    }
    static void CheckPlanner() {
        ((FrameworkElement)panel.FindName("Preferences")).Visibility=Visibility.Collapsed;
        ((FrameworkElement)panel.FindName("PlannerPage")).Visibility=Visibility.Visible;
        enabled.SetValue(null,true);
        RunFor(100);
        foreach (string name in new[]{"PlanTime","PlanReserve","PlanSpeed","ReplayRanges","PetSize"}) {
            if (name=="ReplayRanges") {
                ((FrameworkElement)panel.FindName("PlannerPage")).Visibility=Visibility.Collapsed;
                ((FrameworkElement)panel.FindName("ReplayPage")).Visibility=Visibility.Visible;
                RunFor(100);
            }
            if (name=="PetSize") {
                ((FrameworkElement)panel.FindName("ReplayPage")).Visibility=Visibility.Collapsed;
                ((FrameworkElement)panel.FindName("Preferences")).Visibility=Visibility.Visible;
                ((FrameworkElement)panel.FindName("BarOptions")).Visibility=Visibility.Collapsed;
                ((FrameworkElement)panel.FindName("AlertOptions")).Visibility=Visibility.Collapsed;
                ((FrameworkElement)panel.FindName("PetOptions")).Visibility=Visibility.Visible;
                RunFor(100);
            }
            bar=(UniformGrid)panel.FindName(name);
            buttons=bar.Children.OfType<RadioButton>().ToArray();
            bool animate=SystemParameters.ClientAreaAnimation;
            enabled.SetValue(null,false);
            Pick(0);RunFor(50);
            var start=Snap();
            Assert(start.At(0) && Selected(0),name+" starts at first option");
            enabled.SetValue(null,true);
            var frames=new List<Frame>();
            int end=buttons.Length-1;
            Pick(end);
            RunFor(410,t=>frames.Add(Snap(t)));
            Assert(!animate || frames.Any(f=>f.center>.14 && f.center<end-.14),name+" has visible intermediate position");
            Assert(Selected(end) && frames.Last().At(end),name+" settles on selected option");
            enabled.SetValue(null,false);
            Pick(1);
            Assert(Selected(1) && Snap().At(1),name+" immediate when animation is off");
        }
    }
    [STAThread] static int Main(string[] args) {
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try {
            var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var visuals=assembly.GetType("TOKENER.Visuals",true);
            var motion=assembly.GetType("TOKENER.Motion",true);
            const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
            visuals.GetMethod("Initialize",flags).Invoke(null,null);
            panel=(Window)visuals.GetMethod("Load",flags).MakeGenericMethod(typeof(Window)).Invoke(null,new object[]{"Panel.xaml"});
            enabled=motion.GetField("Enabled",flags);enabled.SetValue(null,true);
            motion.GetMethod("Wire",flags).Invoke(null,new object[]{panel});
            ((FrameworkElement)panel.FindName("Details")).Visibility=Visibility.Collapsed;
            ((FrameworkElement)panel.FindName("Preferences")).Visibility=Visibility.Visible;
            bar=(UniformGrid)panel.FindName("Sections");
            buttons=bar.Children.OfType<RadioButton>().ToArray();
            panel.ShowActivated=false; panel.Topmost=false;panel.ShowInTaskbar=false;
            panel.WindowStartupLocation=WindowStartupLocation.Manual;
            panel.Left=SystemParameters.VirtualScreenLeft-8000;
            panel.Top=SystemParameters.VirtualScreenTop-8000;
            panel.Show(); RunFor(130);
            Console.WriteLine("Production "+assembly.GetName().Version+" / Windows animation "+SystemParameters.ClientAreaAnimation);
            if(!bar.IsVisible || bar.ActualWidth<100 || buttons.Length!=6 || buttons[4].Name!="TabPet" || buttons[5].Name!="TabGeneral") throw new Exception("No tab bar");
            CheckControls();
            if(!SystemParameters.ClientAreaAnimation) {
                Pick(4);
                Assert(Snap().At(4) && Selected(4),"Windows reduced motion selects immediately");
                CheckPlanner();
                return failed==0?0:1;
            }
            Exercise(false);Exercise(true);
            CheckPlanner();
            return failed==0?0:1;
        } catch(Exception ex) {Console.Error.WriteLine(ex); return 2;}
        finally { if(panel!=null) panel.Close();app.Shutdown(); }
    }
}


