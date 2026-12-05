using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// The music playing on this computer (Spotify, Apple Music, Deezer, a browser...): what it is, and
/// play / pause, next, previous, seeking and its volume.
/// Windows: the system's media controls (the same ones the volume pop-up shows), volume through that app's
/// audio session. macOS: Spotify and Music through AppleScript. Linux: MPRIS through playerctl.
public static class Media {
    /// Position / Duration are seconds, -1 when the app doesn't say (so the bar hides instead of showing 0:00)
    /// Shuffle: 0 off, 1 on; Repeat: 0 off, 1 the song, 2 the list; -1 when the app doesn't say (its button hides).
    /// Ad: an advertisement is playing (Spotify Free)
    public sealed record Now(string App, string Title, string Artist, bool Playing, double Volume, string ArtKey, byte[]? Art, double Position = -1, double Duration = -1,
        int Shuffle = -1, int Repeat = -1, bool Ad = false);
    static readonly SemaphoreSlim gate = new(1, 1);
    static string artKey = ""; static byte[]? art;

    public static async Task<Now?> Get() {
        await gate.WaitAsync();
        try { return await Task.Run(() => OperatingSystem.IsWindows() ? Win.Get() : OperatingSystem.IsMacOS() ? MacGet() : OperatingSystem.IsLinux() ? LinuxGet() : null); }
        catch { return null; } finally { gate.Release(); }
    }
    /// `what` is "toggle" / "next" / "prev" / "volume" (0-1) / "seek" (seconds into the current track) /
    /// "shuffle" (0/1) / "repeat" (0 off, 1 song, 2 list) / "play"
    public static Task Do(string what, double value = 0) => Task.Run(async () => {
        await gate.WaitAsync();
        try { if (OperatingSystem.IsWindows()) Win.Do(what, value); else if (OperatingSystem.IsMacOS()) MacDo(what, value); else if (OperatingSystem.IsLinux()) LinuxDo(what, value); }
        catch { } finally { gate.Release(); }
    });

    /// an ad came on: Spotify is closed, opened again straight away, and carries on with the song
    static DateTime restartedAt;
    public static Task RestartSpotify() => Task.Run(async () => {
        if ((DateTime.UtcNow - restartedAt).TotalSeconds < 30) return; // (once per ad)
        restartedAt = DateTime.UtcNow;
        try {
            if (OperatingSystem.IsWindows()) {
                string? exe = null;
                // every Spotify process (it runs several), until none is left: a leftover made a second Spotify each time
                for (int round = 0; round < 10; round++) {
                    var ps = Process.GetProcessesByName("Spotify");
                    if (ps.Length == 0) break;
                    foreach (var p in ps) { try { exe ??= p.MainModule?.FileName; p.Kill(true); } catch { } p.Dispose(); }
                    await Task.Delay(400);
                }
                Tray.Clean(); // (the killed Spotify's icon would stay in the tray until the mouse went over it)
                await Task.Delay(500);
                if (Process.GetProcessesByName("Spotify") is { Length: > 0 } still) { foreach (var p in still) p.Dispose(); goto play; } // it came back by itself
                // the Microsoft Store version can't be started from its file: its link opens it instead
                var psi = exe != null && !exe.Contains("WindowsApps") ? new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { "--minimized" } } : new ProcessStartInfo("spotify:") { UseShellExecute = true };
                Process.Start(psi)?.Dispose();
            } else if (OperatingSystem.IsMacOS()) {
                Run("osascript", "-e", "tell application \"Spotify\" to quit");
                await Task.Delay(1500);
                Run("open", "-g", "-a", "Spotify");
            } else {
                Run("pkill", "-x", "spotify"); await Task.Delay(800);
                Process.Start(new ProcessStartInfo("spotify") { UseShellExecute = false })?.Dispose();
            }
            play:
            // wait for it to be back, then play
            for (int i = 0; i < 40; i++) {
                await Task.Delay(500);
                var now = await Get();
                // (keeps asking until it's really playing: right after starting it ignores "play" while it loads the song)
                if (now != null && now.App.StartsWith("Spotify")) { if (now.Playing) return; if (i % 3 == 0) { await Task.Delay(500); await Do("play"); } }
            }
        } catch { }
    });

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static byte[]? ArtFromUrl(string url) {
        if (url == "") return null;
        if (url == artKey) return art;
        byte[]? b = null;
        try {
            if (url.StartsWith("file://")) b = File.ReadAllBytes(new Uri(url).LocalPath);
            else if (url.StartsWith("https://")) b = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
        } catch { }
        if (b != null && b.Length > 8 << 20) b = null;
        artKey = url; art = b; return b;
    }

    static (int code, string output) Run(string exe, params string[] args) {
        try {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(4000);
            return (p.ExitCode, o.TrimEnd('\n', '\r'));
        } catch { return (-1, ""); }
    }

    /* ---------- macOS: Spotify / Music ---------- */
    static string macApp = "";
    static DateTime browserCheckedAt;
    static Now? MacGet() {
        Now? best = null;
        // only apps that are open get asked (each question starts an AppleScript, which costs a lot when done
        // every second or two for apps that aren't even running)
        var open = MacProc.Works ? MacProc.RunningApps(new[] { "Spotify", "Music", "Safari", "Google Chrome", "Microsoft Edge", "Brave Browser" }) : null;
        foreach (var app in new[] { "Spotify", "Music" }) {
            if (open != null && !open.Contains(app)) continue;
            // "is running" doesn't open the app. Spotify's "duration" is milliseconds; its own and Music's
            // "player position" are both seconds (divided out below, so the script always returns seconds).
            var script = $"if application \"{app}\" is running then\ntell application \"{app}\"\nif player state is stopped then return \"stopped\"\n" +
                (app == "Spotify" ? "return (player state as string) & linefeed & name of current track & linefeed & artist of current track & linefeed & sound volume & linefeed & artwork url of current track & linefeed & player position & linefeed & ((duration of current track) / 1000) & linefeed & shuffling & linefeed & repeating & linefeed & (spotify url of current track)"
                                  : "return (player state as string) & linefeed & name of current track & linefeed & artist of current track & linefeed & sound volume & linefeed & \"\" & linefeed & player position & linefeed & (duration of current track) & linefeed & shuffle enabled & linefeed & (song repeat as string) & linefeed & \"\"") +
                "\nend tell\nend if";
            var (code, o) = Run("osascript", "-e", script);
            if (code != 0 || o == "" || o == "stopped") continue;
            var l = o.Split('\n');
            if (l.Length < 4) continue;
            double.TryParse(l.Length > 5 ? l[5] : "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pos);
            double.TryParse(l.Length > 6 ? l[6] : "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dur);
            int shuf = l.Length > 7 ? (l[7] == "true" ? 1 : 0) : -1;
            // Spotify's AppleScript only knows repeat on/off (on = the list); Music's says off / one / all
            int rep = l.Length > 8 ? l[8] switch { "true" or "all" => 2, "one" => 1, _ => 0 } : -1;
            bool ad = l.Length > 9 && l[9].StartsWith("spotify:ad:");
            var now = new Now(app == "Music" ? "Apple Music" : app, l[1], l[2], l[0] == "playing", double.TryParse(l[3], out var v) ? v / 100 : -1, l.Length > 4 ? l[4] : "", null,
                l.Length > 5 ? pos : -1, l.Length > 6 && dur > 0 ? dur : -1, shuf, rep, ad);
            if (best == null || (now.Playing && !best.Playing)) { best = now; macApp = app; browserApp = ""; }
        }
        // only bother checking browser tabs if the native apps found nothing playing — they're the more
        // reliable source when they've got something
        // browser tabs: only browsers that are open, and not on every check
        if ((best == null || !best.Playing) && (open == null || Browsers.Any(b => open.Contains(b.App))) && (browserApp != "" || (DateTime.UtcNow - browserCheckedAt).TotalSeconds > 8)) {
            browserCheckedAt = DateTime.UtcNow;
            browserOpen = open;
            var web = BrowserGet();
            if (web != null && (best == null || web.Playing)) { best = web; macApp = ""; }
        }
        return best == null ? null : best with { Art = ArtFromUrl(best.ArtKey) };
    }
    static void MacDo(string what, double value) {
        if (macApp != "") {
            bool spot = macApp == "Spotify";
            var cmd = what switch { "toggle" => "playpause", "play" => "play", "next" => "next track", "prev" => "previous track", "volume" => $"set sound volume to {(int)Math.Round(value * 100)}", "seek" => $"set player position to {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                "shuffle" => spot ? $"set shuffling to {(value != 0 ? "true" : "false")}" : $"set shuffle enabled to {(value != 0 ? "true" : "false")}",
                "repeat" => spot ? $"set repeating to {(value != 0 ? "true" : "false")}" : $"set song repeat to {(value == 1 ? "one" : value == 2 ? "all" : "off")}",
                _ => "" };
            if (cmd != "") Run("osascript", "-e", $"tell application \"{macApp}\" to {cmd}");
            return;
        }
        if (browserApp != "") BrowserDo(what);
    }

    /* ---------- macOS: Spotify's own web player (open.spotify.com) running in a browser tab ----------
     * Safari and Chrome/Edge/Brave each need a one-time setting turned on for this to work at all:
     *   Safari: Develop menu -> Allow JavaScript from Apple Events
     *   Chrome/Edge/Brave: View menu -> Developer -> Allow JavaScript from Apple Events
     * If that's off, the script below just finds nothing and Get() falls through to null, same as if
     * no browser tab were open — there's no way to detect "it's off" versus "nothing's playing" from here.
     * Reads navigator.mediaSession, the same official Web API Spotify's player already sets for title/
     * artist/artwork, so that part is solid. There's no public API for playback *position* from outside
     * the page, so a browser-sourced track never gets Position/Duration (stays -1, same as "unknown" —
     * the seek bar just doesn't show). Control (play/pause/skip) clicks Spotify's own player buttons by
     * their data-testid, which is how their web player has identified those buttons for years, but it's
     * still their DOM, not a contract — if Spotify renames them this stops working until updated.
     */
    static string browserApp = ""; // which browser owns the matched tab, for BrowserDo; "" = none/native-app
    static readonly (string App, bool Chrome)[] Browsers = { ("Safari", false), ("Google Chrome", true), ("Microsoft Edge", true), ("Brave Browser", true) };

    static HashSet<string>? browserOpen;
    static Now? BrowserGet() {
        const string readJs = "(function(){var m=navigator.mediaSession;if(!m||!m.metadata)return \"\";var md=m.metadata;" +
            "var art=(md.artwork&&md.artwork.length)?md.artwork[md.artwork.length-1].src:\"\";" +
            "return JSON.stringify({t:md.title||\"\",a:md.artist||\"\",art:art,st:m.playbackState||\"none\"});})()";
        foreach (var (app, chrome) in Browsers) {
            if (browserOpen != null && !browserOpen.Contains(app)) continue;
            var o = RunInSpotifyTab(app, chrome, readJs);
            if (o is null or "" or "missing value") continue;
            try {
                var j = System.Text.Json.JsonDocument.Parse(o).RootElement;
                var st = j.GetProperty("st").GetString() ?? "none";
                var title = j.GetProperty("t").GetString() ?? "";
                if (st == "none" || title == "") continue;
                browserApp = app;
                var artUrl = j.GetProperty("art").GetString() ?? "";
                return new Now($"Spotify ({app.Replace("Google ", "").Replace(" Browser", "")})", title, j.GetProperty("a").GetString() ?? "", st == "playing", -1, artUrl, null);
            } catch { continue; }
        }
        return null;
    }
    static void BrowserDo(string what) {
        if (browserApp == "" || what is not ("toggle" or "next" or "prev")) return;
        var chrome = Browsers.FirstOrDefault(b => b.App == browserApp).Chrome;
        var sel = what switch { "toggle" => "control-button-playpause", "next" => "control-button-skip-forward", _ => "control-button-skip-back" };
        RunInSpotifyTab(browserApp, chrome, $"(function(){{var b=document.querySelector('[data-testid=\"{sel}\"]');if(b)b.click();}})()");
    }
    // finds the first tab across all windows of `app` whose URL is on open.spotify.com and runs `js` in it,
    // returning whatever it evaluates to (Safari: "do JavaScript ... in t"; Chrome family: "execute t javascript ...")
    static string? RunInSpotifyTab(string app, bool chrome, string js) {
        var escaped = js.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var runCmd = chrome ? $"execute t javascript \"{escaped}\"" : $"do JavaScript \"{escaped}\" in t";
        var script =
            $"if application \"{app}\" is running then\n" +
            $"tell application \"{app}\"\n" +
            "repeat with w in windows\n" +
            "repeat with t in tabs of w\n" +
            "try\n" +
            "if (URL of t) contains \"open.spotify.com\" then\n" +
            $"return {runCmd}\n" +
            "end if\n" +
            "end try\n" +
            "end repeat\n" +
            "end repeat\n" +
            "end tell\n" +
            "end if\n" +
            "return \"\"";
        var (code, o) = Run("osascript", "-e", script);
        return code == 0 ? o : null;
    }

    /* ---------- Linux: MPRIS (playerctl) ---------- */
    static Now? LinuxGet() {
        // {{position}} and mpris:length are both microseconds
        var (code, o) = Run("playerctl", "metadata", "--format", "{{status}}\n{{title}}\n{{artist}}\n{{volume}}\n{{mpris:artUrl}}\n{{playerName}}\n{{position}}\n{{mpris:length}}\n{{mpris:trackid}}");
        if (code != 0) return null;
        var (sc, so) = Run("playerctl", "shuffle"); var (lc, lo) = Run("playerctl", "loop");
        var l = o.Split('\n'); if (l.Length < 6 || l[0] is "Stopped" or "") return null;
        var name = l[5].Length > 0 ? char.ToUpperInvariant(l[5][0]) + l[5][1..] : "Music";
        double.TryParse(l.Length > 6 ? l[6] : "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pos);
        double.TryParse(l.Length > 7 ? l[7] : "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dur);
        return new Now(name, l[1], l[2], l[0] == "Playing", double.TryParse(l[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1, l[4], ArtFromUrl(l[4]),
            l.Length > 6 ? pos / 1_000_000 : -1, l.Length > 7 && dur > 0 ? dur / 1_000_000 : -1,
            sc == 0 ? (so.Trim() == "On" ? 1 : 0) : -1, lc == 0 ? lo.Trim() switch { "Track" => 1, "Playlist" => 2, _ => 0 } : -1,
            l.Length > 8 && (l[8].Contains("/ad/") || l[8].Contains(":ad:")));
    }
    static void LinuxDo(string what, double value) {
        switch (what) {
            case "toggle": Run("playerctl", "play-pause"); break;
            case "next": Run("playerctl", "next"); break;
            case "prev": Run("playerctl", "previous"); break;
            case "volume": Run("playerctl", "volume", value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); break;
            case "seek": Run("playerctl", "position", value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); break;
            case "play": Run("playerctl", "play"); break;
            case "shuffle": Run("playerctl", "shuffle", value != 0 ? "On" : "Off"); break;
            case "repeat": Run("playerctl", "loop", value == 1 ? "Track" : value == 2 ? "Playlist" : "None"); break;
        }
    }
    public static bool LinuxReady => !OperatingSystem.IsLinux() || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => File.Exists(Path.Combine(d, "playerctl")));

    /* ---------- Windows: the system media controls (WinRT, called directly) ---------- */
    static class Win {
        [DllImport("combase")] static extern int RoInitialize(int type);
        [DllImport("combase")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
        [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out uint len);
        [DllImport("shcore")] static extern int CreateStreamOverRandomAccessStream(IntPtr ras, ref Guid iid, out IntPtr stream);
        static unsafe IntPtr Fn(IntPtr o, int i) => (*(IntPtr**)o)[i];
        static unsafe void Release(IntPtr o) { if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Fn(o, 2))(o); }
        static unsafe IntPtr QI(IntPtr o, Guid iid) { IntPtr r; return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Fn(o, 0))(o, &iid, &r) == 0 ? r : IntPtr.Zero; }
        static unsafe IntPtr Get(IntPtr o, int slot) { IntPtr r = IntPtr.Zero; return o != IntPtr.Zero && ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(o, slot))(o, &r) == 0 ? r : IntPtr.Zero; }
        /// a TimeSpan/DateTime property getter: both are just one Int64 (100ns ticks) under the hood
        static unsafe long Ticks(IntPtr o, int slot) { long r = 0; if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Fn(o, slot))(o, &r); return r; }
        /// a method that takes one Int64 and returns an object (here: TryChangePlaybackPositionAsync's IAsyncOperation)
        static unsafe int RefInt(IntPtr r) { if (r == IntPtr.Zero) return -1; try { int v = 0; return ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(r, 6))(r, &v) == 0 ? v : -1; } finally { Release(r); } }
        static unsafe int RefBool(IntPtr r) { if (r == IntPtr.Zero) return -1; try { byte v = 0; return ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Fn(r, 6))(r, &v) == 0 ? (v != 0 ? 1 : 0) : -1; } finally { Release(r); } }
        static unsafe IntPtr CallInt(IntPtr o, int slot, int arg) { IntPtr r = IntPtr.Zero; if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Fn(o, slot))(o, arg, &r); return r; }
        static unsafe IntPtr CallByte(IntPtr o, int slot, byte arg) { IntPtr r = IntPtr.Zero; if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, byte, IntPtr*, int>)Fn(o, slot))(o, arg, &r); return r; }
        static unsafe IntPtr CallLong(IntPtr o, int slot, long arg) { IntPtr r = IntPtr.Zero; if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, long, IntPtr*, int>)Fn(o, slot))(o, arg, &r); return r; }
        static string Str(IntPtr o, int slot) {
            var h = Get(o, slot); if (h == IntPtr.Zero) return "";
            try { var p = WindowsGetStringRawBuffer(h, out var n); return Marshal.PtrToStringUni(p, (int)n); } finally { WindowsDeleteString(h); }
        }
        static readonly Guid IAsyncInfo = new("00000036-0000-0000-C000-000000000046");
        /// waits for a WinRT async call and gives its result (slot 8 of IAsyncOperation<T>: GetResults)
        static unsafe IntPtr Await(IntPtr op, bool result = true) {
            if (op == IntPtr.Zero) return IntPtr.Zero;
            var info = QI(op, IAsyncInfo);
            try {
                int status = 0;
                for (int i = 0; i < 300 && info != IntPtr.Zero; i++) {
                    ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(info, 7))(info, &status);
                    if (status != 0) break;
                    Thread.Sleep(10);
                }
                if (status != 1 || !result) return IntPtr.Zero;
                return Get(op, 8);
            } finally { Release(info); Release(op); }
        }
        static IntPtr manager; static bool inited;
        static IntPtr Manager() {
            if (manager != IntPtr.Zero) return manager;
            if (!inited) { RoInitialize(1); inited = true; }
            const string cls = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
            WindowsCreateString(cls, cls.Length, out var h);
            try {
                var iid = new Guid("2050C4EE-11A0-57DE-AED7-C97C70338245");
                if (RoGetActivationFactory(h, ref iid, out var statics) != 0) return IntPtr.Zero;
                try { manager = Await(Get(statics, 6)); } finally { Release(statics); }
            } finally { WindowsDeleteString(h); }
            return manager;
        }
        static IntPtr Session() => Get(Manager(), 6); // GetCurrentSession (null when nothing plays)
        /// the app the player is showing: its buttons go to that one, not whatever Windows calls "current" now (a paused
        /// Spotify stops being current as soon as a browser tab or Discord makes a sound, and play went there instead)
        static string shownAumid = "";
        static unsafe IntPtr Shown() {
            if (shownAumid != "") {
                var v = Get(Manager(), 7); // GetSessions: IVectorView (GetAt 6, Size 7)
                if (v != IntPtr.Zero) try {
                    uint n = 0; ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Fn(v, 7))(v, &n);
                    for (uint i = 0; i < n && i < 32; i++) {
                        IntPtr x = IntPtr.Zero;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Fn(v, 6))(v, i, &x) != 0 || x == IntPtr.Zero) continue;
                        if (Str(x, 6) == shownAumid) return x;
                        Release(x);
                    }
                } finally { Release(v); }
            }
            return Session();
        }
        static unsafe bool IsPlaying(IntPtr s) {
            var pb = Get(s, 9); if (pb == IntPtr.Zero) return false;
            try { int st = 0; ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(pb, 7))(pb, &st); return st == 4; } finally { Release(pb); }
        }
        [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
        /// Spotify's own window takes the media "play" command even when it ignores the system controls (it does
        /// that now and then after being idle, or right after starting)
        static void SpotifyPlay() {
            try {
                foreach (var p in Process.GetProcessesByName("Spotify")) using (p) {
                    var h = p.MainWindowHandle; if (h == IntPtr.Zero) continue;
                    PostMessageW(h, 0x0319 /* WM_APPCOMMAND */, h, (IntPtr)(46 << 16) /* APPCOMMAND_MEDIA_PLAY */);
                    return;
                }
            } catch { }
        }
        /// Spotify's window is titled "Artist - Song" while music plays, and "Spotify" / "Advertisement" during an ad
        /// (it has to say so for two looks in a row, a few seconds apart: between songs it can be "Spotify" for a moment)
        static DateTime adSince;
        static bool SpotifyWindowSaysAd() {
            bool now = false;
            try {
                foreach (var p in Process.GetProcessesByName("Spotify")) {
                    using (p) { var t = p.MainWindowTitle; if (t != "") { now = !t.Contains(" - "); break; } }
                }
            } catch { }
            if (!now) { adSince = default; return false; }
            if (adSince == default) adSince = DateTime.UtcNow;
            return (DateTime.UtcNow - adSince).TotalSeconds >= 2.5;
        }

        public static Now? Get() {
            RoInitialize(1);
            var s = Session(); if (s == IntPtr.Zero) return null;
            try {
                var aumid = Str(s, 6);
                var props = Await(Get(s, 7));
                string title = "", artist = "", album = ""; IntPtr thumb = IntPtr.Zero;
                if (props != IntPtr.Zero) { title = Str(props, 6); artist = Str(props, 9); album = Str(props, 10); thumb = Get(props, 15); Release(props); }
                bool playing = false; int shuf = -1, rep = -1;
                var pb = Get(s, 9);
                if (pb != IntPtr.Zero) {
                    unsafe { int st = 0; ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(pb, 7))(pb, &st); playing = st == 4; }
                    // AutoRepeatMode (slot 9) and IsShuffleActive (slot 11): IReference<T>, null when the app doesn't say
                    rep = RefInt(Get(pb, 9)); shuf = RefBool(Get(pb, 11));
                    Release(pb);
                }
                // the cover: only read again when the song changes
                var key = aumid + "|" + title + "|" + artist;
                byte[]? cover = key == artKey ? art : null;
                if (key != artKey && thumb != IntPtr.Zero) { cover = ReadStream(Await(Get(thumb, 6))); artKey = key; art = cover; }
                Release(thumb);
                if (title == "" && artist == "") return null;
                // a video or a recording open in Windows' own players (Media Player, Photos, Films & TV, Clipchamp), or any
                // file name with no artist: not music, so not shown in the player
                bool winPlayer = aumid.Contains("Zune", StringComparison.OrdinalIgnoreCase) || aumid.Contains("Photos", StringComparison.OrdinalIgnoreCase)
                    || aumid.Contains("Clipchamp", StringComparison.OrdinalIgnoreCase) || aumid.StartsWith("Microsoft.Media", StringComparison.OrdinalIgnoreCase);
                bool fileName = System.Text.RegularExpressions.Regex.IsMatch(title, @"\.(mp4|mkv|mov|avi|webm|wmv|m4v|gif)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                    || title.Contains("RhyoliteLoader", StringComparison.OrdinalIgnoreCase);
                if (artist == "" && (winPlayer || fileName)) return null;
                // GetTimelineProperties (slot 8): StartTime/EndTime/Position on it are slots 6/7/10, each 100ns ticks
                double pos = -1, dur = -1;
                var tl = Get(s, 8);
                if (tl != IntPtr.Zero) {
                    long start = Ticks(tl, 6), end = Ticks(tl, 7), at = Ticks(tl, 10), updated = Ticks(tl, 11);
                    if (end > start) {
                        dur = (end - start) / 1e7; pos = (at - start) / 1e7;
                        // the position is as of LastUpdatedTime (Spotify only says now and then): plus the time since
                        if (playing && updated > 0) { double since = (DateTime.UtcNow.ToFileTimeUtc() - updated) / 1e7; if (since > 0 && since < 3600) pos += since; }
                        pos = Math.Clamp(pos, 0, dur);
                    }
                    Release(tl);
                }
                var appName = AppName(aumid);
                shownAumid = aumid;
                // Spotify ads: "Advertisement", no artist, no album on a short track (sponsored ones have an advertiser
                // as the artist but no album), or Spotify's window not showing "Artist - Song" while it plays
                bool ad = appName == "Spotify" && (title == "Advertisement" || title.StartsWith("Spotify") && artist == "" || artist == "" && dur > 0 && dur <= 35 && title != ""
                    || album == "" && dur > 0 && dur <= 65 || playing && SpotifyWindowSaysAd());
                return new Now(appName, title, artist, playing, Mute.AppVolume(aumid), key, cover, pos, dur, shuf, rep, ad);
            } finally { Release(s); }
        }
        /// absolute tick the session's timeline starts counting from, so a seek target lands in its coordinate space
        static long TimelineStart(IntPtr s) { var tl = Get(s, 8); if (tl == IntPtr.Zero) return 0; try { return Ticks(tl, 6); } finally { Release(tl); } }
        static unsafe byte[]? ReadStream(IntPtr ras) {
            if (ras == IntPtr.Zero) return null;
            try {
                var iid = new Guid("0000000C-0000-0000-C000-000000000046");
                if (CreateStreamOverRandomAccessStream(ras, ref iid, out var st) != 0) return null;
                try {
                    using var ms = new MemoryStream(); var buf = new byte[65536];
                    while (ms.Length < 8 << 20) {
                        uint got = 0;
                        fixed (byte* p = buf) ((delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)Fn(st, 3))(st, p, (uint)buf.Length, &got);
                        if (got == 0) break;
                        ms.Write(buf, 0, (int)got);
                    }
                    return ms.Length > 0 ? ms.ToArray() : null;
                } finally { Release(st); }
            } finally { Release(ras); }
        }
        static string AppName(string aumid) {
            var a = aumid.ToLowerInvariant();
            return a.Contains("spotify") ? "Spotify" : a.Contains("applemusic") || a.Contains("itunes") ? "Apple Music" : a.Contains("deezer") ? "Deezer" : a.Contains("chrome") ? "Chrome"
                : a.Contains("msedge") ? "Edge" : a.Contains("firefox") ? "Firefox" : a.Contains("zunemusic") || a.Contains("media") ? "Media Player" : aumid.Split('!')[0].Split('.')[0].Replace(".exe", "");
        }
        public static void Do(string what, double value) {
            RoInitialize(1);
            if (what == "volume") { var s0 = Shown(); if (s0 != IntPtr.Zero) { var id = Str(s0, 6); Release(s0); Mute.SetAppVolume(id, value); } return; }
            if (what == "seek") {
                var s1 = Shown(); if (s1 == IntPtr.Zero) return;
                try { long target = TimelineStart(s1) + (long)(value * 1e7); Await(CallLong(s1, 24, target), result: false); } finally { Release(s1); }
                return;
            }
            if (what is "shuffle" or "repeat") {
                var s2 = Shown(); if (s2 == IntPtr.Zero) return;
                // TryChangeShuffleActiveAsync (23, a bool) / TryChangeAutoRepeatModeAsync (21: 0 none, 1 track, 2 list)
                try { Await(what == "shuffle" ? CallByte(s2, 23, (byte)(value != 0 ? 1 : 0)) : CallInt(s2, 21, (int)value), result: false); } finally { Release(s2); }
                return;
            }
            int slot = what switch { "toggle" => 20, "play" => 10, "next" => 16, "prev" => 17, _ => 0 };
            var s = Shown();
            if (s == IntPtr.Zero) { if (what is "play" or "toggle" && Process.GetProcessesByName("Spotify").Length > 0) SpotifyPlay(); return; }
            if (slot == 0) { Release(s); return; }
            try {
                // resuming: a plain "play" (not toggle, which a late-reporting app could turn straight back into pause)
                bool resume = what == "play" || (what == "toggle" && !IsPlaying(s));
                Await(Get(s, resume ? 10 : slot), result: false);
                if (!resume || AppName(Str(s, 6)) != "Spotify") return;
                for (int i = 0; i < 8; i++) { Thread.Sleep(200); if (IsPlaying(s)) return; }
                SpotifyPlay(); // it didn't start: ask its window directly
            } finally { Release(s); }
        }
    }
}
