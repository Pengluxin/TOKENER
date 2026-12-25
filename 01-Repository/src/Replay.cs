using System;
using System.Collections.Generic;
using System.Linq;

namespace TOKENER
{
    internal enum ReplayChange { None, Gap, Period, Rise }

    internal sealed class ReplayFrame
    {
        internal readonly DateTime At;
        internal readonly FocusReading[] Values=new FocusReading[2];
        internal readonly ReplayChange[] Changes=new ReplayChange[2];
        internal ReplayFrame(DateTime at) { At=at; }

        internal bool Joins(ReplayFrame previous,int i)=>previous!=null && Changes[i]==ReplayChange.None &&
            Values[i]!=null && Values[i].SamePeriod(previous.Values[i]);
    }

    internal sealed class ReplayPeak
    {
        internal readonly ReplayFrame Begin,End;
        internal readonly double Drop;
        internal ReplayPeak(ReplayFrame begin,ReplayFrame end,double drop)
        {
            Begin=begin;
            End=end;
            Drop=drop;
        }
    }

    internal sealed class ReplayView
    {
        internal readonly ReplayFrame[] Frames;
        internal readonly bool[] Present=new bool[2];
        internal readonly ReplayPeak[] Peaks=new ReplayPeak[2];

        internal ReplayView(ReplayFrame[] frames)
        {
            Frames=frames;
            // Within a verified segment the remaining percentage never increases.
            // The earliest point in the trailing 15 minutes gives the largest observed drop.
            for (int i=0;i<2;i++)
            {
                int begin=0;
                for (int j=0;j<frames.Length;j++)
                {
                    var item=frames[j];
                    if (item.Values[i]==null) continue;
                    Present[i]=true;
                    if (j==0 || !item.Joins(frames[j-1],i)) begin=j;
                    while (begin<j && (item.At-frames[begin].At).TotalMinutes>15) begin++;
                    double drop=frames[begin].Values[i].Left-item.Values[i].Left;
                    if (drop>0 && (Peaks[i]==null || drop>Peaks[i].Drop))
                        Peaks[i]=new ReplayPeak(frames[begin],item,drop);
                }
            }
        }

        internal string BreakReason(int from,int to,int lane)
        {
            if (Frames[from].Values[lane]==null) return Ui.T("缺少读数","missing data");
            for(int k=from+1;k<=to;k++)
            {
                var item=Frames[k];
                if (item.Values[lane]==null || item.Changes[lane]==ReplayChange.Gap) return Ui.T("同步中断","sync gap");
                if (item.Changes[lane]==ReplayChange.Period) return Ui.T("跨周期","new period");
                if (item.Changes[lane]==ReplayChange.Rise) return Ui.T("额度回升","limit increased");
                if (!item.Joins(Frames[k-1],lane)) return Ui.T("周期未知","unknown period");
            }
            return null;
        }

        internal int Nearest(DateTime at)
        {
            int lo=0,hi=Frames.Length-1;
            if (hi<0) return -1;
            while (lo<hi)
            {
                int mid=(lo+hi)/2;
                if (Frames[mid].At<at) lo=mid+1;
                else hi=mid;
            }
            return lo>0 && at-Frames[lo-1].At<Frames[lo].At-at ? lo-1 : lo;
        }
    }

    // Account-scoped RAM only. Keep first, latest and at most two selected samples per 30 seconds.
    internal sealed class ReplayHistory
    {
        readonly List<ReplayFrame> frames=new List<ReplayFrame>();
        string owner,plan;
        bool interrupted;
        internal int Count=>frames.Count;
        internal void Clear()
        {
            frames.Clear();
            owner=plan=null;
            interrupted=false;
        }
        internal void Trim(DateTime now)
        {
            var cutoff=now.AddHours(-24);
            int n=0;
            while(n<frames.Count && frames[n].At<cutoff) n++;
            if (n>0) frames.RemoveRange(0,n);
        }

        internal void Observe(QuotaSnapshot data,DateTime now,DateTime? pin=null,DateTime? anchor=null)
        {
            Trim(now);
            if (data?.NeedsLogin==true) { Clear(); return; }
            if (data?.Source=="会话更新") return;
            if (data?.Source!="Codex" || data.Error!=null || String.IsNullOrEmpty(data.Scope))
            {
                interrupted=true;
                return;
            }
            var stamp=data.UpdatedUtc;
            if ((now-stamp).TotalMinutes>4 || stamp>now.AddSeconds(2)) return;
            var prev=frames.LastOrDefault();
            if (prev!=null && prev.At>now.AddSeconds(2)) { Clear(); prev=null; }
            if (owner!=null && (data.Scope!=owner || data.Plan!=null && plan!=null && plan!=data.Plan))
            {
                Clear();
                prev=null;
            }
            if (prev!=null && stamp<=prev.At) return;
            owner=data.Scope;
            plan=data.Plan ?? plan;
            var frame=new ReplayFrame(stamp);
            for (int i=0;i<2;i++)
            {
                var window=i==0 ? data.Primary : data.Secondary;
                if (window==null || !(window.UsedPercent>=0 && window.UsedPercent<=100) || window.ResetUtc<=now) continue;
                var point=frame.Values[i]=new FocusReading(i,window,stamp);
                if (prev==null) continue;
                var old=prev.Values[i];
                if (interrupted || old==null || (stamp-prev.At).TotalMinutes>4)
                    frame.Changes[i]=ReplayChange.Gap;
                else if (old.Minutes!=point.Minutes || old.Reset!=point.Reset)
                    frame.Changes[i]=ReplayChange.Period;
                else if (point.Left>old.Left)
                    frame.Changes[i]=ReplayChange.Rise;
            }
            if (frame.Values[0]==null && frame.Values[1]==null) { interrupted=true; return; }
            interrupted=false;
            long Bucket(ReplayFrame f)=>f.At.Ticks/(TimeSpan.TicksPerSecond*30);
            frames.Add(frame);
            for (int k=frames.Count-2;k>=1 && Bucket(frames[k-1])==Bucket(frame);k--)
            {
                var remove=frames[k];
                if (remove.At==pin || remove.At==anchor) continue;
                // Keep any break when a burst replaces a middle observation.
                var next=frames[k+1];
                for (int i=0;i<2;i++)
                    if (next.Changes[i]==ReplayChange.None) next.Changes[i]=remove.Changes[i];
                frames.RemoveAt(k);
            }
        }

        internal ReplayView View(DateTime now,int hours)
        {
            Trim(now);
            var begin=now.AddHours(-hours);
            return new ReplayView(frames.Where(f=>f.At>=begin && f.At<=now.AddSeconds(2)).ToArray());
        }
    }
}
