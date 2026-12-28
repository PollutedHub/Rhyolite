using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// rhyoblox.exe --roblox-link "<link>": what Windows runs when a Roblox link is opened (Play on the website, in Chrome,
/// Edge or any browser) while Rhyolite handles the links (Installer.MakeAuto). Starts the installed Roblox that is
/// current right now with the link, then exits; Rhyolite's window doesn't open.
public static class WebLinks {
    public static void Open(string link) {
        if (!OperatingSystem.IsWindows()) return;
        try {
            // Roblox's current version (a few seconds at most: offline, the newest installed is used)
            var ask = Installer.CurrentPlayer();
            var current = ask.Wait(TimeSpan.FromSeconds(6)) ? ask.Result : "";
            var pick = Installer.PickPlayer(current);
            if (pick == null) {
                Box("Roblox isn't installed.\n\nOpen Rhyolite, go to Installation and install Roblox, then join again.", 0x30);
                return;
            }
            if (current != "" && !pick.Version.Equals(current, StringComparison.OrdinalIgnoreCase)) {
                // Roblox has updated and that version isn't here: the newest installed one will probably say it's out of date (280)
                var newest = pick.Number != "" ? pick.Number : pick.Version;
                if (Box($"Roblox has updated, and the new version ({current}) isn't installed.\n\nThe newest installed one ({newest}) will probably say it's out of date (error 280). " +
                        "To fix it, open Rhyolite, go to Installation and press Update.\n\nJoin with the older version anyway?", 0x30 | 0x4 /* warning, Yes / No */) != 6 /* Yes */) return;
            }
            var arg = link == "" ? "" : link.Contains(' ') ? "\"" + link + "\"" : link;
            // with Explorer as its parent, like Rhyolite's own launches
            if (!Detached.Start(pick.Exe, arg, pick.Folder))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pick.Exe, link == "" ? [] : [link]) { WorkingDirectory = pick.Folder, UseShellExecute = false })?.Dispose();
        } catch (Exception e) {
            Box("Couldn't start Roblox: " + e.Message, 0x10);
        }
    }

    static int Box(string text, uint type) => MessageBoxW(IntPtr.Zero, text, "Rhyolite", type | 0x10000 /* in front */);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);
}
