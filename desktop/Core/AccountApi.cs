using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Roblox's web API as one of the saved accounts (its cookie, the CSRF token dance), and what Rhyolite shows about
/// each account: whether its login still works, banned, Robux, Premium, last online. Plus the bulk actions:
/// copying one avatar onto other accounts, and friending the accounts with each other.
public static class AccountApi {
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15) };
    static readonly Dictionary<long, string> csrf = new();

    /// a request as this account: (status, JSON answer). Retries once with the CSRF token Roblox hands back.
    public static async Task<(int status, JsonNode? body)> Send(SavedAccount a, HttpMethod m, string url, JsonNode? body = null) {
        var cookie = AccountStore.Cookie(a) ?? throw new Exception("Couldn't read this account's saved login");
        for (int tries = 0; tries < 2; tries++) {
            using var req = new HttpRequestMessage(m, url);
            req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
            req.Headers.UserAgent.ParseAdd("RhyoliteLoader/" + App.Version);
            lock (csrf) if (csrf.TryGetValue(a.UserId, out var t)) req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", t);
            if (body != null || m == HttpMethod.Post) req.Content = new StringContent(body?.ToJsonString() ?? "{}", Encoding.UTF8, "application/json");
            using var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.Forbidden && res.Headers.TryGetValues("x-csrf-token", out var v) && tries == 0) { lock (csrf) csrf[a.UserId] = v.First(); continue; }
            var text = await res.Content.ReadAsStringAsync();
            JsonNode? json = null; try { json = text.Length > 0 ? JsonNode.Parse(text) : null; } catch { }
            return ((int)res.StatusCode, json);
        }
        return (0, null);
    }

    /* ---------- account info ---------- */
    public sealed class Info {
        public string Health { get; set; } = "";   // ok, expired, banned, error
        public long? Robux { get; set; }
        public bool? Premium { get; set; }
        public DateTime? LastOnline { get; set; }
        public DateTime Checked { get; set; }
    }
    static Dictionary<long, Info>? infos;
    static string InfoPath => Paths.File("account_info.json");
    static Dictionary<long, Info> Infos { get { if (infos != null) return infos; try { infos = JsonSerializer.Deserialize<Dictionary<long, Info>>(File.ReadAllText(InfoPath)); } catch { } return infos ??= new(); } }
    public static event Action? Changed;
    public static Info? Of(long id) { lock (csrf) return Infos.GetValueOrDefault(id); }

    public static async Task<Info> Check(SavedAccount a) {
        var i = new Info { Checked = DateTime.UtcNow };
        try {
            var (st, _) = await Send(a, HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated");
            if (st == 401) { i.Health = "expired"; AccountStore.SetExpired(a.UserId, true); }
            else if (st == 200) {
                i.Health = "ok"; AccountStore.SetExpired(a.UserId, false);
                var (s1, money) = await Send(a, HttpMethod.Get, $"https://economy.roblox.com/v1/users/{a.UserId}/currency");
                if (s1 == 200 && money?["robux"] is JsonNode r) i.Robux = r.GetValue<long>();
                var (s2, prem) = await Send(a, HttpMethod.Get, $"https://premiumfeatures.roblox.com/v1/users/{a.UserId}/validate-membership");
                if (s2 == 200 && prem is JsonValue pv && pv.TryGetValue<bool>(out var pb)) i.Premium = pb;
            } else i.Health = "error";
            // banned shows on the public profile
            var pub = JsonNode.Parse(await RobloxWeb.Http.GetStringAsync($"https://users.roblox.com/v1/users/{a.UserId}")) as JsonObject;
            if (pub?.Bool("isBanned") == true) i.Health = "banned";
            var (s3, pres) = await Send(a, HttpMethod.Post, "https://presence.roblox.com/v1/presence/users", new JsonObject { ["userIds"] = new JsonArray(a.UserId) });
            if (s3 == 200 && (pres?["userPresences"] as JsonArray)?.FirstOrDefault() is JsonObject p && DateTime.TryParse(p.Str("lastOnline"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var lo) && lo.Year > 2010)
                i.LastOnline = lo;
        } catch { if (i.Health == "") i.Health = "error"; }
        lock (csrf) { Infos[a.UserId] = i; try { File.WriteAllText(InfoPath, JsonSerializer.Serialize(Infos)); } catch { } }
        try { Changed?.Invoke(); } catch { }
        return i;
    }
    static bool checkingAll;
    public static bool CheckingAll => checkingAll;
    /// every account, three at a time
    public static async Task CheckAll() {
        if (checkingAll) return; checkingAll = true;
        try {
            using var gate = new SemaphoreSlim(3);
            await Task.WhenAll(AccountStore.All().Select(async a => { await gate.WaitAsync(); try { await Check(a); } finally { gate.Release(); } }));
        } finally { checkingAll = false; try { Changed?.Invoke(); } catch { } }
    }
    static bool loop;
    /// checks every account now and then (every 30 minutes, the first a minute after opening)
    public static void StartLoop() {
        if (loop) return; loop = true;
        _ = Task.Run(async () => { await Task.Delay(60_000); while (true) { try { await CheckAll(); } catch { } await Task.Delay(TimeSpan.FromMinutes(30)); } });
    }

    /* ---------- bulk: copy an avatar ---------- */
    /// puts the source's current avatar (items, body colours, scales, R6/R15) on each target. Items a target doesn't
    /// own can't be worn: they're skipped and counted. Returns a line per account.
    public static async Task<List<string>> CopyAvatar(long source, List<SavedAccount> targets, Action<string>? status = null) {
        var av = JsonNode.Parse(await RobloxWeb.Http.GetStringAsync($"https://avatar.roblox.com/v1/users/{source}/avatar")) as JsonObject ?? throw new Exception("Couldn't read that avatar");
        var assets = new JsonArray((av["assets"] as JsonArray ?? new()).OfType<JsonObject>().Select(x => (JsonNode)new JsonObject { ["id"] = x.Long("id"), ["meta"] = x["meta"]?.DeepClone() }).ToArray());
        var colors = av["bodyColors"]?.DeepClone(); var scales = av["scales"]?.DeepClone(); var type = av.Str("playerAvatarType");
        var outp = new List<string>();
        foreach (var t in targets) {
            if (t.UserId == source) continue;
            status?.Invoke("Dressing " + (t.Display != "" ? t.Display : t.Name) + "…");
            try {
                if (type != "") await Send(t, HttpMethod.Post, "https://avatar.roblox.com/v1/avatar/set-player-avatar-type", new JsonObject { ["playerAvatarType"] = type });
                if (scales != null) await Send(t, HttpMethod.Post, "https://avatar.roblox.com/v1/avatar/set-scales", scales.DeepClone());
                if (colors != null) await Send(t, HttpMethod.Post, "https://avatar.roblox.com/v1/avatar/set-body-colors", colors.DeepClone());
                var (st, res) = await Send(t, HttpMethod.Post, "https://avatar.roblox.com/v2/avatar/set-wearing-assets", new JsonObject { ["assets"] = assets.DeepClone() });
                if (st == 401) { outp.Add($"{t.Name}: login expired"); continue; }
                if (st != 200) { outp.Add($"{t.Name}: Roblox said {st}"); continue; }
                int missing = (res?["invalidAssetIds"] as JsonArray)?.Count ?? 0;
                outp.Add(missing == 0 ? $"{t.Name}: done" : $"{t.Name}: done, {missing} item{(missing == 1 ? "" : "s")} not owned (skipped)");
            } catch (Exception e) { outp.Add($"{t.Name}: {e.Message}"); }
            await Task.Delay(800);
        }
        return outp;
    }

    /* ---------- bulk: friend the accounts with each other ---------- */
    /// each pair that isn't friends yet: one sends a request, the other accepts. Roblox can ask for a captcha on
    /// requests; those pairs are reported, not forced.
    public static async Task<(int made, int already, List<string> problems)> FriendAll(List<SavedAccount> accs, Action<string>? status = null) {
        int made = 0, already = 0; var problems = new List<string>();
        for (int i = 0; i < accs.Count; i++)
            for (int j = i + 1; j < accs.Count; j++) {
                var a = accs[i]; var b = accs[j];
                status?.Invoke($"{a.Name} + {b.Name}…");
                try {
                    var (s0, stat) = await Send(a, HttpMethod.Get, $"https://friends.roblox.com/v1/users/{a.UserId}/friends/statuses?userIds={b.UserId}");
                    var now = ((stat?["data"] as JsonArray)?.FirstOrDefault() as JsonObject)?.Str("status") ?? "";
                    if (now == "Friends") { already++; continue; }
                    if (now != "RequestReceived") {
                        var (s1, r1) = await Send(a, HttpMethod.Post, $"https://friends.roblox.com/v1/users/{b.UserId}/request-friendship", new JsonObject { ["friendshipOriginSourceType"] = 0 });
                        if (s1 != 200) {
                            var why = s1 == 403 && (r1?.ToJsonString() ?? "").Contains("hallenge", StringComparison.Ordinal) ? "Roblox wants a captcha" : s1 == 401 ? "login expired" : (r1?["errors"] as JsonArray)?.FirstOrDefault()?["message"]?.ToString() ?? $"Roblox said {s1}";
                            problems.Add($"{a.Name} → {b.Name}: {why}"); continue;
                        }
                        await Task.Delay(1200);
                        var (s2, _) = await Send(b, HttpMethod.Post, $"https://friends.roblox.com/v1/users/{a.UserId}/accept-friend-request");
                        if (s2 == 200) made++; else problems.Add($"{b.Name} couldn't accept {a.Name} (Roblox said {s2})");
                    } else {
                        // a already has b's request: accept it
                        var (s2, _) = await Send(a, HttpMethod.Post, $"https://friends.roblox.com/v1/users/{b.UserId}/accept-friend-request");
                        if (s2 == 200) made++; else problems.Add($"{a.Name} couldn't accept {b.Name} (Roblox said {s2})");
                    }
                } catch (Exception e) { problems.Add($"{a.Name} + {b.Name}: {e.Message}"); }
                await Task.Delay(1500);
            }
        return (made, already, problems);
    }
}
