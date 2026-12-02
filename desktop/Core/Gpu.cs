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
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ItemDouble { public IntPtr Name; public int Status; public double V; }

    static IntPtr query = IntPtr.Zero, counter = IntPtr.Zero;
    static readonly object mu = new();
    static Dictionary<uint, double> last = new();
    static DateTime sampledAt;

    static bool Init() {
        if (query != IntPtr.Zero) return true;
        if (!OperatingSystem.IsWindows()) return false;
        try {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return false;
            if (PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter) != 0) return false;
            PdhCollectQueryData(query); // the first sample is always 0; it just primes the counter
            return true;
        } catch { query = IntPtr.Zero; return false; }
    }

    /// pid_12345_luid... -> 12345
    static uint PidFromInstance(string name) {
        int i = name.IndexOf("pid_", StringComparison.Ordinal); if (i < 0) return 0;
        int j = i + 4, k = j; while (k < name.Length && char.IsAsciiDigit(name[k])) k++;
        return uint.TryParse(name[j..k], out var pid) ? pid : 0;
    }

    static void Sample() {
        lock (mu) {
            if ((DateTime.UtcNow - sampledAt).TotalMilliseconds < 800) return;
            sampledAt = DateTime.UtcNow;
            if (!Init()) return;
            try {
                if (PdhCollectQueryData(query) != 0) return;
                int size = 0, count = 0;
                int r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, ref count, Array.Empty<byte>());
                if (r != PDH_MORE_DATA && r != 0) return;
                var buf = new byte[size];
                if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, ref count, buf) != 0) return;
                var byPid = new Dictionary<uint, double>();
                int itemSize = Marshal.SizeOf<ItemDouble>();
                unsafe {
                    fixed (byte* p0 = buf) {
                        for (int i = 0; i < count; i++) {
                            var item = Marshal.PtrToStructure<ItemDouble>((IntPtr)(p0 + i * itemSize));
                            if (item.Status != 0 || item.V <= 0) continue;
                            var name = Marshal.PtrToStringUni(item.Name) ?? ""; var pid = PidFromInstance(name);
                            if (pid == 0) continue;
                            byPid[pid] = byPid.GetValueOrDefault(pid) + item.V; // every engine (3D, Copy, Video...) for that process
                        }
                    }
                }
                last = byPid;
            } catch { }
        }
    }

    /// 0-100-ish (several engines can add past 100 on a busy GPU; callers clamp for display if they want)
    public static double For(uint pid) { Sample(); lock (mu) return last.GetValueOrDefault(pid); }
}
