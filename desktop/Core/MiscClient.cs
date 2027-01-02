using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// MiscClient: the custom rove fork (PollutedHub/customroveforrhyolite). Semi-headless Roblox client
/// that Rhyolite drives like any other add-on. The Misc tab is its window.
///
/// Folder (&lt;addons&gt;/misc):
///   app/              the unpacked rove build (rove, rove.exe, or the .app bundle)
///   build-id.txt      the installed build
///   data/             rove's own app data (accounts, saved state, cache)
public static class MiscClient {
    const string Repo = "PollutedHub/customroveforrhyolite";
    public static string Dir => Path.Combine(Addons.Root, "misc");
    public static string AppDir => Path.Combine(Dir, "app");
    public static string DataDir { get { var d = Path.Combine(Dir, "data"); Directory.CreateDirectory(d); return d; } }

    /// user override for the rove binary: Prefs "miscClientPath". Empty → installed app under AppDir.
    public static string BinaryOverride {
        get => Rhyolite.UI.Prefs.Get("miscClientPath");
        set { Rhyolite.UI.Prefs.Set("miscClientPath", value); }
    }

    public static string? ResolveBinary() {
        var ov = BinaryOverride;
        if (!string.IsNullOrWhiteSpace(ov) && File.Exists(ov)) return ov;
        if (!Directory.Exists(AppDir)) return null;
        string[] names = OperatingSystem.IsWindows()
            ? ["rove.exe", "Rove.exe", "rove-desktop.exe"]
            : OperatingSystem.IsMacOS()
                ? ["Rove.app/Contents/MacOS/Rove", "rove"]
                : ["rove", "rove-desktop"];
        foreach (var n in names) {
            var p = Path.Combine(AppDir, n);
            if (File.Exists(p)) return p;
        }
        return Directory.EnumerateFiles(AppDir, "rove*", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
    }

    public static bool Installed => ResolveBinary() != null;
    public static string? InstalledBuild() {
        var f = Path.Combine(Dir, "build-id.txt");
        return File.Exists(f) ? File.ReadAllText(f).Trim() : null;
    }

    public class Session {
        public int Id;
        public string Title = "";
        public string Account = "";
        public Process? Proc;
        public DateTime Started;
        public string State = "starting"; // starting | running | ended
        public string EndReason = "";
        public readonly List<string> Log = new();
        public bool Running => State == "running" || State == "starting";
    }

    static int nextId = 1;
    static readonly List<Session> sessions = new();
    static readonly object gate = new();

    public static event Action<Session>? SessionChanged;
    public static event Action<Session, string>? LineAdded;
    public static event Action? Changed;

    public static List<Session> All() { lock (gate) return sessions.ToList(); }
    public static List<Session> Running() { lock (gate) return sessions.Where(s => s.Running).ToList(); }
    public static Session? Get(int id) { lock (gate) return sessions.FirstOrDefault(s => s.Id == id); }

    public static Session Start(string account, bool withEditor, bool withSpy, string placeId = "", string jobId = "", string? extraArgs = null) {
        var bin = ResolveBinary() ?? throw new InvalidOperationException("MiscClient isn't installed. Set the binary path in the Misc tab or install it.");
        var title = string.IsNullOrWhiteSpace(account) ? "MiscClient" : account;
        if (!string.IsNullOrWhiteSpace(placeId)) title += " · " + placeId;
        var s = new Session {
            Id = Interlocked.Increment(ref nextId),
            Title = title,
            Account = account,
            Started = DateTime.UtcNow,
        };
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(account)) { args.Add("--account"); args.Add(account); }
        if (!string.IsNullOrWhiteSpace(placeId)) { args.Add("--place"); args.Add(placeId); }
        if (!string.IsNullOrWhiteSpace(jobId)) { args.Add("--job"); args.Add(jobId); }
        if (withEditor) args.Add("--editor");
        if (withSpy) args.Add("--remote-spy");
        if (!string.IsNullOrWhiteSpace(extraArgs)) args.Add(extraArgs);
        var psi = new ProcessStartInfo {
            FileName = bin,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.EnvironmentVariables["ROVE_DATA_DIR"] = DataDir;
        psi.EnvironmentVariables["RHYOLITE_EMBED"] = "1";
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) AddLine(s, e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) AddLine(s, "! " + e.Data); };
        p.Exited += (_, _) => {
            s.State = "ended";
            s.EndReason = p.ExitCode == 0 ? "Exited cleanly" : $"Exited ({p.ExitCode})";
            SessionChanged?.Invoke(s); Changed?.Invoke();
        };
        try {
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            s.Proc = p;
            s.State = "running";
        } catch (Exception e) {
            s.State = "ended";
            s.EndReason = e.Message;
        }
        lock (gate) sessions.Add(s);
        SessionChanged?.Invoke(s);
        Changed?.Invoke();
        return s;
    }

    public static bool Stop(Session s) {
        try {
            if (s.Proc != null && !s.Proc.HasExited) {
                s.Proc.Kill(entireProcessTree: true);
                return true;
            }
        } catch { }
        return false;
    }

    public static void Remove(int id) {
        lock (gate) {
            var s = sessions.FirstOrDefault(x => x.Id == id);
            if (s == null) return;
            if (s.Running) Stop(s);
            sessions.Remove(s);
        }
        Changed?.Invoke();
    }

    public static (List<string> lines, long newSeen) LinesSince(Session s, long seen, int cap) {
        List<string> snap;
        lock (gate) snap = s.Log.ToList();
        var from = (int)Math.Max(0, seen);
        var to = snap.Count;
        if (to - from > cap) from = to - cap;
        var result = new List<string>(to - from);
        for (int i = from; i < to; i++) result.Add(snap[i]);
        return (result, to);
    }

    static void AddLine(Session s, string line) {
        lock (gate) {
            s.Log.Add(line);
            if (s.Log.Count > 4000) s.Log.RemoveRange(0, s.Log.Count - 4000);
        }
        LineAdded?.Invoke(s, line);
    }
}
