using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace Rhyolite.Core;

/// Muting one Roblox: Windows mutes that program's own audio session (like the volume mixer does);
/// Linux mutes its PulseAudio / PipeWire stream; on a Mac (no per-app mute there) the bridge turns the
/// game's volume down instead. Kept on while it's open (Roblox can start new sounds streams later).
public static class Mute {
    static readonly HashSet<uint> muted = new();
    /// what went wrong the last time Windows couldn't mute (shown to the user)
    public static string LastWindows = "";
    public static event Action<string>? Problem;
    static Timer? keep;
    public static bool IsMuted(uint pid) { lock (muted) return muted.Contains(pid); }

    /// returns the new state straight away; the muting itself happens in the background
    public static bool Toggle(uint pid, long userId) {
        bool on; lock (muted) { on = !muted.Contains(pid); if (on) muted.Add(pid); else muted.Remove(pid); }
        Task.Run(() => Apply(pid, userId, on));
        return on;
    }
    static void Apply(uint pid, long userId, bool on) {
        bool done = false;
        try { done = OperatingSystem.IsWindows() ? Windows(pid, on) : OperatingSystem.IsLinux() && Pulse(pid, on); } catch (Exception e) { LastWindows = "Mute failed: " + e.Message; }
        if (OperatingSystem.IsWindows() && !done && LastWindows != "") Problem?.Invoke(LastWindows);
        // the bridge only where the system couldn't (it turns the game's own volume setting down)
        // unmute always goes to the bridge too, in case it muted the game before
        if ((!done || !on || !OperatingSystem.IsWindows()) && userId != 0) Hub.Instance.SendToUser(userId, JsonSerializer.Serialize(new { type = "mute", on }));
        keep ??= new Timer(_ => Reapply(), null, 5000, 5000);
    }
    static void Reapply() {
        uint[] list; lock (muted) list = muted.ToArray();
        var alive = Procs.Os.List().Select(p => p.Pid).ToHashSet();
        foreach (var pid in list) {
            if (!alive.Contains(pid)) { lock (muted) muted.Remove(pid); continue; }
            try { if (OperatingSystem.IsWindows()) Windows(pid, true); else if (OperatingSystem.IsLinux()) Pulse(pid, true); } catch { }
        }
    }

    /* ---------- Linux ---------- */
    static bool Pulse(uint pid, bool on) {
        var psi = new ProcessStartInfo("pactl", "list sink-inputs") { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = Process.Start(psi); if (p == null) return false;
        var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000);
        bool any = false; string? id = null;
        foreach (var raw in text.Split('\n')) {
            var line = raw.Trim();
            if (line.StartsWith("Sink Input #")) id = line[12..];
            else if (id != null && line.StartsWith("application.process.id") && line.Contains($"\"{pid}\"")) {
                Process.Start(new ProcessStartInfo("pactl", $"set-sink-input-mute {id} {(on ? 1 : 0)}") { UseShellExecute = false })?.WaitForExit(3000); any = true;
            }
        }
        return any;
    }

    /* ---------- Windows: Core Audio sessions on every speaker / headphones ---------- */
    [DllImport("ole32")] static extern int CoInitializeEx(IntPtr r, uint mode);
    [DllImport("ole32")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint ctx, ref Guid iid, out IntPtr ppv);
    static unsafe IntPtr Fn(IntPtr o, int i) => (*(IntPtr**)o)[i];
    static unsafe void Release(IntPtr o) { if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Fn(o, 2))(o); }
    static IntPtr QI(IntPtr o, Guid iid) => QI(o, iid, out _);
    static unsafe IntPtr QI(IntPtr o, Guid iid, out int hr) { IntPtr r = IntPtr.Zero; if (o == IntPtr.Zero) { hr = -1; return r; } hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Fn(o, 0))(o, &iid, &r); return hr == 0 ? r : IntPtr.Zero; }

    static readonly Dictionary<uint, float> volBefore = new();
    static unsafe bool Windows(uint pid, bool on) {
        var seen = new List<uint>(); var why = new List<string>();
        bool ok = Sessions((spid, ctl, ctl2) => {
            seen.Add(spid);
            if (spid != pid && !ChildOf(spid, pid)) return false;
            // 1) mute the session (what the volume mixer's speaker does)
            foreach (var o in new[] { ctl, ctl2 }) {
                var vol = QI(o, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5"), out var qhr);
                if (vol == IntPtr.Zero) { why.Add($"no volume 0x{qhr:X8}"); continue; }
                try {
                    int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int>)Fn(vol, 5))(vol, on ? 1 : 0, IntPtr.Zero); // SetMute
                    if (hr < 0) { why.Add($"mute 0x{hr:X8}"); }
                    // 2) and its volume to 0 (put back on unmute), in case the mute flag gets ignored
                    float cur = 1; ((delegate* unmanaged[Stdcall]<IntPtr, float*, int>)Fn(vol, 4))(vol, &cur);
                    float to;
                    lock (volBefore) {
                        if (on) { if (cur > 0.001f) volBefore[pid] = cur; to = 0; }
                        else to = volBefore.Remove(pid, out var b0) ? b0 : (cur < 0.001f ? 1 : cur);
                    }
                    int hr2 = ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr, int>)Fn(vol, 3))(vol, to, IntPtr.Zero); // SetMasterVolume
                    if (hr2 < 0) why.Add($"volume 0x{hr2:X8}");
                    if (hr >= 0 || hr2 >= 0) return true;
                } finally { Release(vol); }
            }
            // 3) every channel's volume to 0
            var ch = QI(ctl, new Guid("1C158861-B533-4B30-B1CF-E853E51C59B8"), out var chr);
            if (ch == IntPtr.Zero) { why.Add($"no channels 0x{chr:X8}"); return false; }
            try {
                uint n = 0; ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Fn(ch, 3))(ch, &n);
                bool any = false;
                for (uint i = 0; i < n; i++) if (((delegate* unmanaged[Stdcall]<IntPtr, uint, float, IntPtr, int>)Fn(ch, 4))(ch, i, on ? 0f : 1f, IntPtr.Zero) >= 0) any = true;
                if (!any) why.Add("channels failed");
                return any;
            } finally { Release(ch); }
        });
        string Name(uint id) { try { return id == 0 ? "system" : Process.GetProcessById((int)id).ProcessName + " " + id; } catch { return id.ToString(); } }
        var list = string.Join(", ", seen.Distinct().Select(Name));
        LastWindows = ok ? "" : seen.Contains(pid) ? $"Windows wouldn't mute this Roblox ({pid}): {string.Join(", ", why.Distinct())}"
            : $"Windows has no sound from this Roblox ({pid}). Sound now: {(list == "" ? "nothing" : list)}";
        try { File.AppendAllText(Paths.File("mute.log"), $"{DateTime.Now:HH:mm:ss} pid {pid} {(on ? "mute" : "unmute")}: {(ok ? "done" : "failed " + string.Join(", ", why))} (sessions: {list})\n"); } catch { }
        return ok;
    }
    /// Roblox may play its sound from a helper process it started
    static bool ChildOf(uint child, uint parent) {
        if (child == 0) return false;
        try { return WinProcs.ParentPid(child) == parent; } catch { return false; }
    }

    /* ---------- one Roblox's volume (the slider under its speaker in Instances) ---------- */
    static readonly Dictionary<uint, double> volumes = new();
    /// 0-1, what it was last set to here (1 when never set)
    public static double VolumeOf(uint pid) { lock (volumes) return volumes.TryGetValue(pid, out var v) ? v : 1; }
    /// sets this Roblox's own volume: Windows its audio session (like the volume mixer), Linux its PulseAudio
    /// stream, otherwise (Mac) the game's volume through the bridge
    public static void SetVolume(uint pid, long userId, double level) {
        level = Math.Clamp(level, 0, 1);
        lock (volumes) volumes[pid] = level;
        Task.Run(() => {
            bool done = false;
            try {
                if (OperatingSystem.IsWindows()) done = WinVolume(pid, (float)level);
                else if (OperatingSystem.IsLinux()) done = PulseVolume(pid, level);
            } catch { }
            if (!done && userId != 0) Hub.Instance.SendToUser(userId, JsonSerializer.Serialize(new { type = "volume", level }));
        });
    }
    static unsafe bool WinVolume(uint pid, float level) {
        bool muted; lock (muted0) muted = IsMuted(pid);
        return Sessions((spid, ctl, ctl2) => {
            if (spid != pid && !ChildOf(spid, pid)) return false;
            var vol = QI(ctl, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5")); if (vol == IntPtr.Zero) return false;
            try {
                // muted stays at 0: the level is remembered and comes back on unmute
                if (muted) { lock (volBefore) volBefore[pid] = Math.Max(level, 0.01f); return true; }
                return ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr, int>)Fn(vol, 3))(vol, level, IntPtr.Zero) >= 0;
            } finally { Release(vol); }
        });
    }
    static readonly object muted0 = new();
    static bool PulseVolume(uint pid, double level) {
        var psi = new ProcessStartInfo("pactl", "list sink-inputs") { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = Process.Start(psi); if (p == null) return false;
        var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000);
        bool any = false; string? id = null;
        foreach (var raw in text.Split('\n')) {
            var line = raw.Trim();
            if (line.StartsWith("Sink Input #")) id = line[12..];
            else if (id != null && line.StartsWith("application.process.id") && line.Contains($"\"{pid}\"")) {
                Process.Start(new ProcessStartInfo("pactl", $"set-sink-input-volume {id} {(int)Math.Round(level * 100)}%") { UseShellExecute = false })?.WaitForExit(3000); any = true;
            }
        }
        return any;
    }

    /// a music app's own volume (0-1; -1 when it has no audio session), matched by its app id
    static bool Matches(uint pid, string appId) {
        try { var n = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); var a = appId.ToLowerInvariant(); return n.Length >= 3 && (a.Contains(n) || a.Replace(".exe", "") == n); } catch { return false; }
    }
    public static unsafe double AppVolume(string appId) {
        if (!OperatingSystem.IsWindows() || appId == "") return -1;
        double v = -1;
        try {
            Sessions((pid, ctl, _) => {
                if (v >= 0 || !Matches(pid, appId)) return false;
                var vol = QI(ctl, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5")); if (vol == IntPtr.Zero) return false;
                try { float f; if (((delegate* unmanaged[Stdcall]<IntPtr, float*, int>)Fn(vol, 4))(vol, &f) == 0) v = f; } finally { Release(vol); }
                return true;
            });
        } catch { }
        return v;
    }
    public static unsafe void SetAppVolume(string appId, double level) {
        if (!OperatingSystem.IsWindows() || appId == "") return;
        try {
            Sessions((pid, ctl, _) => {
                if (!Matches(pid, appId)) return false;
                var vol = QI(ctl, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5")); if (vol == IntPtr.Zero) return false;
                try { ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr, int>)Fn(vol, 3))(vol, (float)Math.Clamp(level, 0, 1), IntPtr.Zero); } finally { Release(vol); }
                return true;
            });
        } catch { }
    }

    /// every app's audio session on every output; each: (its process, the session) -> whether it was used
    static unsafe bool Sessions(Func<uint, IntPtr, IntPtr, bool> each) {
        CoInitializeEx(IntPtr.Zero, 0);
        var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); var iidEnum = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
        if (CoCreateInstance(ref clsid, IntPtr.Zero, 0x17, ref iidEnum, out var en) != 0) return false;
        bool found = false; IntPtr devices = IntPtr.Zero;
        try {
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, uint, IntPtr*, int>)Fn(en, 3))(en, 0, 1, &devices) != 0) return false; // active outputs
            uint count; ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Fn(devices, 3))(devices, &count);
            var iidMgr = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
            for (uint i = 0; i < count; i++) {
                IntPtr dev = IntPtr.Zero, mgr = IntPtr.Zero, sessions = IntPtr.Zero;
                try {
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Fn(devices, 4))(devices, i, &dev) != 0) continue;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)Fn(dev, 3))(dev, &iidMgr, 0x17, IntPtr.Zero, &mgr) != 0) continue;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(mgr, 5))(mgr, &sessions) != 0) continue; // GetSessionEnumerator
                    int n; ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(sessions, 3))(sessions, &n);
                    for (int k = 0; k < n; k++) {
                        IntPtr ctl = IntPtr.Zero, ctl2 = IntPtr.Zero;
                        try {
                            if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Fn(sessions, 4))(sessions, k, &ctl) != 0) continue;
                            ctl2 = QI(ctl, new Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")); if (ctl2 == IntPtr.Zero) continue;
                            uint spid; ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Fn(ctl2, 14))(ctl2, &spid); // GetProcessId
                            if (each(spid, ctl, ctl2)) found = true;
                        } finally { Release(ctl2); Release(ctl); }
                    }
                } finally { Release(sessions); Release(mgr); Release(dev); }
            }
        } finally { Release(devices); Release(en); }
        return found;
    }
}
