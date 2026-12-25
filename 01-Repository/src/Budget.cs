using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TOKENER
{
    // Personal goals are independent of the server's percentage windows.
    internal sealed class Budget
    {
        internal const long Limit=999999999999999;
        internal readonly long Daily, Monthly;
        internal readonly DateTime Day;
        internal readonly long? Today;
        internal readonly decimal? Spent, Projection, PerDay;
        internal readonly int Known, DaysInMonth;
        internal readonly decimal Recorded;
        internal int DaysLeft => DaysInMonth-Day.Day;

        internal Budget(long?[] history,DateTime day,long daily,long monthly)
        {
            Day=day.Date;
            Daily=daily;
            Monthly=monthly;
            DaysInMonth=DateTime.DaysInMonth(day.Year,day.Month);
            if (history==null || history.Length==0) return;
            Today=history[history.Length-1];
            var month=history.Skip(Math.Max(0,history.Length-day.Day)).Where(n=>n.HasValue).ToArray();
            Known=month.Length;
            Recorded=month.Sum(n=>(decimal)n.Value);
            if (Known!=day.Day) return;
            Spent=Recorded;
            if (monthly>0 && DaysLeft>0)
                PerDay=Math.Floor(Math.Max(0,monthly-Recorded)/DaysLeft);
            // Do not extrapolate a partial day or fill gaps. At least seven closed days.
            if (day.Day>=8)
            {
                decimal avg=(Recorded-Today.Value)/(day.Day-1);
                Projection=decimal.Round(Recorded+avg*DaysLeft+Math.Max(0,avg-Today.Value),0,MidpointRounding.AwayFromZero);
            }
        }

        internal static bool TryAmount(string input,out long amount)
        {
            amount=0;
            string value=(input ?? "").Trim().ToUpperInvariant();
            if (value.Length==0 || value=="0") return true;
            if (value.Length>24) return false;
            decimal multiplier=1;
            switch (value[value.Length-1])
            {
                case 'K': multiplier=1000; break;
                case 'M': multiplier=1000000; break;
                case 'B': multiplier=1000000000; break;
                case '万': multiplier=10000; break;
                case '亿': multiplier=100000000; break;
            }
            if (multiplier!=1) value=value.Substring(0,value.Length-1).TrimEnd();
            if (!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) ||
                n<=0 || n>Limit) return false;
            n*=multiplier;
            if (n>Limit || decimal.Truncate(n)!=n) return false;
            amount=(long)n;
            return true;
        }
    }

    internal sealed class GoalAlerts
    {
        sealed class Threshold
        {
            DateTime period;
            long target;
            int stage;

            internal string Check(string label, DateTime start,long goal,decimal? used)
            {
                if (period!=start || target!=goal) { period=start; target=goal; stage=0; }
                if (goal<=0 || !used.HasValue) return null;
                int next=used>=goal ? 2 : used*5>=goal*4 ? 1 : 0;
                if (next<=stage) return null;
                stage=next;
                if (Ui.En) return label+" token budget "+(next==2 ? "reached" : "at least 80% used")+
                    " ("+TokenChart.Short(used.Value)+" / "+TokenChart.Short(goal)+")";
                return label+" Token 预算"+(next==2 ? "已达 100%" : "已用 80% 以上")+
                    "（"+TokenChart.Short(used.Value)+" / "+TokenChart.Short(goal)+"）";
            }
        }
        readonly Threshold daily=new Threshold(), monthly=new Threshold();

        internal List<string> Observe(Budget view)
        {
            var lines=new List<string>(2);
            string day=daily.Check(Ui.T("今日","Daily"),view.Day,view.Daily,view.Today);
            string month=monthly.Check(Ui.T("本月","Monthly"),view.Day.AddDays(1-view.Day.Day),view.Monthly,view.Spent);
            if (day!=null) lines.Add(day);
            if (month!=null) lines.Add(month);
            return lines;
        }
    }
}
