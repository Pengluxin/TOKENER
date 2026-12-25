using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TOKENER;
using static ProductTests;

namespace TOKENER
{
    internal static partial class PetArt
    {
        internal static long CachedBytes => frames.Where(f=>f!=null).Sum(f=>4L*f.PixelWidth*f.PixelHeight);
    }
}

internal static class PetTests
{
    internal static void Run()
    {
        TestReadings();
        TestMoves();
        TestTouch();
        TestMixedDpi();
        TestFrameDelay();
        TestFlyouts();
        TestCommands();
        TestClips();
        TestMenu();
        TestView();
        TestFrameCache();
    }

    static void TestMixedDpi()
    {
        var grip=new PetGrip(new Point(1918,600),0);
        grip.Rebase(.5);
        grip.Move(new Point(961,300),.03);
        Check(!grip.Lifted && grip.Tilt==0,"four physical pixels at a DPI boundary are still a tap");
        grip.Move(new Point(961,300),.21);
        for(int i=0;i<3;i++)
        {
            grip.Rebase(2);
            grip.Move(new Point(1918,600),.27+i*.1);
            grip.Rebase(.5);
            grip.Move(new Point(961,300),.32+i*.1);
        }
        Check(grip.Lifted && grip.ShakenUntil==0 && Math.Abs(grip.Tilt)<2,
            "crossing a mixed-DPI seam repeatedly does not fling or shake the pet");
        grip.Move(new Point(1030,300),.61);
        grip.Move(new Point(970,300),.68);
        grip.Move(new Point(1040,300),.75);
        Check(grip.ShakenUntil>.75,"deliberate shaking still works after changing monitors");
    }

    static void TestFrameDelay()
    {
        var idle=new PetLife(new Rect(0,0,1200,800),196,new Random(1));
        int wakes=0,blinks=0;
        while (idle.Time<60 && wakes<60)
        {
            idle.Step(idle.Time+DesktopPet.FrameDelay(idle)/1000d,null,true);
            if (idle.Action==PetAction.Blink) blinks++;
            wakes++;
        }
        Check(idle.Time>=60 && wakes<45 && blinks>=9 && blinks<=21,
            "one minute of hover waits for blinks without continuous redraws");
        if (idle.Action==PetAction.Blink) idle.Step(idle.Time+.16,null,true);
        Check(idle.MoveDue,"hover defers an overdue gesture");
        idle.Step(idle.Time+.08,null,false);
        Check(idle.Action!=PetAction.Stand && idle.Action!=PetAction.Blink,"leaving releases the gesture");
        idle.Perform(PetAction.Stand);
        idle.Remind("quota",idle.X+260);
        Check(idle.Reporting && DesktopPet.FrameDelay(idle)==16,"reminders wake a stationary pet immediately");

        var pet=new PetLife(new Rect(0,0,1200,800),196,new Random(2));
        pet.Perform(PetAction.Read);
        var frames=new HashSet<int>();
        int ticks=0;
        while (pet.Performing && ticks<200)
        {
            frames.Add(PetArt.Pose(pet.Action,pet.Phase,true));
            pet.Step(pet.Time+DesktopPet.FrameDelay(pet)/1000d,null,false);
            ticks++;
        }
        Check(!pet.Performing && ticks<40 && frames.Count==4,
            "reading skips duplicate exposures without losing a pose or delaying completion");
        pet.Perform(PetAction.Fly);
        Check(DesktopPet.FrameDelay(pet)==16,"travel uses a short movement interval");
        pet.Animate=false;
        Check(DesktopPet.FrameDelay(pet)==250,"reduced motion uses a low-frequency timer");
        pet.Press(new Point(pet.X,pet.Y));
        Check(DesktopPet.FrameDelay(pet)==16,"drag remains responsive without animations");
        pet.Release();
    }

    static void TestFrameCache()
    {
        PetArt.ClearCache();
        var standby=PetArt.Frame(0);
        Check(PetArt.CachedBytes==4L*standby.PixelWidth*standby.PixelHeight,"a single pose does not load its sheet");
        foreach (int id in new[]{1,12,13,14,15}) PetArt.Frame(id);
        Check(PetArt.CachedBytes<3*1024*1024,"greeting and standby stay under three MiB of decoded pixels");
        var first=PetArt.Frame(32);
        var recent=PetArt.Frame(44);
        Check(PetArt.Frame(35)!=null && PetArt.Frame(32)==first,"two simultaneous clips retain their current drawings");
        PetArt.Frame(56);
        Check(PetArt.Frame(32)==first && PetArt.Frame(44)!=recent && recent.IsFrozen,
            "least recently used clip is released without changing an in-use frame");
        long peak=0;
        for (int i=0;i<116;i++)
        {
            PetArt.Frame(i);
            peak=Math.Max(peak,PetArt.CachedBytes);
        }
        Check(peak<10*1024*1024,"browsing all poses stays under ten MiB of cached pixels");
        Check(PetArt.Frame(0)==standby && PetArt.Frame(32)!=first,"base poses stay hot when browsing all moves");
        PetArt.ClearCache();
        Check(PetArt.Frame(0)!=standby,"closing the pet releases cached base poses");
        PetArt.ClearCache();
    }

    static void TestReadings()
    {
        var prefs=new Preferences();
        var watch=new PetRings();
        DateTime now=DateTime.UtcNow;
        var a=new QuotaWindow{ UsedPercent=13, Minutes=300,ResetUtc=now.AddHours(3) };
        var b=new QuotaWindow{ UsedPercent=78, Minutes=10080,ResetUtc=now.AddDays(2) };
        var q=new QuotaSnapshot{ Source="Codex",Plan="Plus",Scope="test",UpdatedUtc=now };
        void See(bool silent=false) => watch.Observe(q,a,b,false,prefs,now,silent);
        string Read() => watch.Take(now);
        See();
        Check(Read()==null,"pet does not warn on first reading");
        a.UsedPercent+=2;
        b.UsedPercent++;
        See(); See();
        string both=Read();
        Check(both.Contains("外环") && both.Contains("85%") && both.Contains("内环") &&
            both.Contains("21%") && Read()==null,"pet combines two drops and deduplicates rendering");
        Check(watch.StillCurrent(both,now) && !watch.StillCurrent(both,now.AddHours(4)),
            "a reset makes the active bubble stale");
        a.UsedPercent=18; b.UsedPercent=99;
        See();
        var pair=watch.TakeLines(now);
        Check(pair.Length==2 && !pair[0].Inner && !pair[0].Low && pair[0].Amount=="82%" &&
            pair[1].Inner && pair[1].Low && pair[1].Tint=="LongLow" && pair[1].Amount=="1%" &&
            watch.StillCurrent(PetLine.Format(pair),now) && watch.TakeLines(now)==null,
            "structured rows preserve order, warning tint and live reading identity");
        b.UsedPercent=79; See();
        prefs.PetInner=false;
        b.UsedPercent++;
        See();
        Check(Read()==null,"inner ring disabled");
        prefs.PetInner=true; prefs.PetOuter=false;
        See();
        a.UsedPercent++;
        b.UsedPercent++;
        See();
        string inner=Read();
        Check(inner.Contains("内环") && !inner.Contains("外环"),"outer ring disabled independently");
        prefs.PetOuter=true;
        See();
        a.ResetUtc=now.AddHours(4);
        a.UsedPercent++;
        See();
        Check(Read()==null,"new quota period never compared");
        b.UsedPercent=10;
        See();
        Check(Read()==null,"recovery is not a drop");
        q.Scope="other";
        a.UsedPercent+=30;
        See();
        Check(Read()==null,"pet isolates account changes");
        a.UsedPercent++;
        See(true); See();
        Check(Read()==null,"quiet drop is not replayed");
        q.UpdatedUtc=now.AddMinutes(-5);
        b.UsedPercent=50; See();
        Check(Read()==null,"out of order reading ignored");
        q.UpdatedUtc=now;
        q.Source="本地记录";
        See();
        q.Source="Codex";
        See();
        Check(Read()==null,"offline fallback never generates a warning");
        q.Source="会话更新";
        a.UsedPercent++;
        See();
        Check(Read().Contains("外环"),"live session update uses same ring logic");
        a.UsedPercent++;
        See();
        Check(watch.Take(now.AddMinutes(2))==null,"delayed warning expires");
        a.UsedPercent++;
        See(); q.NeedsLogin=true; See();
        Check(Read()==null,"sign out forgets pending message");
        q.NeedsLogin=false;
        var month=new QuotaWindow { Minutes=43200,UsedPercent=10 };
        void Month(DateTime t)=>watch.Observe(q,a,month,true,prefs,t,false);
        Month(now);
        month.UsedPercent=12; Month(now);
        Check(Read().Contains("本月估算还剩 88%"),"single period monthly estimate can trigger");
        prefs.MonthlyGoal=2000;month.UsedPercent=35;Month(now);
        Check(Read()==null,"editing budget does not look like spending");
        month.UsedPercent=36; Month(now);
        Check(Read().Contains("本月预算"),"custom monthly budget named accurately");
        month.UsedPercent=48;Month(now.AddMonths(1));
        Check(watch.Take(now.AddMonths(1))==null,"month rollover isolated");
        prefs.Presenting=true;Month(now);prefs.Presenting=false;Month(now);
        Check(Read()==null,"no report after presentation");
        prefs.PetEnabled=false; a.UsedPercent++; See();
        Check(Read()==null,"no alerts with hidden pet");
    }

    static void TestFlyouts()
    {
        var area=new Rect(0,0,1280,720);
        var panel=new Rect(800,156,428,564);
        var banner=new Rect(470,600,330,120);
        var feet=new Point(1100,716);
        var speech=new Size(254,64);
        Point Show(Point pt,Rect a,Rect b) => pt+DesktopPet.Offset(area,pt,196,speech,a,b,1);
        Point aside=Show(feet,panel,Rect.Empty);
        Check(aside.Y==feet.Y && aside.X+127<panel.Left && aside.X>panel.Left-160,
            "pet moves beside details and leaves room for the bubble");
        Check(Show(feet,Rect.Empty,Rect.Empty)==feet && Show(aside,panel,Rect.Empty)==aside,
            "pet restores when closed and stays put outside the panel");
        Check(Show(feet,panel,banner).X+127<banner.Left,"pet clears both details and banner");
        var left=new Rect(0,156,428,564);
        Check(Show(new Point(220,716),left,Rect.Empty).X-127>left.Right,"pet uses free space on right");
        var secondary=new Rect(-1280,0,1280,720);
        var remote=new Point(-180,716);
        var scaled=panel;
        scaled.Offset(-1280,0);
        scaled.Scale(1.5,1.5);
        Vector Shift(Rect r) => DesktopPet.Offset(secondary,remote,196,speech,r,Rect.Empty,1.5);
        Check(Shift(panel)==new Vector() && Shift(scaled)==aside-feet,
            "pet avoids only same-screen windows at 150 percent and negative origin");
        var narrow=new Rect(0,0,640,980);
        var low=new Rect(120,416,428,564);
        var origin=new Point(330,976);
        Point above=origin+DesktopPet.Offset(narrow,origin,258,speech,low,Rect.Empty,1);
        Check(above.Y<low.Top && above.Y>258+speech.Height && above.X==origin.X,
            "pet stays above details on narrow portrait screen");
        var p=new PetLife(area,196,new Random(40));
        p.Fit(area,196,feet.X);
        Point hand=aside-new Vector(0,125);
        p.Press(hand,aside-feet);
        p.Step(.04,hand,false);
        Check(!p.Dragging && p.X==feet.X,"pet keeps the original spot during a tap beside details");
        p.Step(.1,hand-new Vector(20,0),false);
        Check(p.Dragging && p.X==aside.X-20,"pet follows the pointer from its visible position");
    }

    static void TestMoves()
    {
        var area=new Rect(0,0,1280,760);
        var p=new PetLife(area,196,new Random(40));
        var hand=new Point(p.X,p.Y-155);
        p.Press(hand);
        p.Step(.05,hand,false);p.Release();
        Check(p.Action==PetAction.Smile && p.Text!=null,"tap is a smile");
        p.Press(hand);
        p.Step(.30,hand,false);
        Check(p.Action==PetAction.Lift && p.Held,"long press lifts without travel");
        p.Step(.35,hand+new Vector(130,-210),false);
        p.Step(.41,hand+new Vector(210,-235),false);
        Check(p.Action==PetAction.Lift && p.Y<p.Floor-175,"ordinary drag does not shake");
        p.Step(.49,hand+new Vector(100,-235),false);
        p.Step(.57,hand+new Vector(180,-235),false);
        Check(p.Action==PetAction.Shake && p.Text.Contains("晕"),"rapid reversals shake");
        p.Release();
        Check(!p.Held && p.Action==PetAction.Fall,"release starts fall");
        for(int i=1;i<=20;i++)p.Step(.57+i*.03,null,false);
        Check(p.Action==PetAction.Land && p.Y==p.Floor,"gravity settles at desktop floor");
        p.Step(2,null,false);
        var home=p.X;
        p.Remind("测试",1120);
        Check(p.Action==PetAction.Fly,"fly toward live badge");
        p.Step(4,null,false);
        Check(p.Action==PetAction.Point && p.X<p.Target && p.Facing==1 && p.Text=="测试","right pointing and bubble");
        p.Step(10,null,false);p.Step(12,null,false);
        Check(Math.Abs(p.X-home)<1 && !p.Reporting && p.Text==null,"go home after pointing");
        p.Animate=false;
        p.Remind("测试",54);
        Check(p.Action==PetAction.Point && p.Facing==-1 && p.X>p.Target,"left target in reduced motion");
        p.Dismiss();
        p.Remind("仅气泡",null);
        Check(!p.Target.HasValue && p.Text=="仅气泡" && p.Action!=PetAction.Point,"hidden badge fallback");
        p.CancelReport(true);
        p.Step(100,null,false);
        Check(p.X==home && p.Text==null,"muting dismisses speech");
        p.Fit(new Rect(-1920,0,1920,1040),258,-540);
        p.Animate=true;
        var poses=new HashSet<PetAction>();
        bool inside=true;
        for(int i=1;i<=30000;i++)
        {
            p.Step(100+i*.033,null,false);
            poses.Add(p.Action);
            inside&=p.X<0 && p.X>-1920 && p.Y<=p.Floor && p.Y>=p.Area.Top+p.Size;
        }
        Check(inside && poses.Contains(PetAction.Walk) && poses.Contains(PetAction.Sleep) &&
            poses.Contains(PetAction.Fly) && poses.Contains(PetAction.Stretch) && poses.Contains(PetAction.Wave) &&
            poses.Contains(PetAction.Blink) && poses.Contains(PetAction.Bow),"autonomous moves remain inside negative-coordinate monitor");
        p.Roam=false;
        p.Fit(area,148,440);
        for(int i=1;i<=5000;i++)p.Step(1090+i*.04,null,false);
        p.Step(p.Time+15,null,true);
        Check(p.X==440 && p.Y==p.Floor,"roaming can be disabled");
    }

    static void TestTouch()
    {
        var area=new Rect(0,0,1280,760);
        var pet=new PetLife(area,196,new Random(27));
        void Tick(double dt,Point? hand=null) => pet.Step(pet.Time+dt,hand,false);
        Point Hand() => new Point(pet.X,pet.Y-142);
        void Tap(bool twice=false)
        {
            var hand=Hand();
            pet.Press(hand,doubleTap:twice);
            Tick(.045,hand);
            pet.Release();
        }
        pet.Perform(PetAction.Sleep);
        Tap();
        Check(pet.Action==PetAction.Smile && pet.Text.Contains("醒"),"tapping a sleeping pet wakes her");
        bool fresh=true;
        for (int i=0;i<24;i++)
        {
            string before=pet.Text;
            Tap();
            fresh&=pet.Text!=before && pet.SpeechLeft>2;
        }
        Check(fresh,"single taps vary their replies without consecutive repeats");
        Tap(true);
        Check(pet.Action==PetAction.Heart && pet.Text!=null && pet.Performing,"double tap starts one heart performance");
        var origin=Hand();
        pet.Press(origin,doubleTap:true);
        Tick(.2,origin);
        Tick(.12,origin+new Vector(90,-220));
        double angle=pet.Angle;
        Check(pet.Dragging && angle>1 && pet.Action==PetAction.Lift,"drag wins over double tap and trails the pointer");
        pet.Release();
        Check(pet.Action==PetAction.Fall && pet.Angle==angle,"dropping preserves release tilt");
        Tick(.25);
        Check(Math.Abs(pet.Angle)<Math.Abs(angle)*.2 && pet.Y<pet.Floor,"tilt settles smoothly during descent");
        Tick(.32); Tick(.55);
        Check(pet.Angle==0 && pet.Y==pet.Floor && pet.Action==PetAction.Stand,"drag leaves no pending double tap");

        double home=pet.X;
        pet.Remind("提醒",180);
        Tick(2);
        double here=pet.X;
        pet.Dismiss();
        Check(!pet.Reporting && pet.Target==null && pet.Text==null && pet.Action==PetAction.Fly &&
            pet.X==here && pet.Facing==1,"dismissing removes data immediately and starts the return in place");
        Tick(.4);
        Check(pet.X>here && pet.X<home && pet.Y<pet.Floor,"return flies toward the original spot");
        Tick(1.5);
        Check(pet.X==home && pet.Y==pet.Floor,"dismissed flight reaches its remembered home");
        pet.Remind("提醒",140);
        Tick(.5);
        double air=pet.Y;
        pet.Press(Hand());
        Check(pet.Y==air && air<pet.Floor && !pet.Reporting,"catching a flying pet does not teleport to the floor");
        pet.Release();
        Tick(.6);
        Check(pet.Action==PetAction.Smile && pet.Y==pet.Floor,"in-flight tap gets a response upon landing");
        pet.Fit(new Rect(-1280,-720,1280,720),258,-320);
        pet.Press(Hand());
        Tick(.08,new Point(-500,-990));
        Check(pet.Y-pet.Size*1.16-60>=pet.Area.Top && pet.Y<=pet.Floor,
            "dragging to the top of a secondary screen reserves space for the bubble");
        pet.Release();
        Tick(1.3);
        pet.Fit(area,196,600);
        pet.Animate=false;
        Tap(true);
        Check(pet.Action==PetAction.Heart && pet.Y==pet.Floor && pet.Angle==0,"reduced motion still accepts a double tap");
        pet.Remind("测试",1060);
        here=pet.X;
        pet.Dismiss();
        Check(pet.X!=here && pet.Action==PetAction.Stand && pet.Text==null,"dismissal respects reduced motion");
        foreach (int side in new[]{-1,1})
        {
            var p=new PetLife(area,196,new Random(71));
            p.Fit(area,196,side<0 ? 0 : area.Right);
            var hand=new Point(p.X,p.Y-134);
            p.Press(hand);
            p.Step(.2,hand,false);
            p.Step(.32,hand+new Vector(side*122,-80),false);
            double inward=p.Angle*side;
            p.Step(.49,hand+new Vector(side*3,-80),false);
            Check(inward>2 && Math.Abs(p.Angle)<.01,"near screen edge "+side+" keep grip stable while swinging inward");
        }
        double Walk(int frames)
        {
            var p=new PetLife(area,196,new Random(26));
            p.Perform(PetAction.Walk);
            for (int i=1;i<=frames;i++) p.Step(1.8*i/frames,null,false);
            return p.X;
        }
        Check(Math.Abs(Walk(3)-Walk(108))<.001,"walk distance is independent of render cadence");
    }

    static void TestCommands()
    {
        var area=new Rect(-1280,0,1280,740);
        var pet=new PetLife(area,196,new Random(54)) { Roam=false };
        void Advance(int frames)
        {
            for (int i=0;i<frames;i++) pet.Step(pet.Time+.03,null,true);
        }
        pet.Fit(area,196,-92);
        double start=pet.X;
        pet.Perform(PetAction.Walk);
        Advance(20);
        Check(pet.Performing && pet.X<start-50 && !pet.Roam,
            "requested walk turns away from edge, ignores hover and preserves roam preference");
        start=pet.X;
        pet.Perform(PetAction.Fly);
        Advance(13);
        Check(pet.Action==PetAction.Fly && pet.Y<pet.Floor-20 && pet.X!=start,"requested flight crosses the desktop");
        pet.Perform(PetAction.Stand);
        Check(pet.Y==pet.Floor && pet.Action==PetAction.Stand,"stand stops flight immediately");
        foreach (var action in new[]{PetAction.Lift,PetAction.Shake,PetAction.Fall})
        {
            pet.Perform(action);
            Advance(8);
            bool aloft=!pet.Held && pet.Y<pet.Floor-15 && pet.Action==action;
            bool landed=false;
            for (int i=0;i<120;i++) { Advance(1); landed|=pet.Action==PetAction.Land; }
            Check(aloft && landed && !pet.Performing && pet.Y==pet.Floor,action+" command lands without mouse capture");
        }
        pet.Remind("旧提醒",-1140);
        pet.Perform(PetAction.Stretch);
        Check(!pet.Reporting && pet.Text==null && pet.Target==null,"manual action clears stale reminder");
        pet.Remind("新提醒",-1110);
        Check(!pet.Performing && pet.Reporting,"fresh reminder supersedes a manual action");
        pet.Perform(PetAction.Shake);
        Advance(10);
        var hand=new Point(pet.X,pet.Y-100);
        pet.Press(hand);
        pet.Perform(PetAction.Sleep);
        pet.Step(pet.Time+.3,hand,false);
        Check(pet.Held && !pet.Performing && pet.Action==PetAction.Lift,"real drag has priority over menu actions");
        pet.Release();
        Advance(40);
        foreach (bool animate in new[]{true,false})
        {
            pet.Animate=animate;
            bool valid=true;
            var poses=new HashSet<int>();
            foreach (PetAction action in Enum.GetValues(typeof(PetAction)))
            {
                double here=pet.X;
                pet.Perform(action);
                Advance(5);
                valid&=pet.Action==action && !pet.Held && !pet.Reporting;
                if (!animate) {
                    int frame=PetArt.Pose(action,pet.Phase,false);
                    valid&=poses.Add(frame) && frame==PetArt.Pose(action,pet.Phase+.32,false) &&
                        pet.X==here && pet.Y==pet.Floor;
                }
                Advance(240);
                valid&=!pet.Performing && pet.Action==PetAction.Stand && pet.Y==pet.Floor;
            }
            Check(valid,animate ? "all requested actions resolve and return to idle" :
                "reduced motion gives each command a distinct stationary pose");
        }
    }

    static void TestClips()
    {
        Check(PetMoves.Actions.Length==35 && PetArt.Clips.Length==21,"21 new performances and 35 total actions");
        var drawings=new HashSet<int>();
        var preview=new Image { Height=100,Width=92 };
        foreach (var clip in PetArt.Clips)
        {
            var ids=new HashSet<int>();
            var sources=new HashSet<ImageSource>();
            for(int i=0;i<80;i++)
            {
                double time=clip.Duration*i/80;
                int id=PetArt.Pose(clip.Action,time,true);
                ids.Add(id);
                drawings.Add(id);
                PetMoves.Preview(preview,clip.Action,time,true);
                sources.Add(preview.Source);
            }
            PetMoves.Preview(preview,clip.Action,0,false);
            Check(ids.Count==4 && sources.Count>=4 && ids.Contains(PetArt.Pose(clip.Action,0,false)) &&
                preview.RenderTransform==Transform.Identity && preview.Source==PetArt.Frame(PetArt.Pose(clip.Action,0,false)),
                clip.Name+" uses its four drawings and a still preview");
        }
        Check(drawings.SetEquals(Enumerable.Range(32,84)),"new actions have independent sprite rows");
        var pet=new PetLife(new Rect(0,0,1280,720),196,new Random(8)) { Roam=false };
        double x=pet.X;
        var seen=new HashSet<PetAction>();
        for(int i=0;i<26;i++)
        {
            pet.Step(pet.Time+20,null,false);
            seen.Add(pet.Action);
            pet.Step(pet.Time+14,null,true);
        }
        Check(seen.Count==26 && PetArt.Clips.All(c=>seen.Contains(c.Action)) && pet.X==x,
            "each new idle gesture appears once per cycle without roaming");
        pet.Perform(PetAction.Jump);
        pet.Step(pet.Time+.5*PetArt.Duration(PetAction.Jump),null,true);
        Check(pet.Y<pet.Floor-30 && pet.X==x,"jump rises in place");
        pet.Step(pet.Time+.4*PetArt.Duration(PetAction.Jump),null,true);
        Check(pet.Action==PetAction.Land && pet.Y==pet.Floor,"jump lands on the same floor");
        pet.Perform(PetAction.Tea);
        Check(!String.IsNullOrEmpty(pet.Text),"manual tea break shows a speech bubble");
        pet.Remind("额度提醒",900);
        pet.Step(pet.Time+2,null,false);
        Check(pet.Reporting && !pet.Performing && pet.Text=="额度提醒","a report replaces the tea bubble");
    }

    static void TestMenu()
    {
        var chosen=new List<PetAction>();
        int settings=0;
        var picker=new PetMenu(chosen.Add,()=>settings++,paused=>{});
        var menu=picker.Panel;
        menu.Measure(new Size(720,600));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        var tiles=menu.Items.Cast<MenuItem>().ToArray();
        int count=PetMoves.Actions.Length;
        Check(menu.ActualHeight<=560 && menu.ActualWidth<=460 && tiles.Length==count+1 &&
            tiles.All(tile=>tile.ActualWidth>=60 && tile.ActualHeight>=72),
            "action menu has 36 accessible click targets");
        var thumbnails=tiles.Take(count).Select(tile=>(BitmapSource)((Image)((StackPanel)tile.Header).Children[0]).Source).ToArray();
        bool HasArt(BitmapSource thumb)
        {
            if (!thumb.IsFrozen || thumb.PixelWidth!=PetArt.ThumbWidth || thumb.PixelHeight!=PetArt.ThumbHeight) return false;
            var pixels=new byte[thumb.PixelWidth*thumb.PixelHeight*4];
            thumb.CopyPixels(pixels,thumb.PixelWidth*4,0);
            int solid=0;
            for (int i=3;i<pixels.Length;i+=4) if (pixels[i]>128) solid++;
            return solid>500 && solid<pixels.Length/4;
        }
        Check(thumbnails.Distinct().Count()==count && thumbnails.All(HasArt),
            "all 35 menu previews use lightweight transparent artwork");
        var labels=tiles.Select(tile=>System.Windows.Automation.AutomationProperties.GetName(tile)).ToArray();
        Check(labels.Distinct().Count()==tiles.Length && labels.All(s=>!String.IsNullOrEmpty(s)) &&
            labels[count]=="随机动作","all menu actions named for automation");
        foreach (var tile in tiles.Take(count))
            tile.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(chosen.SequenceEqual(PetMoves.Actions) &&
            chosen.Distinct().Count()==Enum.GetValues(typeof(PetAction)).Length,
            "each menu item dispatches its own action exactly once");
        for (int i=0;i<32;i++) tiles[count].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(chosen.Count==count+32 && chosen.Skip(count).All(a=>a!=PetAction.Stand && a!=PetAction.Point) &&
            chosen.Skip(count+1).Select((action,i)=>action!=chosen[count+i]).All(different=>different),
            "shuffle avoids consecutive repeats and never simulates a quota alert");
        ((Button)menu.Template.FindName("Settings",menu)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(settings==1 && chosen.Count==count+32,"settings button does not trigger a performance");
        var target=new Size(154,200);
        var picks=PetMenu.Place(menu.DesiredSize,target,new Point());
        Check(picks[0].Point.X>=target.Width && picks[1].Point.X+menu.ActualWidth<=0 &&
            picks[2].Point.Y+menu.ActualHeight<=0,"menu offers clear right, left and upper placement");
        menu.MaxHeight=320;
        menu.Measure(new Size(720,320));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        var scroll=(ScrollViewer)menu.Template.FindName("Moves",menu);
        Check(menu.ActualHeight<=320 && scroll.ScrollableHeight>0,"short screens scroll without shrinking the tiles");
        var image=new Image{Width=50,Height=51};
        PetMoves.Preview(image,PetAction.Walk,0,true);
        var start=image.Source;
        PetMoves.Preview(image,PetAction.Walk,.15,true);
        Check(start!=image.Source,"walking thumbnail changes on hover");
        PetMoves.Preview(image,PetAction.Walk,.15,false);
        Check(start==image.Source && image.RenderTransform==Transform.Identity,
            "preview stops when motion is disabled");
        bool contained=true;
        foreach (Size size in new[]{new Size(50,49),new Size(92,100)})
        {
            image.Width=size.Width; image.Height=size.Height;
            var bounds=new Rect(-size.Width/2,-size.Height/2,size.Width,size.Height);
            foreach (var action in PetMoves.Actions)
                for (int i=0;i<=60;i++)
                {
                    PetMoves.Preview(image,action,i*PetArt.Duration(action)/61,true);
                    contained&=bounds.Contains(image.RenderTransform.TransformBounds(bounds));
                }
        }
        Check(contained,"all animated thumbnails stay inside both preview sizes");
        PetMoves.Preview(image,PetAction.Shake,.1,true);
        var transform=image.RenderTransform;
        var matrix=transform.Value;
        PetMoves.Preview(image,PetAction.Shake,.25,true);
        Check(transform==image.RenderTransform && transform.Value!=matrix,
            "motion previews reuse the transform while updating the angle");
    }

    static void TestView()
    {
        var view=new PetView();
        Check(view.Window.AllowsTransparency && !view.Window.ShowActivated && !view.Window.ShowInTaskbar,
            "pet is a transparent non-activating tool window");
        Check(Enumerable.Range(0,116).All(n=>PetArt.Frame(n).IsFrozen && PetArt.Frame(n).PixelWidth>250),
            "116 full resolution sprite frames loaded");
        var actor=(FrameworkElement)view.Window.Content;
        bool visible=true;
        foreach (double size in new[]{148d,196d,258d})
        {
            view.Resize(size);
            view.Say("外环 · 5 小时还剩 76%\n内环 · 每周还剩 41%");
            var region=new Size(view.Window.Width,view.Window.Height);
            foreach (PetAction action in Enum.GetValues(typeof(PetAction)))
            {
                view.Draw(action,.7,region.Width*.5,region.Height-4,1,0,region.Height-4,
                    region.Width*.5+size*.64,true,1.5);
                actor.Measure(region);actor.Arrange(new Rect(region));actor.UpdateLayout();
                visible&=view.Actor.ActualHeight>100 && view.Actor.Source!=null && Canvas.GetTop(view.Cloud)>0;
            }
            visible&=view.Window.Find<System.Windows.Shapes.Path>("Guide").Visibility==Visibility.Collapsed;
            view.Draw(PetAction.Point,1,region.Width*.5,region.Height-4,1,0,region.Height-4,
                region.Width*.5+size*.64,true,1);
            visible&=view.Window.Find<System.Windows.Shapes.Path>("Guide").Visibility==Visibility.Visible;
        }
        Check(visible,"all poses and pointing guide render at all three sizes");
        view.Say(null);
        Check(!view.Cloud.IsVisible && view.Message=="","bubble clears text");
        bool fits=true;
        foreach (var text in new[]{"咦，要带我去哪里？","慢一点，要转晕啦…","我在呢。","内环 · 本月估算还剩 80%"})
        {
            view.Say(text);
            view.Draw(PetAction.Shake,.2,172,311,1,0,311,null,true,.2);
            actor.UpdateLayout();
            var label=view.Window.Find<TextBlock>("Speech");
            fits&=view.Cloud.DesiredSize.Width>=label.DesiredSize.Width+32 && label.DesiredSize.Width>30;
        }
        Check(fits,"bubble measures after hiding and rapid text changes");
        var pair=new[]{new PetLine(false,"5 小时",new QuotaWindow{UsedPercent=22}),
            new PetLine(true,"本月估算",new QuotaWindow{UsedPercent=99})};
        var quota=view.Window.Find<StackPanel>("QuotaLines");
        var guide=view.Window.Find<System.Windows.Shapes.Path>("Guide");
        var light=view.Window.Find<System.Windows.Shapes.Ellipse>("GuideLight");
        var foot=view.Window.Find<System.Windows.Shapes.Ellipse>("Foot");
        var marks=view.Window.Find<Canvas>("Details");
        view.Resize(196);
        view.Say(PetLine.Format(pair),pair);
        void Draw(PetAction action,double t,double now,bool motion=true,double remaining=2,double altitude=0)
        {
            double floor=720-view.StageTop(720-altitude,720);
            view.Draw(action,t,120,floor-altitude,1,0,floor,245,motion,now,remaining);
            var s=new Size(view.Window.Width,view.Window.Height);
            actor.Measure(s);actor.Arrange(new Rect(s));actor.UpdateLayout();
        }
        Draw(PetAction.Point,.6,1);
        double start=view.Cloud.Opacity;
        var initialGuide=guide.Data;
        var beforeLight=light.RenderTransform.Value;
        Draw(PetAction.Point,.8,1.2);
        Check(guide.Data==initialGuide && guide.Data.IsFrozen,"pointing to a fixed badge reuses its guide");
        Check(light.Visibility==Visibility.Visible && !light.IsHitTestVisible && beforeLight!=light.RenderTransform.Value,
            "pointing light travels without intercepting clicks");
        view.Draw(PetAction.Point,.9,120,310,1,0,310,230,true,1.3);
        Check(guide.Data!=initialGuide,"moving the badge updates the guide");
        Check(start==0 && view.Cloud.Opacity==1 && quota.Children.Count==3 &&
            view.Window.Find<TextBlock>("Speech").Visibility==Visibility.Collapsed &&
            guide.Stroke==Visuals.Brush("LongLow") && view.Message==PetLine.Format(pair),
            "quota bubble fades in with two rows, one divider and the warning tint");
        Draw(PetAction.Point,5.5,6.1,true,.1);
        Check(view.Cloud.Opacity>0 && view.Cloud.Opacity<1,"bubble fades out before expiry");
        view.Say(PetLine.Format(pair.Skip(1).ToArray()),pair.Skip(1).ToArray());
        Draw(PetAction.Point,0,7,false);
        Check(light.Visibility==Visibility.Collapsed && guide.Visibility==Visibility.Visible,
            "reduced motion keeps the arrow and hides the traveling light");
        Check(quota.Children.Count==1 && view.Cloud.Opacity==1 && view.Cloud.DesiredSize.Height<56,
            "a single reading has no separator and reduced motion skips fading");
        view.Say(null);
        Check(quota.Children.Count==0 && view.Message=="" && view.Cloud.Visibility==Visibility.Collapsed,
            "dismissing quota clears the visible and accessible text");
        Draw(PetAction.Heart,1,8);
        Check(marks.Visibility==Visibility.Visible && marks.Children[0].Visibility==Visibility.Visible &&
            !marks.IsHitTestVisible,"heart details cannot capture clicks");
        Draw(PetAction.Smile,.26,8.05);
        Check(marks.Visibility==Visibility.Visible && marks.Children[0].Visibility==Visibility.Visible,
            "a tap gives brief visible feedback");
        Draw(PetAction.Smile,1.5,8.08);
        Check(marks.Visibility==Visibility.Collapsed,"tap feedback clears before the smile ends");
        Draw(PetAction.Sleep,1,8.1,false);
        Check(marks.Visibility==Visibility.Collapsed,"no floating decorations with reduced motion");
        Draw(PetAction.Fall,.1,9,true,2,25);
        Check(foot.Visibility==Visibility.Visible && foot.Opacity>0 && foot.Opacity<1,
            "a low flight keeps a fading ground shadow");
        Draw(PetAction.Fall,.2,9.1,true,2,88);
        Check(foot.Visibility==Visibility.Collapsed,"no detached shadow at altitude");
        bool inBounds=true,clear=true;
        view.Say("慢一点，要转晕啦…");
        foreach (double size in new[]{148d,196d,258d})
        foreach (int facing in new[]{-1,1})
        foreach (int edge in new[]{-1,1})
        foreach (double angle in new[]{-26d,0,26d})
        foreach (var pose in new[]{PetAction.Shake,PetAction.Lift,PetAction.Fall})
        {
            view.Resize(size);
            var win=new Rect(0,0,view.Window.Width,view.Window.Height);
            double floor=720-view.StageTop(620,720);
            double x=edge<0 ? size*.45 : win.Width-size*.45;
            view.Draw(pose,.35,x,floor-100,facing,angle,floor,null,true,12);
            actor.Measure(win.Size); actor.Arrange(win); actor.UpdateLayout();
            int id=PetArt.Pose(pose,.35,true);
            var ink=PetArt.Bounds(id);
            ink.Scale(size/PetArt.Unit(id),size/PetArt.Unit(id));
            var art=view.Actor.TransformToAncestor(actor).TransformBounds(ink);
            var cloud=view.Cloud.TransformToAncestor(actor).TransformBounds(new Rect(view.Cloud.RenderSize));
            inBounds&=win.Contains(art) && win.Contains(cloud);
            clear&=art.Top>=cloud.Bottom;
        }
        Check(inBounds && clear,"dragged sprite, horns and bubble fit at both edges in all sizes and directions");
        view.Window.Close();
    }
}
