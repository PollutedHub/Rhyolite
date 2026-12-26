using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Which account is in each Roblox. Roblox writes a log for every window it opens, and the log
/// records the user who joined. Each Roblox is matched to the log it actually has open (exact); if
/// the system can't say, to the log created closest to when it started. Only the user ID and the
/// place joined are read from it.
public static class Accounts {
    static readonly object mu = new();
    static readonly Dictionary<uint, long> pidUsers = new();
    static readonly Dictionary<uint, string> pidLogs = new();
    static readonly Dictionary<uint, (long place, DateTime at, long read)> pidPlaces = new();
    static readonly Dictionary<uint, DateTime> pidChecked = new();
    static readonly Regex UserIdRe = new(@"(?i)(?:""userId""\s*:\s*|userid[:= ]+)(\d{3,})");
    /// joining a game (its place id), or leaving one: back at Roblox's main menu (no game), disconnected or kicked
    // joined a game (its place) | left it | connected to a game server (back in the game it last joined: a
    // reconnect, where Roblox logs the old connection closing after the new join, used to read as "left")
    // (a bare "Client:Disconnect" isn't leaving: after a move to another server the old connection writes it late)
    static readonly Regex PlaceRe = new(@"(?i)(?:Joining game '[^']*' place |placeid[:= ]+|""placeId""\s*:\s*)(\d{3,})|(leaveUGCGameInternal|returnToLuaApp|Disconnection Notification|Lost connection with reason|Lost connection due to)|(Connection accepted from|Replicator created|ClientReplicator ?created)", RegexOptions.Compiled);
    static readonly Dictionary<uint, long> pidJoined = new(); // the last game each Roblox's log said it joined
    static readonly Regex Stamp = new(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z");

    public static void Forget(uint pid) { lock (mu) { pidUsers.Remove(pid); pidChecked.Remove(pid); pidLogs.Remove(pid); pidPlaces.Remove(pid); } }

    static IEnumerable<string> LogFiles() {
        foreach (var dir in Paths.RobloxLogDirs) {
            string[] files; try { files = Directory.GetFiles(dir, "*.log"); } catch { continue; }
            foreach (var f in files) yield return f;
        }
    }

    /// when a log was started: Windows' creation time; elsewhere the first timestamp written in it
    /// (Linux has no reliable creation time, and Sober reuses its file names)
    public static DateTime? Created(string path) {
        try {
            if (OperatingSystem.IsWindows()) return File.GetCreationTimeUtc(path);
            using var f = File.OpenRead(path);
            var buf = new byte[16 << 10]; int n = f.Read(buf);
            var m = Stamp.Match(Encoding.UTF8.GetString(buf, 0, n));
            if (m.Success && DateTime.TryParse(m.Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t)) return t;
            return File.GetLastWriteTimeUtc(path);
        } catch { return null; }
    }

    static readonly object assignMu = new();
    static Dictionary<uint, string> assigned = new();
    static DateTime assignedAt;

    // when each log was started (it never changes: read once per file), and the Roblox each one exactly belongs to
    static readonly Dictionary<string, DateTime> createdCache = new();
    static readonly Dictionary<uint, (string path, long started)> exact = new();
    static string[] lastFiles = []; static long filesAt = -10_000;
    static Dictionary<string, DateTime> LogTimes() {
        if (Environment.TickCount64 - filesAt > 4000) {
            // (Windows: the folder listing already has each file's creation time, so nothing is opened or asked per file:
            // a Roblox logs folder can hold thousands, and asking for each one at startup was a big CPU spike)
            if (OperatingSystem.IsWindows()) {
                var l = new List<string>();
                foreach (var dir in Paths.RobloxLogDirs) {
                    try { foreach (var fi in new DirectoryInfo(dir).EnumerateFiles("*.log")) { l.Add(fi.FullName); lock (createdCache) createdCache.TryAdd(fi.FullName, fi.CreationTimeUtc); } } catch { }
                }
                lastFiles = l.ToArray();
            } else lastFiles = LogFiles().ToArray();
            filesAt = Environment.TickCount64;
        }
        var outp = new Dictionary<string, DateTime>();
        lock (createdCache) {
            foreach (var f in lastFiles) {
                if (!createdCache.TryGetValue(f, out var c)) { if (Created(f) is not { } cc) continue; createdCache[f] = c = cc; }
                outp[f] = c;
            }
            if (createdCache.Count > lastFiles.Length + 500) { var keep = lastFiles.ToHashSet(); foreach (var k in createdCache.Keys.Where(k => !keep.Contains(k)).ToList()) createdCache.Remove(k); }
        }
        return outp;
    }
    /// The log for this Roblox. Robloxes already matched to the log they have open keep it; only ones not matched yet are
    /// looked up, and only against the few logs started around when they did. (It used to ask Windows who had open every
    /// log started since the oldest running Roblox, again and again: with Robloxes left running for hours, hundreds of
    /// logs, which used a lot of CPU, worst right after Rhyolite restarted with them still open.)
    public static string LogFor(uint pid, long startedMs) {
        if (Procs.IsWebClient(pid)) return ""; // the WebClient writes no Roblox log
        using var _perf = Perf.Of("match logs");
        lock (assignMu) {
            if (assigned.TryGetValue(pid, out var p) && DateTime.UtcNow - assignedAt < TimeSpan.FromSeconds(4)) return p;
            if (DateTime.UtcNow - assignedAt < TimeSpan.FromMilliseconds(700)) return assigned.GetValueOrDefault(pid, "");
            var starts = Procs.Starts();
            if (!starts.ContainsKey(pid)) starts[pid] = startedMs;
            foreach (var k in exact.Keys.Where(k => !starts.TryGetValue(k, out var st) || st != exact[k].started).ToList()) exact.Remove(k);
            var created = LogTimes();
            var m = new Dictionary<uint, string>(); var used = new HashSet<string>();
            foreach (var (k, e) in exact) if (created.ContainsKey(e.path)) { m[k] = e.path; used.Add(e.path); }
            var todo = starts.Where(kv => !m.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            if (todo.Count > 0) {
                // a Roblox starts its log as it starts: only logs from around then can be its
                bool Near(DateTime c, long st) { var d = c - DateTimeOffset.FromUnixTimeMilliseconds(st).UtcDateTime; return d >= TimeSpan.FromSeconds(-5) && d <= TimeSpan.FromSeconds(120); }
                var near = created.Where(kv => !used.Contains(kv.Key) && todo.Values.Any(st => Near(kv.Value, st))).Select(kv => kv.Key).ToList();
                var owners = LogOwners.Find(near, todo.Keys.ToHashSet());
                foreach (var path in owners.Keys.OrderByDescending(x => created[x])) { // a Roblox with two logs open: its newest
                    var o = owners[path]; if (!m.ContainsKey(o)) { m[o] = path; used.Add(path); exact[o] = (path, starts[o]); }
                }
                // then the rest by start time, closest pairs first; no log is given to two
                var cands = new List<(uint pid, string path, TimeSpan diff)>();
                foreach (var path in near) {
                    if (used.Contains(path)) continue;
                    foreach (var (pp, st) in todo) {
                        if (m.ContainsKey(pp)) continue;
                        var diff = created[path] - DateTimeOffset.FromUnixTimeMilliseconds(st).UtcDateTime;
                        if (diff < TimeSpan.FromSeconds(-5) || diff > TimeSpan.FromSeconds(90)) continue;
                        cands.Add((pp, path, diff.Duration()));
                    }
                }
                foreach (var c in cands.OrderBy(x => x.diff)) if (!m.ContainsKey(c.pid) && used.Add(c.path)) m[c.pid] = c.path;
            }
            assigned = m; assignedAt = DateTime.UtcNow;
            return m.GetValueOrDefault(pid, "");
        }
    }

    public static long UserFor(uint pid, long startedMs) {
        if (Procs.Fake) return FakeProcs.UserOf(pid);
        if (Procs.IsWebClient(pid)) return WebClient.UserOf(pid); // known from its launch
        var path = LogFor(pid, startedMs);
        lock (mu) {
            if (pidUsers.TryGetValue(pid, out var id) && pidLogs.GetValueOrDefault(pid) == path) return id;
            if (pidChecked.TryGetValue(pid, out var t) && DateTime.UtcNow - t < TimeSpan.FromSeconds(3) && pidLogs.GetValueOrDefault(pid) == path) return 0;
            pidChecked[pid] = DateTime.UtcNow;
        }
        long user = UserInLog(path);
        lock (mu) {
            if (pidLogs.GetValueOrDefault(pid) != path) pidPlaces.Remove(pid);
            pidLogs[pid] = path;
            if (user != 0) pidUsers[pid] = user; else pidUsers.Remove(pid);
        }
        return user;
    }
    public static void SetUser(uint pid, long id) { lock (mu) pidUsers[pid] = id; }
    /// the log matched to this Roblox (empty until it's been matched)
    public static string LogOf(uint pid) { lock (mu) return pidLogs.GetValueOrDefault(pid, ""); }
    public static long Known(uint pid) { lock (mu) return pidUsers.GetValueOrDefault(pid); }

    static long UserInLog(string path) {
        using var _perf = Perf.Of("read log user");
        if (path == "") return 0;
        try {
            // the account is written near the start: the first 2 MB, in a borrowed buffer (this ran every 3 seconds per
            // Roblox, each time with a new buffer of up to 16 MB, and that memory piled up)
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = System.Buffers.ArrayPool<byte>.Shared.Rent((int)Math.Min(2 << 20, Math.Max(1, f.Length)));
            try {
                int n = f.Read(buf, 0, (int)Math.Min(buf.Length, f.Length));
                var m = UserIdRe.Match(Encoding.UTF8.GetString(buf, 0, n));
                return m.Success && long.TryParse(m.Groups[1].Value, out var id) ? id : 0;
            } finally { System.Buffers.ArrayPool<byte>.Shared.Return(buf); }
        } catch { return 0; }
    }

    /// the place this Roblox is in now: the last one its log says it joined (so teleports count)
    public static long PlaceFor(uint pid) {
        using var _perf = Perf.Of("read log place");
        if (Procs.Fake) return FakeProcs.PlaceOf(pid);
        if (Procs.IsWebClient(pid)) return WebClient.PlaceOf(pid);
        string path; long place = 0, read = 0, joined = 0; bool left = false;
        lock (mu) {
            left = pidLeft.GetValueOrDefault(pid);
            joined = pidJoined.GetValueOrDefault(pid);
            path = pidLogs.GetValueOrDefault(pid, "");
            if (path == "") return 0;
            if (pidPlaces.TryGetValue(pid, out var c)) {
                if (DateTime.UtcNow - c.at < TimeSpan.FromSeconds(8)) return c.place;
                place = c.place; read = c.read;
            }
            // already being read by another caller: its last answer for now (several reading the same huge log at
            // once, from the start, is what used 8 CPU threads flat out as Rhyolite opened)
            if (!placeBusy.Add(pid)) return place;
        }
        try { return ReadPlace(pid, path, place, read, joined, left); }
        finally { lock (mu) placeBusy.Remove(pid); }
    }
    static readonly HashSet<uint> placeBusy = new();
    static long ReadPlace(uint pid, string path, long place, long read, long joined, bool left) {
        // reads on from where it got to last time, so the join line is found even in a log hours long
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (read > f.Length) { read = 0; place = 0; }
            // first look at a log: from its end backwards to the last join / leave, not the whole log from the start
            // (a Roblox left running for hours can have a log hundreds of MB long)
            if (read == 0 && f.Length > (2 << 20)) { (place, joined, left) = Backwards(f, joined); read = f.Length; }
            long from = Math.Max(0, read - 512); // a little overlap so a line cut in half last time still matches
            var buf = System.Buffers.ArrayPool<byte>.Shared.Rent(1 << 20); // borrowed, not a new 4 MB each time
            try {
                while (from < f.Length) {
                    f.Seek(from, SeekOrigin.Begin);
                    int n = f.Read(buf, 0, 1 << 20); if (n <= 0) break;
                    var all = PlaceRe.Matches(Encoding.UTF8.GetString(buf, 0, n));
                    // the last thing that happened: joined (that game) or left (main menu: no game)
                    foreach (Match mt in all) {
                        if (mt.Groups[1].Success && long.TryParse(mt.Groups[1].Value, out var pl)) { joined = pl; place = pl; left = false; }
                        else if (mt.Groups[2].Success) { left = true; place = 0; }
                        else if (mt.Groups[3].Success && joined != 0) { left = false; place = joined; } // connected again
                    }
                    read = from + n;
                    if (read >= f.Length) break;
                    from = read - 512;
                }
            } finally { System.Buffers.ArrayPool<byte>.Shared.Return(buf); }
        } catch { }
        lock (mu) { pidPlaces[pid] = (place, DateTime.UtcNow, read); pidLeft[pid] = left; if (joined != 0) pidJoined[pid] = joined; }
        return place;
    }
    /// the last join or leave in a log, reading 1 MB at a time from the end (at most 64 MB back)
    static (long place, long joined, bool left) Backwards(FileStream f, long joined) {
        const int Chunk = 1 << 20;
        var buf = System.Buffers.ArrayPool<byte>.Shared.Rent(Chunk + 512);
        bool connected = false; // "connected again" seen after the last join: it's in that game
        try {
            for (long end = f.Length; end > 0 && f.Length - end < (64L << 20);) {
                long from = Math.Max(0, end - Chunk);
                int len = (int)Math.Min(Chunk + 512, f.Length - from);
                f.Seek(from, SeekOrigin.Begin);
                int n = 0; while (n < len) { int r = f.Read(buf, n, len - n); if (r <= 0) break; n += r; }
                var all = PlaceRe.Matches(Encoding.UTF8.GetString(buf, 0, n));
                for (int i = all.Count - 1; i >= 0; i--) {
                    var mt = all[i];
                    if (mt.Groups[1].Success && long.TryParse(mt.Groups[1].Value, out var pl)) return (pl, pl, false);
                    if (mt.Groups[2].Success && !connected) return (0, joined, true);
                    if (mt.Groups[3].Success) connected = true;
                }
                end = from;
            }
        } finally { System.Buffers.ArrayPool<byte>.Shared.Return(buf); }
        return (connected ? joined : 0, joined, false);
    }

    /// the server (job ID) this Roblox joined last, from its log ("" until it has joined one)
    static readonly Regex JobRe = new(@"Joining game '([0-9a-fA-F-]{36})'", RegexOptions.Compiled);
    public static string JobFor(uint pid) {
        if (Procs.IsWebClient(pid)) return WebClient.Of(pid)?.Job ?? "";
        var path = LogOf(pid); if (path == "") return "";
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // the last 4 MB is plenty (it's written every time it joins a server)
            long from = Math.Max(0, f.Length - (4 << 20)); f.Seek(from, SeekOrigin.Begin);
            var buf = new byte[f.Length - from]; int n = f.Read(buf, 0, buf.Length);
            var all = JobRe.Matches(Encoding.UTF8.GetString(buf, 0, n));
            return all.Count > 0 ? all[^1].Groups[1].Value : "";
        } catch { return ""; }
    }

    /// its log says it left its game (it's at Roblox's main menu)
    static readonly Dictionary<uint, bool> pidLeft = new();
    public static bool LeftGame(uint pid) { lock (mu) return pidLeft.GetValueOrDefault(pid); }

    /// Robloxes still without an account: the bridges on this PC say which accounts are in game.
    /// One left over for one Roblox (or one in the same game as it) must be that one.
    public static void MatchByBridge(List<Proc> procs) {
        var known = procs.Where(p => p.UserId != 0).Select(p => p.UserId).ToHashSet();
        var missing = procs.Where(p => p.UserId == 0 && (p.HasWindow || p.Headless)).ToList();
        if (missing.Count == 0) return;
        var free = Hub.Instance.Devices.Where(d => !d.Remote && d.UserId != 0 && !known.Contains(d.UserId)).Select(d => (d.UserId, d.Place)).ToList();
        if (free.Count == 0) return;
        void Assign(Proc p, long user) { p.UserId = user; SetUser(p.Pid, user); }
        if (free.Count == 1) {
            // one bridge, several Roblox without an account (a Mac's Roblox app + its player): the game uses the most memory
            var best = missing.OrderByDescending(p => p.Ram).First();
            if (missing.Count == 1 || best.PlaceId == 0 || best.PlaceId == free[0].Place) { Assign(best, free[0].UserId); return; }
        }
        foreach (var p in missing) {
            var hit = free.Where(d => p.PlaceId != 0 && d.Place == p.PlaceId).ToList();
            if (hit.Count == 1) Assign(p, hit[0].UserId);
        }
    }
}

/// Which Roblox has each log file open (Roblox keeps its log open while it runs).
/// Windows: the Restart Manager (what "this file is in use by ..." uses). Linux: /proc. macOS: lsof.
public static class LogOwners {
    [DllImport("rstrtmgr", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint session, uint nFiles, string[] files, uint nApps, IntPtr apps, uint nSvc, IntPtr svc);
    [DllImport("rstrtmgr")] static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? info, out uint reasons);
    [DllImport("rstrtmgr")] static extern int RmEndSession(uint session);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct RmProcessInfo {
        public uint Pid; public long Start;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
        public uint AppType, AppStatus, Session; public int Restartable;
    }
    static readonly Dictionary<string, uint> cache = new();     // a log's owner never changes
    static readonly Dictionary<string, DateTime> miss = new();  // nobody had it open (looked again later)

    static uint WinOwner(string path, HashSet<uint> pids) {
        try {
            if (RmStartSession(out var s, 0, new StringBuilder(64)) != 0) return 0;
            try {
                if (RmRegisterResources(s, 1, [path], 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) return 0;
                uint count = 16; var info = new RmProcessInfo[16];
                if (RmGetList(s, out _, ref count, info, out _) != 0) return 0;
                for (int i = 0; i < count && i < info.Length; i++) if (pids.Contains(info[i].Pid)) return info[i].Pid;
            } finally { RmEndSession(s); }
        } catch { }
        return 0;
    }

    public static Dictionary<string, uint> Find(List<string> paths, HashSet<uint> pids) {
        using var _perf = Perf.Of("log owners");
        var outp = new Dictionary<string, uint>();
        if (Procs.Fake) return outp;
        if (OperatingSystem.IsWindows()) {
            foreach (var path in paths) {
                lock (cache) {
                    if (cache.TryGetValue(path, out var c)) { if (pids.Contains(c)) outp[path] = c; continue; }
                    if (miss.TryGetValue(path, out var at) && (DateTime.UtcNow - at < TimeSpan.FromSeconds(15) || at == DateTime.MaxValue)) continue;
                }
                var pid = WinOwner(path, pids);
                // (a log no running Roblox has open and that was started over 2 minutes ago is from one that closed: not asked again)
                bool old; try { old = DateTime.UtcNow - File.GetCreationTimeUtc(path) > TimeSpan.FromMinutes(2); } catch { old = true; }
                lock (cache) { if (pid != 0) { cache[path] = pid; miss.Remove(path); outp[path] = pid; } else miss[path] = old ? DateTime.MaxValue : DateTime.UtcNow; if (miss.Count > 5000) miss.Clear(); }
            }
            return outp;
        }
        string Real(string p) { try { return new FileInfo(p).LinkTarget is { } t ? Path.GetFullPath(t, Path.GetDirectoryName(p)!) : Path.GetFullPath(p); } catch { return p; } }
        var want = new Dictionary<string, string>();
        foreach (var p in paths) { want[Path.GetFullPath(p)] = p; want[Real(p)] = p; }
        void Found(uint pid, string file) { if (want.TryGetValue(Path.GetFullPath(file), out var p) || want.TryGetValue(Real(file), out p)) outp[p] = pid; }
        if (OperatingSystem.IsLinux()) {
            foreach (var pid in pids) {
                string[] fds; try { fds = Directory.GetFileSystemEntries($"/proc/{pid}/fd"); } catch { continue; }
                foreach (var fd in fds) { try { var t = new FileInfo(fd).LinkTarget; if (t != null && t.EndsWith(".log")) Found(pid, t); } catch { } }
            }
        } else if (OperatingSystem.IsMacOS() && pids.Count > 0) {
            try {
                var psi = new ProcessStartInfo("lsof", "-n -P -F pn -p " + string.Join(",", pids)) { RedirectStandardOutput = true, UseShellExecute = false };
                using var pr = Process.Start(psi)!; var output = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(5000);
                uint cur = 0;
                foreach (var line in output.Split('\n')) {
                    if (line.Length < 2) continue;
                    if (line[0] == 'p') uint.TryParse(line[1..], out cur);
                    else if (line[0] == 'n' && cur != 0 && line.EndsWith(".log")) Found(cur, line[1..]);
                }
            } catch { }
        }
        return outp;
    }
}
