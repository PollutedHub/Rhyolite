using System.Text.Json;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Small helpers over System.Text.Json.Nodes (messages are loose JSON, like in the web version).
public static class J {
    public static readonly JsonSerializerOptions Opts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };
    public static JsonObject? Parse(string s) { try { return JsonNode.Parse(s) as JsonObject; } catch { return null; } }
    public static string Str(this JsonNode? n, string key, string def = "") {
        if (n is not JsonObject o || !o.TryGetPropertyValue(key, out var v) || v is null) return def;
        return v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v.ToJsonString();
    }
    public static long Long(this JsonNode? n, string key, long def = 0) {
        if (n is not JsonObject o || !o.TryGetPropertyValue(key, out var v) || v is not JsonValue jv) return def;
        if (jv.TryGetValue<long>(out var l)) return l;
        if (jv.TryGetValue<double>(out var d)) return (long)d;
        if (jv.TryGetValue<string>(out var s) && long.TryParse(s, out l)) return l;
        // values made in code (an int, a float...) don't convert by themselves
        if (jv.GetValueKind() == JsonValueKind.Number && double.TryParse(jv.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return (long)d;
        return def;
    }
    public static double Num(this JsonNode? n, string key, double def = 0) {
        if (n is not JsonObject o || !o.TryGetPropertyValue(key, out var v) || v is not JsonValue jv) return def;
        if (jv.TryGetValue<double>(out var d)) return d;
        if (jv.TryGetValue<string>(out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
        if (jv.GetValueKind() == JsonValueKind.Number && double.TryParse(jv.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
        return def;
    }
    public static bool Bool(this JsonNode? n, string key, bool def = false) {
        if (n is not JsonObject o || !o.TryGetPropertyValue(key, out var v) || v is not JsonValue jv) return def;
        if (jv.TryGetValue<bool>(out var b)) return b;
        if (jv.TryGetValue<double>(out var d)) return d != 0; // the bridge marks flags as 1 (shorter than true)
        return def;
    }
    public static bool Truthy(JsonNode? v) => v switch {
        null => false,
        JsonValue jv when jv.TryGetValue<bool>(out var b) => b,
        JsonValue jv when jv.TryGetValue<double>(out var d) => d != 0,
        JsonValue jv when jv.TryGetValue<string>(out var s) => s.Length > 0,
        _ => true,
    };
    public static JsonArray Arr(this JsonNode? n, string key) => n is JsonObject o && o[key] is JsonArray a ? a : new JsonArray();
    public static JsonObject Obj(this JsonNode? n, string key) => n is JsonObject o && o[key] is JsonObject x ? x : new JsonObject();
    public static string Msg(object o) => JsonSerializer.Serialize(o, Opts);
}
