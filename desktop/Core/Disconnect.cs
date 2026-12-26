using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Notices a Roblox that's been disconnected from its game (lost connection, kicked, "Error Code: 2xx") from
/// Roblox's own log, so Recover can rejoin it. No bridge or executor needed. Leaving a game yourself (Leave in
/// Roblox's menu) isn't a kick: Roblox logs the leave before the connection closes, while a kick's disconnect
/// reason arrives first.
/// Being moved to another server isn't one either. Roblox often connects to the new server first and closes the old
/// connection a second or two later, writing a bare "Client:Disconnect" that doesn't say which connection it means:
/// taking that for the new one closed and reopened Roblox about 12 seconds after a hop. So that line isn't used.
/// Without a reason, it's only a lost connection when the connection it is using now (its "Replicator") is destroyed.
public static class Disconnect {
    internal sealed class State {
        public string Path = ""; public long Read;
        DateTime? at; int code; string line = "", message = ""; bool leftOnPurpose;
        string current = "";      // the connection in use: the last one made
        DateTime? moving;         // being moved to another server since (until it joins one)
        DateTime? joinedAt;
        public string Job = "";   // the server it joined last
        public bool Moving(DateTime now) => moving is { } m && (now - m).TotalSeconds < MoveSeconds;
        public bool JustJoined(DateTime now, double seconds) => joinedAt is { } j && (now - j).TotalSeconds < seconds;
        public void Reset() { at = null; code = 0; message = line = current = ""; leftOnPurpose = false; moving = joinedAt = null; }

        public void Take(string l, DateTime now) {
            if (Move.IsMatch(l)) { moving = now; return; }
            if (Joined.IsMatch(l)) {
                at = null; code = 0; message = ""; leftOnPurpose = false; moving = null; joinedAt = now;
                if (JoinJob.Match(l) is { Success: true } j) { Job = j.Groups[1].Value; current = ""; }
                if (Made.Match(l) is { Success: true } r) current = r.Groups[1].Value;
                return;
            }
            // Leave pressed while still connected (nothing had gone wrong yet): everything after is just the leaving
            if (Left.IsMatch(l)) { if (at == null) leftOnPurpose = true; return; }
            if (leftOnPurpose) return;
            if (Destroyed.Match(l) is { Success: true } d) {
                if (current == "" || d.Groups[1].Value != current) return; // the old server's connection being tidied away
                current = ""; at ??= now; if (line == "") line = l.Trim();
                return;
            }
            var m = Gone.Match(l);
            if (!m.Success) return;
            at ??= now;
            var c = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : "";
            if (int.TryParse(c, out var n) && n > 1) code = n;
            if (Said.Match(l) is { Success: true } s && s.Groups[1].Value.Trim() is { Length: > 2 } said) message = said.Length > 240 ? said[..240] + "…" : said;
            line = l.Trim();
        }
        public (string why, bool final)? Verdict(DateTime now, double graceSeconds) {
            if (leftOnPurpose || at is not { } t) return null;
            // still on its way to another server: given longer to get there
            if (Moving(now) || (now - t).TotalSeconds < graceSeconds) return null;
            return (Describe(code, line, message), Final.ContainsKey(code));
        }
    }
    /// how long a move to another server may take before a closed connection counts
    const double MoveSeconds = 60;
    static readonly Dictionary<uint, State> states = new();
    static readonly object mu = new();

    // what Roblox writes when the game connection ends, with why
    // (includes "Lost connection due to an unknown network error", the kick Roblox shows with Error Code 277 and no reason)
    static readonly Regex Gone = new(@"Disconnection Notification\. Reason: (\d+)|Sending disconnect with reason: (\d+)|Disconnect reason received: (\d+)|Lost connection with reason|Lost connection due to|unknown network error|Connection lost - Cannot contact server|has been disconnected with reason", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // the words Roblox showed in its box ("You were kicked from this experience: …", "Same account launched …")
    static readonly Regex Said = new(@"(?:has been disconnected with reason|Lost connection with reason)\s*:?\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // ...and when it's in a game again
    static readonly Regex Joined = new(@"! Joining game '|\[FLog::Network\] serverId:|Connection accepted from|Replicator created", RegexOptions.Compiled);
    static readonly Regex JoinJob = new(@"! Joining game '([0-9a-fA-F-]{36})'", RegexOptions.Compiled);
    static readonly Regex Made = new(@"Replicator created: ([0-9A-Fa-fx]+)", RegexOptions.Compiled);
    static readonly Regex Destroyed = new(@"Replicator destroyed: ([0-9A-Fa-fx]+)", RegexOptions.Compiled);
    // the game is moving it to another server
    static readonly Regex Move = new(@"UgcExperienceController: (?:doTeleport: url|finishTeleportWithJoinScriptPayload: begin)", RegexOptions.Compiled);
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
    static State? Of(uint pid) { lock (mu) return states.GetValueOrDefault(pid); }
    /// it's being moved to another server, or got to one this recently (its window can freeze while the new one loads)
    public static bool Hopping(uint pid, double seconds = 60) => Of(pid) is { } s && (s.Moving(DateTime.UtcNow) || s.JustJoined(DateTime.UtcNow, seconds));
    /// the server it joined last ("" until its log said)
    public static string Job(uint pid) => Of(pid)?.Job ?? "";

    /// null while it's fine (or you left yourself); otherwise why it was disconnected and whether that's one not to rejoin
    public static (string why, bool final)? Check(uint pid, double graceSeconds = 12) {
        var path = Accounts.LogOf(pid);
        if (path == "") return null;
        State st;
        lock (mu) { if (!states.TryGetValue(pid, out st!) || st.Path != path) states[pid] = st = new State { Path = path }; }
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (st.Read > f.Length) { st.Read = 0; st.Reset(); }
            if (f.Length > st.Read) {
                f.Seek(st.Read, SeekOrigin.Begin);
                var buf = new byte[Math.Min(8 << 20, f.Length - st.Read)];
                int n = f.Read(buf, 0, buf.Length);
                // only whole lines; a half-written last line is read next time
                int end = Array.LastIndexOf(buf, (byte)'\n', Math.Max(0, n - 1));
                if (end >= 0) {
                    foreach (var line in Encoding.UTF8.GetString(buf, 0, end).Split('\n')) st.Take(line, DateTime.UtcNow);
                    st.Read += end + 1;
                }
                if (st.Read < f.Length - (1 << 20)) return null; // still catching up on a long log: not at now yet
            }
        } catch { return null; }
        return st.Verdict(DateTime.UtcNow, graceSeconds);
    }

    /// e.g. "You were kicked from this experience: Exploiting (error 267: kicked by the game)"
    static string Describe(int code, string line, string message) {
        var meaning = code > 1 ? Meaning.GetValueOrDefault(code, "disconnected") : line.Contains("unknown network error", StringComparison.OrdinalIgnoreCase) ? "lost connection (unknown network error)" : "lost connection to the game";
        var why = code > 1 ? $"error {code}: {meaning}" : meaning;
        // (Roblox's own words, minus the "(Error Code: 267)" it already ends with)
        var said = Regex.Replace(message, @"\s*\(Error Code:\s*\d+\)\s*$", "", RegexOptions.IgnoreCase).Trim();
        return said != "" && !said.Equals(meaning, StringComparison.OrdinalIgnoreCase) ? $"{said} ({why})" : char.ToUpper(why[0]) + why[1..];
    }
}
