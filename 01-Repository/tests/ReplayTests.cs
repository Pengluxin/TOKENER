using System;
using System.Linq;
using TOKENER;

static class ReplayTests
{
    static readonly DateTime start=new DateTime(2026,12,31,23,50,0,DateTimeKind.Utc);
    static DateTime At(double t)=>start.AddMinutes(t);

    internal static QuotaSnapshot Mock(DateTime at,DateTime? reset,double? shortLeft,double? weekLeft,string owner="account")
    {
        return new QuotaSnapshot { Scope=owner, Plan="Plus", Source="Codex", UpdatedUtc=at,
            Primary=shortLeft.HasValue ? new QuotaWindow { Minutes=300, UsedPercent=100-shortLeft.Value, ResetUtc=reset } : null,
            Secondary=weekLeft.HasValue ? new QuotaWindow { Minutes=10080, UsedPercent=100-weekLeft.Value, ResetUtc=At(6000) } : null };
    }
    internal static void Run()
    {
        void Check(bool yes,string name)=>ProductTests.Check(yes,"replay / "+name);
        var history=new ReplayHistory();
        void Read(double t,double? shortLeft,double? weekLeft,double reset=30,string owner="account")
            =>history.Observe(Mock(At(t),At(reset),shortLeft,weekLeft,owner),At(t));
        var first=Mock(At(0),At(30),98,77);
        history.Observe(first,At(0));
        first.Primary.UsedPercent=99;
        var view=history.View(At(0),1);
        Check(view.Frames.Length==1 && view.Frames[0].Values[0].Left==98 && view.Peaks[0]==null,
            "a single immutable reading is not a trend");
        for(int i=1;i<=20;i++) Read(i,98-i,77-i*.5);
        view=history.View(At(20),1);
        Check(view.Peaks[0]?.Drop==15 && view.Peaks[1]?.Drop==7.5 &&
            (view.Peaks[0].End.At-view.Peaks[0].Begin.At).TotalMinutes==15,"per-window peaks across midnight");
        Check(view.Nearest(At(-2))==0 && view.Nearest(At(25))==view.Frames.Length-1 &&
            view.Frames[view.Nearest(At(12.4))].At==At(12),"seek clamps and picks nearest real sample");
        Read(21,97,62,330);
        Read(22,96,58,330);
        view=history.View(At(22),1);
        Check(view.Frames[view.Frames.Length-2].Changes[0]==ReplayChange.Period &&
            view.Peaks[0].Drop==15 && view.Peaks[1].Drop==15.5,"short reset splits only the short series");
        Read(23,99,57,330);
        Check(history.View(At(23),1).Frames.Last().Changes[0]==ReplayChange.Rise,
            "same-period increase is marked without claiming a reset");
        Read(30,40,32,330);
        view=history.View(At(30),1);
        Check(view.Frames.Last().Changes.All(c=>c==ReplayChange.Gap) && view.Peaks[0].Drop==15,
            "sleep gap cannot manufacture a drop");
        var offline=Mock(At(31),At(330),1,0);
        offline.Source="本地记录";
        history.Observe(offline,At(31));
        Read(32,8,9,330);
        view=history.View(At(32),1);
        Check(view.Frames.Last().Changes[0]==ReplayChange.Gap && view.Frames.All(f=>f.At!=At(31)),
            "unverified offline records mark a break, never a point");
        var notice=Mock(At(33),At(330),2,1);
        notice.Source="会话更新";
        history.Observe(notice,At(33));
        Read(34,6,7,330);
        history.Observe(Mock(At(33),At(330),90,94),At(34));
        view=history.View(At(34),1);
        Check(view.Frames.Last().Changes[0]==ReplayChange.None && view.Frames.All(f=>f.At!=At(33)),
            "local hints and late responses cannot rewrite the series");
        Read(35,null,6,330);
        Read(36,1,5,330);
        view=history.View(At(36),1);
        Check(view.Frames.Last().Changes[0]==ReplayChange.Gap && view.Frames.Last().Changes[1]==ReplayChange.None,
            "a missing period is an independent break");
        Read(37,null,50,330,"other");
        Read(39,null,42,330,"other");
        view=history.View(At(39),1);
        Check(view.Frames.Length==2 && !view.Present[0] && view.Present[1] && view.Peaks[1]?.Drop==8,
            "owner switch discards history and weekly-only never creates a monthly estimate");
        history.Observe(new QuotaSnapshot { NeedsLogin=true },At(40));
        Check(history.View(At(40),1).Frames.Length==0,"logout clears history");
        history.Observe(Mock(At(41),At(330),50,50,null),At(41));
        history.Observe(Mock(At(42),At(330),50,50),At(55));
        history.Observe(Mock(At(56),At(56),50,null),At(56));
        Check(history.View(At(56),1).Frames.Length==0,"unknown owner, stale and expired windows are excluded");
        history.Observe(Mock(At(57),null,80,null),At(57));
        history.Observe(Mock(At(58),null,15,null),At(58));
        Check(history.View(At(58),1).Peaks[0]==null,"unknown reset cannot produce a peak");
        history.Clear();
        for(int i=0;i<=1600;i++) Read(i,null,90-i/100.0,5000);
        Check(history.View(At(1600),24).Frames.First().At==At(160) &&
              history.View(At(1600),5).Frames.First().At==At(1300) &&
              history.View(At(1600),1).Frames.First().At==At(1540),"range filters and hard 24-hour retention");
        history.Trim(At(3100));
        Check(history.View(At(1600),24).Frames.Length==0,"expiration removes old data even when disconnected");
        for(int i=0;i<600;i++) Read(3300+i/600d,null,50-i/100.0,5000);
        view=history.View(At(3301),1);
        Check(view.Frames.Length<=4 && Math.Abs(view.Frames.Last().Values[1].Left-44.01)<.001,
            "notification bursts stay bounded and retain the latest reading");
        history.Clear();
        Check(history.View(At(3301),1).Nearest(At(3300))==-1,"manual erase clears navigation");
    }
}
