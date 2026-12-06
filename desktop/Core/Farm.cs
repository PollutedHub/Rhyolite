using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// A saved farming setup: which accounts, which game (or private server, or whoever to follow), how they join,
/// whether they hop servers, and when it runs by itself.
public sealed class FarmPreset {
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "New farm";
    public List<long> Accounts { get; set; } = new();
    public long Place { get; set; }
    public string PlaceName { get; set; } = "";
    /// a private server link (roblox.com/share?code=… or a game link with privateServerLinkCode=…), "" for public servers
    public string Link { get; set; } = "";
    /// own: each account finds its own server; same: all into the first one's server; follow: join FollowUser
    public string Mode { get; set; } = "own";
    public long FollowUser { get; set; }
    public string FollowName { get; set; } = "";
    /// move to a different server every this many minutes (0 = never); Small: pick emptier servers
    public int HopMinutes { get; set; }
    public bool HopSmall { get; set; } = true;
    public bool Scheduled { get; set; }
    public string StartAt { get; set; } = "02:00"; // local time
    public double RunHours { get; set; } = 6;      // then closes (0 = keeps running)
    public List<int> Days { get; set; } = new();   // 0 = Sunday … 6; empty = every day
    public bool OnStartup { get; set; }
    public DateTime LastScheduled { get; set; }
}

/// Runs farm presets: starting their accounts (smart staggered), hopping servers, the schedule, closing them.
public static class Farm {
    sealed class Run { public CancellationTokenSource Cts = new(); public DateTime Since = DateTime.UtcNow, LastHop = DateTime.UtcNow; public string Status = ""; public bool Launching; public string Job = ""; }
    static readonly object mu = new();
    static List<FarmPreset>? list;
    static readonly Dictionary<string, Run> running = new();
    static string FilePath => Paths.File("farm.json");
    public static event Action? Changed;
    static void Tell() { try { Changed?.Invoke(); } catch { } }

    /* ---------- settings ---------- */
    /// wait for each Roblox to get into its game and the computer to calm down before starting the next
    public static bool Smart { get => Data.Options.Bool("farmSmart", true); set { Data.Options["farmSmart"] = value; Data.Save(); } }

    /* ---------- presets ---------- */
    public static List<FarmPreset> All() {
        lock (mu) {
            if (list == null) { try { list = JsonSerializer.Deserialize<List<FarmPreset>>(File.ReadAllText(FilePath)); } catch { } list ??= new(); }
            return list.ToList();
        }
    }
    static void Save() { lock (mu) { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true })); } catch { } } Tell(); }
    public static void Put(FarmPreset p) { lock (mu) { All(); var i = list!.FindIndex(x => x.Id == p.Id); if (i >= 0) list[i] = p; else list.Add(p); } Save(); }
    public static void Remove(string id) { Stop(id, close: false); lock (mu) { All(); list!.RemoveAll(x => x.Id == id); } Save(); }
    public static FarmPreset? Find(string idOrName) => All().FirstOrDefault(p => p.Id == idOrName) ?? All().FirstOrDefault(p => p.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase));

    public static bool IsRunning(string id) { lock (mu) return running.ContainsKey(id); }
    public static string StatusOf(string id) { lock (mu) return running.TryGetValue(id, out var r) ? r.Status : ""; }
    public static DateTime? SinceOf(string id) { lock (mu) return running.TryGetValue(id, out var r) ? r.Since : null; }

    /// game links and private server links -> place ID and private server link code
    public static (long place, string code, string share) ParseLink(string text) {
        text = text.Trim();
        if (long.TryParse(text, out var id)) return (id, "", "");
        var place = Regex.Match(text, @"/games/(\d+)") is { Success: true } g ? long.Parse(g.Groups[1].Value) : Regex.Match(text, @"placeId=(\d+)", RegexOptions.IgnoreCase) is { Success: true } q ? long.Parse(q.Groups[1].Value) : 0;
        var code = Regex.Match(text, @"privateServerLinkCode=([\w-]+)", RegexOptions.IgnoreCase) is { Success: true } c ? c.Groups[1].Value : "";
        var share = Regex.Match(text, @"share\?code=([\w-]+)", RegexOptions.IgnoreCase) is { Success: true } s ? s.Groups[1].Value : "";
        return (place, code, share);
    }

    /// next time the schedule starts it (local time), null when it isn't scheduled
    public static DateTime? NextRun(FarmPreset p) {
        if (!p.Scheduled || !TimeSpan.TryParse(p.StartAt, out var at)) return null;
        var now = DateTime.Now;
        for (int d = 0; d < 8; d++) {
            var day = now.Date.AddDays(d) + at;
            if (day <= now) continue;
            if (p.Days.Count == 0 || p.Days.Contains((int)day.DayOfWeek)) return day;
        }
        return null;
    }

    /* ---------- running ---------- */
    public static void Start(string id) {
        var p = Find(id) ?? throw new Exception("No farm preset called that");
        if (p.Accounts.Count == 0) throw new Exception("Pick at least one account for this farm");
        if (p.Place == 0 && p.Mode != "follow" && p.Link == "") throw new Exception("Pick a game for this farm");
        if (p.Mode == "follow" && p.FollowUser == 0) throw new Exception("Pick who to follow");
        Run r;
        lock (mu) { if (running.ContainsKey(p.Id)) return; running[p.Id] = r = new Run { Launching = true, Status = "Starting…" }; }
        Tell();
        _ = Task.Run(async () => {
            try { await Launch(p, r); }
            catch (OperationCanceledException) { }
            catch (Exception e) { r.Status = "Stopped: " + e.Message; AccountServices.Notify("Farm couldn't start", $"{p.Name}: {e.Message}"); lock (mu) running.Remove(p.Id); }
            finally { r.Launching = false; Tell(); }
        });
    }

    /// stops it; close: its accounts' Robloxes are closed too (Recover leaves them closed)
    public static void Stop(string id, bool close = true) {
        Run? r; FarmPreset? p = Find(id);
        lock (mu) { running.Remove(id, out r); }
        r?.Cts.Cancel();
        if (close && p != null) {
            var ids = p.Accounts.ToHashSet();
            foreach (var pr in Manager.List().Where(x => ids.Contains(x.UserId))) try { Manager.Kill(pr.Pid); } catch { }
        }
        Tell();
    }

    static async Task Launch(FarmPreset p, Run r) {
        var ct = r.Cts.Token;
        var accs = p.Accounts.Select(id => AccountStore.All().FirstOrDefault(a => a.UserId == id)).Where(a => a != null).Cast<SavedAccount>().ToList();
        if (accs.Count == 0) throw new Exception("its accounts aren't saved any more");
        // private server: the share link is resolved once, as the first account
        long place = p.Place; string code = "";
        if (p.Link != "") {
            var (lp, lc, share) = ParseLink(p.Link);
            if (share != "") { var got = await AccountLauncher.ResolveShareLink(accs[0], share) ?? throw new Exception("couldn't open the private server link (is it still valid?)"); place = got.place; code = got.linkCode; }
            else { place = lp != 0 ? lp : place; code = lc; }
            if (place == 0 || code == "") throw new Exception("that private server link isn't one Rhyolite understands");
        }
        var already = Manager.List().Where(x => x.HasWindow || x.Headless).Select(x => x.UserId).ToHashSet();
        string job = "";
        for (int i = 0; i < accs.Count; i++) {
            ct.ThrowIfCancellationRequested();
            var a = accs[i];
            r.Status = $"Starting {i + 1} of {accs.Count}: {(a.Display != "" ? a.Display : a.Name)}"; Tell();
            if (already.Contains(a.UserId)) continue; // it's already playing
            if (p.Mode == "same" && i > 0 && job == "") job = await WaitForJob(accs[0].UserId, ct);
            try {
                if (p.Mode == "follow") await AccountLauncher.Start(a, 0, followUser: p.FollowUser);
                else await AccountLauncher.Start(a, place, p.Mode == "same" ? job : "", linkCode: code);
            } catch (AccountException e) { AccountServices.Notify("Farm: couldn't start an account", $"{p.Name}: {a.Name}: {e.Message}"); continue; }
            if (i < accs.Count - 1) await Stagger(a.UserId, ct);
        }
        r.Job = job;
        r.Status = "Running"; r.LastHop = DateTime.UtcNow; Tell();
    }

    /// the server the first account landed in (for "same server"); "" after 90 seconds without one
    static async Task<string> WaitForJob(long userId, CancellationToken ct) {
        for (int t = 0; t < 90; t++) {
            var pr = Manager.List().FirstOrDefault(x => x.UserId == userId);
            if (pr != null && pr.PlaceId != 0 && Accounts.JobFor(pr.Pid) is { Length: > 0 } job) return job;
            await Task.Delay(1000, ct);
        }
        return "";
    }

    /// the wait before the next account: at least the launch delay; with Smart, until this one is in its game and
    /// the Robloxes together use under 85% of the computer (90 seconds at most)
    static async Task Stagger(long userId, CancellationToken ct) {
        var min = TimeSpan.FromSeconds(Math.Max(0, AccountSettings.Get().LaunchDelay));
        var start = DateTime.UtcNow;
        await Task.Delay(min, ct);
        if (!Smart) return;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(90)) {
            var l = Manager.List();
            var me = l.FirstOrDefault(x => x.UserId == userId);
            bool inGame = me != null && me.PlaceId != 0 && (DateTime.UtcNow - start).TotalSeconds > 4;
            if (inGame && l.Sum(x => x.Cpu) < 85) return;
            await Task.Delay(1500, ct);
        }
    }

    /* ---------- the loop: schedule, hopping, keep awake ---------- */
    static bool started;
    public static void StartLoop() {
        if (started) return; started = true;
        Autostart.Apply();
        _ = Task.Run(async () => {
            // started with the computer: presets set to "on startup" (after a moment, for the network)
            if (Autostart.StartedByIt) {
                await Task.Delay(20000);
                foreach (var p in All().Where(x => x.OnStartup)) try { Start(p.Id); } catch { }
            }
        });
        _ = Task.Run(async () => {
            while (true) {
                try { await Tick(); } catch { }
                await Task.Delay(30000);
            }
        });
    }

    static async Task Tick() {
        var procs = Manager.List();
        KeepAwake.RobloxRunning(procs.Any(x => x.HasWindow || x.Headless));
        var now = DateTime.Now;
        foreach (var p in All()) {
            // the schedule: starts in the minute it's set for (once that day), closes after its hours
            if (p.Scheduled && !IsRunning(p.Id) && TimeSpan.TryParse(p.StartAt, out var at) && (p.Days.Count == 0 || p.Days.Contains((int)now.DayOfWeek))) {
                var when = now.Date + at;
                if (now >= when && now < when.AddMinutes(2) && p.LastScheduled.Date != now.Date) {
                    p.LastScheduled = now; Put(p);
                    try { Start(p.Id); AccountServices.Notify("Farm started", $"{p.Name} started on its schedule."); } catch (Exception e) { AccountServices.Notify("Farm couldn't start", $"{p.Name}: {e.Message}"); }
                }
            }
            Run? r; lock (mu) running.TryGetValue(p.Id, out r);
            if (r == null || r.Launching) continue;
            if (p.Scheduled && p.RunHours > 0 && DateTime.UtcNow - r.Since >= TimeSpan.FromHours(p.RunHours)) {
                Stop(p.Id); AccountServices.Notify("Farm finished", $"{p.Name} ran its {p.RunHours:0.#} hours and closed."); continue;
            }
            if (p.HopMinutes > 0 && p.Mode != "follow" && p.Link == "" && DateTime.UtcNow - r.LastHop >= TimeSpan.FromMinutes(p.HopMinutes)) {
                r.LastHop = DateTime.UtcNow;
                try { await Hop(p, r, procs); } catch { }
            }
        }
    }

    /// moves its Robloxes to another server (through the bridge if it's there, else closing and starting again)
    static async Task Hop(FarmPreset p, Run r, List<Proc> procs) {
        var ids = p.Accounts.ToHashSet();
        var mine = procs.Where(x => ids.Contains(x.UserId) && x.PlaceId == p.Place).ToList();
        if (mine.Count == 0) return;
        var current = mine.Select(x => Accounts.JobFor(x.Pid)).Where(j => j != "").ToHashSet();
        var servers = await Servers(p.Place, p.HopSmall);
        // "same server": one server with room for all of them; otherwise each to its own
        var free = servers.Where(s => !current.Contains(s.id) && s.max - s.playing >= (p.Mode == "same" ? mine.Count : 1)).ToList();
        if (free.Count == 0) return;
        r.Status = "Hopping servers…"; Tell();
        for (int i = 0; i < mine.Count; i++) {
            var target = p.Mode == "same" ? free[0] : free[i % free.Count];
            try { await Rejoin.Join(mine[i].Pid, mine[i].UserId, p.Place, target.id); } catch { }
            if (i < mine.Count - 1) await Task.Delay(TimeSpan.FromSeconds(Math.Max(2, AccountSettings.Get().LaunchDelay)));
        }
        r.Status = "Running"; Tell();
    }

    /// a Roblox username -> its user ID and display name (null: no such user)
    public static async Task<(long id, string name)?> UserOf(string username) {
        try {
            var body = new JsonObject { ["usernames"] = new JsonArray(username.Trim().TrimStart('@')), ["excludeBannedUsers"] = true }.ToJsonString();
            using var res = await RobloxWeb.Http.PostAsync("https://users.roblox.com/v1/usernames/users", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            var d = (JsonNode.Parse(await res.Content.ReadAsStringAsync())?["data"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
            return d == null || d.Long("id") == 0 ? null : (d.Long("id"), d.Str("name"));
        } catch { return null; }
    }

    /// a game's public servers (Roblox's list, a page of 100): id, players, max players
    public static async Task<List<(string id, int playing, int max)>> Servers(long place, bool smallFirst) {
        var l = new List<(string, int, int)>();
        try {
            var json = await RobloxWeb.Http.GetStringAsync($"https://games.roblox.com/v1/games/{place}/servers/Public?sortOrder={(smallFirst ? "Asc" : "Desc")}&limit=100&excludeFullGames=true");
            if (JsonNode.Parse(json)?["data"] is JsonArray arr)
                foreach (var s in arr.OfType<JsonObject>()) {
                    var id = s.Str("id"); int playing = (int)s.Long("playing"), max = (int)s.Long("maxPlayers");
                    // an empty server can be about to close: one with someone in it is safer
                    if (id != "" && max > 0 && (!smallFirst || playing > 0)) l.Add((id, playing, max));
                }
        } catch { }
        return l;
    }
}
