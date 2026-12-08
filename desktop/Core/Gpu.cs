using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Per-process GPU usage, read the same way Task Manager reads it: Windows' own "GPU Engine" performance
/// counters (PDH), summed per process across its render/copy/decode engines. Windows only; elsewhere this
/// always reports 0.
public static class Gpu {
    const int PDH_FMT_DOUBLE = 0x00000200, PDH_MORE_DATA = unchecked((int)0x800007D2);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string? src, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterArray(IntPtr counter, int format, ref int size, ref int count, [Out] byte[] buf);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetRawCounterArrayW(IntPtr counter, ref int size, ref int count, [Out] byte[] buf);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ItemDouble { public IntPtr Name; public int Status; public double V; }

    static IntPtr query = IntPtr.Zero, counter = IntPtr.Zero;
    static readonly object mu = new();
    static Dictionary<uint, double> last = new();
    static DateTime sampledAt, retryAt, builtAt;
    static bool raw;
    static readonly Dictionary<string, (long busy, long at)> prev = new();
    public static int LastError { get; private set; } // for diagnosing a stuck-at-0% report

    /// On any failure this must leave `query` back at Zero, or Sample() would see "already set up"
    /// forever and never retry - which is exactly how this was stuck reporting 0% before this fix.
    static bool Init() {
        if (query != IntPtr.Zero) return true;
        if (!OperatingSystem.IsWindows()) return false;
        if (DateTime.UtcNow < retryAt) return false; // don't hammer PDH if it's genuinely unavailable
        var q = IntPtr.Zero;
        try {
            int r = PdhOpenQuery(null, IntPtr.Zero, out q);
            if (r != 0) { LastError = r; retryAt = DateTime.UtcNow.AddSeconds(10); return false; }
            // "Running Time": how long each engine has been busy, 100 ns units. Worked out here between two
            // readings (Windows' own % gave nothing whenever the list of engines changed between readings)
            raw = PdhAddEnglishCounter(q, @"\GPU Engine(*)\Running Time", IntPtr.Zero, out counter) == 0;
            r = raw ? 0 : PdhAddEnglishCounter(q, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter);
            if (r != 0) { LastError = r; PdhCloseQuery(q); retryAt = DateTime.UtcNow.AddSeconds(10); return false; }
            PdhCollectQueryData(q); // the first sample is always 0; it just primes the counter
            query = q; LastError = 0; builtAt = DateTime.UtcNow; return true;
        } catch (Exception e) { LastError = e.HResult; try { if (q != IntPtr.Zero) PdhCloseQuery(q); } catch { } retryAt = DateTime.UtcNow.AddSeconds(10); return false; }
    }

    /// pid_12345_luid... -> 12345
    static uint PidFromInstance(string name) {
        int i = name.IndexOf("pid_", StringComparison.Ordinal); if (i < 0) return 0;
        int j = i + 4, k = j; while (k < name.Length && char.IsAsciiDigit(name[k])) k++;
        return uint.TryParse(name[j..k], out var pid) ? pid : 0;
    }

    static void Sample() {
        using var _perf = Perf.Of("gpu sample");
        lock (mu) {
            // (reading every GPU engine of every program is heavy, the same thing that makes Task Manager busy: every 3 s is plenty)
            if ((DateTime.UtcNow - sampledAt).TotalMilliseconds < 3000) return;
            sampledAt = DateTime.UtcNow;
            // the list of engines is read again now and then, so a Roblox started after this began is counted too
            if (query != IntPtr.Zero && (DateTime.UtcNow - builtAt).TotalSeconds > 90) { try { PdhCloseQuery(query); } catch { } query = IntPtr.Zero; }
            bool fresh = query == IntPtr.Zero;
            if (!Init()) return;
            if (fresh) return; // (just set up: the first reading only primes it; the last numbers stay until the next)
            try {
                int cr = PdhCollectQueryData(query);
                if (cr != 0) {
                    LastError = cr;
                    // the query handle itself has gone bad (not just "no instances right now"): drop it so Init() rebuilds it
                    if (unchecked((uint)cr) is 0xC0000BB8 or 0xC0000BBB) { try { PdhCloseQuery(query); } catch { } query = IntPtr.Zero; }
                    return;
                }
                if (raw) { ReadRaw(); return; }
                int size = 0, count = 0;
                int r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, ref count, Array.Empty<byte>());
                if (r != PDH_MORE_DATA && r != 0) { LastError = r; return; }
                // pinned: Windows writes the names as addresses inside this buffer, so it must never be moved by memory clean-up
                var buf = GC.AllocateUninitializedArray<byte>(size + 4096, pinned: true); size = buf.Length;
                if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, ref count, buf) != 0) return;
                LastError = 0;
                var byPid = new Dictionary<uint, double>();
                int itemSize = Marshal.SizeOf<ItemDouble>();
                unsafe {
                    fixed (byte* p0 = buf) {
                        for (int i = 0; i < count; i++) {
                            var item = Marshal.PtrToStructure<ItemDouble>((IntPtr)(p0 + i * itemSize));
                            if ((item.Status != 0 && item.Status != 1) || item.V <= 0 || double.IsNaN(item.V)) continue; // (1: new data, also fine)
                            var name = NameAt(item.Name, p0, buf.Length); var pid = PidFromInstance(name);
                            if (pid == 0) continue;
                            byPid[pid] = byPid.GetValueOrDefault(pid) + item.V; // every engine (3D, Copy, Video...) for that process
                        }
                    }
                }
                last = byPid;
            } catch { }
        }
    }

    /// each engine's busy time against the clock since the last reading; a process shows its busiest
    /// engine (like Task Manager's GPU column)
    static void ReadRaw() {
        int size = 0, count = 0;
        int r = PdhGetRawCounterArrayW(counter, ref size, ref count, Array.Empty<byte>());
        if (r != PDH_MORE_DATA && r != 0) { LastError = r; return; }
        // pinned: Windows writes the names as addresses inside this buffer, so it must never be moved by memory clean-up
        var buf = GC.AllocateUninitializedArray<byte>(size + 4096, pinned: true);
        size = buf.Length;
        r = PdhGetRawCounterArrayW(counter, ref size, ref count, buf);
        if (r != 0) { LastError = r; return; }
        LastError = 0;
        long now = DateTime.UtcNow.Ticks; // 100 ns
        var byPid = new Dictionary<uint, double>(); var seen = new HashSet<string>();
        unsafe {
            fixed (byte* p0 = buf) {
                for (int i = 0; i < count && (i + 1) * 48 <= buf.Length; i++) {
                    byte* item = p0 + i * 48; // PDH_RAW_COUNTER_ITEM_W: name, then CStatus, TimeStamp, FirstValue (at 24)...
                    int status = *(int*)(item + 8);
                    if (status != 0 && status != 1) continue;
                    var name = NameAt(*(IntPtr*)item, p0, buf.Length);
                    if (name == "") continue;
                    long busy = *(long*)(item + 24);
                    seen.Add(name);
                    if (prev.TryGetValue(name, out var pv) && now > pv.at && busy >= pv.busy) {
                        var pid = PidFromInstance(name);
                        double pct = (busy - pv.busy) * 100.0 / (now - pv.at);
                        if (pid != 0) byPid[pid] = Math.Max(byPid.GetValueOrDefault(pid), Math.Min(100, pct));
                    }
                    prev[name] = (busy, now);
                }
            }
        }
        foreach (var k in prev.Keys.Where(k => !seen.Contains(k)).ToList()) prev.Remove(k);
        last = byPid;
    }

    /// a name Windows put in the buffer: only read when it really points inside it, and never past its end
    static unsafe string NameAt(IntPtr ptr, byte* p0, int len) {
        long off = (long)ptr - (long)p0;
        if (ptr == IntPtr.Zero || off < 0 || off >= len) return "";
        int max = (int)((len - off) / 2); char* c = (char*)ptr; int n = 0;
        while (n < max && c[n] != 0) n++;
        return n == max ? "" : new string(c, 0, n);
    }
    /// 0-100-ish (several engines can add past 100 on a busy GPU; callers clamp for display if they want)
    public static double For(uint pid) { Sample(); lock (mu) return query == IntPtr.Zero ? -1 : last.GetValueOrDefault(pid); }
    /// why there's no reading (shown when it can't be read)
    public static string Problem => LastError == 0 ? "" : $"Windows' GPU counters didn't answer (0x{LastError:X8})";
}
