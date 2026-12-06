using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// desktop/community.json on GitHub (main branch), read every 15 minutes, like the staff list. Only people who can
/// push to the repo can change it, and every app picks it up without a new release:
///   announcements: [{ id, title, text, link?, level: "info" | "warn", until?: "2026-12-31" }]  a banner in the app
///   minVersion:    "2.4.0"  older versions must update before they can be used (for a serious bug)
///   minReason:     why, shown on that screen
///   bugReportWebhook: a Discord webhook for "Report a bug" ("" = reports open a GitHub issue instead)
/// And desktop/changelog.json: the "What's new" shown once after each update.
public static class Community {
    const string Base = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/";
    public sealed record News(string Id, string Title, string Text, string Link, string Level);
    static readonly object mu = new();
    static List<News> news = new();
    public static string MinVersion { get; private set; } = "";
    public static string MinReason { get; private set; } = "";
    public static string BugWebhook { get; private set; } = "";
    public static event Action? Changed;
    static bool started;

    public static List<News> Announcements() {
        lock (mu) return news.Where(n => !Dismissed.Contains(n.Id)).ToList();
    }
    static HashSet<string> Dismissed => (Data.Options["dismissedNews"] as JsonArray ?? new()).Select(x => x?.ToString() ?? "").ToHashSet();
    public static void Dismiss(string id) {
        if (Data.Options["dismissedNews"] is not JsonArray a) Data.Options["dismissedNews"] = a = new JsonArray();
        if (!a.Any(x => x?.ToString() == id)) a.Add(id);
        Data.Save(); try { Changed?.Invoke(); } catch { }
    }
    /// this version is older than the one community.json says everyone needs
    public static bool MustUpdate => MinVersion != "" && Update.Newer(MinVersion, App.Version);

    public static void Start() {
        if (started) return; started = true;
        new Thread(() => { while (true) { try { Refresh().Wait(TimeSpan.FromSeconds(20)); } catch { } Thread.Sleep(TimeSpan.FromMinutes(15)); } }) { IsBackground = true, Name = "community" }.Start();
    }
    static async Task Refresh() {
        var text = await RobloxWeb.Http.GetStringAsync(Base + "community.json?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300);
        if (JsonNode.Parse(text) is not JsonObject o) return;
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        var got = (o["announcements"] as JsonArray ?? new()).OfType<JsonObject>()
            .Where(n => n.Str("id") != "" && n.Str("title") != "" && (n.Str("until") == "" || string.CompareOrdinal(n.Str("until"), today) >= 0))
            .Where(n => n.Str("link") == "" || n.Str("link").StartsWith("https://"))
            .Select(n => new News(n.Str("id"), n.Str("title"), n.Str("text"), n.Str("link"), n.Str("level") == "warn" ? "warn" : "info")).ToList();
        List<News> fresh;
        lock (mu) { fresh = got.Where(g => news.All(x => x.Id != g.Id)).ToList(); news = got; }
        MinVersion = o.Str("minVersion"); MinReason = o.Str("minReason");
        var hook = o.Str("bugReportWebhook"); BugWebhook = Webhook.Valid(hook) ? hook : "";
        // a new announcement also goes to the notifications once
        foreach (var n in fresh.Where(n => !Dismissed.Contains(n.Id) && !Seen(n.Id))) AccountServices.Notify("📣 " + n.Title, n.Text);
        try { Changed?.Invoke(); } catch { }
    }
    static bool Seen(string id) {
        if (Data.Options["seenNews"] is not JsonArray a) Data.Options["seenNews"] = a = new JsonArray();
        if (a.Any(x => x?.ToString() == id)) return true;
        a.Add(id); Data.Save(); return false;
    }

    /// the changelog entries newer than `since`, up to this version (newest first)
    public static async Task<List<(string version, string date, List<string> items)>> WhatsNew(string since) {
        var l = new List<(string, string, List<string>)>();
        try {
            var text = await RobloxWeb.Http.GetStringAsync(Base + "changelog.json?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300);
            foreach (var e in (JsonNode.Parse(text) as JsonArray ?? new()).OfType<JsonObject>()) {
                var v = e.Str("version");
                if (v == "" || Update.Newer(v, App.Version) || (since != "" && !Update.Newer(v, since))) continue;
                var items = (e["items"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x != "").ToList() ?? new();
                if (items.Count == 0 && e.Str("notes") != "") items.Add(e.Str("notes"));
                l.Add((v, e.Str("date"), items));
            }
        } catch { }
        return l.OrderByDescending(x => Version.TryParse(x.Item1, out var vv) ? vv : new Version()).ToList();
    }
}
