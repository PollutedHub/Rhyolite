using System.Text.Json.Nodes;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// What the window knows (the web version's S object).
public sealed class State {
    public bool Game;
    public string? Player, Bridge;
    public long UserId;
    public JsonArray Libs = new();
    public long Selected;
    public JsonObject? Layout;
    public MirrorModel? Mirror;
    public JsonObject? UiTheme;
    public Dictionary<string, JsonNode?> Values = new();
    public string Mode = "layout";      // layout | mirror
    public string View = "loader";      // loader | ui | robloxes | builder | editor | player
    public string? Tab;
    public string Search = "";
    public bool Shown = true;
    public readonly Dictionary<string, List<Action<JsonNode?>>> Updaters = new();
    public string Version = "";
    public JsonObject Features = new();
    public string RunKind = "", RunText = "";
    public List<Device> Devices = new();
    public bool LanOn;

    public void Watch(string key, Action<JsonNode?> f) { if (!Updaters.TryGetValue(key, out var l)) Updaters[key] = l = new(); l.Add(f); }
    public bool F(string feature) => Features[feature] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}

/// Small things the window remembers between runs (the web version kept them in localStorage).
public static class Prefs {
    static JsonObject? data;
    static string FilePath => Paths.File("window.json");
    public static JsonObject Data {
        get {
            if (data != null) return data;
            try { data = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject; } catch { }
            return data ??= new JsonObject();
        }
    }
    public static void Save() { try { File.WriteAllText(FilePath, Data.ToJsonString()); } catch { } }
    public static string Get(string k, string def = "") => Data.Str(k, def);
    public static void Set(string k, JsonNode? v) { Data[k] = v; Save(); }
}
