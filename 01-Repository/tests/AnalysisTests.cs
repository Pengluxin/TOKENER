using System;
using System.Linq;
using TOKENER;
static class AnalysisTests
{
    static void Check(string label,bool ok)
    {
        if(!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    static void Main()
    {
        var leap=new DateTime(2024,2,29);
        var hist=Enumerable.Repeat<long?>(100,60).ToArray();
        for(int j=31;j<60;j++) hist[j]=25;
        var m=MonthEstimate.Calculate(hist,leap);
        Check("monthly leap budget",m.Budget==2900 && m.Spent==725 && m.Used==25 && m.Samples==28);
        hist[59]=3000;
        Check("month cap",MonthEstimate.Calculate(hist,leap).Used==100);
        hist[59]=null;
        m=MonthEstimate.Calculate(hist,leap);
        Check("missing day estimated without changing the source",m.Spent==800 && m.Budget==2900 && !hist[59].HasValue);
        var late=new DateTime(2026,12,24);
        var rolling=Enumerable.Repeat<long?>(100,30).ToArray();
        rolling[29]=50;
        m=MonthEstimate.Calculate(rolling,late);
        Check("30-day history on the 24th uses closed days",m!=null && m.Budget==3100 && m.Spent==2350 && m.Samples==28);
        var sparse=new long?[]{100,null,100,null,100,100,25};
        m=MonthEstimate.Calculate(sparse,late);
        Check("sparse last week keeps an estimate",m!=null && m.Spent==2325 && m.Budget==3100 && m.Samples==4);
        Check("no activity this month reported",MonthEstimate.Calculate(new long?[]{200,100,null},new DateTime(2026,1,1))==null);
        Check("partial day alone cannot set a budget",MonthEstimate.Calculate(new long?[]{100},late)==null);
        Check("no data",MonthEstimate.Calculate(null,late)==null);
        m=MonthEstimate.Calculate(new long?[]{100,0,0,100,0},new DateTime(2026,2,5));
        Check("reported zero is not missing",m.Spent==200 && m.Budget==1400 && m.Samples==4);
        m=MonthEstimate.Calculate(Enumerable.Repeat<long?>(long.MaxValue,30).ToArray(),new DateTime(2026,12,31));
        Check("31st and large totals",m.Budget==31m*long.MaxValue && m.Used==100);
        Check("short history",MonthEstimate.Calculate(new long?[4],leap)==null);
        Check("no spending baseline",MonthEstimate.Calculate(Enumerable.Repeat<long?>(0,60).ToArray(),leap)==null);
        var end=new DateTime(2026,1,1);
        var h=Enumerable.Repeat<long?>(5,60).ToArray();
        for(int i=30;i<60;i++) h[i]=10;
        var r=new UsageReport(h,end,30);
        Check("month",r.Total==300 && r.Change==100 && r.Active==30 && r.PeakIndex==29);
        Check("year boundary",r.Date(0)==new DateTime(2025,12,3) && r.Date(29)==end);
        h[59]=0; h[58]=null; h[56]=15;
        r=new UsageReport(h,end,7);
        Check("partial records",r.Total==55 && r.Active==5 && r.Known==6 && r.Change==null);
        Check("sorting",r.Order(true).First()==3 && r.Order(true).Last()==5);
        Check("table",r.Table(false).StartsWith("日期\tTokens\r\n2026-01-01\t0\r\n2025-12-31\t\r\n") && r.Table(true).Contains("2025-12-29\t15"));
        Check("empty",new UsageReport(null,end,7).Known==0);
        Check("zero baseline",new UsageReport(Enumerable.Repeat<long?>(0,60).ToArray(),end,14).Change==null);
        Check("large total",new UsageReport(Enumerable.Repeat<long?>(long.MaxValue,60).ToArray(),end,30).Total==30m*long.MaxValue);
    }
}
