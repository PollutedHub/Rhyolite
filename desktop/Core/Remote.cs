using System.Collections.Concurrent;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// The "Rhyolite Remote" phone companion: a read+launch channel over the same LAN pairing
/// connection devices.json already uses (Lan.cs), on its own "/control" path so it's never confused
/// with a real Roblox bridge connecting in on "/game". No Roblox or executor runs on the phone side —
/// it watches the account list and what's running, and can ask this PC to launch or close.
///
/// PC → phone:  {"type":"state", pc, app, accounts[], groups[], games[], target, versions[], instances[], starting[]}
///              {"type":"locked"}  (Accounts tab has a password and this phone hasn't given it yet)
///              {"type":"toast", text}
/// phone → PC:  {"type":"launch", userIds[], place?, version?}   place: 0 = main menu, absent = the PC's current pick
///              {"type":"kill", pid}
///              {"type":"unlock", pin}
public static class Remote {
    /// accounts being started right now (from the phone or not), shown as "Starting…" on the phone
    static readonly ConcurrentDictionary<long, byte> starting = new();

    sealed class Session(IConn conn) {
        public readonly IConn Conn = conn;
        public bool Unlocked;
        public volatile bool Dirty = true;
        public void Toast(string text) => Conn.Send(new JsonObject { ["type"] = "toast", ["text"] = text }.ToJsonString());
    }

    public static async Task Handle(IConn conn, CancellationToken ct) {
        var s = new Session(conn);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var push = PushLoop(s, stop.Token);
        while (true) {
            var msg = await conn.ReadAsync(ct);
            if (msg == null) break;
            try { await Handle1(s, msg); } catch { }
        }
        stop.Cancel();
        conn.Close();
        try { await push; } catch { }
    }

    static bool Locked(Session s) => AccountSettings.Get().LockOn && !s.Unlocked;

    static async Task Handle1(Session s, string msg) {
        var m = JsonNode.Parse(msg)?.AsObject();
        if (m == null) return;
        switch ((string?)m["type"]) {
            case "unlock":
                if (AccountSettings.Get().CheckPin((string?)m["pin"] ?? "")) { s.Unlocked = true; s.Dirty = true; }
                else { await Task.Delay(700); s.Toast("Wrong password"); }
                break;
            case "launch":
                if (Locked(s)) return;
                var ids = (m["userIds"] as JsonArray)?.Select(x => (long?)x ?? 0).Where(x => x != 0).ToList() ?? new();
                if ((long?)m["userId"] is long one) ids.Add(one);
                _ = Launch(s, ids, m.ContainsKey("place") ? (long?)m["place"] : null, (string?)m["version"]);
                break;
            case "kill":
                if (Locked(s)) return;
                if ((long?)m["pid"] is long pid && pid > 0 && Procs.IsRoblox((uint)pid)) {
                    Manager.Kill((uint)pid); s.Dirty = true; s.Toast("Closed");
                }
                break;
        }
    }

    static async Task Launch(Session s, List<long> ids, long? place, string? version) {
        var accs = ids.Distinct().Select(id => AccountStore.All().FirstOrDefault(a => a.UserId == id)).OfType<SavedAccount>()
            .Where(a => !starting.ContainsKey(a.UserId)).ToList();
        if (accs.Count == 0) return;
        long p; string job;
        if (place == null) (p, job) = UI.AccountsPage.CurrentTarget();
        else { p = place.Value; job = UI.AccountsPage.Games().FirstOrDefault(g => g.place == p).job ?? ""; }
        string? exe = null;
        if (!string.IsNullOrEmpty(version)) exe = Versions().FirstOrDefault(v => v.key == version).exe;
        s.Toast(accs.Count == 1 ? "Starting " + Name(accs[0]) + "…" : $"Starting {accs.Count} accounts…");
        for (int i = 0; i < accs.Count; i++) {
            var a = accs[i];
            if (a.Expired) { s.Toast(Name(a) + ": login expired, sign in again on the PC"); continue; }
            starting[a.UserId] = 0; s.Dirty = true;
            try { await AccountLauncher.Start(a, p, job, exe); }
            catch (AccountException e) when (e.Expired) { s.Toast(Name(a) + ": login expired (E401), sign in again on the PC"); }
            catch (AccountException e) { s.Toast($"{Name(a)}: {e.Message} ({e.Code})"); }
            catch (Exception e) { s.Toast(Name(a) + ": " + e.Message); }
            finally { starting.TryRemove(a.UserId, out _); s.Dirty = true; }
            if (i < accs.Count - 1) await Task.Delay((int)(AccountSettings.Get().LaunchDelay * 1000));
        }
    }

    static string Name(SavedAccount a) => a.Display != "" ? a.Display : a.Name;

    /* ---------- installed Roblox versions (cached: finding them scans the disk) ---------- */
    static List<(string key, string label, bool latest, string exe)> versions = new();
    static DateTime versionsAt;
    static List<(string key, string label, bool latest, string exe)> Versions() {
        if ((DateTime.UtcNow - versionsAt).TotalSeconds < 30) return versions;
        versionsAt = DateTime.UtcNow;
        try {
            var players = Installer.Find().Where(i => i.Kind == "Player").ToList();
            string Key(Installer.Installed i) => i.Version != "" ? i.Version : i.Number;
            System.Version Num(Installer.Installed i) => System.Version.TryParse(i.Number, out var v) ? v : new System.Version(0, 0);
            var distinct = players.GroupBy(Key).Select(g => g.First()).OrderByDescending(Num).ToList();
            versions = distinct.Select((i, n) => (Key(i), i.Source != "Roblox" ? "Roblox · " + i.Source : "Roblox", n == 0, i.Exe)).ToList();
        } catch { versions = new(); }
        return versions;
    }

    /* ---------- state push ---------- */
    // a fresh snapshot right away, then once a second if anything changed (usage numbers move constantly);
    // something the phone just did (launch, close, unlock) is pushed within a quarter second instead
    static async Task PushLoop(Session s, CancellationToken ct) {
        string last = "";
        var lastAt = DateTime.MinValue;
        while (!ct.IsCancellationRequested) {
            if (s.Dirty || (DateTime.UtcNow - lastAt).TotalMilliseconds >= 1000) {
                s.Dirty = false; lastAt = DateTime.UtcNow;
                string snap;
                try { snap = Locked(s) ? """{"type":"locked"}""" : Snapshot(); } catch { snap = ""; }
                if (snap != "" && snap != last) { s.Conn.Send(snap); last = snap; }
            }
            try { await Task.Delay(250, ct); } catch { break; }
        }
    }

    static string Snapshot() {
        var accArr = new JsonArray();
        foreach (var a in AccountStore.All())
            accArr.Add(new JsonObject {
                ["userId"] = a.UserId,
                ["name"] = a.Display != "" ? a.Display : a.Name,
                ["username"] = a.Name,
                ["group"] = a.Group,
                ["lastUsed"] = new DateTimeOffset(DateTime.SpecifyKind(a.LastUsed, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                ["expired"] = a.Expired,
            });
        var groups = new JsonArray();
        foreach (var g in AccountStore.All().Select(a => a.Group).Where(g => g != "").Distinct()) groups.Add(g);
        var games = new JsonArray();
        foreach (var g in UI.AccountsPage.Games()) games.Add(new JsonObject { ["place"] = g.place, ["name"] = g.name });
        var (tp, _) = UI.AccountsPage.CurrentTarget();
        var vers = new JsonArray();
        foreach (var v in Versions()) vers.Add(new JsonObject { ["key"] = v.key, ["label"] = v.label, ["latest"] = v.latest });
        var insArr = new JsonArray();
        foreach (var p in Manager.List())
            insArr.Add(new JsonObject {
                ["pid"] = p.Pid,
                ["userId"] = p.UserId,
                ["name"] = p.Display != "" ? p.Display : p.Name,
                ["username"] = p.Name,
                ["placeId"] = p.PlaceId,
                ["game"] = p.Game,
                ["gameIcon"] = p.GameIcon,
                ["started"] = p.Started,
                ["ramMb"] = p.Ram / (1024 * 1024),
                ["cpu"] = Math.Round(p.Cpu, 1),
                ["gpu"] = Math.Round(p.Gpu, 1),
            });
        var startArr = new JsonArray();
        foreach (var id in starting.Keys) startArr.Add(id);
        return new JsonObject {
            ["type"] = "state",
            ["pc"] = Environment.MachineName,
            ["app"] = App.Version,
            ["accounts"] = accArr,
            ["groups"] = groups,
            ["games"] = games,
            ["target"] = new JsonObject { ["place"] = tp, ["label"] = UI.AccountsPage.CurrentLabel() },
            ["versions"] = vers,
            ["instances"] = insArr,
            ["starting"] = startArr,
        }.ToJsonString();
    }
}
