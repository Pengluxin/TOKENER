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
