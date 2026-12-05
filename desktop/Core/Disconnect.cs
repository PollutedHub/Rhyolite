using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Notices a Roblox that's been disconnected from its game (lost connection, kicked, "Error Code: 2xx") from
/// Roblox's own log, so Recover can rejoin it. No bridge or executor needed. A teleport also disconnects for a
/// moment, so it only counts once nothing has joined again for a little while.
public static class Disconnect {
    sealed class State { public string Path = ""; public long Read; public DateTime? At; public int Code; public string Line = ""; }
    static readonly Dictionary<uint, State> states = new();
    static readonly object mu = new();

    // what Roblox writes when the game connection ends
    // (includes "Lost connection due to an unknown network error", the kick Roblox shows with Error Code 277 and no reason)
    static readonly Regex Gone = new(@"Disconnection Notification\. Reason: (\d+)|Sending disconnect with reason: (\d+)|Lost connection with reason|Lost connection due to|unknown network error|Connection lost - Cannot contact server|Client:Disconnect|Disconnect reason received", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // ...and when it's in a game again
    static readonly Regex Joined = new(@"! Joining game '|\[FLog::Network\] serverId:|Connection accepted from|Replicator created", RegexOptions.Compiled);

    /// codes where rejoining would only fight it: the same account playing on another device (264, 273 — rejoining
    /// would kick that one off in turn) or banned (600). Kicks (267), lost connection (277, 279), shutdowns
    /// and so on are rejoined.
    static readonly Dictionary<int, string> Final = new() {
        [264] = "the same account joined from another device", [273] = "the same account joined from another device",
        [600] = "banned from the game",
    };

    public static void Forget(uint pid) { lock (mu) states.Remove(pid); }

    /// null while it's fine; otherwise why it was disconnected and whether that's one not to rejoin
    public static (string why, bool final)? Check(uint pid, double graceSeconds = 12) {
        var path = Accounts.LogOf(pid);
        if (path == "") return null;
        State st;
        lock (mu) { if (!states.TryGetValue(pid, out st!) || st.Path != path) states[pid] = st = new State { Path = path }; }
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (st.Read > f.Length) { st.Read = 0; st.At = null; }
            if (f.Length > st.Read) {
                f.Seek(st.Read, SeekOrigin.Begin);
                var buf = new byte[Math.Min(8 << 20, f.Length - st.Read)];
                int n = f.Read(buf, 0, buf.Length);
                var text = Encoding.UTF8.GetString(buf, 0, n);
                // only whole lines; a half-written last line is read next time
                int end = text.LastIndexOf('\n');
                if (end >= 0) {
                    foreach (var line in text[..end].Split('\n')) {
                        if (Joined.IsMatch(line)) { st.At = null; st.Code = 0; continue; }
                        var m = Gone.Match(line);
                        if (!m.Success) continue;
                        st.At ??= DateTime.UtcNow;
                        var code = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : "";
                        if (int.TryParse(code, out var c) && c > 1) st.Code = c;
                        st.Line = line.Trim();
                    }
                    st.Read += Encoding.UTF8.GetByteCount(text[..(end + 1)]);
                }
            }
        } catch { return null; }
        if (st.At is not { } at || (DateTime.UtcNow - at).TotalSeconds < graceSeconds) return null;
        if (Final.TryGetValue(st.Code, out var why)) return ($"{why} (error {st.Code})", true);
        if (st.Line.Contains("unknown network error", StringComparison.OrdinalIgnoreCase)) return ("lost its connection (unknown network error)", false);
        return (st.Code > 1 ? $"was disconnected (error {st.Code})" : "lost its connection to the game", false);
    }
}
