using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Everything the Stats tab shows, kept in stats.json:
///   events:   kicks, rejoins, crashes, freezes, recoveries (and how long until it was back in a game)
///   days:     per account per day: minutes running, minutes in a game, kicks, crashes, rejoins
///   samples:  every minute for the last 24 hours: CPU % and RAM per account, plus the CPU temperature
///   progress: leaderstats (coins, level…) read through the bridge every 5 minutes, kept for 30 days
/// Plus the daily summary (Telegram and the Discord webhook).
public static class History {
    public sealed class Event { public long At { get; set; } public long User { get; set; } public string Name { get; set; } = ""; public string Kind { get; set; } = ""; public string Why { get; set; } = ""; public long Place { get; set; } public int BackAfter { get; set; } = -1; }
    public sealed class Day { public int Run { get; set; } public int Game { get; set; } public int Kicks { get; set; } public int Crashes { get; set; } public int Rejoins { get; set; } }
    public sealed class Sample { public long T { get; set; } public float Cpu { get; set; } public float RamMb { get; set; } }
    public sealed class Point { public long T { get; set; } public double V { get; set; } }
    sealed class Store {
        public List<Event> Events { get; set; } = new();
        public Dictionary<string, Dictionary<string, Day>> Days { get; set; } = new();          // "2026-12-06" -> user -> day
        public Dictionary<string, List<Sample>> Samples { get; set; } = new();                  // user -> last 24 h
        public List<Point> Temp { get; set; } = new();
        public Dictionary<string, Dictionary<string, List<Point>>> Progress { get; set; } = new(); // user -> stat -> points
        public Dictionary<string, string> Names { get; set; } = new();
        public string LastSummary { get; set; } = "";
    }
    static readonly object mu = new();
    static Store? store;
    static string FilePath => Paths.File("stats.json");
    static Store S { get { if (store != null) return store; try { store = JsonSerializer.Deserialize<Store>(File.ReadAllText(FilePath)); } catch { } return store ??= new(); } }
    static bool dirty;
    public static event Action? Changed;

    /* ---------- settings ---------- */
    public static bool TrackProgress { get => Data.Options.Bool("statsProgress"); set { Data.Options["statsProgress"] = value; Data.Save(); } }
    public static bool Summary { get => Data.Options.Bool("dailySummary"); set { Data.Options["dailySummary"] = value; Data.Save(); } }
    public static string SummaryAt { get => Data.Options.Str("dailySummaryAt", "09:00"); set { Data.Options["dailySummaryAt"] = value; Data.Save(); } }

    static string Today => DateTime.Now.ToString("yyyy-MM-dd");
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static string NameOf(long user) {
        if (AccountStore.All().FirstOrDefault(a => a.UserId == user) is { } a) return a.Display != "" ? a.Display : a.Name;
        lock (mu) return S.Names.GetValueOrDefault(user.ToString(), "Account " + user);
    }
    static Day DayOf(string date, long user) {
        if (!S.Days.TryGetValue(date, out var d)) S.Days[date] = d = new();
        if (!d.TryGetValue(user.ToString(), out var x)) d[user.ToString()] = x = new();
        return x;
    }

    /* ---------- events (from Recover) ---------- */
    sealed class Pending { public long At; public uint Pid; public string Job = ""; public int Index; }
    static readonly Dictionary<long, Pending> waiting = new(); // kicked / crashed, not back in a game yet

    public static void Add(long user, string kind, string why = "", long place = 0, uint pid = 0) {
        lock (mu) {
            var e = new Event { At = Now, User = user, Name = NameOf(user), Kind = kind, Why = why, Place = place };
            S.Events.Add(e);
            if (S.Events.Count > 2000) S.Events.RemoveRange(0, S.Events.Count - 2000);
            var d = DayOf(Today, user);
            if (kind == "kick") d.Kicks++; else if (kind is "crash" or "frozen") d.Crashes++; else if (kind == "rejoin") d.Rejoins++;
            if (kind is "kick" or "crash" or "frozen") waiting[user] = new Pending { At = e.At, Pid = pid, Job = pid != 0 ? Accounts.JobFor(pid) : "", Index = S.Events.Count - 1 };
            dirty = true;
        }
        try { Changed?.Invoke(); } catch { }
    }

    /// called with the running Robloxes every few seconds: a kicked / crashed account back in a game gets its time
    public static void Seen(List<Proc> procs) {
        lock (mu) {
            foreach (var (user, w) in waiting.ToList()) {
                var p = procs.FirstOrDefault(x => x.UserId == user && x.PlaceId != 0);
                if (p == null) { if (Now - w.At > 3600_000) waiting.Remove(user); continue; }
                bool back = p.Pid != w.Pid || (Accounts.JobFor(p.Pid) is { Length: > 0 } j && j != w.Job);
                if (!back) continue;
                var secs = (int)((Now - w.At) / 1000);
                if (w.Index < S.Events.Count && S.Events[w.Index].User == user) S.Events[w.Index].BackAfter = secs;
                waiting.Remove(user); dirty = true;
            }
        }
    }

    /* ---------- the minute loop ---------- */
    static bool started;
    public static void Start() {
        if (started) return; started = true;
        _ = Task.Run(async () => {
            int minute = 0;
            while (true) {
                await Task.Delay(60_000);
                try { SampleNow(); } catch { }
                if (++minute % 5 == 0) { try { if (TrackProgress) await ReadProgress(); } catch { } Save(); }
                try { await MaybeSummary(); } catch { }
            }
        });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Save();
    }

    static void SampleNow() {
        var procs = Manager.List().Where(p => (p.HasWindow || p.Headless) && p.UserId != 0).ToList();
        long t = Now, cut = t - 24 * 3600_000;
        lock (mu) {
            foreach (var p in procs) {
                var d = DayOf(Today, p.UserId);
                d.Run++;
                if (p.PlaceId != 0 && !Accounts.LeftGame(p.Pid)) d.Game++;
                var key = p.UserId.ToString();
                if (!S.Samples.TryGetValue(key, out var l)) S.Samples[key] = l = new();
                l.Add(new Sample { T = t, Cpu = (float)Math.Round(p.Cpu, 1), RamMb = p.Ram / 1048576f });
                if (p.Name != "") S.Names[key] = p.Display != "" ? p.Display : p.Name;
            }
            foreach (var l in S.Samples.Values) l.RemoveAll(x => x.T < cut);
            foreach (var k in S.Samples.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) S.Samples.Remove(k);
            if (!double.IsNaN(TempGuard.Now)) S.Temp.Add(new Point { T = t, V = Math.Round(TempGuard.Now, 1) });
            S.Temp.RemoveAll(x => x.T < cut);
            // days older than 60 are dropped
            var old = DateTime.Now.AddDays(-60).ToString("yyyy-MM-dd");
            foreach (var k in S.Days.Keys.Where(k => string.CompareOrdinal(k, old) < 0).ToList()) S.Days.Remove(k);
            dirty = true;
        }
        try { Changed?.Invoke(); } catch { }
    }

    public static void Save() {
        lock (mu) {
            if (!dirty || store == null) return;
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(store)); dirty = false; } catch { }
        }
    }

    /* ---------- leaderstats through the bridge ---------- */
    const string ProgressLua = """
        local p = game:GetService("Players").LocalPlayer
        local ls = p and p:FindFirstChild("leaderstats")
        local out = {}
        if ls then for _, v in ipairs(ls:GetChildren()) do if v:IsA("ValueBase") then out[v.Name] = tostring(v.Value) end end end
        print("RHYSTATS" .. game:GetService("HttpService"):JSONEncode(out))
        """;
    static async Task ReadProgress() {
        foreach (var d in Hub.Instance.Devices.Where(x => x.UserId != 0).ToList()) {
            try {
                var res = await Mcp.Call("execute_script", new JsonObject { ["source"] = ProgressLua, ["account"] = d.UserId.ToString(), ["wait_seconds"] = 2 });
                var text = res.ToJsonString();
                var m = Regex.Match(Regex.Unescape(text), @"RHYSTATS(\{.*?\})(?=\\n|""|\n|$)");
                if (!m.Success || JsonNode.Parse(m.Groups[1].Value) is not JsonObject o) continue;
                long t = Now, cut = t - 30L * 24 * 3600_000;
                lock (mu) {
                    var key = d.UserId.ToString();
                    if (!S.Progress.TryGetValue(key, out var stats)) S.Progress[key] = stats = new();
                    foreach (var (name, v) in o) {
                        if (ParseNumber(v?.ToString() ?? "") is not { } n) continue;
                        if (!stats.TryGetValue(name, out var pts)) stats[name] = pts = new();
                        pts.Add(new Point { T = t, V = n });
                        pts.RemoveAll(x => x.T < cut);
                    }
                    dirty = true;
                }
            } catch { }
        }
        try { Changed?.Invoke(); } catch { }
    }
    /// "12,345", "1.2K", "3.4M", "5B", "$1.5T" -> a number
    public static double? ParseNumber(string s) {
        s = s.Trim().Replace(",", "").Replace("$", "").Replace(" ", "");
        if (s == "") return null;
        double mult = 1;
        var last = char.ToUpperInvariant(s[^1]);
        var suf = new Dictionary<char, double> { ['K'] = 1e3, ['M'] = 1e6, ['B'] = 1e9, ['T'] = 1e12, ['Q'] = 1e15 };
        if (suf.TryGetValue(last, out var mm)) { mult = mm; s = s[..^1]; }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v * mult : null;
    }
    public static string Short(double v) {
        var a = Math.Abs(v);
        return a >= 1e12 ? (v / 1e12).ToString("0.##") + "T" : a >= 1e9 ? (v / 1e9).ToString("0.##") + "B" : a >= 1e6 ? (v / 1e6).ToString("0.##") + "M" : a >= 1e4 ? (v / 1e3).ToString("0.#") + "K" : v.ToString("0.##");
    }

    /* ---------- reading it back (Stats tab, Telegram, summary) ---------- */
    public static List<Event> Events(int days) { long cut = Now - days * 86400_000L; lock (mu) return S.Events.Where(e => e.At >= cut).OrderByDescending(e => e.At).ToList(); }
    /// per day (oldest first), with every account's numbers
    public static List<(DateTime day, Dictionary<long, Day> users)> Days(int days) {
        var l = new List<(DateTime, Dictionary<long, Day>)>();
        lock (mu) for (int i = days - 1; i >= 0; i--) {
            var d = DateTime.Now.Date.AddDays(-i);
            var u = S.Days.TryGetValue(d.ToString("yyyy-MM-dd"), out var x) ? x.ToDictionary(kv => long.Parse(kv.Key), kv => kv.Value) : new();
            l.Add((d, u));
        }
        return l;
    }
    public static Dictionary<long, List<Sample>> Samples() { lock (mu) return S.Samples.ToDictionary(kv => long.Parse(kv.Key), kv => kv.Value.ToList()); }
    public static List<Point> Temps() { lock (mu) return S.Temp.ToList(); }
    public static Dictionary<long, Dictionary<string, List<Point>>> Progress() { lock (mu) return S.Progress.ToDictionary(kv => long.Parse(kv.Key), kv => kv.Value.ToDictionary(x => x.Key, x => x.Value.ToList())); }
    public static string Name(long user) => NameOf(user);
    /// the change in each leaderstat over the last `days` days: (stat, now, change)
    public static List<(string stat, double now, double change)> Gains(long user, int days) {
        long cut = Now - days * 86400_000L; var l = new List<(string, double, double)>();
        lock (mu) {
            if (!S.Progress.TryGetValue(user.ToString(), out var stats)) return l;
            foreach (var (name, pts) in stats) {
                var inRange = pts.Where(p => p.T >= cut).ToList(); if (inRange.Count == 0) continue;
                l.Add((name, inRange[^1].V, inRange[^1].V - inRange[0].V));
            }
        }
        return l.OrderByDescending(x => Math.Abs(x.Item3)).ToList();
    }
    public static string Hours(int minutes) => minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min";

    /// the summary text (the last 24 hours: today and yesterday's part)
    public static string SummaryText() {
        var days = Days(2); var since = DateTime.Now.AddHours(-24);
        var users = days.SelectMany(d => d.users.Keys).Distinct().ToList();
        var ev = Events(1);
        var lines = new List<string> { "📊 Rhyolite daily summary", "" };
        if (users.Count == 0 && ev.Count == 0) { lines.Add("No farming in the last 24 hours."); return string.Join("\n", lines); }
        int totalGame = 0;
        foreach (var u in users.OrderByDescending(u => days.Sum(d => d.users.GetValueOrDefault(u)?.Game ?? 0))) {
            int game = days[1].users.GetValueOrDefault(u)?.Game ?? 0; // today
            game += days[0].users.GetValueOrDefault(u)?.Game ?? 0;     // and yesterday (roughly the last day)
            totalGame += game;
            int kicks = ev.Count(e => e.User == u && e.Kind == "kick"), crashes = ev.Count(e => e.User == u && e.Kind is "crash" or "frozen");
            var line = $"• {NameOf(u)}: {Hours(game)} in game";
            if (kicks > 0) line += $", {kicks} kick{(kicks == 1 ? "" : "s")}";
            if (crashes > 0) line += $", {crashes} crash{(crashes == 1 ? "" : "es")}";
            var g = Gains(u, 1).Where(x => x.change != 0).Take(3).ToList();
            if (g.Count > 0) line += " · " + string.Join(", ", g.Select(x => $"{x.stat} {(x.change > 0 ? "+" : "")}{Short(x.change)}"));
            lines.Add(line);
        }
        lines.Insert(2, $"Total time in game: {Hours(totalGame)}"); lines.Insert(3, "");
        return string.Join("\n", lines);
    }

    static async Task MaybeSummary() {
        if (!Summary || !TimeSpan.TryParse(SummaryAt, out var at)) return;
        var now = DateTime.Now; var when = now.Date + at;
        string today; lock (mu) today = S.LastSummary;
        if (now < when || now > when.AddMinutes(30) || today == Today) return;
        lock (mu) { S.LastSummary = Today; dirty = true; }
        await SendSummary();
    }
    public static async Task SendSummary() {
        var text = SummaryText();
        Telegram.Broadcast(text);
        await Webhook.Send("Daily summary", text.Replace("📊 Rhyolite daily summary\n\n", ""), "summary");
    }
}
