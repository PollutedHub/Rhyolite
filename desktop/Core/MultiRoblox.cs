using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Windows: Roblox lets only one copy run through a named mutex, "ROBLOX_singletonMutex". Whoever holds it
/// first decides: if the app holds it, every Roblox can run side by side. Roblox that was already open
/// before (or while the app restarted) holds it itself, so it's closed inside those Robloxes first and then
/// taken here, so another account can be started without closing the ones already running.
/// The mutex is held on a thread of its own that never ends (a mutex is let go when its thread ends).
public static class MultiRoblox {
    const string Name = "ROBLOX_singletonMutex";
    static Thread? holder;
    static readonly object mu = new();
    static bool held;
    static AutoResetEvent? ask; static ManualResetEventSlim? answered; static bool wantRelease;

    public static bool Held { get { lock (mu) return held; } }

    /// makes sure the app holds Roblox's mutex (true when it does)
    public static bool Ensure() {
        if (!OperatingSystem.IsWindows()) return false;
        lock (mu) {
            if (held) return true;
            if (holder == null) {
                ask = new AutoResetEvent(false); answered = new ManualResetEventSlim(false);
                holder = new Thread(Hold) { IsBackground = true, Name = "roblox-mutex" };
                holder.Start();
            }
            answered!.Reset(); wantRelease = false; ask!.Set();
        }
        answered!.Wait(TimeSpan.FromSeconds(8));
        return Held;
    }
    /// right before starting another Roblox: the running ones stop listening for "close, a new one started"
    public static void BeforeLaunch() {
        if (!OperatingSystem.IsWindows()) return;
        Ensure();
        try { CloseInRoblox(); } catch { }
    }
    /// the app is closing or restarting (an update): without the app holding it, a Roblox waiting for the
    /// mutex would take it and close all the others. Their hold on it (and on the "close" event) is closed
    /// first, so every Roblox keeps running
    public static void BeforeExit() {
        if (!OperatingSystem.IsWindows() || !Held) return;
        try { CloseInRoblox(); } catch { }
    }
    /// Multi Roblox turned off: let it go (the next Roblox takes it again)
    public static void Release() {
        lock (mu) { if (holder == null || !held) return; answered!.Reset(); wantRelease = true; ask!.Set(); }
        answered!.Wait(TimeSpan.FromSeconds(3));
    }

    static void Hold() {
        Mutex? mine = null;
        while (true) {
            ask!.WaitOne();
            bool release; lock (mu) release = wantRelease;
            if (release) {
                try { mine?.ReleaseMutex(); } catch { }
                try { mine?.Dispose(); } catch { }
                mine = null; lock (mu) held = false; answered!.Set(); continue;
            }
            if (mine == null) {
                for (int attempt = 0; attempt < 3 && mine == null; attempt++) {
                    mine = TryTake();
                    if (mine == null) { try { CloseInRoblox(); } catch { } Thread.Sleep(150); }
                }
            }
            lock (mu) held = mine != null;
            answered!.Set();
        }
    }
    /// ours if nobody else has it (made new, or left behind by a Roblox that closed)
    static Mutex? TryTake() {
        try {
            var m = new Mutex(true, Name, out bool created);
            if (created) return m;
            bool got;
            try { got = m.WaitOne(0); } catch (AbandonedMutexException) { got = true; }
            if (got) return m;
            m.Dispose();
        } catch { }
        return null;
    }

    /* ---------- closing Roblox's own handle to it ---------- */
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    [DllImport("ntdll")] static extern int NtQueryObject(IntPtr h, int cls, IntPtr buf, int len, out int ret);
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] static extern bool DuplicateHandle(IntPtr srcProc, IntPtr src, IntPtr dstProc, out IntPtr dst, uint access, bool inherit, uint options);
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateMutexW(IntPtr attrs, bool owner, string? name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateEventW(IntPtr attrs, bool manual, bool initial, string? name);
    // Roblox also has an event: a new Roblox sets it and the one already running closes itself. With the
    // running ones' hold on it closed, the new one can't reach them.
    static readonly string[] Names = { Name, "ROBLOX_singletonEvent" };

    // SYSTEM_HANDLE_TABLE_ENTRY_INFO_EX (x64: 40 bytes) after a 16-byte header
    record struct Entry(long Pid, long Handle, ushort Type);
    static List<Entry> Handles() {
        int size = 1 << 22; var list = new List<Entry>();
        for (int i = 0; i < 6; i++) {
            var buf = Marshal.AllocHGlobal(size);
            try {
                int st = NtQuerySystemInformation(0x40, buf, size, out int ret);
                if (st == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, ret + (1 << 20)); continue; } // too small
                if (st != 0) return list;
                long n = Marshal.ReadInt64(buf);
                for (long k = 0; k < n; k++) {
                    var e = buf + 16 + (int)(k * 40);
                    list.Add(new Entry(Marshal.ReadInt64(e, 8), Marshal.ReadInt64(e, 16), (ushort)Marshal.ReadInt16(e, 30))); // (object type is at 30: 28 is the back-trace index)
                }
                return list;
            } finally { Marshal.FreeHGlobal(buf); }
        }
        return list;
    }
    static string ObjectName(IntPtr h) {
        var buf = Marshal.AllocHGlobal(2048);
        try {
            if (NtQueryObject(h, 1, buf, 2048, out _) != 0) return "";
            int len = (ushort)Marshal.ReadInt16(buf);
            var p = Marshal.ReadIntPtr(buf, 8);
            return len > 0 && p != IntPtr.Zero ? Marshal.PtrToStringUni(p, len / 2) : "";
        } finally { Marshal.FreeHGlobal(buf); }
    }
    static void CloseInRoblox() {
        var pids = Process.GetProcessesByName("RobloxPlayerBeta").Select(p => { var id = p.Id; p.Dispose(); return (long)id; }).ToHashSet();
        if (pids.Count == 0) return;
        // which object types a mutex and an event are (the numbers change between Windows versions): from our own
        var probe = CreateMutexW(IntPtr.Zero, false, null); var probe2 = CreateEventW(IntPtr.Zero, false, false, null);
        var closed = new List<string>();
        try {
            var all = Handles();
            long me = Environment.ProcessId;
            var types = all.Where(e => e.Pid == me && (e.Handle == (long)probe || e.Handle == (long)probe2)).Select(e => e.Type).Where(t => t != 0).ToHashSet();
            if (types.Count == 0) { Log($"no object types found ({all.Count} handles)"); return; }
            foreach (var group in all.Where(e => types.Contains(e.Type) && pids.Contains(e.Pid)).GroupBy(e => e.Pid)) {
                var proc = OpenProcess(0x0040 /* PROCESS_DUP_HANDLE */, false, (int)group.Key);
                if (proc == IntPtr.Zero) continue;
                try {
                    foreach (var e in group) {
                        if (!DuplicateHandle(proc, (IntPtr)e.Handle, GetCurrentProcess(), out var dup, 0, false, 2 /* same access */)) continue;
                        string name;
                        try { name = ObjectName(dup); } finally { CloseHandle(dup); }
                        if (Names.Any(n => name.EndsWith(n, StringComparison.Ordinal))) {
                            bool ok = DuplicateHandle(proc, (IntPtr)e.Handle, IntPtr.Zero, out _, 0, false, 1 /* close it there */);
                            closed.Add($"{group.Key}:{name[(name.LastIndexOf('\\') + 1)..]}{(ok ? "" : " (refused)")}");
                        }
                    }
                } finally { CloseHandle(proc); }
            }
        } finally { CloseHandle(probe); CloseHandle(probe2); Log($"Robloxes {string.Join(",", pids)}: closed {(closed.Count == 0 ? "nothing" : string.Join(", ", closed))}"); }
    }
    static void Log(string s) { try { File.AppendAllText(Paths.File("multi.log"), $"{DateTime.Now:HH:mm:ss} {s}\n"); } catch { } }
}
