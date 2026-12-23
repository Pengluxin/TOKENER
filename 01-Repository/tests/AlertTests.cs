using System;
using System.Linq;
using TOKENER;

static class AlertTests
{
    static void Check(string name,bool ok)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Main()
    {
        var a = new AlertOptions();
        var now = new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        Check("quiet default", a.Valid() && !a.Muted(now,false) && a.Muted(now,true));
        a.Quiet = true;
        Check("overnight", a.Muted(now.AddHours(22),false) && a.Muted(now,false) && !a.Muted(now.AddHours(8),false));
        a.Start="12:15"; a.End="13:00";
        Check("daytime",a.Muted(now.AddMinutes(735),false) && !a.Muted(now,false));
        a.End="25:00";
        Check("bad time",!a.Valid());
        a = new AlertOptions();
        var w = new QuotaWindow { Minutes=300, ResetUtc=now.AddHours(2) };
        var data = new QuotaSnapshot { Source="Codex", Primary=w, Resets=new ResetSummary { Count=1 }};
        var alerts = new Alerts();
        string[] Read(double used) { w.UsedPercent=used; return alerts.Observe(data,a,now).ToArray(); }
        Check("baseline",Read(79).Length==0);
        Check("threshold once",Read(80).Single().Contains("20%") && Read(80).Length==0);
        Check("jitter",Read(79).Length==0 && Read(81).Length==0);
        Check("cross multiple",Read(96).Single().Contains("4%") && Read(97).Length==0);
        data.Source="本地记录";
        Check("offline ignored",Read(0).Length==0);
        data.Source="Codex";
        now=now.AddHours(2);
        Check("stale reset",Read(0).Length==0);
        w.ResetUtc=now.AddHours(5);
        Check("recovery",Read(0).Single().Contains("已恢复") && Read(0).Length==0);
        data.Secondary=new QuotaWindow { Minutes=10080, UsedPercent=91 };
        Check("both windows",Read(90).Length==2);
        data.Resets.Count=2;
        data.Resets.Cards.Add(new ResetCard{Expires=now.AddHours(25)});
        Check("new card",Read(90).Single().Contains("新增 1") && Read(90).Length==0);
        now=now.AddHours(1);
        Check("expiry once",Read(90).Single().Contains("24 小时") && Read(90).Length==0);
        a.Low=false; a.Recovery=false; a.NewCards=false; a.Expiry=false;
        data.Resets.Count++;
        data.Resets.Cards.Add(new ResetCard{Expires=now.AddHours(1)});
        Check("disabled",Read(100).Length==0 && Read(0).Length==0);
        a.Levels=new[]{40,25,15}; a.Low=true;
        Check("custom levels",Read(60).Length==1 && Read(75).Length==1 && Read(85).Length==1);
    }
}
