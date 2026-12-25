using System;
using System.Collections.Generic;
using System.Linq;

namespace TOKENER
{
    // A copy of one official observation. No mutable snapshots or account information in results.
    internal sealed class FocusReading
    {
        internal readonly int Index, Minutes;
        internal readonly double Left;
        internal readonly DateTime At;
        internal readonly DateTime? Reset;
        // Format retained readings in the current UI language, including old sessions.
        internal string Name => QuotaRow.Duration(new QuotaWindow { Minutes=Minutes },Index+1,false);
        internal FocusReading(int index,QuotaWindow window,DateTime at)
        {
            Index=index;
            Minutes=window.Minutes;
            Left=100-window.UsedPercent;
            Reset=window.ResetUtc;
            At=at;
        }
        internal bool SamePeriod(FocusReading other)=>other!=null && Index==other.Index && Reset.HasValue &&
            Reset==other.Reset && Minutes==other.Minutes;
    }

    internal sealed class FocusLane
    {
        internal FocusReading Reading;
        internal int Index=>Reading.Index;
        internal double Left=>Reading.Left;
        internal double? After,Rate,ToReserve;
        internal double Available;
        internal bool CrossesReset;
        internal double ObservedMinutes;
    }

    internal sealed class FocusPreview
    {
        internal readonly List<FocusLane> Lanes=new List<FocusLane>();
        internal double? SafeMinutes;
        internal int? Rounds;
        internal bool Blocked,CrossesReset,Incomplete;
        internal DateTime? CheckAgain;
    }

    internal sealed class FocusRound
    {
        internal DateTime Began,Deadline,End;
        internal int Minutes,Reserve;
        internal bool Early=>End!=default(DateTime) && End<Deadline;
        internal readonly List<FocusReading> Start=new List<FocusReading>();
        readonly FocusReading[] last=new FocusReading[2];
        readonly bool[] changed=new bool[2];
        bool warned;
        internal void Capture(FocusReading point)
        {
            Start.Add(point);
            last[point.Index]=point;
        }

        internal void Update(FocusReading[] next,List<string> notices)
        {
            foreach (var first in Start)
            {
                int i=first.Index;
                var point=next[i];
                if (point==null || point.At<=Began || point.At>Deadline) continue;
                if (point.Minutes!=first.Minutes || point.Reset!=first.Reset || point.Left>last[i].Left || point.Reset<=point.At)
                    changed[i]=true;
                if (!warned && point.Minutes==last[i].Minutes && last[i].Left>Reserve && point.Left<=Reserve && !(point.Reset<=point.At))
                {
                    notices.Add(Ui.T("专注提醒 · "+point.Name+"额度已到 "+Reserve+"% 预留线。",
                        "Focus · "+point.Name+" · Your quota reached the "+Reserve+"% reserve."));
                    warned=true;
                }
                last[i]=point;
            }
        }

        internal bool Changed(int index,DateTime at)=>changed[index] || last[index]?.Reset<=at;
        internal FocusReading Last(int index)=>last[index];
        internal double? Delta(int index,DateTime? until=null)
        {
            var point=last[index];
            var at=until ?? End;
            if (point==null || point.At<=Began || point.At>at || !point.Reset.HasValue ||
                Changed(index,at) || (at-point.At).TotalMinutes>4) return null;
            return Start.First(p=>p.Index==index).Left-point.Left;
        }
    }

    internal sealed class FocusPlanner
    {
        // Retain one sample per minute plus the original anchor, only for this process.
        sealed class Pace
        {
            readonly List<FocusReading> samples=new List<FocusReading>();
            internal void Clear()=>samples.Clear();
            internal void Add(FocusReading point)
            {
                var last=samples.LastOrDefault();
                if (point==null || !point.SamePeriod(last) || point.At<=last.At ||
                    !Fresh(last.At,point.At) || point.Left>last.Left) Clear();
                if (point==null) return;
                samples.RemoveAll(s=>(point.At-s.At).TotalMinutes>30);
                if (samples.Count>1 && point.At.Ticks/TimeSpan.TicksPerMinute==last.At.Ticks/TimeSpan.TicksPerMinute)
                    samples[samples.Count-1]=point;
                else samples.Add(point);
            }

            internal double? Rate(out double elapsed)
            {
                elapsed=0;
                if (samples.Count<2) return null;
                var first=samples[0];
                var last=samples[samples.Count-1];
                elapsed=(last.At-first.At).TotalMinutes;
                double spent=first.Left-last.Left;
                if (elapsed<10 || spent<1 || samples.Count<4) return null;
                // A lone jump or a long idle tail is a poor predictor of the next session.
                int drops=0;
                DateTime change=first.At;
                for (int i=1;i<samples.Count;i++)
                    if (samples[i].Left<samples[i-1].Left) { drops++; change=samples[i].At; }
                if (drops<2 || (last.At-change).TotalMinutes>=10) return null;
                return spent/elapsed;
            }
        }

        const int Horizon=120;
        readonly FocusReading[] latest=new FocusReading[2];
        readonly Pace[] pace={new Pace(),new Pace()};
        string owner,plan;
        DateTime observed;
        static bool Fresh(DateTime stamp,DateTime now)=>(now-stamp).TotalMinutes<=4 && (now-stamp).TotalSeconds>=-2;
        void Invalidate()
        {
            Array.Clear(latest,0,latest.Length);
            foreach(var p in pace) p.Clear();
        }

        internal FocusRound Active { get; private set; }
        internal List<FocusRound> History { get; }=new List<FocusRound>();
        internal void ClearHistory()=>History.Clear();
        int?[] watch;
        internal bool Watching=>watch!=null;
        internal int WatchReserve { get; private set; }
        internal bool Watch(DateTime now,int reserve)
        {
            var state=Preview(now,25,reserve,1);
            if (state.Incomplete || !state.Blocked) return false;
            watch=latest.Select(x=>x?.Minutes).ToArray();
            WatchReserve=reserve;
            return true;
        }
        internal void CancelWatch()=>watch=null;

        void CheckWatch(DateTime now,List<string> notices)
        {
            if (!Watching) return;
            for (int i=0;i<latest.Length;i++)
            {
                if (watch[i].HasValue && latest[i]?.Minutes!=watch[i]) return;
                if (latest[i]!=null && (latest[i].Left<=WatchReserve || latest[i].Reset<=now)) return;
            }
            CancelWatch();
            notices.Add(Ui.T("开工提醒 · 各周期剩余额度已超过 "+WatchReserve+"%，可以重新规划。",
                "Ready to focus · All limits have more than "+WatchReserve+"% left."));
        }

        internal void Begin(DateTime now,int minutes,int reserve)
        {
            if (Active!=null) return;
            Active=new FocusRound { Began=now,Minutes=minutes,Reserve=reserve,Deadline=now.AddMinutes(minutes) };
            if (Fresh(observed,now))
                foreach (var point in latest)
                    if (point!=null && point.At<=now && !(point.Reset<=now)) Active.Capture(point);
        }

        internal void Finish(DateTime now)
        {
            if (Active==null) return;
            Active.End=now>Active.Deadline ? Active.Deadline : now<Active.Began ? Active.Began : now;
            History.Insert(0,Active);
            if (History.Count>5) History.RemoveAt(5);
            Active=null;
        }

        internal List<string> Advance(DateTime now)
        {
            var notices=new List<string>();
            if (Active!=null && now>=Active.Deadline)
            {
                Finish(Active.Deadline);
                notices.Add(Ui.T(History[0].Minutes+" 分钟专注结束，可以查看本轮复盘。",
                    "Your "+History[0].Minutes+"-minute focus session is over. Your recap is ready."));
            }
            return notices;
        }

        internal void Clear()
        {
            Invalidate();
            Active=null;
            CancelWatch();
            WatchReserve=0;
            ClearHistory();
            owner=plan=null;
            observed=default(DateTime);
        }

        internal List<string> Observe(QuotaSnapshot data,DateTime now)
        {
            var notices=new List<string>();
            if (data?.NeedsLogin==true || (owner!=null && data?.Scope!=null && owner!=data.Scope))
                Clear();
            if (data?.Source=="Codex" && plan!=null && data.Plan!=null && plan!=data.Plan) Clear();
            if (Active!=null && now>Active.Deadline) notices.AddRange(Advance(now));
            if (data?.Source=="会话更新") return notices;
            if (data?.Source!="Codex" || data.NeedsLogin || data.Error!=null ||
                String.IsNullOrEmpty(data.Scope) || !Fresh(data.UpdatedUtc,now))
            {
                Invalidate();
                return notices;
            }
            if (data.UpdatedUtc<=observed && observed<=now.AddSeconds(2)) return notices;
            if (observed>now.AddSeconds(2)) Clear();
            owner=data.Scope;
            plan=data.Plan ?? plan;
            observed=data.UpdatedUtc;
            void Read(int index,QuotaWindow value)
            {
                var point=value!=null && value.UsedPercent>=0 && value.UsedPercent<=100 ?
                    new FocusReading(index,value,observed) : null;
                latest[index]=point;
                pace[index].Add(point);
            }
            Read(0,data.Primary);
            Read(1,data.Secondary);
            Active?.Update(latest,notices);
            CheckWatch(now,notices);
            if (Active!=null && now>=Active.Deadline) notices.AddRange(Advance(now));
            return notices;
        }

        // A what-if using one completed round's actual cost. Never feed simulated usage into the pace.
        internal FocusPreview Replay(DateTime now,FocusRound round)
        {
            if (round==null || round.Early || !History.Contains(round) || round.Start.Count==0 ||
                !Fresh(observed,now) || round.End>now || latest.Count(x=>x!=null)!=round.Start.Count) return null;
            var result=new FocusPreview();
            foreach (var first in round.Start)
            {
                var point=latest[first.Index];
                var cost=round.Delta(first.Index);
                if (!first.SamePeriod(point) || point.Reset<=now.AddMinutes(round.Minutes) ||
                    !cost.HasValue || cost.Value<=0 || point.Left>round.Last(first.Index).Left) return null;
                result.Lanes.Add(new FocusLane { Reading=point, After=Math.Max(0,point.Left-cost.Value) });
            }
            return result;
        }

        internal FocusPreview Preview(DateTime now,double minutes,int reserve,double intensity)
        {
            var preview=new FocusPreview();
            if (!Fresh(observed,now)) return preview;
            double capacity=Horizon;
            foreach(var point in latest)
            {
                if (point==null) continue;
                if (point.Reset<=now) { preview.Incomplete=true; continue; }
                var lane=new FocusLane { Reading=point,Available=Math.Max(0,point.Left-reserve) };
                preview.Lanes.Add(lane);
                lane.Rate=pace[point.Index].Rate(out lane.ObservedMinutes)*intensity;
                if (point.Left<=reserve) preview.Blocked=true;
                if (point.Reset.HasValue)
                {
                    double remaining=(point.Reset.Value-now).TotalMinutes;
                    capacity=Math.Min(capacity,remaining);
                    lane.CrossesReset=remaining<=minutes;
                    if (lane.CrossesReset) preview.CrossesReset=true;
                }
                if (lane.Rate.HasValue)
                {
                    lane.ToReserve=lane.Available/lane.Rate.Value;
                    capacity=Math.Min(capacity,lane.ToReserve.Value);
                    if (!lane.CrossesReset) lane.After=Math.Max(0,point.Left-minutes*lane.Rate.Value);
                }
            }
            if (preview.Blocked)
            {
                var limited=preview.Lanes.Where(x=>x.Left<=reserve).ToList();
                if (limited.All(x=>x.Reading.Reset.HasValue)) preview.CheckAgain=limited.Max(x=>x.Reading.Reset);
            }
            if (preview.Lanes.Count>0 && !preview.Incomplete && preview.Lanes.All(x=>x.Rate.HasValue))
            {
                preview.SafeMinutes=capacity;
                if (!preview.CrossesReset) preview.Rounds=(int)Math.Floor((capacity+1e-8)/minutes);
            }
            return preview;
        }
    }
}
