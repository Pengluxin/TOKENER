using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace TOKENER
{
    // Compile with src/Quota.cs and /r:System.Web.Extensions.dll.
    // Pass --live to additionally exercise the installed Codex and current user's local records.
    internal static class QuotaTests
    {
        static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        static readonly DateTime Now = DateTime.UtcNow;
        static int count;

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            count++;
        }

        static Json Parse(string text)
        {
            return (Json)Serializer.DeserializeObject(text.Replace('\'', '"'));
        }

        static string Event(DateTime stamp, string id, int used)
        {
            return Serializer.Serialize(new
            {
                timestamp = stamp.ToString("o"), type = "event_msg",
                payload = new
                {
                    type = "token_count",
                    rate_limits = new
                    {
                        limit_id = id, plan_type = "plus",
                        primary = new { used_percent = used, window_minutes = 300, resets_at = new DateTimeOffset(Now).ToUnixTimeSeconds() + 3600 },
                        secondary = new { used_percent = 21, window_minutes = 10080, resets_at = new DateTimeOffset(Now).ToUnixTimeSeconds() + 86400 }
                    }
                }
            });
        }

        static void TestParser()
        {
            Check(QuotaReader.ParseResets(null)==null,"missing resets");
            Check(QuotaReader.ParseResets(Parse("{'availableCount':0}")).Count==0,"zero resets");
            var cards = QuotaReader.ParseResets(Parse(@"{'availableCount':5,'credits':[
                {'status':'available','expiresAt':null,'resetType':'codexRateLimits'},
                {'status':'available','expiresAt':2500000000},
                {'status':'available','expiresAt':2000000000},
                {'status':'redeemed','expiresAt':null},
                {'status':'available','expiresAt':1}]}"));
            Check(cards.Count==5 && cards.Cards.Count==3,"partial list and filtered rows");
            Check(cards.Cards[2].NoExpiry && cards.Cards[0].Expires<cards.Cards[1].Expires,"expiry order");
            Check(QuotaReader.ParseResets(Parse("{'availableCount':2,'credits':null}")).Cards.Count==0,"count only");
            var days = QuotaReader.ParseWeek(Parse(@"{'result':{'dailyUsageBuckets':[
                {'startDate':'2026-12-31','tokens':12345678901},
                {'startDate':'2026-12-26','tokens':10},
                {'startDate':'2026-12-25','tokens':500},
                {'startDate':'2027-01-02','tokens':40},
                {'startDate':'2026-12-29','tokens':-3},
                {'startDate':'2027-01-01','tokens':0}]}}"),new DateTime(2027,1,1));
            Check(days.Length==7 && days[0]==10 && days[5]==12345678901 && days[6]==0,"7 calendar days across year");
            Check(!days[1].HasValue && !days[3].HasValue,"missing or invalid day is not zero");
            Check(QuotaReader.ParseWeek(Parse("{'error':{}}"),Now)==null,"no usage service");
            string[] tiers = "free go plus pro prolite promax team self_serve_business_prolite self_serve_business_usage_based business ent26 hc_consumption law finserv enterprise_cbp_automation enterprise_cbp_usage_based enterprise edu edu_plus edu_pro sci sci_plus unknown".Split(' ');
            foreach (var code in tiers)
            {
                var limits = QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':{'planType':'"+code+"','primary':{'windowDurationMins':10080,'usedPercent':52}}}}"));
                Check(limits.Primary.Minutes == 10080 && limits.Secondary == null &&
                    (code == "unknown" ? limits.Plan == null : !String.IsNullOrEmpty(limits.Plan)),code);
            }
            QuotaSnapshot Snapshot(string json) => QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':"+json+"}}"));
            Check(Snapshot("{'planType':'prolite','credits':{'balance':'49.5'}}").Credits == "49.5", "balance only");
            Check(Snapshot("{'planType':'promax','credits':{'unlimited':true}}").Credits == "不限", "unlimited credits");
            Check(Snapshot("{'planType':'edu','credits':{'balance':'0'}}").Credits == "0","zero balance");
            Check(Snapshot("{'planType':'business','rateLimitReachedType':'workspace_member_usage_limit_reached'}").Notice != null,"member cap");
            Check(Snapshot("{'planType':'enterprise'}").Notice != null,"no quota");
            Check(Snapshot("{'planType':'future_plan','primary':{'usedPercent':0}}").Plan=="Future Plan","future tier");
            Check(Snapshot("{'primary':{'windowDurationMins':10080,'usedPercent':3},'secondary':{'windowDurationMins':300,'usedPercent':1}}").Primary.Minutes==300,"sort");
            Check(QuotaReader.ParseResponse(Parse("{'result':{'accountPlan':'pro','rateLimits':{}}}")).Plan=="Pro","account plan fallback");
            var notice = QuotaReader.ParseNotice(Parse(@"{'method':'account/rateLimits/updated','params':{
                'rateLimits':{'limitId':'codex','primary':{'usedPercent':15},'credits':{'balance':'0'}}}}"));
            Check(notice?.Primary?.UsedPercent == 15 && notice.Credits == "0", "notice with zero credits");
            Check(QuotaReader.ParseNotice(Parse(@"{'method':'account/rateLimits/updated','params':{
                'rateLimits':{'limitId':'other','primary':{'usedPercent':99}}}}")) == null, "ignore unrelated notices");
            Check(!new QuotaWindow { UsedPercent = 89.99 }.IsLow, "above 10 percent");
            Check(!new QuotaWindow { UsedPercent = 90 }.IsLow, "exactly 10 percent");
            Check(new QuotaWindow { UsedPercent = 90.01 }.IsLow, "below 10 percent");
            Check(new QuotaWindow { UsedPercent = 100 }.IsLow, "empty");
            var live = QuotaReader.ParseResponse(Parse(@"{
                'result': {
                    'rateLimits': {'limitId':'other','primary':{'usedPercent':20}},
                    'rateLimitsByLimitId': {
                        'codex': {'limitId':'codex', 'planType':'plus', 'primary':{
                            'usedPercent':37.5,'windowDurationMins':300,'resetsAt':1798017115},
                            'secondary':{'usedPercent':0,'windowDurationMins':10080},
                            'credits':{'hasCredits':true,'balance':'37.50'}}
                    }
                }
            }"));
            Check(live.Source == "Codex" && live.Primary.UsedPercent == 37.5 && live.Primary.Minutes == 300, "main bucket");
            Check(live.Primary.ResetUtc == new DateTime(2026, 12, 23, 9, 11, 55, DateTimeKind.Utc), "reset UTC");
            Check(live.Secondary.Minutes == 10080 && live.Secondary.UsedPercent == 0 && live.Secondary.ResetUtc == null, "weekly");
            Check(live.Plan == "Plus" && live.Credits == "37.5", "metadata");
            var old = QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':{'primary':{'usedPercent':111},'secondary':null}}}"));
            Check(old.Primary.UsedPercent == 100 && old.Secondary == null, "legacy response");
            Check(QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':{'primary':{}}}}")) == null, "missing is unknown");
            Check(QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':{'limitId':'other','primary':{'usedPercent':1}}}}")) == null, "specialty");
            Check(QuotaReader.ParseResponse(Parse("{'result':{'rateLimits':{'primary':{'usedPercent':-1}}}}")) == null, "invalid");
            var row = Parse(Event(Now, "codex", 70));
            var local = QuotaReader.ParseEvent(row, Now);
            Check(local.UpdatedUtc == Now && local.Primary.UsedPercent == 70 && local.Secondary.Minutes == 10080, "event");
            Check(QuotaReader.ParseEvent(Parse(Event(Now, "premium", 10)), Now) == null, "local specialty");
            Check(QuotaReader.ParseEvent(row, Now.AddHours(2)).Primary == null, "expired window");
            Check(QuotaReader.ParseEvent(row, Now.AddDays(2)) == null, "expired record");
            Check(QuotaReader.ParseEvent(row, Now.AddDays(-1)) == null, "future record");
        }

        static void TestTail()
        {
            string previous = Environment.GetEnvironmentVariable("CODEX_HOME");
            string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Environment.SetEnvironmentVariable("CODEX_HOME", temp);
                Check(QuotaReader.ReadLocal().Error != null, "missing history");
                string day = Path.Combine(temp, @"sessions\2026\12\23");
                Directory.CreateDirectory(day);
                string path=Path.Combine(day, "rollout-a.jsonl");
                File.WriteAllLines(path, new[] {
                    new string('x', 300000), Event(Now, "codex", 37), Event(Now, "premium", 12),
                    "{\"type\":\"token_count\",\"rate_limits\":" });
                File.WriteAllText(Path.Combine(day, "rollout-b.jsonl"), Event(Now.AddMinutes(-2), "codex", 45));
                var best = QuotaReader.ReadLocal();
                Check(best.Source == "本地记录" && best.Primary.UsedPercent == 37, "newest complete event");

                File.WriteAllText(path, Event(Now,"codex",15), System.Text.Encoding.UTF8);
                Check(QuotaReader.ReadLocal().Primary?.UsedPercent==15,"BOM and final line without newline");

                string Padded(DateTime at,int used,int chars)
                {
                    string suffix="\","+Event(at,"codex",used).Substring(1);
                    return "{\"extra\":\"".PadRight(chars-suffix.Length,'测')+suffix;
                }
                // Split CRLF at the read boundary. The limit counts decoded characters, not bytes.
                File.WriteAllText(path,new string('x',16384)+"\r\n"+Padded(Now,81,16385)+"\r"+
                    Padded(Now.AddSeconds(-1),72,16384));
                Check(QuotaReader.ReadLocal().Primary?.UsedPercent==72,"line size limit and split delimiters");

                string tail=Event(Now,"codex",33)+"\n"+Event(Now.AddSeconds(-1),"codex",27)+"\n";
                File.WriteAllText(path,"discarded prefix"+tail.PadRight(256*1024));
                Check(QuotaReader.ReadLocal().Primary?.UsedPercent==27,"discard partial first line even when suffix is valid JSON");
            }
            finally
            {
                Environment.SetEnvironmentVariable("CODEX_HOME", previous);
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
            }
        }

        public static void Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            TestParser();
            TestTail();
            if (Array.IndexOf(args, "--live") >= 0)
            {
                var timer = Stopwatch.StartNew();
                var cached = QuotaReader.ReadLocal();
                Console.WriteLine("local data available={0}, {1} ms", cached.Error == null, timer.ElapsedMilliseconds);
                timer.Restart();
                QuotaReader.Updated += snapshot => { };
                var live = QuotaReader.Read();
                Console.WriteLine("live data available={0}, {1} ms, window minutes={2}/{3}",
                    live.Source == "Codex", timer.ElapsedMilliseconds, live.Primary?.Minutes, live.Secondary?.Minutes);
                Check(live.Source == "Codex" && live.Error == null && (live.Primary != null || live.Secondary != null), "live connection");
                Console.WriteLine("Reset card count returned: {0}",live.Resets!=null);
                timer.Restart();
                var again = QuotaReader.Read();
                var week = QuotaReader.ReadWeek(DateTime.Today);
                Console.WriteLine("Daily usage returned for {0} days",week==null ? 0 : Array.FindAll(week,n=>n.HasValue).Length);
                var history = QuotaReader.ReadWeek(DateTime.Today,60);
                Console.WriteLine("History coverage out of 60: {0}", history == null ? 0 : Array.FindAll(history,n=>n.HasValue).Length);
                QuotaReader.Stop();
                Check(week!=null && week.Length==7 && Array.Exists(week,n=>n.HasValue),"account usage");
                Check(again.Source == "Codex" && again.UpdatedUtc > live.UpdatedUtc, "repeat query");
                Console.WriteLine("repeat request and shutdown {0} ms", timer.ElapsedMilliseconds);
            }
            Console.WriteLine("Passed {0} checks.", count);
        }
    }
}
