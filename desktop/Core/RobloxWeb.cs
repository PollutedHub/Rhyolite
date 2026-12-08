using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

public sealed class GameInfo {
    public long PlaceId { get; set; }
    public long UniverseId { get; set; }
    public string Name { get; set; } = "";
    public long Playing { get; set; }
    public long Up { get; set; }
    public long Down { get; set; }
    public string Icon { get; set; } = "";
    public string Creator { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Genre { get; set; } = "";
}

/// Roblox's public web APIs (names, games, icons, avatars). Lookups for the lists run in the
/// background and are cached, so nothing waits on Roblox.
public static class RobloxWeb {
    public static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(12) };
    static RobloxWeb() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("RhyoliteLoader/" + App.Version); Http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json")); }

    public static async Task<JsonNode?> Get(string url, CancellationToken ct = default) {
        using var r = await Http.GetAsync(url, ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException(url + ": " + (int)r.StatusCode);
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
    }

    static readonly ConcurrentDictionary<long, (string name, string display)> names = new();
    static readonly ConcurrentDictionary<long, bool> nameAsked = new();
    /// cached; "" until it has been looked up
    public static (string name, string display) UserName(long id) {
        if (id == 0) return ("", "");
        if (names.TryGetValue(id, out var n)) return n;
        if (nameAsked.TryAdd(id, true)) Task.Run(async () => {
            try { var b = await Get($"https://users.roblox.com/v1/users/{id}"); if (b.Str("name") is { Length: > 0 } nm) { names[id] = (nm, b.Str("displayName")); return; } } catch { }
            await Task.Delay(30000); nameAsked.TryRemove(id, out _);
        });
        return ("", "");
    }

    static readonly ConcurrentDictionary<long, GameInfo> games = new();
    static readonly ConcurrentDictionary<long, bool> gameAsked = new();
    /// game name and icon for a place; null until looked up
    public static GameInfo? PlaceInfo(long place) {
        if (place == 0) return null;
        if (games.TryGetValue(place, out var g)) return g;
        if (gameAsked.TryAdd(place, true)) Task.Run(async () => {
            try { if (await GameByPlace(place) is { } x) { games[place] = x; return; } } catch { }
            await Task.Delay(30000); gameAsked.TryRemove(place, out _);
        });
        return null;
    }

    public static async Task<long> PlaceToUniverse(long place) => (await Get($"https://apis.roblox.com/universes/v1/places/{place}/universe")).Long("universeId");

    public static async Task<Dictionary<long, GameInfo>> GameDetails(IEnumerable<long> universes) {
        var outp = new Dictionary<long, GameInfo>();
        var all = universes.Distinct().ToList(); if (all.Count == 0) return outp;
        // (Roblox takes 100 at a time)
        if (all.Count > 100) { foreach (var chunk in all.Chunk(100)) foreach (var (k, v) in await GameDetails(chunk)) outp[k] = v; return outp; }
        var ids = all;
        var b = await Get("https://games.roblox.com/v1/games?universeIds=" + string.Join(",", ids));
        foreach (var d in b.Arr("data").OfType<JsonObject>())
            outp[d.Long("id")] = new GameInfo { UniverseId = d.Long("id"), PlaceId = d.Long("rootPlaceId"), Name = d.Str("name"), Playing = d.Long("playing"), Creator = d.Obj("creator").Str("name"), Desc = d.Str("description"),
                Genre = d.Str("genre_l1") is { Length: > 0 } g1 ? g1 : d.Str("genre") is { Length: > 0 } g0 && g0 != "All" ? g0 : "" };
        try {
            var v = await Get("https://games.roblox.com/v1/games/votes?universeIds=" + string.Join(",", ids));
            foreach (var d in v.Arr("data").OfType<JsonObject>()) if (outp.TryGetValue(d.Long("id"), out var g)) { g.Up = d.Long("upVotes"); g.Down = d.Long("downVotes"); }
        } catch { }
        return outp;
    }

    public static async Task<Dictionary<long, string>> Icons(IEnumerable<long> universes) {
        var outp = new Dictionary<long, string>();
        var all = universes.Distinct().ToList(); if (all.Count == 0) return outp;
        foreach (var ids in all.Chunk(100)) // (Roblox takes 100 at a time)
            try {
                var b = await Get("https://thumbnails.roblox.com/v1/games/icons?universeIds=" + string.Join(",", ids) + "&size=256x256&format=Png&returnPolicy=PlaceHolder");
                foreach (var d in b.Arr("data").OfType<JsonObject>()) if (d.Str("state") == "Completed" && d.Str("imageUrl") != "") outp[d.Long("targetId")] = d.Str("imageUrl");
            } catch { }
        return outp;
    }

    public static async Task<GameInfo?> GameByPlace(long place) {
        var uni = await PlaceToUniverse(place);
        if (uni == 0) return null;
        var g = (await GameDetails([uni])).GetValueOrDefault(uni) ?? new GameInfo { PlaceId = place, UniverseId = uni, Name = "Place " + place };
        if (g.PlaceId == 0) g.PlaceId = place;
        g.Icon = (await Icons([uni])).GetValueOrDefault(uni, "");
        return g;
    }

    /* ---------- images (avatars, game icons), cached ---------- */
    static readonly ConcurrentDictionary<string, Task<byte[]?>> images = new();
    static bool SafeImage(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && (u.Host.EndsWith(".rbxcdn.com") || u.Host == "cdn.weao.gg" || u.Host is "scriptblox.com" or "rscripts.net" || u.Host.EndsWith(".rscripts.net"));
    /// PNG, JPEG, GIF or WebP (what the app can draw); a "picture" that's really a web page (a host's bot check) isn't
    static bool IsPic(byte[]? b) => b is { Length: > 12 } && ((b[0] == 0x89 && b[1] == 0x50) || (b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
        || (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E'));
    /// a script's / game's picture. Known image hosts are fetched directly; any other host (imgur, Discord, a script
    /// site's own CDN...) only through an image relay, so this PC's address isn't handed to random sites, which also
    /// turns AVIF / odd formats into a PNG. (Unknown hosts used to be skipped: those scripts showed Rhyolite's logo.)
    public static Task<byte[]?> Image(string url) {
        url = url.Trim();
        if (url.StartsWith("//")) url = "https:" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return Task.FromResult<byte[]?>(null);
        bool known = SafeImage(url);
        return images.GetOrAdd(url, async u => {
            if (known) {
                try { var b = await Http.GetByteArrayAsync(u); if (IsPic(b)) return b; } catch { }
                // some image hosts turn away anything that doesn't look like a browser: once more as one, asking for an image
                try {
                    using var req = new HttpRequestMessage(HttpMethod.Get, u);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
                    req.Headers.TryAddWithoutValidation("Accept", "image/webp,image/png,image/jpeg,image/*;q=0.8,*/*;q=0.5");
                    using var r = await Http.SendAsync(req);
                    if (r.IsSuccessStatusCode && await r.Content.ReadAsByteArrayAsync() is var b2 && IsPic(b2)) return b2;
                } catch { }
            }
            // unknown host, or a known one that still turned it away (bot protection, odd format): through the relay, as a PNG
            if (!u.Contains("rbxcdn.com")) try {
                var relay = "https://images.weserv.nl/?output=png&w=256&url=" + Uri.EscapeDataString(u.Replace("https://", "").Replace("http://", ""));
                var b = await Http.GetByteArrayAsync(relay); if (IsPic(b)) return b;
            } catch { }
            images.TryRemove(u, out Task<byte[]?>? _); return null;
        });
    }
    public static Task<byte[]?> Avatar(long user) => images.GetOrAdd("avatar:" + user, async _ => {
        try {
            var b = await Get($"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={user}&size=150x150&format=Png&isCircular=false");
            var url = b.Arr("data").OfType<JsonObject>().FirstOrDefault()?.Str("imageUrl") ?? "";
            if (!SafeImage(url)) { images.TryRemove("avatar:" + user, out Task<byte[]?>? _); return null; }
            return await Http.GetByteArrayAsync(url);
        } catch { images.TryRemove("avatar:" + user, out Task<byte[]?>? _); return null; }
    });
}
