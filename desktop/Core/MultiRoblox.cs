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
    // What Roblox does (seen in multi.log): a new Roblox signals "ROBLOX_singletonEvent", and the Roblox that
    // made that event closes itself. Closing that event inside a running Roblox closed it too. So nothing in
    // a running Roblox is touched: a small helper makes the mutex and the event before any Roblox can, and
    // keeps them, so no Roblox is ever the one listening. It's its own process (PowerShell, nothing to
    // install) so it stays through the app closing or updating, and ends a while after the last Roblox closes.
    const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        $created = $false
        $me = New-Object System.Threading.Mutex($false, 'Local\RhyoliteMultiHolder', [ref]$created)
        if (-not $created) { exit }
        $m = New-Object System.Threading.Mutex($false, 'ROBLOX_singletonMutex')
        try { [void]$m.WaitOne(0) } catch { }
        $e = New-Object System.Threading.EventWaitHandle($false, [System.Threading.EventResetMode]::ManualReset, 'ROBLOX_singletonEvent')
        $stop = New-Object System.Threading.EventWaitHandle($false, [System.Threading.EventResetMode]::ManualReset, 'Local\RhyoliteMultiStop')
        [void]$stop.Reset()
        $ready = New-Object System.Threading.EventWaitHandle($false, [System.Threading.EventResetMode]::ManualReset, 'Local\RhyoliteMultiReady')
        [void]$ready.Set()
        $idle = 0; $n = 0
        while ($true) {
            if ($stop.WaitOne(250)) { break }
            [void]$e.Reset()
            $n++
            if ($n % 20 -eq 0) {
                if (@(Get-Process RobloxPlayerBeta, RhyoliteLoader -ErrorAction SilentlyContinue).Count -gt 0) { $idle = 0 } else { $idle++ }
                if ($idle -ge 12) { break }
            }
        }
        [void]$ready.Reset()
        """;

    public static bool Held => Running();
    static bool Running() { try { if (Mutex.TryOpenExisting(@"Local\RhyoliteMultiHolder", out var m)) { m.Dispose(); return true; } } catch { } return false; }

    /// makes sure the helper is running (true when it is)
    public static bool Ensure() {
        if (!OperatingSystem.IsWindows()) return false;
        if (Running()) return true;
        try {
            var enc = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(Script));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " + enc) { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi)?.Dispose();
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\RhyoliteMultiReady");
            ready.WaitOne(TimeSpan.FromSeconds(6));
            Log("helper started");
        } catch (Exception e) { Log("couldn't start the helper: " + e.Message); }
        return Running();
    }
    /// Multi Roblox turned off: the helper ends (the next Roblox takes it again)
    public static void Release() {
        try { using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\RhyoliteMultiStop"); stop.Set(); } catch { }
    }
    public static void BeforeLaunch() {
        if (!OperatingSystem.IsWindows()) return;
        var running = Process.GetProcessesByName("RobloxPlayerBeta").Select(p => { var id = p.Id; p.Dispose(); return id; }).ToList();
        Log($"launching (helper {(Ensure() ? "on" : "OFF")}; Robloxes open: {string.Join(",", running)})");
    }
    /// (nothing to do: the helper keeps going while the app is closed)
    public static void BeforeExit() { }

    static void Log(string s) { try { File.AppendAllText(Paths.File("multi.log"), $"{DateTime.Now:HH:mm:ss} {s}\n"); } catch { } }
}
