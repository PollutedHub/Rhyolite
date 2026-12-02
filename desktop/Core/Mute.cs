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
        // the bridge too (turns that game's own volume down), so it goes quiet even if Windows' mixer didn't take
        if (userId != 0) Hub.Instance.SendToUser(userId, JsonSerializer.Serialize(new { type = "mute", on }));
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
    static unsafe IntPtr QI(IntPtr o, Guid iid) { IntPtr r; return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Fn(o, 0))(o, &iid, &r) == 0 ? r : IntPtr.Zero; }

    static unsafe bool Windows(uint pid, bool on) {
        var seen = new List<uint>();
        bool ok = Sessions((spid, ctl) => {
            seen.Add(spid);
            if (spid != pid && !ChildOf(spid, pid)) return false;
            var vol = QI(ctl, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5")); if (vol == IntPtr.Zero) return false;
            int hr;
            try { hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int>)Fn(vol, 5))(vol, on ? 1 : 0, IntPtr.Zero); } finally { Release(vol); } // SetMute
            return hr >= 0;
        });
        string Name(uint id) { try { return id == 0 ? "system" : Process.GetProcessById((int)id).ProcessName + " " + id; } catch { return id.ToString(); } }
        var list = string.Join(", ", seen.Distinct().Select(Name));
        LastWindows = ok ? "" : $"Windows has no sound from this Roblox ({pid}). Sound now: {(list == "" ? "nothing" : list)}";
        try { File.AppendAllText(Paths.File("mute.log"), $"{DateTime.Now:HH:mm:ss} pid {pid} {(on ? "mute" : "unmute")}: {(ok ? "done" : "no session")} (sessions: {list})\n"); } catch { }
        return ok;
    }
    /// Roblox may play its sound from a helper process it started
    static bool ChildOf(uint child, uint parent) {
        if (child == 0) return false;
        try { return WinProcs.ParentPid(child) == parent; } catch { return false; }
    }

    /// a music app's own volume (0-1; -1 when it has no audio session), matched by its app id
    static bool Matches(uint pid, string appId) {
        try { var n = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); var a = appId.ToLowerInvariant(); return n.Length >= 3 && (a.Contains(n) || a.Replace(".exe", "") == n); } catch { return false; }
    }
    public static unsafe double AppVolume(string appId) {
        if (!OperatingSystem.IsWindows() || appId == "") return -1;
        double v = -1;
        try {
            Sessions((pid, ctl) => {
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
            Sessions((pid, ctl) => {
                if (!Matches(pid, appId)) return false;
                var vol = QI(ctl, new Guid("87CE5498-68D6-44E5-9215-6F9EA7B5F2C5")); if (vol == IntPtr.Zero) return false;
                try { ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr, int>)Fn(vol, 3))(vol, (float)Math.Clamp(level, 0, 1), IntPtr.Zero); } finally { Release(vol); }
                return true;
            });
        } catch { }
    }

    /// every app's audio session on every output; each: (its process, the session) -> whether it was used
    static unsafe bool Sessions(Func<uint, IntPtr, bool> each) {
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
                            if (each(spid, ctl)) found = true;
                        } finally { Release(ctl2); Release(ctl); }
                    }
                } finally { Release(sessions); Release(mgr); Release(dev); }
            }
        } finally { Release(devices); Release(en); }
        return found;
    }
}
