using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TOKENER
{
    internal sealed class AlertOptions
    {
        public bool Low { get; set; } = true;
        public bool Recovery { get; set; } = true;
        public bool NewCards { get; set; } = true;
        public bool Expiry { get; set; } = true;
        public bool Fullscreen { get; set; } = true;
        public bool Quiet { get; set; }
        public string Start { get; set; } = "22:00";
        public string End { get; set; } = "08:00";
        public int[] Levels { get; set; } = { 20, 10, 5 };
        public int Red { get; set; } = 10;

        public static bool Time(string text, out TimeSpan t) =>
            TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out t);
        public bool Valid() => Levels?.Length == 3 && Levels.All(x => x > 0 && x < 100)
            && Levels[0] > Levels[1] && Levels[1] > Levels[2] && Red > 0 && Red < 100
            && Time(Start,out _) && Time(End,out _) && Start != End;
        public bool Muted(DateTime local, bool fullscreen)
        {
            if (Fullscreen && fullscreen) return true;
            if (!Quiet || !Time(Start,out var a) || !Time(End,out var b)) return false;
            var t = local.TimeOfDay;
            return a < b ? t >= a && t < b : t >= a || t < b;
        }
    }

    internal sealed class Alerts
    {
        sealed class Period
        {
            public int Minutes, Stage;
            public double Remaining;
            public DateTime? Reset;
        }
        readonly Period[] periods = new Period[2];
        int[] levels;
        long? count;
        string plan;
        HashSet<long> expiring = new HashSet<long>();

        static string LocalTime(DateTime utc) =>
            utc.ToLocalTime().ToString(Ui.T("M/d HH:mm","MMM d 'at' HH:mm"),Ui.Culture);

        public List<string> Observe(QuotaSnapshot data, AlertOptions options, DateTime now)
        {
            var lines = new List<string>();
            if (data == null || data.Error != null || data.NeedsLogin ||
                (data.Source != "Codex" && data.Source != "会话更新")) return lines;
            if (data.Plan != null && plan != null && plan != data.Plan)
            {
                periods[0] = periods[1] = null;
                count = null;
                expiring.Clear();
            }
            plan = data.Plan ?? plan;
            if (levels == null || !levels.SequenceEqual(options.Levels))
            {
                levels = options.Levels.ToArray();
                foreach (var previous in periods)
                    if (previous != null) previous.Stage = levels.Count(x => previous.Remaining <= x);
            }
            void Check(QuotaWindow w, int index)
            {
                if (w == null || w.ResetUtc <= now) return;
                var prev = periods[index];
                if (prev?.Minutes != w.Minutes) prev = null;
                var left = Math.Max(0,100 - w.UsedPercent);
                int stage = options.Levels.Count(x => left <= x);
                var label = QuotaRow.QuotaLabel(w,index+1);
                bool rolled = prev != null && prev.Reset <= now && w.ResetUtc > prev.Reset;
                bool restored = prev != null && left > prev.Remaining &&
                    (rolled || prev.Remaining == 0 || left == 100 ||
                     (prev.Stage > 0 && stage == 0 && w.ResetUtc > prev.Reset));
                var amount = left > 0 && left < 1 ? Ui.T("不足 1%","<1%") : left.ToString("0.#",Ui.Culture) + "%";
                if (restored && options.Recovery)
                    lines.Add(label + Ui.T("已恢复，剩余 "+amount," restored · "+amount+" left"));
                else if (options.Low && stage > (rolled ? 0 : prev?.Stage ?? 0))
                {
                    string line=label+(left==0 ? Ui.T("已用完"," used up") : Ui.T("剩余 "+amount," · "+amount+" left"));
                    if (w.ResetUtc.HasValue)
                    {
                        string reset=LocalTime(w.ResetUtc.Value);
                        line+=Ui.T("，"+reset+" 重置"," · Resets "+reset);
                    }
                    lines.Add(line);
                }
                periods[index] = new Period { Minutes=w.Minutes, Remaining=left, Reset=w.ResetUtc,
                    Stage=rolled || restored ? stage : Math.Max(stage,prev?.Stage ?? 0) };
            }
            Check(data.Primary,0);
            Check(data.Secondary,1);
            var cards = data.Resets;
            if (cards != null && data.Source == "Codex")
            {
                if (options.NewCards && cards.Count > count)
                {
                    long added=cards.Count-count.Value;
                    lines.Add(Ui.T("新增 "+added+" 张重置卡，现有 "+cards.Count+" 张",
                        added+(added==1 ? " new reset card" : " new reset cards")+" · "+cards.Count+" available"));
                }
                count = cards.Count;
                var soon = cards.Cards.Where(c => c.Expires > now && c.Expires <= now.AddHours(24))
                    .Select(c => c.Expires.Value.Ticks).ToList();
                if (options.Expiry && soon.Any(x => !expiring.Contains(x)))
                {
                    string first=LocalTime(new DateTime(soon.Min(),DateTimeKind.Utc));
                    lines.Add(Ui.T(soon.Count+" 张重置卡将在 24 小时内到期，最早 "+first,
                        soon.Count==1 ? "1 reset card expires within 24 hours · "+first :
                        soon.Count+" reset cards expire within 24 hours · First expiry "+first));
                }
                expiring = new HashSet<long>(soon);
            }
            return lines;
        }
    }
}
