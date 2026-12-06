using System.Runtime.Versioning;
namespace Rhyolite.Core;

/// "Start with the computer" (Farm page): Rhyolite opens when you log in, with --startup (it then starts any farm
/// preset set to "on startup"). Windows: the Run key; macOS: a LaunchAgent; Linux: ~/.config/autostart.
/// The entry is written again at each start, so it follows the app if it's moved or updated.
public static class Autostart {
    const string Name = "Rhyolite";
    public static bool StartedByIt => Environment.GetCommandLineArgs().Contains("--startup");
    public static bool On {
        get => Data.Options.Bool("autostart");
        set { Data.Options["autostart"] = value; Data.Save(); Apply(); }
    }
    static string Exe => Environment.ProcessPath ?? "";
    static string MacPlist => Path.Combine(Paths.Home, "Library", "LaunchAgents", "app.rhyolite.startup.plist");
    static string LinuxDesktop => Path.Combine(Paths.Home, ".config", "autostart", "rhyolite.desktop");

    public static void Apply() {
        try {
            if (OperatingSystem.IsWindows()) Win(On);
            else if (OperatingSystem.IsMacOS()) {
                if (!On) { if (File.Exists(MacPlist)) File.Delete(MacPlist); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(MacPlist)!);
                File.WriteAllText(MacPlist, $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                    <plist version="1.0"><dict>
                      <key>Label</key><string>app.rhyolite.startup</string>
                      <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(Exe)}</string><string>--startup</string></array>
                      <key>RunAtLoad</key><true/>
                      <key>ProcessType</key><string>Interactive</string>
                    </dict></plist>
                    """);
            } else {
                if (!On) { if (File.Exists(LinuxDesktop)) File.Delete(LinuxDesktop); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(LinuxDesktop)!);
                File.WriteAllText(LinuxDesktop, $"[Desktop Entry]\nType=Application\nName=Rhyolite\nExec=\"{Exe}\" --startup\nX-GNOME-Autostart-enabled=true\n");
            }
        } catch { }
    }
    [SupportedOSPlatform("windows")]
    static void Win(bool on) {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (k == null) return;
        if (on) k.SetValue(Name, $"\"{Exe}\" --startup"); else if (k.GetValue(Name) != null) k.DeleteValue(Name, false);
    }
}
