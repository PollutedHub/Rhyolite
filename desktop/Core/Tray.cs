using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Windows keeps a closed program's tray icon until the mouse goes over it: this "goes over" every tray icon so
/// the dead ones (Spotify after a restart) disappear.
public static class Tray {
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string? cls, string? name);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    public static void Clean() {
        if (!OperatingSystem.IsWindows()) return;
        try {
            var tray = FindWindowExW(FindWindowExW(FindWindowExW(FindWindowW("Shell_TrayWnd", null), IntPtr.Zero, "TrayNotifyWnd", null), IntPtr.Zero, "SysPager", null), IntPtr.Zero, "ToolbarWindow32", null);
            Sweep(tray);
            var overflow = FindWindowExW(FindWindowW("NotifyIconOverflowWindow", null), IntPtr.Zero, "ToolbarWindow32", null);
            Sweep(overflow);
        } catch { }
    }
    static void Sweep(IntPtr bar) {
        if (bar == IntPtr.Zero || !GetClientRect(bar, out var r)) return;
        for (int x = 0; x < r.R; x += 5)
            for (int y = 0; y < r.B; y += 5)
                SendMessageW(bar, 0x0200, IntPtr.Zero, (IntPtr)((y << 16) | x)); // WM_MOUSEMOVE
    }
}
