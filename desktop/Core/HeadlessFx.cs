using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Headless settings (Settings > Headless settings). The graphics ones are applied by Rhyolite's bridge in each
/// headless Roblox (executor needed) and undone when it's viewed; Windows' power savers need nothing.
public static class HeadlessFx {
    static JsonObject O => Data.Options.Obj("headlessFx");
    public static int Version { get; private set; } = 1;
    /// settings were replaced (a config was loaded): headless Robloxes get them again
    public static void Changed() => Version++;
    public static bool Get(string key, bool def) => O[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : def;
    public static void Set(string key, bool on) { var o = (JsonObject)O.DeepClone(); o[key] = on; Data.Options["headlessFx"] = o; Data.Save(); Version++; }
    /// FPS while headless (0 = left as it is)
    public static int Fps { get => O[ "fps"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 30; set { var o = (JsonObject)O.DeepClone(); o["fps"] = value; Data.Options["headlessFx"] = o; Data.Save(); Version++; } }

    /// (key, label, what it does, on by default)
    public static readonly (string key, string label, string sub, bool def)[] Options = {
        ("no3d", "Turn off 3D rendering", "The game world isn't drawn at all (the biggest saving)", true),
        ("quality", "Lowest graphics quality", "Roblox's graphics slider at 1", true),
        ("effects", "No bloom, blur or other effects", "Bloom, blur, sun rays, colour correction and depth of field off", true),
        ("water", "No water waves or reflections", "Water stays flat and plain", true),
        ("shadows", "No shadows", "", true),
        ("clouds", "No clouds", "", true),
        ("particles", "No particles", "Smoke, fire, sparkles, trails and beams off, including new ones", true),
        ("sound", "No sound", "Saves the CPU used to mix the game's audio", true),
        ("textures", "No textures (less RAM)", "Decals and textures are hidden: frees memory, takes a moment to apply in big games", false),
        ("plastic", "Plain materials (less RAM)", "Every part drawn as plain plastic", false),
    };

    /// what the bridge in a headless Roblox is sent
    public static string Message(bool on) {
        if (!on) return "{\"type\":\"headlessfx\",\"on\":false}";
        var m = new JsonObject { ["type"] = "headlessfx", ["on"] = true, ["fps"] = Fps };
        foreach (var (key, _, _, def) in Options) {
            bool v = Get(key, def);
            switch (key) {
                case "no3d": m["render3d"] = !v; break;
                case "quality": m["quality"] = v; break;
                case "plastic": m["plastic"] = v; break;
                default: m[key] = !v; break; // (false = that thing off)
            }
        }
        return m.ToJsonString();
    }
    /// Windows' own power savers for headless Robloxes (no executor)
    public static bool WinSavers { get => Get("winSavers", true); set => Set("winSavers", value); }
    /// lower memory and disk priority too (off by default: can slow a PC that's short of RAM)
    public static bool LowPriority { get => Get("lowPriority", false); set => Set("lowPriority", value); }
}
