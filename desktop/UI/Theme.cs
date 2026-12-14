using System.Globalization;
using Avalonia;
using Avalonia.Media;
namespace Rhyolite.UI;

/// The app's colours, as resources ("Bg", "Main", "Acc", "Out", "Font", "Risky") so everything
/// recolours live when the theme changes, like the web version's CSS variables.
public sealed record Palette(string Name, string Bg, string Main, string Acc, string Out, string Font, string? Fx = null);

public static class AppTheme {
    public static readonly Dictionary<string, Palette> All = new() {
        ["christmas"] = new("Christmas", "rgba(5,16,10,.30)", "rgba(14,34,23,.80)", "#ff3b52", "#2f5a3f", "#fff8ee", "christmas"),
        ["newyear"] = new("New Year 2027", "rgba(6,6,22,.30)", "rgba(18,14,44,.80)", "#ffc94d", "#3a3266", "#fff8e8", "newyear"),
        ["auto"] = new("Match loaded UI", "#0f0f0f", "#191919", "#7d55ff", "#282828", "#ffffff"),
        ["rhyolite"] = new("Rhyolite", "#0d0a12", "#1b1426", "#8f5bff", "#2e2440", "#ffffff"),
        ["emerald"] = new("Emerald", "#06120a", "#0e2216", "#3fd17a", "#1a3a25", "#ffffff"),
        ["midnight"] = new("Midnight", "#0b0e14", "#161b26", "#4f8cff", "#232a3a", "#ffffff"),
        ["ocean"] = new("Ocean", "#061418", "#0d2229", "#2fd0c4", "#173840", "#ffffff"),
        ["crimson"] = new("Crimson", "#120708", "#22100f", "#ff4757", "#3a1a1c", "#ffffff"),
        ["sirmeme"] = new("SirMeme", "rgba(8,3,10,.80)", "rgba(34,10,38,.88)", "#ff2ad9", "#4a1a52", "#ffffff", "sirmeme"),
        ["space"] = new("Space", "rgba(0,0,0,.28)", "rgba(8,11,22,.78)", "#7cc4ff", "#24324e", "#f4f7ff", "space"),
        ["stickman"] = new("Dancing Stickman", "rgba(0,0,0,.25)", "rgba(12,8,20,.45)", "#b45cff", "#2c1f40", "#ffffff", "stickman"),
        ["synth"] = new("Synthesiser", "rgba(6,4,16,.62)", "rgba(20,11,38,.84)", "#d462ff", "#3b2763", "#ffffff", "synth"),
    };
    public static Palette Current { get; private set; } = All["auto"];
    public static event Action? Changed;
    public const double R = 12; // corner radius (--r)

    public static Color Parse(string s) {
        s = s.Trim();
        if (s.StartsWith("rgba(") || s.StartsWith("rgb(")) {
            var n = s[(s.IndexOf('(') + 1)..s.IndexOf(')')].Split(',').Select(x => double.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
            return Color.FromArgb((byte)Math.Round((n.Length > 3 ? n[3] : 1) * 255), (byte)n[0], (byte)n[1], (byte)n[2]);
        }
        if (!s.StartsWith('#')) s = "#" + s;
        return Color.TryParse(s, out var c) ? c : Colors.Magenta;
    }
    public static Color Acc => Parse(Current.Acc);
    public static Color Mix(Color a, Color b, double t) => Color.FromArgb((byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static void Apply(Palette p) {
        Current = p;
        var res = Application.Current!.Resources;
        void Set(string k, Color c) => res[k] = new SolidColorBrush(c);
        Color bg = Parse(p.Bg), main = Parse(p.Main), acc = Parse(p.Acc), outl = Parse(p.Out), font = Parse(p.Font);
        Set("Bg", bg); Set("Main", main);
        // pop-ups over the page (Settings, notifications) can't be see-through, even when the theme's background is
        Set("BgSolid", Color.FromArgb(255, bg.R, bg.G, bg.B)); Set("Acc", acc); Set("Out", outl); Set("Font", font);
        Set("Risky", Parse("#ff5a5a"));
        Set("AccSoft", Color.FromArgb(36, acc.R, acc.G, acc.B));
        Set("MainHalf", Color.FromArgb((byte)(main.A / 2), main.R, main.G, main.B));
        Set("FontDim", Color.FromArgb(150, font.R, font.G, font.B));
        // Fluent controls (text boxes, scroll bars, menus) in the same colours
        foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) Set(k, main);
        Set("TextControlBorderBrush", outl); Set("TextControlBorderBrushPointerOver", acc); Set("TextControlBorderBrushFocused", acc);
        foreach (var k in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) Set(k, font);
        Set("TextControlPlaceholderForeground", Color.FromArgb(110, font.R, font.G, font.B));
        Set("TextControlPlaceholderForegroundPointerOver", Color.FromArgb(110, font.R, font.G, font.B));
        Set("TextControlPlaceholderForegroundFocused", Color.FromArgb(110, font.R, font.G, font.B));
        Set("TextControlSelectionHighlightColor", Color.FromArgb(120, acc.R, acc.G, acc.B));
        Set("ScrollBarThumbFill", outl); Set("ScrollBarThumbFillPointerOver", acc);
        res["SystemAccentColor"] = acc; res["SystemAccentColorLight1"] = acc; res["SystemAccentColorDark1"] = acc;
        Changed?.Invoke();
    }
}
