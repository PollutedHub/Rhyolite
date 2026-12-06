using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Rhyolite's staff, by Discord user ID: read only from desktop/staff.json on GitHub (main branch), so only people who
/// can push to the repo can change who is staff. Nothing is saved on the PC or built into the app (there's no file to
/// edit): until GitHub answers, or offline, nobody has a badge. The role shows as a badge on the Discord card.
public static class Staff {
    public sealed record Member(string Id, string Name, string Role, string Icon, string Color);
    const string Url = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/staff.json";
    static readonly object gate = new();
    static Dictionary<string, Member> list = new();
    static bool started;
    public static event Action? Changed;

    public static Member? Of(string? discordId) {
        if (string.IsNullOrEmpty(discordId)) return null;
        lock (gate) return list.GetValueOrDefault(discordId);
    }

    /// fetches the list now, then every 15 minutes
    public static void Start() {
        lock (gate) { if (started) return; started = true; }
        new Thread(() => {
            // the old saved copy (from 2.1.0) goes, so nothing on the PC is ever read
            try { File.Delete(Paths.File("staff.json")); } catch { }
            while (true) {
                bool ok = false;
                try { ok = Refresh().Wait(TimeSpan.FromSeconds(20)); } catch { }
                Thread.Sleep(ok ? TimeSpan.FromMinutes(15) : TimeSpan.FromSeconds(30)); // not reached yet: try again soon
            }
        }) { IsBackground = true, Name = "staff list" }.Start();
    }

    static async Task Refresh() {
        var text = await RobloxWeb.Http.GetStringAsync(Url + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300);
        var got = Parse(text);
        if (got.Count == 0) return; // a broken file on GitHub never wipes the badges
        bool same;
        lock (gate) { same = got.Count == list.Count && got.All(kv => list.TryGetValue(kv.Key, out var m) && m == kv.Value); list = got; }
        if (!same) try { Changed?.Invoke(); } catch { }
    }

    static Dictionary<string, Member> Parse(string text) {
        var d = new Dictionary<string, Member>();
        try {
            if (JsonNode.Parse(text) is not JsonObject o || o["staff"] is not JsonArray arr) return d;
            foreach (var n in arr.OfType<JsonObject>()) {
                var id = (n["id"]?.ToString() ?? "").Trim();
                var role = (n["role"]?.ToString() ?? "").Trim();
                if (id == "" || role == "" || !id.All(char.IsDigit)) continue;
                var color = (n["color"]?.ToString() ?? "").Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) color = "#A78BFA";
                d[id] = new Member(id, (n["name"]?.ToString() ?? "").Trim(), role, (n["icon"]?.ToString() ?? "badge-check").Trim(), color);
            }
        } catch { }
        return d;
    }
}
