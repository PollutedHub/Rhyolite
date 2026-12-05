using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Notices a Roblox that's been disconnected from its game (lost connection, kicked, "Error Code: 2xx") from
/// Roblox's own log, so Recover can rejoin it. No bridge or executor needed. A teleport also disconnects for a
/// moment, so it only counts once nothing has joined again for a little while. Leaving a game yourself (Leave in
/// Roblox's menu) isn't a kick: Roblox logs the leave before the connection closes, while a kick's disconnect
/// reason arrives first.
public static class Disconnect {
    sealed class State { public string Path = ""; public long Read; public DateTime? At; public int Code; public string Line = "", Message = ""; public bool LeftOnPurpose; }
    static readonly Dictionary<uint, State> states = new();
    static readonly object mu = new();

    // what Roblox writes when the game connection ends
    // (includes "Lost connection due to an unknown network error", the kick Roblox shows with Error Code 277 and no reason)
    static readonly Regex Gone = new(@"Disconnection Notification\. Reason: (\d+)|Sending disconnect with reason: (\d+)|Disconnect reason received: (\d+)|Lost connection with reason|Lost connection due to|unknown network error|Connection lost - Cannot contact server|Client:Disconnect|has been disconnected with reason", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // the words Roblox showed in its box ("You were kicked from this experience: …", "Same account launched …")
    static readonly Regex Said = new(@"(?:has been disconnected with reason|Lost connection with reason)\s*:?\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // ...and when it's in a game again
    static readonly Regex Joined = new(@"! Joining game '|\[FLog::Network\] serverId:|Connection accepted from|Replicator created", RegexOptions.Compiled);
    // you pressed Leave (back to Roblox's home screen) or Roblox went back to its app on its own because of that
    static readonly Regex Left = new(@"leaveUGCGameInternal|returnToLuaApp", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// codes where rejoining would only fight it: the same account playing on another device (264, 273 — rejoining
    /// would kick that one off in turn) or banned (600). Kicks (267), lost connection (277, 279), shutdowns
    /// and so on are rejoined.
    static readonly Dictionary<int, string> Final = new() {
        [264] = "the same account joined from another device", [273] = "the same account joined from another device",
        [600] = "banned from the game",
    };
    /// what each code means, in plain words (Roblox's own names for them: ConnectionError)
    static readonly Dictionary<int, string> Meaning = new() {
        [256] = "the server shut down", [260] = "a problem receiving data", [261] = "a problem receiving data", [262] = "a problem sending data",
        [263] = "an illegal teleport", [264] = "the same account joined from another device", [265] = "a duplicate join ticket", [266] = "timed out",
        [267] = "kicked by the game", [268] = "kicked for unexpected client behaviour", [271] = "the server closed (no players)",
        [272] = "a security key mismatch", [273] = "the same account joined from another device", [274] = "the game is under maintenance (developer)",
        [275] = "Roblox maintenance", [277] = "lost connection to the game server", [278] = "idle for 20 minutes (AFK kick)",
        [279] = "failed to connect", [280] = "disconnected by the server", [285] = "the client disconnected (server shutdown or crash, usually)",
        [600] = "banned from the game",
    };

    public static void Forget(uint pid) { lock (mu) states.Remove(pid); }

    /// null while it's fine (or you left yourself); otherwise why it was disconnected and whether that's one not to rejoin
    public static (string why, bool final)? Check(uint pid, double graceSeconds = 12) {
        var path = Accounts.LogOf(pid);
        if (path == "") return null;
        State st;
        lock (mu) { if (!states.TryGetValue(pid, out st!) || st.Path != path) states[pid] = st = new State { Path = path }; }
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (st.Read > f.Length) { st.Read = 0; st.At = null; st.LeftOnPurpose = false; }
            if (f.Length > st.Read) {
                f.Seek(st.Read, SeekOrigin.Begin);
                var buf = new byte[Math.Min(8 << 20, f.Length - st.Read)];
                int n = f.Read(buf, 0, buf.Length);
                var text = Encoding.UTF8.GetString(buf, 0, n);
                // only whole lines; a half-written last line is read next time
                int end = text.LastIndexOf('\n');
                if (end >= 0) {
                    foreach (var line in text[..end].Split('\n')) {
                        if (Joined.IsMatch(line)) { st.At = null; st.Code = 0; st.Message = ""; st.LeftOnPurpose = false; continue; }
                        // Leave pressed while still connected (nothing had gone wrong yet): everything after is just the leaving
                        if (Left.IsMatch(line)) { if (st.At == null) st.LeftOnPurpose = true; continue; }
                        if (st.LeftOnPurpose) continue;
                        var m = Gone.Match(line);
                        if (!m.Success) continue;
                        st.At ??= DateTime.UtcNow;
                        var code = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : "";
                        if (int.TryParse(code, out var c) && c > 1) st.Code = c;
                        if (Said.Match(line) is { Success: true } s && s.Groups[1].Value.Trim() is { Length: > 2 } said) st.Message = said.Length > 240 ? said[..240] + "…" : said;
                        st.Line = line.Trim();
                    }
                    st.Read += Encoding.UTF8.GetByteCount(text[..(end + 1)]);
                }
            }
        } catch { return null; }
        if (st.LeftOnPurpose) return null;
        if (st.At is not { } at || (DateTime.UtcNow - at).TotalSeconds < graceSeconds) return null;
        var why = Describe(st);
        return (why, Final.ContainsKey(st.Code));
    }

    /// e.g. "You were kicked from this experience: Exploiting (error 267: kicked by the game)"
    static string Describe(State st) {
        var meaning = st.Code > 1 ? Meaning.GetValueOrDefault(st.Code, "disconnected") : st.Line.Contains("unknown network error", StringComparison.OrdinalIgnoreCase) ? "lost connection (unknown network error)" : "lost connection to the game";
        var code = st.Code > 1 ? $"error {st.Code}: {meaning}" : meaning;
        // (Roblox's own words, minus the "(Error Code: 267)" it already ends with)
        var said = Regex.Replace(st.Message, @"\s*\(Error Code:\s*\d+\)\s*$", "", RegexOptions.IgnoreCase).Trim();
        return said != "" && !said.Equals(meaning, StringComparison.OrdinalIgnoreCase) ? $"{said} ({code})" : char.ToUpper(code[0]) + code[1..];
    }
}
