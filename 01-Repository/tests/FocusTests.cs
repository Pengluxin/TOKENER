using System;
using System.Linq;
using TOKENER;

static class FocusTests
{
    static readonly DateTime zero=new DateTime(2026,12,31,23,40,0,DateTimeKind.Utc);
    static DateTime At(double minutes)=>zero.AddMinutes(minutes);
    static QuotaSnapshot Data(double t,double? shortLeft=70,double? weekLeft=36,string owner="test",double? reset=150,string source="Codex")
    {
        return new QuotaSnapshot {
            UpdatedUtc=At(t), Source=source, Scope=owner, Plan="Plus",
            Primary=shortLeft.HasValue ? new QuotaWindow { UsedPercent=100-shortLeft.Value,Minutes=300,ResetUtc=reset.HasValue ? At(reset.Value) : (DateTime?)null } : null,
            Secondary=weekLeft.HasValue ? new QuotaWindow { UsedPercent=100-weekLeft.Value, Minutes=10080,ResetUtc=At(3500) } : null
        };
    }

    static FocusPlanner Sample(double? reset=150)
    {
        var p=new FocusPlanner();
        for(int i=0;i<=10;i+=2) p.Observe(Data(i,70-i,36-i*.2,reset:reset),At(i));
        return p;
    }

    internal static void Run()
    {
        void Check(bool ok,string title)=>ProductTests.Check(ok,"focus / "+title);
        bool Near(double? value,double expected)=>value.HasValue && Math.Abs(value.Value-expected)<.001;
        var p=Sample();
        var plan=p.Preview(At(10),25,10,1);
        Check(plan.Lanes.Count==2 && Near(plan.Lanes[0].After,35) && Near(plan.Lanes[1].After,29),
            "independent pace per quota window");
        Check(Near(plan.SafeMinutes,50) && plan.Rounds==2 && !plan.Blocked,"limited by earliest reserve");
        Check(Near(p.Preview(At(10),25,10,2).SafeMinutes,25) && p.Preview(At(10),25,10,.5).Rounds==4,
            "intensity sandbox does not mutate observations");
        Check(p.Preview(At(15),25,10,1).Lanes.Count==0,"old snapshot cannot be treated as live");
        p=Sample(30);
        plan=p.Preview(At(10),25,10,1);
        Check(plan.Lanes[0].After==null && plan.Lanes[1].After!=null && plan.CrossesReset && plan.Rounds==null,
            "mid-task reset never assumes a refill");
        Check(p.Preview(At(31),25,10,1).Lanes.Count==0,"skips estimates after a missed reset");
        p=Sample(null);
        plan=p.Preview(At(10),25,10,1);
        Check(plan.Lanes[0].Rate==null && plan.Rounds==null,"unknown reset never extrapolated");
        p=Sample();
        p.Observe(Data(11,80,33),At(11));
        plan=p.Preview(At(11),25,10,1);
        Check(plan.Lanes[0].Rate==null && plan.Lanes[1].Rate.HasValue,"upward correction invalidates only the affected pace");
        p=Sample();
        p.Observe(Data(11,50,32,reset:250),At(11));
        Check(!p.Preview(At(11),25,10,1).Lanes[0].Rate.HasValue,"reset id is part of a period");
        p=Sample();
        p.Observe(Data(17,45,32),At(17));
        Check(!p.Preview(At(17),25,10,1).SafeMinutes.HasValue,"no interpolation across a sleep gap");
        p=new FocusPlanner();
        for(int i=0;i<=15;i++) p.Observe(Data(i,null,34),At(i));
        plan=p.Preview(At(15),25,10,1);
        Check(plan.Lanes.Single().Index==1 && !plan.SafeMinutes.HasValue && plan.Rounds==null,"flat weekly-only never infers an unlimited pace or a monthly quota");
        p.Observe(Data(16,null,30),At(16));
        Check(!p.Preview(At(16),25,10,1).SafeMinutes.HasValue,"a single spike cannot set a pace");
        p.Observe(Data(17,null,28),At(17));
        Check(p.Preview(At(17),25,10,1).SafeMinutes.HasValue,"weekly-only becomes usable on repeated evidence");
        p.Observe(Data(18,50,8,source:"会话更新"),At(18));
        Check(p.Preview(At(18),25,10,1).Lanes.Single().Left==28,"local event cannot override the latest official reading");
        p.Observe(Data(19,50,8,source:"本地记录"),At(19));
        Check(p.Preview(At(19),25,10,1).Lanes.Count==0,"offline fallback is excluded");
        p.Observe(Data(20,50,8,null),At(20));
        Check(p.Preview(At(20),25,10,1).Lanes.Count==0,"missing account identity is excluded");
        p=Sample();
        p.Observe(Data(11,45,9,"other"),At(11));
        Check(!p.Preview(At(11),25,10,1).SafeMinutes.HasValue,"account switch starts with a clean slate");
        CheckRounds();
        CheckReplay();
    }

    static void CheckReplay()
    {
        void Check(bool ok,string name)=>ProductTests.Check(ok,"focus / "+name);
        var p=Sample();
        p.Begin(At(10),25,10);
        for(int i=12;i<=34;i+=2) p.Observe(Data(i,70-i,36-i*.2),At(i));
        p.Observe(Data(35,35,29),At(35));
        var last=p.History[0];
        var replay=p.Replay(At(35),last);
        Check(replay!=null && replay.Lanes[0].After==10 && replay.Lanes[1].After==24,
            "replay uses the completed round actual spend, separately per period");
        p.Observe(Data(36,33,28),At(36));
        Check(p.Replay(At(36),last).Lanes[0].After==8 && last.Delta(0)==25,
            "replay changes with current balance, original recap stays immutable");
        Check(p.Replay(At(43),last)==null,"no replay from stale online data");
        p.Observe(Data(44,100,28,reset:344),At(44));
        Check(p.Replay(At(44),last)==null,"cannot replay across a new period");
        p=Sample(50);
        p.Begin(At(10),25,10);
        p.Observe(Data(34,50,30,reset:50),At(34));
        p.Advance(At(35));
        Check(p.Replay(At(35),p.History[0])==null,"next round interrupted by reset");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Observe(Data(11,54,32),At(11));
        p.Finish(At(12));
        Check(p.Replay(At(12),p.History[0])==null,"an early stop is not a full round");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Observe(Data(34,60,34),At(34));
        p.Advance(At(35));
        Check(p.Replay(At(35),p.History[0])==null,"zero change cannot authorize a free replay");
        p=Sample();
        for(int i=11;i<=21;i++) p.Observe(Data(i,60,34),At(i));
        Check(!p.Preview(At(21),25,10,1).SafeMinutes.HasValue,"idle tail disables optimistic projections");
    }

    static void CheckRounds()
    {
        void Check(bool ok,string title)=>ProductTests.Check(ok,"focus / "+title);
        var p=Sample();
        p.Begin(At(10),25,20);
        Check(p.Active!=null && p.Active.Deadline==At(35) && p.Active.Start.Count==2,"snapshots official starting points");
        p.Begin(At(12),90,10);
        Check(p.Active.Deadline==At(35) && p.Active.Reserve==20,"double activation cannot overwrite an active round");
        Check(p.Observe(Data(13,20,32),At(13)).Count==1 && p.Observe(Data(14,18,12),At(14)).Count==0,"guard warns once at the reserve");
        p.Observe(Data(34,16,10),At(34));
        Check(p.Advance(At(35)).Count==1 && p.Advance(At(36)).Count==0 && p.Active==null,"ends exactly once across midnight");
        var r=p.History.Single();
        Check(r.Delta(0)==44 && r.Delta(1)==24 && !r.Early && r.End==At(35),"frozen per-period declines in percentage points");
        p.Observe(Data(36,1,0),At(36));
        Check(r.Delta(0)==44,"later use cannot leak into a recap");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Observe(Data(12,50,32,reset:250),At(12));
        p.Observe(Data(14,47,30,reset:250),At(14));
        p.Finish(At(14));
        r=p.History.Single();
        Check(r.Early && r.Delta(0)==null && r.Delta(1)==4 && r.End==At(14),"early end never bridges a reset");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Observe(Data(11,64,33),At(11));
        p.Observe(Data(12,40,29),At(12));
        p.Finish(At(12));
        Check(p.History[0].Delta(0)==null,"mid-round refill permanently invalidates comparison");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Observe(Data(36,0,0),At(36));
        Check(p.Active==null && p.History[0].Delta(0)==null,"first poll after sleep is excluded from the past round");
        p=Sample(null);
        p.Begin(At(10),25,10);
        Check(p.Observe(Data(11,8,32,reset:null),At(11)).Count==1,
            "reserve crossing still protects a window with unknown reset");
        p.Finish(At(12));
        Check(!p.History[0].Delta(0).HasValue,"no comparison on unknown reset");
        p=Sample();
        p.Begin(At(10),25,10);
        p.Finish(At(10.1));
        Check(p.History[0].Delta(0)==null,"no fresh observation after start is not zero usage");
        p.Clear();
        for(int i=0;i<7;i++) { p.Begin(At(i),25,10); p.Finish(At(i+.5)); }
        Check(p.History.Count==5 && p.History[0].Began==At(6) && p.History[0].Start.Count==0,"bounded local timer history, even without a quota");
        p.ClearHistory();
        Check(p.History.Count==0,"user can erase all recaps");

        p.Observe(Data(10,6,8),At(10));
        Check(p.Preview(At(10),50,10,1).CheckAgain==At(3500),"two constrained quotas select the later reset for rechecking");
        Check(p.Watch(At(10),10) && p.Watching,"one-time recovery request");
        Check(p.Observe(Data(11,20,null),At(11)).Count==0 && p.Watching,"a missing weekly quota cannot trigger a recovery");
        Check(p.Observe(Data(12,20,10),At(12)).Count==0 && p.Watching,"all windows must exceed reserve");
        Check(p.Observe(Data(13,20,15,source:"本地记录"),At(13)).Count==0 && p.Watching,"offline readings cannot trigger a reminder");
        Check(p.Observe(Data(14,20,15),At(14)).Count==1 && !p.Watching && p.Observe(Data(15,30,20),At(15)).Count==0,"verified recovery fires once");
        Check(!p.Watch(At(15),10),"no pending watch if already above reserve");
        p.Observe(Data(16,4,10),At(16));
        p.Watch(At(16),10);
        p.CancelWatch();
        Check(!p.Watching && p.Observe(Data(17,50,50),At(17)).Count==0,"cancellation is immediate");
        p.Begin(At(18),25,10);
        p.Finish(At(19));
        p.Begin(At(20),25,10);
        Check(p.Observe(Data(47,4,4,"new"),At(47)).Count==0,"switching accounts takes precedence over overdue notices");
        Check(p.Active==null && p.History.Count==0 && !p.Watching,"owner change wipes focus state");
        p.Watch(At(47),10);
        p.Observe(new QuotaSnapshot {NeedsLogin=true},At(48));
        Check(!p.Watching && p.Preview(At(48),25,10,1).Lanes.Count==0,"logout wipes reminders and periods");
        p=Sample();
        p.Begin(At(10),25,10);
        var incoming=Data(12,40,21);
        incoming.Plan="Pro";
        p.Observe(incoming,At(12));
        Check(p.Active==null && !p.Preview(At(12),25,10,1).SafeMinutes.HasValue,"subscription changes invalidate comparisons");
        p=Sample();
        p.Observe(Data(9.9,0,0),At(10));
        Check(p.Preview(At(10),25,10,1).Lanes[0].Left==60,"out-of-order readings cannot overwrite the latest poll");
        p.Observe(Data(20,0,0),At(11));
        Check(!p.Watch(At(11),10),"a future timestamp never enables a booking");
        p=Sample();
        for(int i=11;i<=100;i++) p.Observe(Data(i,60-i*.2,34-i*.1),At(i));
        var longRun=p.Preview(At(100),25,10,1);
        Check(longRun.Lanes.All(l=>l.ObservedMinutes<=30) && longRun.SafeMinutes==50,"the rolling window forgets older observations and caps at reset");
    }
}
