using System.Text;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Discord webhook alerts: Rhyolite's notifications posted to a channel in your server (Server Settings >
/// Integrations > Webhooks > New webhook > Copy URL). Which kinds go there is picked in the Stats tab.
public static class Webhook {
    static JsonObject Cfg { get { if (Data.Options["webhook"] is not JsonObject o) Data.Options["webhook"] = o = new JsonObject(); return o; } }
    public static string Url { get => Cfg.Str("url"); set { Cfg["url"] = value.Trim(); Data.Save(); } }
    /// kinds: kicks, crashes (and recovery), farm, summary, other
    public static readonly (string id, string label, string sub)[] Kinds = {
        ("kicks", "Kicks and rejoins", "Disconnected, kicked, rejoining"),
        ("crashes", "Crashes and recovery", "Crashed, frozen, recovered, couldn't recover"),
        ("farm", "Farms", "A farm started, finished or couldn't start"),
        ("summary", "Post the daily summary here", "When \"Send a daily summary\" below is on"),
        ("other", "Everything else", "Expired logins, limits, updates and other notifications"),
    };
    public static bool Wants(string kind) => Cfg.Bool("k_" + kind, kind != "other");
    public static void Set(string kind, bool on) { Cfg["k_" + kind] = on; Data.Save(); }
    public static bool Valid(string url) => url.StartsWith("https://discord.com/api/webhooks/") || url.StartsWith("https://discordapp.com/api/webhooks/") || url.StartsWith("https://ptb.discord.com/api/webhooks/") || url.StartsWith("https://canary.discord.com/api/webhooks/");

    /// a notification's kind, from its title
    public static string KindOf(string title) =>
        title.StartsWith("Kicked") || title.StartsWith("Rejoin") ? "kicks"
        : title.Contains("recover", StringComparison.OrdinalIgnoreCase) || title.Contains("crash", StringComparison.OrdinalIgnoreCase) || title.Contains("frozen", StringComparison.OrdinalIgnoreCase) ? "crashes"
        : title.StartsWith("Farm") ? "farm" : "other";

    /// every notification comes through here (Notifications.Notify)
    public static void Forward(string title, string text) { var k = KindOf(title); _ = Send(title, text, k); }

    public static async Task<string?> Send(string title, string text, string kind, bool force = false) {
        var url = Url;
        if (url == "" || !Valid(url) || (!force && !Wants(kind))) return "No webhook set";
        int color = kind switch { "kicks" => 0xF5B942, "crashes" => 0xEF4444, "farm" => 0x34D399, "summary" => 0x38BDF8, _ => 0xA78BFA };
        var body = new JsonObject {
            ["username"] = "Rhyolite",
            ["embeds"] = new JsonArray(new JsonObject { ["title"] = Cut(title, 250), ["description"] = Cut(text, 4000), ["color"] = color, ["timestamp"] = DateTime.UtcNow.ToString("o"), ["footer"] = new JsonObject { ["text"] = "Rhyolite " + App.Version + " · " + Environment.MachineName } }),
        };
        try {
            using var res = await RobloxWeb.Http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
            return res.IsSuccessStatusCode ? null : $"Discord said {(int)res.StatusCode}";
        } catch (Exception e) { return e.Message; }
    }
    static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
