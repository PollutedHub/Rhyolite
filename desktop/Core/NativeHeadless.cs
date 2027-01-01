using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Rhyolite.Core;

/// <summary>
/// Spawns the standalone C++ headless Roblox client (rhyolite_headless.exe).
/// No GPU, ~4 MB per instance, RSB1 challenge solver, replication and physics,
/// PathfindingService / CFrame / TweenService. Lives next to RhyoliteLoader.exe.
/// If it's not there, it's fetched from GitHub (sha256-verified) on demand.
/// </summary>
public static class NativeHeadless {
    // Pinned URL + hash of the Windows build. Bumped each time the native binary
    // is rebuilt. When these two values are out of date the file is re-downloaded.
    const string WinUrl    = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/dist/rhyolite_headless.exe";
    const string WinSha256 = "9fd8f84887d48a0dae08d98e5fb95d6c7b459e8cbc99b6326382ad23dbaa5907";

    static readonly HttpClient http = new() {
        Timeout = TimeSpan.FromMinutes(5),
        DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader/NativeHeadless" } }
    };

    public static string BinaryPath {
        get {
            var dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            return Path.Combine(dir, OperatingSystem.IsWindows() ? "rhyolite_headless.exe" : "rhyolite_headless");
        }
    }

    public static bool IsPresent() => File.Exists(BinaryPath) && HashOf(BinaryPath) == WinSha256;

    public static async Task<bool> EnsureAsync() {
        if (IsPresent()) return true;
        if (!OperatingSystem.IsWindows()) return false; // only Windows binary published so far
        try {
            var tmp = BinaryPath + ".part";
            using (var r = await http.GetAsync(WinUrl, HttpCompletionOption.ResponseHeadersRead))
            using (var s = await r.Content.ReadAsStreamAsync())
            using (var f = File.Create(tmp)) {
                await s.CopyToAsync(f);
            }
            if (HashOf(tmp) != WinSha256) { File.Delete(tmp); return false; }
            if (File.Exists(BinaryPath)) File.Delete(BinaryPath);
            File.Move(tmp, BinaryPath);
            return true;
        } catch { return false; }
    }

    static string HashOf(string path) {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    /// <summary>Spawn the native client for (place, cookie). Non-blocking; returns pid.</summary>
    public static int Spawn(long place, string cookie, string buildHash = "") {
        var psi = new ProcessStartInfo(BinaryPath) {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("--place");  psi.ArgumentList.Add(place.ToString());
        psi.ArgumentList.Add("--cookie"); psi.ArgumentList.Add(cookie);
        psi.ArgumentList.Add("--log");    psi.ArgumentList.Add("trace");
        if (!string.IsNullOrEmpty(buildHash)) { psi.ArgumentList.Add("--build-hash"); psi.ArgumentList.Add(buildHash); }
        var p = Process.Start(psi);
        if (p == null) return 0;
        string logPath = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? ".", "..", "..", "AppData", "Local", "RhyoliteLoader", "native_headless.log");
        // simpler: use the same folder that native_headless.log is in already
        logPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RhyoliteLoader", "native_headless.log");
        void append(string line) { try { File.AppendAllText(logPath, line + "\n"); } catch { } }
        append($"{DateTime.Now:HH:mm:ss.fff} [native {p.Id}] START place={place}");
        p.ErrorDataReceived  += (_, e) => { if (e.Data != null) append($"{DateTime.Now:HH:mm:ss.fff} [native {p.Id} ERR] {e.Data}"); };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) append($"{DateTime.Now:HH:mm:ss.fff} [native {p.Id} OUT] {e.Data}"); };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => append($"{DateTime.Now:HH:mm:ss.fff} [native {p.Id}] EXITED code={p.ExitCode}");
        return p.Id;
    }
}
