using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// macOS: running processes read straight from the system (libproc) instead of starting `ps` again and again,
/// which kept a Mac busy (and warm) every second
public static class MacProc {
    const string Lib = "/usr/lib/libSystem.B.dylib";
    [DllImport(Lib)] static extern int proc_listallpids(int[] buf, int bytes);
    [DllImport(Lib)] static extern int proc_pidpath(int pid, byte[] buf, uint size);
    [DllImport(Lib)] static extern int proc_pidinfo(int pid, int flavor, ulong arg, byte[] buf, int size);
    [DllImport(Lib)] static extern int mach_timebase_info(ref Timebase t);
    [StructLayout(LayoutKind.Sequential)] struct Timebase { public uint Numer, Denom; }

    static bool? works;
    static double tickNs = 1;
    static readonly Dictionary<int, string> paths = new(); // pid -> executable (a pid's path doesn't change)

    public static bool Works {
        get {
            if (works != null) return works.Value;
            try { var t = new Timebase(); mach_timebase_info(ref t); tickNs = t.Denom == 0 ? 1 : (double)t.Numer / t.Denom; Pids(); works = true; }
            catch { works = false; }
            return works.Value;
        }
    }

    public static int[] Pids() {
        var buf = new int[8192];
        int n = proc_listallpids(buf, buf.Length * 4);
        return n <= 0 ? Array.Empty<int>() : buf.Take(Math.Min(n, buf.Length)).Where(p => p > 0).ToArray();
    }
    public static string Path(int pid) {
        lock (paths) if (paths.TryGetValue(pid, out var known)) return known;
        var b = new byte[4096];
        int n = proc_pidpath(pid, b, (uint)b.Length);
        var p = n > 0 ? Encoding.UTF8.GetString(b, 0, n) : "";
        if (p != "") lock (paths) { if (paths.Count > 4000) paths.Clear(); paths[pid] = p; }
        return p;
    }
    /// resident memory (bytes), CPU time (100 ns units) and start time (unix ms); null if it's gone or not ours to read
    public static (ulong rss, ulong cpu, long started)? Info(int pid) {
        var t = new byte[96];
        if (proc_pidinfo(pid, 4 /* PROC_PIDTASKINFO */, 0, t, t.Length) < t.Length) return null;
        ulong rss = BitConverter.ToUInt64(t, 8), user = BitConverter.ToUInt64(t, 16), sys = BitConverter.ToUInt64(t, 24);
        var bsd = new byte[136];
        long started = 0;
        if (proc_pidinfo(pid, 3 /* PROC_PIDTBSDINFO */, 0, bsd, bsd.Length) >= bsd.Length)
            started = (long)BitConverter.ToUInt64(bsd, 120) * 1000 + (long)BitConverter.ToUInt64(bsd, 128) / 1000;
        return (rss, (ulong)((user + sys) * tickNs / 100), started);
    }
    /// is an app with this name running (e.g. "Spotify" matches .../Spotify.app/...)
    public static HashSet<string> RunningApps(IEnumerable<string> names) {
        var want = names.ToList(); var found = new HashSet<string>();
        foreach (var pid in Pids()) {
            var p = Path(pid);
            foreach (var n in want) if (p.Contains("/" + n + ".app/")) found.Add(n);
            if (found.Count == want.Count) break;
        }
        return found;
    }
}
