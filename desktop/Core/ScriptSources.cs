using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// one script from a script site
public sealed class HubScript {
    public string Source = "", Id = "", Title = "", Game = "", Image = "", Description = "", Page = "", Raw = "", Loadstring = "", Author = "";
    public long Views, Likes, Dislikes, PlaceId;
    public bool Key, Verified, Patched, Universal, Mobile, Paid;
    public DateTime Updated;
}

/// Script Hub's sources: ScriptBlox and Rscripts (their public APIs)
public static class ScriptSources {
    static HttpClient Http => RobloxWeb.Http;

    /// sort: "new" | "views" | "likes"
    public static async Task<(List<HubScript> list, bool more)> ScriptBlox(string query, string sort, int page, bool noKey) {
        var sb = sort switch { "views" => "views", "likes" => "likeCount", _ => "updatedAt" };
        var q = query.Trim();
        var url = q == ""
            ? $"https://scriptblox.com/api/script/fetch?page={page}&max=20&sortBy={sb}&order=desc"
            : $"https://scriptblox.com/api/script/search?q={Uri.EscapeDataString(q)}&page={page}&max=20&sortBy={sb}&order=desc";
        if (noKey) url += "&key=0";
        var root = JsonNode.Parse(await Http.GetStringAsync(url)) as JsonObject;
        var r = root?["result"] as JsonObject ?? throw new Exception("ScriptBlox sent nothing back");
        var list = new List<HubScript>();
        foreach (var o in (r["scripts"] as JsonArray ?? new()).OfType<JsonObject>()) {
            var g = o["game"] as JsonObject;
            string Abs(string s) => s.StartsWith("/") ? "https://scriptblox.com" + s : s;
            var slug = o.Str("slug");
            list.Add(new HubScript {
                Source = "ScriptBlox", Id = o.Str("_id"), Title = o.Str("title"), Game = g?.Str("name") ?? "", PlaceId = g?.Long("gameId") ?? 0,
                Image = Abs(o.Str("image") is { Length: > 0 } im ? im : g?.Str("imageUrl") ?? ""),
                Page = "https://scriptblox.com/script/" + slug, Raw = "https://scriptblox.com/raw/" + slug,
                Loadstring = o.Str("script") is { Length: > 0 } ls ? ls : $"loadstring(game:HttpGet(\"https://scriptblox.com/raw/{slug}\"))()",
                Views = o.Long("views"), Likes = o.Long("likeCount"), Dislikes = o.Long("dislikeCount"),
                Key = o.Bool("key"), Verified = o.Bool("verified"), Patched = o.Bool("isPatched"), Universal = o.Bool("isUniversal"), Paid = o.Str("scriptType") == "paid",
                Updated = DateTime.TryParse(o.Str("lastUpdate") is { Length: > 0 } lu ? lu : o.Str("updatedAt"), out var d) ? d : default,
            });
        }
        int total = (int)r.Long("totalPages");
        return (list, page < total);
    }

    public static async Task<(List<HubScript> list, bool more)> Rscripts(string query, string sort, int page, bool noKey) {
        var ob = sort switch { "views" => "views", "likes" => "likes", _ => "date" };
        var url = $"https://rscripts.net/api/v2/scripts?page={page}&orderBy={ob}&sort=desc";
        if (query.Trim() != "") url += "&q=" + Uri.EscapeDataString(query.Trim());
        if (noKey) url += "&noKeySystem=true";
        var root = JsonNode.Parse(await Http.GetStringAsync(url)) as JsonObject ?? throw new Exception("Rscripts sent nothing back");
        var list = new List<HubScript>();
        foreach (var o in (root["scripts"] as JsonArray ?? new()).OfType<JsonObject>()) {
            var g = o["game"] as JsonObject; var u = o["user"] as JsonObject;
            var raw = o.Str("rawScript");
            var s = new HubScript {
                Source = "Rscripts", Id = o.Str("_id"), Title = o.Str("title"), Game = g?.Str("title") ?? "", Description = o.Str("description"),
                PlaceId = long.TryParse(g?.Str("placeId"), out var pid) ? pid : 0,
                Image = (o.Str("image") is { Length: > 0 } im ? im : g?.Str("imgurl") ?? "") is var ri && ri.StartsWith("/") && !ri.StartsWith("//") ? "https://rscripts.net" + ri : ri,
                Page = "https://rscripts.net/script/" + o.Str("slug"), Raw = raw,
                Loadstring = raw != "" ? $"loadstring(game:HttpGet(\"{raw}\"))()" : "",
                Views = o.Long("views"), Likes = o.Long("likes"), Dislikes = o.Long("dislikes"), Key = o.Bool("keySystem"), Mobile = o.Bool("mobileReady"), Paid = o.Bool("paid"),
                Author = u?.Str("username") ?? "", Verified = u?.Bool("verified") ?? false,
                Updated = DateTime.TryParse(o.Str("lastUpdated"), out var d) ? d : default,
            };
            if (noKey && s.Key) continue;
            list.Add(s);
        }
        var info = root["info"] as JsonObject;
        return (list, info != null && info.Long("currentPage") < info.Long("maxPages"));
    }

    /// the script's code itself (for the editor)
    public static async Task<string> Code(HubScript s) {
        if (s.Raw == "") return s.Loadstring;
        var text = await Http.GetStringAsync(s.Raw);
        return text.Length > 2_000_000 ? s.Loadstring : text;
    }
    /// ScriptBlox's description (only on the script's own page)
    public static async Task<string> Details(HubScript s) {
        if (s.Source != "ScriptBlox" || s.Description != "") return s.Description;
        try {
            var slug = s.Page[(s.Page.LastIndexOf('/') + 1)..];
            var o = JsonNode.Parse(await Http.GetStringAsync("https://scriptblox.com/api/script/" + slug)) as JsonObject;
            return (o?["script"] as JsonObject)?.Str("features") is { Length: > 0 } f ? f : (o?["script"] as JsonObject)?.Str("description") ?? "";
        } catch { return ""; }
    }
}
