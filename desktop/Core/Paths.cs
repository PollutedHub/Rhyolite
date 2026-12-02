using System.Runtime.InteropServices;
namespace Rhyolite.Core;

public static class Paths {
    public const int Port = 47821, LanPort = 47822;
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsMac => OperatingSystem.IsMacOS();
    public static bool IsLinux => OperatingSystem.IsLinux();
    public static string Platform => IsWindows ? "windows" : IsMac ? "darwin" : "linux";

    /// RhyoliteLoader's own folder (settings, saved data): the same one the Go version used, so
    /// accounts, groups and settings carry over.
    public static string AppData {
        get {
            var test = Environment.GetEnvironmentVariable("RHYOLITELOADER_HOME");
            string dir = test != null ? Path.Combine(test, "RhyoliteLoader")
                : IsWindows ? Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Home, "RhyoliteLoader")
                : IsMac ? Path.Combine(Home, "Library", "Application Support", "RhyoliteLoader")
                : Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(Home, ".local", "share"), "RhyoliteLoader");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
    public static string File(string name) => Path.Combine(AppData, name);
    public static string SoberDir(params string[] parts) => Path.Combine(new[] { Home, ".var", "app", "org.vinegarhq.Sober" }.Concat(parts).ToArray());

    public static string[] RobloxLogDirs {
        get {
            if (Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_ROBLOX") is { Length: > 0 } t) return [Path.Combine(t, "Roblox", "logs")];
            if (IsWindows) return [Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Roblox", "logs")];
            if (IsMac) return [Path.Combine(Home, "Library", "Logs", "Roblox")];
            return [SoberDir("data", "sober", "sober_logs"), SoberDir("data", "sober", "appData", "logs")];
        }
    }
    public static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64";
}
