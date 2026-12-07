using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Configs (Settings > Configs): Rhyolite's settings saved under a name, exported to a file and imported back.
/// Only safe settings go in: app settings, theme, headless settings, game (launch) settings and the Accounts tab's
/// behaviour. Never accounts, cookies, passwords, the password lock, webhooks, the Telegram bot or any key.
public static class Configs {
    public static string Dir { get { var d = Paths.File("configs"); Directory.CreateDirectory(d); return d; } }

    // app options that aren't settings (what's been seen, one-time switches) or belong to this PC only, or are secret
    static readonly HashSet<string> SkipOptions = new(StringComparer.OrdinalIgnoreCase) {
        "telegram", "webhook", "batteryWas", "christmasDefault", "dismissedNews", "seenNews", "statsProgress", "autostart",
    };
    // the Accounts tab's settings that are about security: never shared
    static readonly HashSet<string> SkipAccount = new(StringComparer.OrdinalIgnoreCase) {
        "LockOn", "PinSalt", "PinHash", "RememberPasswords", "AutoResign", "RecoverDefaulted",
    };
    // any setting named like a secret, at any depth, is left out too (belt and braces)
    static readonly Regex Secret = new(@"token|secret|password|passwd|cookie|roblosecurity|apikey|api_key|webhook|chatid|chat_id|^pin(hash|salt)?$|credential|session|auth", RegexOptions.IgnoreCase);
    static bool SecretValue(string s) => s.Contains("discord.com/api/webhooks", StringComparison.OrdinalIgnoreCase) || s.Contains("_|WARNING", StringComparison.Ordinal) || s.Contains("api.telegram.org", StringComparison.OrdinalIgnoreCase);

    static JsonNode? Clean(JsonNode? n) {
        switch (n) {
            case JsonObject o: {
                var c = new JsonObject();
                foreach (var (k, v) in o) { if (Secret.IsMatch(k)) continue; var cv = Clean(v); if (v != null && cv == null) continue; c[k] = cv; }
                return c;
            }
            case JsonArray a: { var c = new JsonArray(); foreach (var v in a) { var cv = Clean(v); if (v == null || cv != null) c.Add(cv); } return c; }
            case JsonValue v when v.TryGetValue<string>(out var s) && SecretValue(s): return null;
            default: return n?.DeepClone();
        }
    }

    /// the current settings, ready to save or export
    public static JsonObject Current(string name) {
        var opts = new JsonObject();
        foreach (var (k, v) in Data.Options) if (!SkipOptions.Contains(k)) opts[k] = v?.DeepClone();
        var launch = JsonSerializer.SerializeToNode(Launch.Load())!.AsObject();
        var acc = JsonSerializer.SerializeToNode(AccountSettings.Get())!.AsObject();
        foreach (var k in SkipAccount) acc.Remove(k);
        return new JsonObject {
            ["rhyoliteConfig"] = 1, ["name"] = name, ["version"] = App.Version, ["saved"] = DateTime.UtcNow.ToString("o"),
            ["app"] = Clean(opts), ["game"] = Clean(launch), ["accountsTab"] = Clean(acc),
        };
    }

    /// puts a config's settings in place (anything secret in the file is ignored). Returns what was set
    public static string Apply(JsonObject cfg) {
        if (cfg["rhyoliteConfig"] == null) throw new InvalidDataException("That isn't a Rhyolite config");
        var parts = new List<string>();
        if (Clean(cfg["app"]) is JsonObject app) {
            foreach (var (k, v) in app) if (!SkipOptions.Contains(k)) Data.Options[k] = v?.DeepClone();
            Data.Save(); HeadlessFx.Changed(); parts.Add("app settings");
        }
        if (Clean(cfg["game"]) is JsonObject game) {
            var now = JsonSerializer.SerializeToNode(Launch.Load())!.AsObject();
            foreach (var (k, v) in game) now[k] = v?.DeepClone();
            if (now.Deserialize<LaunchSettings>() is { } ls) { Launch.Save(ls); parts.Add("game settings"); }
        }
        if (Clean(cfg["accountsTab"]) is JsonObject acc) {
            var cur = AccountSettings.Get();
            var now = JsonSerializer.SerializeToNode(cur)!.AsObject();
            foreach (var (k, v) in acc) if (!SkipAccount.Contains(k)) now[k] = v?.DeepClone();
            if (now.Deserialize<AccountSettings>() is { } a)
                foreach (var p in typeof(AccountSettings).GetProperties().Where(p => p.CanWrite && !SkipAccount.Contains(p.Name))) p.SetValue(cur, p.GetValue(a));
            AccountSettings.Save(); parts.Add("Accounts tab settings");
        }
        return string.Join(", ", parts);
    }

    /// every setting back to how a new install has it. Accounts, saved configs and private things (the password lock,
    /// webhooks, the Telegram bot, keys) are kept
    public static void ResetAll() {
        foreach (var k in Data.Options.Select(kv => kv.Key).ToList())
            if (!SkipOptions.Contains(k) && !Secret.IsMatch(k) && k is not ("christmasDefault" or "seenNews" or "dismissedNews")) Data.Options.Remove(k);
        Data.Options["theme"] = "christmas";
        Data.Save(); HeadlessFx.Changed();
        Launch.Save(new LaunchSettings());
        var cur = AccountSettings.Get(); var fresh = new AccountSettings();
        foreach (var p in typeof(AccountSettings).GetProperties().Where(p => p.CanWrite && !SkipAccount.Contains(p.Name))) p.SetValue(cur, p.GetValue(fresh));
        AccountSettings.Save();
    }

    public sealed record Saved(string Name, string File, DateTime At);
    public static List<Saved> List() {
        var l = new List<Saved>();
        foreach (var f in Directory.GetFiles(Dir, "*.json")) {
            try { var o = JsonNode.Parse(File.ReadAllText(f)) as JsonObject; l.Add(new Saved(o?["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(f), f, File.GetLastWriteTime(f))); } catch { }
        }
        return l.OrderByDescending(x => x.At).ToList();
    }
    static string FileFor(string name) {
        var safe = new string(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_').ToArray()).Trim();
        return Path.Combine(Dir, (safe == "" ? "config" : safe) + ".json");
    }
    public static void Save(string name) => File.WriteAllText(FileFor(name), Current(name).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    /// a config picked from a file: kept in the list too
    public static string Import(string json) {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("That isn't a Rhyolite config");
        if (o["rhyoliteConfig"] == null) throw new InvalidDataException("That isn't a Rhyolite config");
        var name = o["name"]?.GetValue<string>() is { Length: > 0 } n ? n : "Imported";
        var res = Apply(o);
        // the cleaned copy (nothing secret even if the file had some)
        var keep = new JsonObject { ["rhyoliteConfig"] = 1, ["name"] = name, ["version"] = o["version"]?.DeepClone(), ["saved"] = DateTime.UtcNow.ToString("o"), ["app"] = Clean(o["app"]), ["game"] = Clean(o["game"]), ["accountsTab"] = Clean(o["accountsTab"]) };
        try { File.WriteAllText(FileFor(name), keep.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); } catch { }
        return res;
    }
}
