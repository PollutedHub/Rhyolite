using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Platform;
namespace Rhyolite.UI;

/// Lucide icons (the same set and names the Rhyolite library uses), built in so they work offline.
public static class Icons {
    static Dictionary<string, string>? paths, aliases;
    static readonly Dictionary<string, Geometry?> cache = new();
    static void Load() {
        if (paths != null) return;
        using (var s = AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/icons.json"))) paths = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
        using (var s = AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/icon-aliases.json"))) aliases = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
    }
    public static bool Has(string? name) { Load(); return name != null && (paths!.ContainsKey(name) || aliases!.ContainsKey(name)); }
    public static Geometry? Get(string? name) {
        if (string.IsNullOrEmpty(name)) return null;
        Load();
        name = name.Trim().ToLowerInvariant();
        if (cache.TryGetValue(name, out var g)) return g;
        if (!paths!.TryGetValue(name, out var d) && aliases!.TryGetValue(name, out var real)) paths.TryGetValue(real, out d);
        try { g = d == null ? null : Geometry.Parse(d); } catch { g = null; }
        return cache[name] = g;
    }
    /// an icon size x size, drawn in `key`'s colour (a theme resource) or `brush`
    public static Control Make(string? name, double size = 16, string key = "Acc", IBrush? brush = null) {
        var geo = Get(name) ?? Get("circle-small");
        var path = new Avalonia.Controls.Shapes.Path { Data = geo, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        if (brush != null) path.Stroke = brush; else path.Bind(Shape.StrokeProperty, Application.Current!.GetResourceObservable(key));
        var canvas = new Canvas { Width = 24, Height = 24, Children = { path } };
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    }
}
