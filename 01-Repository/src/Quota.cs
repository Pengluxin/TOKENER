using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace TOKENER
{
    internal sealed class QuotaWindow
    {
        public double UsedPercent { get; set; }
        internal static int WarningPercent = 10;
        public bool IsLow => UsedPercent > 100 - WarningPercent;
        public int Minutes { get; set; }
        public DateTime? ResetUtc { get; set; }
    }

    internal sealed class ResetCard
    {
        public string Title, Description, Scope;
        public DateTime? Granted, Expires;
        public bool NoExpiry;
    }

    internal sealed class ResetSummary
    {
        public long Count;
        public readonly List<ResetCard> Cards = new List<ResetCard>();
    }

    internal sealed class QuotaSnapshot
    {
        // Ephemeral process-local identity. Never included in preferences, exports or diagnostics.
        internal string Scope;
        public ResetSummary Resets { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public string Source { get; set; }
        public string Plan { get; set; }
        public string Error { get; set; }
        public bool NeedsLogin { get; set; }
        public QuotaWindow Primary { get; set; }
        public QuotaWindow Secondary { get; set; }
        public string Credits { get; set; }
        public string Notice { get; set; }
        public bool HasWindows => Primary != null || Secondary != null;
    }

    // Called on a background thread. Only Codex itself handles credentials and network access.
    internal static class QuotaReader
    {
        internal static long?[] ParseWeek(Json response, DateTime today, int length = 7)
        {
            var result = Value(response, "result") as Json;
            var rows = Value(result,"dailyUsageBuckets") as object[];
            if (rows == null) return null;
            var days = new long?[length];
            foreach (var item in rows)
            {
                var row = item as Json;
                if (!DateTime.TryParseExact(Text(row,"startDate"),"yyyy-MM-dd",Invariant,
                    DateTimeStyles.None,out DateTime date)) continue;
                int index = length - 1 - (today.Date - date).Days;
                if (index >= 0 && index < length && long.TryParse(Text(row,"tokens"), NumberStyles.Integer,
                    Invariant,out long tokens) && tokens >= 0)
                    days[index] = tokens;
            }
            return days;
        }

        public static long?[] ReadWeek(DateTime today, int length = 7, string scope = null)
        {
            try
            {
                Channel current;
                lock (Sync) current = channel;
                if (current == null) return null;
                var reply = current.Usage(scope);
                lock (Sync) if (channel != current || (scope!=null && current.Scope!=scope)) return null;
                return ParseWeek(reply, today, length);
            }
            catch (Exception) { return null; }
        }

        const string Local = "本地记录";
        const string Missing = "未找到 Codex，请安装或更新 Codex";
        const string Offline = "暂时无法获取额度，请检查网络或登录状态";
        const string Unavailable = "当前账户未提供 Codex 额度";
        const int TimeoutMs = 12000;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        internal static volatile bool AllowSessions = false;
        public static QuotaSnapshot Read() => ReadUsing(null);

        internal static QuotaSnapshot ReadUsing(string component,string expectedScope=null,bool allowFallback=true)
        {
            string error = Offline;
            try
            {
                string path = component ?? FindCodex();
                if (path == null) error = Missing;
                else
                {
                    var response = Request(path);
                    if (Value(response, "needsLogin") is bool)
                        return SignedOut(Text(response,"accountType") == "apiKey");
                    // A successful response without Codex windows is authoritative.
                    // Never substitute usage from an older login in this case.
                    if (Value(response, "result") is Json)
                    {
                        var snapshot=ParseResponse(response) ?? new QuotaSnapshot { Error = Unavailable };
                        snapshot.Scope=Value(response,"localScope") as string;
                        return snapshot;
                    }

                    string scope=Value(response,"localScope") as string;
                    var rpcError = Value(response, "error") as Json;
                    var reason = Text(Value(rpcError, "data") as Json, "reason");
                    if (reason == "usageUnavailable")
                        return new QuotaSnapshot { Error = Unavailable, Scope=scope };
                    string detail = Text(rpcError, "message") ?? "";
                    if (detail.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        detail.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        detail.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0)
                        return SignedOut();
                    if (scope!=null && expectedScope!=null && scope!=expectedScope)
                        return new QuotaSnapshot { Scope=scope, Error=Offline };
                }
            }
            catch (InvalidDataException) { return new QuotaSnapshot { Error = "组件校验失败，请重新下载完整安装包。" }; }
            catch (UnauthorizedAccessException) { error = "无法访问 Codex 组件，请检查当前用户的文件权限。"; }
            catch (IOException) { error = "请检查磁盘可用空间和网络连接，然后点击刷新。"; }
            catch (Exception) { /* Never expose raw server messages or paths in the panel. */ }
            if (!allowFallback || !AllowSessions) return new QuotaSnapshot { Error=error };
            var cached = ReadLocal();
            return cached.Error == null ? cached : new QuotaSnapshot { Error = error };
        }

        static QuotaSnapshot SignedOut(bool apiKey = false) => new QuotaSnapshot
        {
            NeedsLogin = true, Error = apiKey ?
                "当前 Codex 使用 API 密钥。继续登录将把本机 Codex 切换为 ChatGPT 账户。" :
                "登录后，即可在任务栏查看 Codex 剩余额度。"
        };

        static string bundledPath;
        static string Bundled()
        {
            if (bundledPath != null && File.Exists(bundledPath)) return bundledPath;
            var assembly = Assembly.GetExecutingAssembly();
            using (var payload = assembly.GetManifestResourceStream("codex.gz"))
            {
                if (payload == null) return null;
                string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string root=Path.Combine(local,"TOKENER");
                string here=Path.GetDirectoryName(assembly.Location);
                if (!string.Equals(here,Path.Combine(local,"Programs","TOKENER"),StringComparison.OrdinalIgnoreCase))
                    using (var registration=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TOKENER"))
                        if (string.Equals(here,registration?.GetValue("InstallLocation") as string,StringComparison.OrdinalIgnoreCase))
                            root=here;
                var dir=Path.Combine(root,"runtime-0.180.0-x64");
                Directory.CreateDirectory(dir);
                if ((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0) throw new IOException("运行组件目录不能是链接。");
                var exe = Path.Combine(dir, "codex.exe");
                bool Valid(string path)
                {
                    if (!File.Exists(path) || new FileInfo(path).Length != 412357936) return false;
                    using (var sha = SHA256.Create())
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                        64 * 1024, FileOptions.SequentialScan))
                        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") ==
                            "1CED3037C27AB68BD7E53E7EF5801293FEA743EC7474B6318D2788C8D0BBF9A2";
                }
                foreach (var name in new[] { "LICENSE-Codex.txt", "NOTICE-Codex.txt" })
                    using (var source = assembly.GetManifestResourceStream(name))
                    using (var target = File.Create(Path.Combine(dir, name))) source.CopyTo(target);
                if (!Valid(exe))
                {
                    var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        using (var gzip = new GZipStream(payload, CompressionMode.Decompress))
                        using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                            gzip.CopyTo(output);
                        if (!Valid(tmp)) throw new InvalidDataException();
                        if (File.Exists(exe)) File.Replace(tmp, exe, null);
                        else File.Move(tmp, exe);
                    }
                    finally { if (File.Exists(tmp)) File.Delete(tmp); }
                }
                return bundledPath = exe;
            }
        }

        static string FindCodex()
        {
            var bundled = Bundled();
            if (bundled != null) return bundled;
            // The Store app includes a native CLI but doesn't always add it to Explorer's PATH.
            const string packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(packages))
                {
                    if (key != null)
                    {
                        foreach (string name in key.GetSubKeyNames().Where(n =>
                            n.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) &&
                            n.EndsWith("__2p2nqsd0c76g0", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase))
                        {
                            using (var app = key.OpenSubKey(name))
                            {
                                var root = app?.GetValue("PackageRootFolder") as string;
                                if (String.IsNullOrEmpty(root)) continue;
                                string exe = Path.Combine(root, @"app\resources\codex.exe");
                                if (File.Exists(exe)) return exe;
                            }
                        }
                    }
                }
            }
            catch (Exception) { /* Standalone installations may not have an AppX registry entry. */ }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dirs = new[] { Path.Combine(local, @"Programs\Codex\resources"), Path.Combine(profile, @".codex\bin") }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") == "ARM64" ? "arm64" : "x64";
            string triple = (arch == "arm64" ? "aarch64" : "x86_64") + "-pc-windows-msvc";
            foreach (string entry in dirs)
            {
                string dir = entry.Trim().Trim('"');
                // Avoid shell wrappers, relative paths and network shares.
                if (dir.Length < 3 || dir[1] != ':' || dir[2] != '\\' || dir.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    continue;
                string exe = Path.Combine(dir, "codex.exe");
                if (File.Exists(exe)) return exe;
                if (!File.Exists(Path.Combine(dir, "codex.cmd"))) continue;
                string npm = Path.Combine(dir, @"node_modules\@openai");
                foreach (string pkg in new[] { "codex", "codex-win32-" + arch, @"codex\node_modules\@openai\codex-win32-" + arch })
                {
                    exe = Path.Combine(npm, pkg, "vendor", triple, "codex", "codex.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            return null;
        }

        // The meter keeps one stdio connection. One-shot callers close it after reading.
        public static event Action<QuotaSnapshot> Updated;
        public static event Action AccountChanged;
        static readonly object Sync = new object();
        static Channel channel;
        static bool stopped;
        static Process login;
        static readonly byte[] sessionKey = Guid.NewGuid().ToByteArray();

        internal static string AccountScope(Json state,string fallback)
        {
            var info=Value(state,"account") as Json;
            string id=Text(state,"userId");
            if (string.IsNullOrEmpty(id)) id=Text(info,"email");
            if (string.IsNullOrEmpty(id)) return fallback;
            using (var tag=new HMACSHA256(sessionKey))
                return Convert.ToBase64String(tag.ComputeHash(Encoding.UTF8.GetBytes(
                    id.Length.ToString(Invariant)+":"+id+Text(info,"workspaceName"))));
        }

        public static bool Login()
        {
            try
            {
                var exe = FindCodex();
                if (exe == null) return false;
                using (var child = new Process { StartInfo = new ProcessStartInfo(exe, "login") {
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    CreateNoWindow = true, UseShellExecute = false,
                    RedirectStandardOutput = true, RedirectStandardError = true
                }})
                {
                    lock (Sync)
                    {
                        if (stopped || login != null) return false;
                        channel?.Dispose();
                        channel = null;
                        child.Start();
                        login = child;
                    }
                    try
                    {
                        child.BeginOutputReadLine();
                        child.BeginErrorReadLine();
                        return child.WaitForExit(180000) && child.ExitCode == 0;
                    }
                    finally
                    {
                        lock (Sync)
                        {
                            login = null;
                            if (!child.HasExited) child.Kill();
                        }
                    }
                }
            }
            catch (Exception) { return false; }
        }

        public static void Stop()
        {
            lock (Sync)
            {
                stopped = true;
                try { if (login != null && !login.HasExited) login.Kill(); } catch (Exception) { }
                channel?.Dispose();
                channel = null;
            }
        }

        static Json Request(string exe)
        {
            Channel current;
            lock (Sync)
            {
                if (stopped) return null;
                if (channel == null || channel.Path != exe || channel.Dead)
                {
                    channel?.Dispose();
                    channel = new Channel(exe);
                }
                current = channel;
            }
            bool keep = false;
            try
            {
                var answer = current.Query();
                keep = Value(answer,"result") is Json && Updated != null;
                return answer;
            }
            finally
            {
                lock (Sync)
                    if (!keep && channel == current) { channel.Dispose(); channel = null; }
            }
        }

        internal static QuotaSnapshot ParseNotice(Json message)
        {
            if (Text(message,"method") != "account/rateLimits/updated") return null;
            var args = Value(message,"params") as Json;
            return ParseLimits(Value(args,"rateLimits") as Json, "Codex", DateTime.UtcNow);
        }

        sealed class Channel : IDisposable
        {
            public readonly string Path;
            readonly Process process;
            readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
            volatile TaskCompletionSource<Json> pending;
            volatile int requestId;
            volatile bool closed;
            internal volatile string Scope;
            readonly string anonymous = Guid.NewGuid().ToString("N");
            volatile int revision;
            public bool Dead => closed || process.HasExited;

            public Channel(string path)
            {
                Path = path;
                process = Process.Start(new ProcessStartInfo(path, "app-server") {
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    CreateNoWindow = true, UseShellExecute = false,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                });
                try
                {
                    process.OutputDataReceived += Receive;
                    process.BeginErrorReadLine();
                    process.BeginOutputReadLine();
                }
                catch { Dispose(); throw; }
            }

            void Receive(object sender, DataReceivedEventArgs e)
            {
                if (closed) return;
                if (e.Data == null) { closed = true; pending?.TrySetResult(null); return; }
                try
                {
                    var message = serializer.DeserializeObject(e.Data) as Json;
                    if (Value(message,"id") is int id && id == requestId && !message.ContainsKey("method"))
                        pending?.TrySetResult(message);
                    else if (Text(message,"method")=="account/updated" &&
                        Text(Value(message,"params") as Json,"reason")!="workspaceRoutingReady")
                    {
                        bool active=Scope!=null;
                        Scope=null;
                        revision++;
                        if (active) AccountChanged?.Invoke();
                    }
                    else if (Scope!=null && ParseNotice(message) is QuotaSnapshot update && !closed)
                    {
                        update.Scope=Scope;
                        Updated?.Invoke(update);
                    }
                }
                catch (Exception) { /* Ignore unrelated or incomplete notifications. */ }
            }

            Json Send(string method, string parameters, Stopwatch timer)
            {
                var reply = new TaskCompletionSource<Json>();
                int id = ++requestId;
                pending = reply;
                try
                {
                    if (Dead) return null;
                    process.StandardInput.WriteLine("{\"id\":" + id + ",\"method\":\"" + method + "\"" + parameters + "}");
                    return reply.Task.Wait(Math.Max(0, TimeoutMs - (int)timer.ElapsedMilliseconds)) ? reply.Task.Result : null;
                }
                // Send is serialized by Query/Usage. Release the raw response between polls.
                finally { pending = null; }
            }

            public Json Usage(string expectedScope)
            {
                lock (this)
                {
                    if (Scope==null || (expectedScope!=null && Scope!=expectedScope)) return null;
                    return Send("account/usage/read", @",""params"":{}", Stopwatch.StartNew());
                }
            }

            public Json Query()
            {
                lock (this)
                {
                    var timer = Stopwatch.StartNew();
                    if (requestId == 0)
                    {
                        var init = Send("initialize", @",""params"":{""clientInfo"":{""name"":""TOKENER"",""title"":""TOKENER"",""version"":""3.5.6""}}", timer);
                        if (Value(init,"result") == null) return null;
                        process.StandardInput.WriteLine(@"{""method"":""initialized""}");
                    }
                    // Check on every poll. Two different accounts can have exactly the same tier.
                    var auth = Send("account/read", @",""params"":{""refreshToken"":false}", timer);
                    int start=revision;
                    if (!(Value(auth,"result") is Json state)) return null;
                    var accountInfo=Value(state,"account") as Json;
                    if (accountInfo==null || Text(accountInfo,"type")=="apiKey")
                        return new Json { ["needsLogin"]=true, ["accountType"]=Text(accountInfo,"type") };
                    string current=AccountScope(state,anonymous);
                    if (Scope!=null && Scope!=current)
                    {
                        Scope=null;
                        AccountChanged?.Invoke();
                    }
                    var reply = Send("account/rateLimits/read", @",""params"":{""excludeResetCreditDetails"":false}",timer);
                    if (revision!=start) return null;
                    if (reply==null) reply=new Json();
                    reply["localScope"]=current;
                    if (Value(reply,"result") is Json result)
                    {
                        Scope=current;
                        if (Text(accountInfo,"type")=="chatgpt") result["accountPlan"]=Text(accountInfo,"planType");
                    }
                    return reply;
                }
            }

            public void Dispose()
            {
                closed = true;
                pending?.TrySetResult(null);
                try
                {
                    try { process.StandardInput.Close(); } catch (IOException) { }
                    if (!process.WaitForExit(600)) process.Kill();
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                finally { process.Dispose(); }
            }
        }

        // Visit the newest dates first and avoid following directory junctions.
        static IEnumerable<DirectoryInfo> DateDirectories(DirectoryInfo parent, string pattern)
        {
            return parent.EnumerateDirectories(pattern)
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && d.Name.All(Char.IsDigit))
                .OrderByDescending(d => d.Name, StringComparer.Ordinal);
        }

        // Read only small tails of recent rollouts, including sessions resumed on a later day.
        // Callers always see the event timestamp and can distinguish this fallback from live data.
        public static string SessionFolder()
        {
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (String.IsNullOrWhiteSpace(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            return Path.Combine(home, "sessions");
        }

        static bool Contains(char[] buffer, int start, int end, string marker)
        {
            for (int i=start; i<=end-marker.Length; i++)
            {
                if (buffer[i]!=marker[0]) continue;
                int n=1;
                while (n<marker.Length && buffer[i+n]==marker[n]) n++;
                if (n==marker.Length) return true;
            }
            return false;
        }

        // StreamReader keeps BOM detection and UTF-8 decoding across reads. Hold at most
        // one valid line plus its delimiter, never materializing oversized log messages.
        const int MaxEventChars = 16384;
        static IEnumerable<string> EventLines(StreamReader reader, bool skipLine, char[] buffer)
        {
            int used=0;
            while (true)
            {
                int read=reader.Read(buffer,used,buffer.Length-used);
                int end=used+read;
                if (read==0) buffer[end++]='\n'; // A final line need not have a newline.
                int start=0;
                for (int i=used;i<end;i++)
                {
                    if (buffer[i]!='\n' && buffer[i]!='\r') continue;
                    if (!skipLine && Contains(buffer,start,i,"\"token_count\"") &&
                        Contains(buffer,start,i,"\"rate_limits\""))
                        yield return new string(buffer,start,i-start);
                    skipLine=false;
                    start=i+1;
                }
                if (read==0) yield break;
                used=end-start;
                if (used>MaxEventChars) skipLine=true;
                if (skipLine) used=0;
                else if (used==buffer.Length) Array.Resize(ref buffer,MaxEventChars+1); // File grew during the read.
                else if (start>0 && used>0) Array.Copy(buffer,start,buffer,0,used);
            }
        }

        public static QuotaSnapshot ReadLocal(DateTime? since = null)
        {
            QuotaSnapshot latest = null;
            try
            {
                var root = new DirectoryInfo(SessionFolder());
                var clock = Stopwatch.StartNew();
                var serializer = new JavaScriptSerializer();
                var days = DateDirectories(root, "????")
                    .SelectMany(year => DateDirectories(year, "??"))
                    .SelectMany(month => DateDirectories(month, "??"))
                    .TakeWhile(day => clock.ElapsedMilliseconds < 500);
                var files = days.SelectMany(day => day.EnumerateFiles("rollout-*.jsonl"))
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
                    .Where(f => !since.HasValue || f.LastWriteTimeUtc >= since.Value)
                    .TakeWhile(f => clock.ElapsedMilliseconds < 500)
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(12);
                char[] buffer=null;
                foreach (FileInfo file in files)
                {
                    if (clock.ElapsedMilliseconds > 1000) break;
                    try
                    {
                        using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete))
                        {
                            long length=stream.Length;
                            stream.Position = Math.Max(0, length - 256 * 1024);
                            using (var reader = new StreamReader(stream, Encoding.UTF8))
                            {
                                int capacity=(int)Math.Min(length,MaxEventChars)+1;
                                if (buffer==null || buffer.Length<capacity) buffer=new char[capacity];
                                foreach (var line in EventLines(reader,stream.Position!=0,buffer))
                                {
                                    QuotaSnapshot record;
                                    try { record = ParseEvent(serializer.DeserializeObject(line) as Json, DateTime.UtcNow); }
                                    catch (ArgumentException) { continue; } // Incomplete last line.
                                    catch (InvalidOperationException) { continue; }
                                    if (record != null && (latest == null || latest.UpdatedUtc < record.UpdatedUtc))
                                        latest = record;
                                }
                            }
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception) { /* No accessible history. */ }
            return latest ?? new QuotaSnapshot { Error = "暂无可用的本地额度记录" };
        }

        internal static QuotaSnapshot ParseEvent(Json row, DateTime now)
        {
            Json payload = Value(row, "payload") as Json;
            if (Text(row, "type") != "event_msg" || Text(payload, "type") != "token_count") return null;
            DateTime stamp;
            if (!DateTime.TryParse(Text(row, "timestamp"), Invariant, DateTimeStyles.AssumeUniversal |
                DateTimeStyles.AdjustToUniversal, out stamp) || stamp < now.AddDays(-1) || stamp > now.AddMinutes(2))
                return null;
            var record = ParseLimits(Value(payload, "rate_limits") as Json, Local, stamp);
            if (record == null) return null;
            if (!record.HasWindows)
                return record.Credits != null && stamp.AddMinutes(15) > now ? record : null;
            if ((record.Primary?.ResetUtc ?? stamp.AddMinutes(15)) <= now) record.Primary = null;
            if ((record.Secondary?.ResetUtc ?? stamp.AddMinutes(15)) <= now) record.Secondary = null;
            return record.Primary != null || record.Secondary != null ? record : null;
        }

        internal static QuotaSnapshot ParseResponse(Json response)
        {
            var result = Value(response, "result") as Json;
            var buckets = Value(result, "rateLimitsByLimitId") as Json;
            var limits = Value(buckets, "codex") as Json ?? Value(result, "rateLimits") as Json;
            var snapshot = ParseLimits(limits, "Codex", DateTime.UtcNow);
            string fallback = PlanName(Text(result, "accountPlan"));
            if (snapshot == null && fallback != null)
                snapshot = new QuotaSnapshot { Source = "Codex", UpdatedUtc = DateTime.UtcNow, Notice = Unavailable };
            if (snapshot != null)
            {
                if (snapshot.Plan == null) snapshot.Plan = fallback;
                snapshot.Resets = ParseResets(Value(result,"rateLimitResetCredits") as Json);
            }
            return snapshot;
        }

        internal static ResetSummary ParseResets(Json input)
        {
            if (!long.TryParse(Text(input,"availableCount"),NumberStyles.Integer,Invariant,out long count) || count < 0)
                return null;
            var summary = new ResetSummary { Count = count };
            if (count == 0 || !(Value(input,"credits") is object[] rows)) return summary;
            DateTime? FromEpoch(Json row,string field)
            {
                if (long.TryParse(Text(row,field),out long seconds) && seconds > 0 && seconds <= 253402300799L)
                    return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
                return null;
            }
            foreach (var item in rows)
            {
                var row = item as Json;
                if (Text(row,"status") != "available") continue;
                var expires = FromEpoch(row,"expiresAt");
                if (expires <= DateTime.UtcNow) continue;
                string title = Text(row,"title").Trim();
                summary.Cards.Add(new ResetCard {
                    Title = title.Length == 0 || title == "Rate-limit reset" ? "额度重置卡" : title,
                    Description = Text(row,"description").Trim(),
                    Scope = Text(row,"resetType") == "codexRateLimits" ? "Codex 额度" : "未提供适用范围",
                    Granted = FromEpoch(row,"grantedAt"), Expires = expires,
                    NoExpiry = row.ContainsKey("expiresAt") && row["expiresAt"] == null
                });
            }
            summary.Cards.Sort((a,b) => (a.Expires ?? DateTime.MaxValue).CompareTo(b.Expires ?? DateTime.MaxValue));
            if (summary.Cards.Count > count) summary.Cards.RemoveRange((int)count,summary.Cards.Count-(int)count);
            return summary;
        }

        internal static string PlanName(string code)
        {
            if (String.IsNullOrWhiteSpace(code) || code.Length > 80 ||
                !code.All(c => Char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ' ')) return null;
            switch (code.ToLowerInvariant())
            {
                case "unknown": return null;
                case "prolite": return "Pro Lite";
                case "promax": return "Pro Max";
                case "self_serve_business_prolite": return "Business Pro Lite";
                case "self_serve_business_usage_based": return "Business 按量";
                case "enterprise_cbp_automation": return "Enterprise 自动化";
                case "enterprise_cbp_usage_based": return "Enterprise 按量";
                case "ent26": return "Ent26";
                case "hc_consumption": return "HC Consumption";
                case "finserv": return "FinServ";
                default: return Invariant.TextInfo.ToTitleCase(code.Replace('_',' ').Replace('-',' ').ToLowerInvariant());
            }
        }

        static QuotaSnapshot ParseLimits(Json limits, string source, DateTime at)
        {
            string id = Text(limits, "limitId", "limit_id");
            if (!String.IsNullOrEmpty(id) && !String.Equals(id, "codex", StringComparison.OrdinalIgnoreCase)) return null;
            var primary = ParseWindow(Value(limits, "primary") as Json);
            var secondary = ParseWindow(Value(limits, "secondary") as Json);
            // Keep the short period first even if the server sends the weekly window first.
            if (primary != null && secondary != null && secondary.Minutes > 0 && primary.Minutes > secondary.Minutes)
            {
                var temp = primary; primary = secondary; secondary = temp;
            }
            var credits = Value(limits, "credits") as Json;
            string balance = null;
            decimal amount;
            if (Equals(Value(credits, "unlimited"), true)) balance = "不限";
            else if (Decimal.TryParse(Text(credits, "balance"), NumberStyles.Float, Invariant, out amount) &&
                     amount >= 0)
                balance = amount.ToString("0.##", Invariant);
            else if (Equals(Value(credits,"hasCredits","has_credits"),true)) balance = "可用";
            string plan = PlanName(Text(limits,"planType","plan_type"));
            string notice = null;
            switch (Text(limits,"rateLimitReachedType","rate_limit_reached_type"))
            {
                case "workspace_owner_credits_depleted": notice = "工作区点数已用尽，请联系管理员。"; break;
                case "workspace_member_credits_depleted": notice = "个人分配的工作区点数已用尽。"; break;
                case "workspace_owner_usage_limit_reached": notice = "工作区已达到用量上限。"; break;
                case "workspace_member_usage_limit_reached": notice = "已达到工作区为你设置的用量上限。"; break;
                case "rate_limit_reached": notice = "已达到当前额度上限。"; break;
            }
            if (primary == null && secondary == null && balance == null && notice == null)
            {
                if (plan == null) return null;
                notice = "当前账户未返回固定周期额度或点数余额。";
            }
            return new QuotaSnapshot
            {
                Source = source, UpdatedUtc = at, Plan = plan, Credits = balance, Notice = notice,
                Primary = primary, Secondary = secondary
            };
        }

        static QuotaWindow ParseWindow(Json data)
        {
            double used;
            if (!Double.TryParse(Text(data, "usedPercent", "used_percent"), NumberStyles.Float, Invariant, out used)
                || Double.IsNaN(used) || Double.IsInfinity(used) || used < 0) return null;
            int minutes;
            Int32.TryParse(Text(data, "windowDurationMins", "window_minutes"), out minutes);
            long epoch;
            DateTime? reset = null;
            if (Int64.TryParse(Text(data, "resetsAt", "resets_at"), out epoch) && epoch > 0 && epoch <= 253402300799L)
                reset = DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime;
            return new QuotaWindow { UsedPercent = Math.Min(100, used), Minutes = Math.Max(0, minutes), ResetUtc = reset };
        }

        static object Value(Json data, string name, string alias = null)
        {
            object value;
            return data != null && (data.TryGetValue(name, out value) || (alias != null && data.TryGetValue(alias, out value)))
                ? value : null;
        }

        static string Text(Json data, string name, string alias = null)
        {
            return Convert.ToString(Value(data, name, alias), Invariant);
        }
    }
}
