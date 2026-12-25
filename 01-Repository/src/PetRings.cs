using System;
using System.Collections.Generic;

namespace TOKENER
{
    // Keep display values and accessible text together, including custom thresholds.
    internal sealed class PetLine
    {
        internal readonly bool Inner,Low;
        internal readonly string Label,Amount;
        internal string Tint => (Inner ? "Long" : "Short")+(Low ? "Low" : "");
        internal string Summary => Ui.En ? Label+", "+Amount+" left" : Label+"还剩 "+Amount;

        internal PetLine(bool inner,string period,QuotaWindow window)
        {
            Inner=inner;
            Low=window.IsLow;
            Label=(inner ? Ui.T("内环","Inner") : Ui.T("外环","Outer"))+" · "+period;
            Amount=QuotaRow.Percent(window,false);
        }

        internal static string Format(PetLine[] lines) =>
            lines==null ? null : String.Join("\n",Array.ConvertAll(lines,line=>line.Summary));
    }

    // Keep only the last displayed readings and an unspoken drop for each ring.
    // Feed this from the same pair as DrawRing, including the optional local estimate.
    internal sealed class PetRings
    {
        sealed class Reading
        {
            internal int Minutes;
            internal long Budget;
            internal DateTime? Reset;
            internal DateTime Until, At;
            internal double Used;
            internal PetLine Line;
            internal string Summary => Line.Summary;
        }

        readonly Reading[] last=new Reading[2];
        string scope,plan;

        internal void Clear()
        {
            last[0]=last[1]=null;
            scope=plan=null;
        }

        internal void Observe(QuotaSnapshot data,QuotaWindow outer,QuotaWindow inner,bool monthly,
            Preferences prefs,DateTime utc,bool silent)
        {
            if (!prefs.PetEnabled || prefs.Presenting || data==null || data.NeedsLogin ||
                data.Error!=null || (data.Source!="Codex" && data.Source!="会话更新"))
            {
                Clear();
                return;
            }
            if (data.Scope!=scope || data.Plan!=plan) Clear();
            scope=data.Scope;
            plan=data.Plan;
            Watch(0,outer,false,prefs.PetOuter);
            Watch(1,inner,monthly,prefs.PetInner);

            void Watch(int index,QuotaWindow window,bool month,bool enabled)
            {
                if (!enabled || window==null || window.ResetUtc<=utc ||
                    !(window.UsedPercent>=0 && window.UsedPercent<=100))
                {
                    last[index]=null;
                    return;
                }
                var was=last[index];
                if (was!=null && data.UpdatedUtc<was.At) return;
                var local=utc.ToLocalTime();
                DateTime? reset=month ? new DateTime(local.Year,local.Month,1,0,0,0,DateTimeKind.Local)
                    .AddMonths(1).ToUniversalTime() : window.ResetUtc;
                long budget=month ? prefs.MonthlyGoal : -1;
                string label=month ? (budget>0 ? Ui.T("本月预算","Monthly budget") : Ui.T("本月估算","Monthly estimate")) : QuotaRow.Duration(window,index+1,false);
                var next=new Reading {
                    At=data.UpdatedUtc, Minutes=window.Minutes, Budget=budget, Reset=reset,
                    Used=window.UsedPercent,
                    Line=new PetLine(index!=0,label,window)
                };
                if (!silent && was!=null && was.Minutes==next.Minutes && was.Reset==reset && was.Budget==budget)
                {
                    if (next.Used>was.Used && next.Summary!=was.Summary)
                        next.Until=utc.AddMinutes(1);
                    else if (next.Used>=was.Used) next.Until=was.Until;
                }
                last[index]=next;
            }
        }

        // Discard an on-screen message if a reset or a newer result supersedes it.
        internal bool StillCurrent(string message,DateTime utc)
        {
            if (String.IsNullOrEmpty(message)) return true;
            foreach (string line in message.Split('\n'))
            {
                bool found=false;
                foreach (var reading in last)
                    if (reading!=null && line==reading.Summary && !(reading.Reset<=utc)) found=true;
                if (!found) return false;
            }
            return true;
        }

        internal string Take(DateTime utc) => PetLine.Format(TakeLines(utc));

        internal PetLine[] TakeLines(DateTime utc)
        {
            List<PetLine> lines=null;
            foreach (var reading in last)
            {
                if (reading==null || reading.Until<=utc || reading.Reset<=utc) continue;
                if (lines==null) lines=new List<PetLine>(2);
                lines.Add(reading.Line);
                reading.Until=default(DateTime);
            }
            return lines?.ToArray();
        }
    }
}
