using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// Error codes: every crash or error the app catches gets one (shown in a window and written to its own crash log
/// file), and "Rhyolite Error Codes.txt" on the Desktop says what each one means.
///
///   RHY-1xx  Rhyolite closed (a crash)
///   RHY-2xx  an error in the window: Rhyolite kept running
///   RHY-3xx  an error in something running in the background: Rhyolite kept running
///   last two digits: what kind of problem (the same in all three)
///   E401 / E403 / E429 / E503  launching an account (from Roblox's side)
public static class Errors {
    public sealed record Kind(int N, string Name, string Meaning, string Fix);
    public static readonly List<Kind> Kinds = new() {
        new(0, "Unexpected error", "Something went wrong that doesn't fit another code.", "Restart Rhyolite. If it keeps happening, send the crash log."),
        new(1, "Out of memory", "This PC ran out of free memory (RAM).", "Close some Robloxes or other programs, or turn on Rhyolite's RAM limits / auto clear."),
        new(2, "Missing value", "Something Rhyolite expected wasn't there (a Roblox window that just closed, a setting that wasn't saved yet).", "Usually harmless and doesn't happen again. If it does, send the crash log."),
        new(3, "File or folder", "A file couldn't be read or written (in use by another program, no permission, or deleted).", "Close programs that may be using Rhyolite's files (antivirus can too) and try again."),
        new(4, "Network", "Couldn't reach Roblox, GitHub or a phone / bridge over the network.", "Check the internet / Wi-Fi connection and try again."),
        new(5, "Bad data", "Something Rhyolite read wasn't in the shape it expected (a damaged settings file, an odd reply from Roblox).", "Try again. If it's about a settings file, the crash log says which one."),
        new(6, "Timed out", "Something took too long (Roblox, a website, the PC being very busy).", "Try again in a moment."),
        new(7, "Windows / system", "Windows (or macOS) refused something Rhyolite asked it to do: a window, sound, the screen, graphics.", "Restart Rhyolite. If a Roblox window was involved, restart that Roblox too."),
        new(8, "Out of range", "Rhyolite asked for something that isn't there (a list item, a window that changed size).", "Usually harmless and doesn't happen again. If it does, send the crash log."),
        new(9, "Wrong moment", "Something was used while it was closing or before it was ready.", "Try again. Restart Rhyolite if it keeps happening."),
        new(10, "Graphics", "Drawing a picture went wrong (a Roblox window's picture for the phone, the app's own drawing).", "Update your graphics driver if it keeps happening."),
    };
    public static readonly (string code, string meaning, string fix)[] Launch = {
        ("E401", "The account's saved login has run out (or couldn't be read).", "Accounts → sign that account in again."),
        ("E403", "Roblox wouldn't sign the account in right now.", "Wait a little and try again; sign the account in again if it keeps happening."),
        ("E429", "Roblox says too many tries.", "Wait a minute before launching again."),
        ("E423", "Roblox locked the account for suspicious activity.", "Accounts → Take me there, then confirm you're human on Roblox.com."),
        ("E503", "Couldn't reach Roblox.", "Check the internet connection; Roblox may be down."),
    };

    static int KindOf(Exception e) {
        var x = e is AggregateException a && a.InnerException != null ? a.InnerException : e;
        var n = x.GetType().FullName ?? "";
        return x switch {
            OutOfMemoryException or InsufficientExecutionStackException => 1,
            NullReferenceException => 2,
            UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException or PathTooLongException => 3,
            HttpRequestException or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException => 4,
            System.Text.Json.JsonException or FormatException or InvalidCastException or InvalidDataException => 5,
            TimeoutException or OperationCanceledException => 6,
            System.ComponentModel.Win32Exception or ExternalException or DllNotFoundException or EntryPointNotFoundException or AccessViolationException => 7,
            IndexOutOfRangeException or ArgumentException or KeyNotFoundException => 8,
            InvalidOperationException or ObjectDisposedException or NotSupportedException => 9,
            IOException => x.InnerException is System.Net.Sockets.SocketException ? 4 : 3,
            _ when n.Contains("Skia") || n.Contains("Avalonia.Media") => 10,
            _ => 0,
        };
    }
    /// where in Rhyolite it happened (the first of Rhyolite's own parts in the stack): "Docking", "ScreenMirror"...
    public static string Area(Exception e) {
        var st = new System.Diagnostics.StackTrace(e is AggregateException a && a.InnerException != null ? a.InnerException : e, false);
        foreach (var f in st.GetFrames() ?? []) {
            var t = f.GetMethod()?.DeclaringType; while (t?.DeclaringType != null && t.Name.Contains('<')) t = t.DeclaringType;
            if (t?.Namespace?.StartsWith("Rhyolite") == true) return t.Name;
        }
        return "app";
    }
    public static string Code(Exception e, int where) => $"RHY-{where}{KindOf(e):00}";
    public static Kind KindFor(string code) => int.TryParse(code[^2..], out var k) ? Kinds.FirstOrDefault(x => x.N == k) ?? Kinds[0] : Kinds[0];

    public static string LogDir => Path.Combine(Paths.AppData, "crash-logs");
    /// a new log file for this crash / error, named with its date and time; returns (code, file)
    static readonly Dictionary<string, (long at, string file)> recent = new();
    public static (string code, string file) Log(Exception e, int where, string what) {
        var code = Code(e, where); var kind = KindFor(code); var area = Area(e);
        string file = "";
        // the same error again within a minute (something that fails every frame) isn't written again: writing a log
        // many times a second is what made Rhyolite use a lot of CPU when one thing kept failing
        if (where != 1) {
            var key = code + "|" + e.GetType().Name + "|" + e.Message + "|" + (e.StackTrace?.Split('\n').FirstOrDefault() ?? "");
            long now = Environment.TickCount64;
            lock (recent) {
                if (recent.TryGetValue(key, out var r) && now - r.at < 60_000) return (code, r.file);
                if (recent.Count > 200) recent.Clear();
                recent[key] = (now, "");
            }
        }
        try {
            Directory.CreateDirectory(LogDir);
            // only the newest 50 are kept
            foreach (var old in new DirectoryInfo(LogDir).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTime).Skip(49)) try { old.Delete(); } catch { }
            file = Path.Combine(LogDir, $"{(where == 1 ? "crash" : "error")}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{code}.txt");
            File.WriteAllText(file, new StringBuilder()
                .AppendLine($"Rhyolite {App.Version} · {(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux")} · {DateTime.Now:dddd d MMMM yyyy, HH:mm:ss}")
                .AppendLine($"Error code: {code} · {kind.Name} · in {area}")
                .AppendLine(where == 1 ? "Rhyolite closed." : "Rhyolite kept running.")
                .AppendLine($"What it means: {kind.Meaning}")
                .AppendLine($"What to do: {kind.Fix}")
                .AppendLine().AppendLine("---- details (" + what + ") ----").AppendLine(e.ToString()).ToString());
        } catch { }
        if (where != 1) lock (recent) foreach (var k in recent.Where(kv => kv.Value.file == "" ).Select(kv => kv.Key).ToList()) recent[k] = (recent[k].at, file);
        return (code, file);
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);
    /// the crash window: shown when Rhyolite is about to close (Windows' own message box: the app's window is gone by then)
    public static void ShowCrash(string code, string file, Exception e) {
        var k = KindFor(code);
        var text = $"Rhyolite crashed and has to close.\n\nError code: {code} ({k.Name}, in {Area(e)})\n{k.Meaning}\n\nWhat to do: {k.Fix}\n\nCrash log: {file}\nEvery code is explained in \"Rhyolite Error Codes.txt\" on your Desktop.";
        try {
            if (OperatingSystem.IsWindows()) MessageBoxW(IntPtr.Zero, text, "Rhyolite crashed · " + code, 0x10 | 0x10000 /* error icon, in front */);
        } catch { }
    }

    /// "Rhyolite Error Codes.txt" on the Desktop: what every code means (written again when the list changes)
    public static void WriteGuide() {
        try {
            var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desk) || !Directory.Exists(desk)) return;
            var file = Path.Combine(desk, "Rhyolite Error Codes.txt");
            var sb = new StringBuilder();
            sb.AppendLine("RHYOLITE ERROR CODES");
            sb.AppendLine("(made by Rhyolite " + App.Version + ". Crash logs are in " + LogDir + ", one file per crash, named with its date and time.)");
            sb.AppendLine();
            sb.AppendLine("HOW TO READ A CODE: RHY-1xx = Rhyolite closed (a crash). RHY-2xx = an error in the window, Rhyolite kept running.");
            sb.AppendLine("RHY-3xx = an error in something running in the background, Rhyolite kept running. The last two digits say what kind:");
            sb.AppendLine();
            foreach (var k in Kinds) {
                sb.AppendLine($"RHY-1{k.N:00} / RHY-2{k.N:00} / RHY-3{k.N:00}   {k.Name}");
                sb.AppendLine($"    What it means: {k.Meaning}");
                sb.AppendLine($"    What to do:    {k.Fix}");
                sb.AppendLine();
            }
            sb.AppendLine("LAUNCHING ACCOUNTS (shown when an account won't start)");
            sb.AppendLine();
            foreach (var (c, m, f) in Launch) { sb.AppendLine($"{c}   {m}"); sb.AppendLine($"    What to do:    {f}"); sb.AppendLine(); }
            sb.AppendLine("Each crash log also says which part of Rhyolite it happened in (for example Docking = Roblox windows in the");
            sb.AppendLine("Instances tab, ScreenMirror / WinCapture = the phone's live view, Remote = the phone app, Mcp = AI apps).");
            var text = sb.ToString();
            if (File.Exists(file) && File.ReadAllText(file) == text) return;
            File.WriteAllText(file, text);
        } catch { }
    }
}
