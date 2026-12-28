using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Windows: starts a program as if Explorer had started it (Explorer is its parent, not Rhyolite).
/// Task Manager adds a program's children to its total, so with Robloxes started by Rhyolite "Rhyolite" showed
/// their CPU and RAM as its own (50% and more with a few open), though Rhyolite itself was using a few percent.
public static class Detached {
    /// false: couldn't (the caller starts it the usual way)
    public static bool Start(string exe, string args, string? workDir) => StartLine("\"" + exe + "\" " + args, workDir);
    /// the whole command line (the program, quoted, then its arguments)
    public static bool StartLine(string cmd, string? workDir) {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr parent = IntPtr.Zero, list = IntPtr.Zero;
        try {
            var shell = GetShellWindow(); if (shell == IntPtr.Zero) return false;
            GetWindowThreadProcessId(shell, out var shellPid); if (shellPid == 0) return false;
            parent = OpenProcess(0x0080 /* PROCESS_CREATE_PROCESS */, false, shellPid); if (parent == IntPtr.Zero) return false;
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) { Marshal.FreeHGlobal(list); list = IntPtr.Zero; return false; }
            var hp = Marshal.AllocHGlobal(IntPtr.Size);
            try {
                Marshal.WriteIntPtr(hp, parent);
                if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x00020000 /* PROC_THREAD_ATTRIBUTE_PARENT_PROCESS */, hp, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) return false;
                var si = new StartupInfoEx(); si.StartupInfo.cb = Marshal.SizeOf<StartupInfoEx>(); si.AttributeList = list;
                if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /* EXTENDED_STARTUPINFO_PRESENT */ | 0x00000400 /* CREATE_UNICODE_ENVIRONMENT */,
                    IntPtr.Zero, string.IsNullOrEmpty(workDir) ? null : workDir, ref si, out var pi)) return false;
                CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                return true;
            } finally { Marshal.FreeHGlobal(hp); }
        } catch { return false; }
        finally {
            if (list != IntPtr.Zero) { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); }
            if (parent != IntPtr.Zero) CloseHandle(parent);
        }
    }

    /// the command line Windows would run to open this link (its registered program, with the link put in), and that
    /// program's folder; null if none is registered
    public static (string cmd, string dir)? HandlerLine(string scheme, string link) {
        if (!OperatingSystem.IsWindows()) return null;
        try {
            using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(scheme + @"\shell\open\command");
            var cmd = (k?.GetValue("") as string)?.Trim(); if (string.IsNullOrWhiteSpace(cmd)) return null;
            var exe = cmd.StartsWith('"') ? cmd[1..cmd.IndexOf('"', 1)] : cmd.Split(' ')[0];
            if (!File.Exists(exe)) return null;
            // Rhyolite handles the links (Auto): the version it would pick, started directly (not another Rhyolite first)
            if (cmd.Contains(Installer.LinkArg) && Installer.PickPlayer(Weao.CachedCurrent(false)) is { } pick) {
                exe = pick.Exe; cmd = "\"" + exe + "\" %1";
            }
            var arg = link.Contains(' ') ? "\"" + link + "\"" : link;
            var line = cmd.Contains("\"%1\"") ? cmd.Replace("\"%1\"", "\"" + link + "\"") : cmd.Contains("%1") ? cmd.Replace("%1", arg) : cmd + " " + arg;
            return (line, Path.GetDirectoryName(exe) ?? "");
        } catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct StartupInfoEx { public StartupInfo StartupInfo; public IntPtr AttributeList; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
    [DllImport("kernel32")] static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessW(string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref StartupInfoEx si, out ProcessInfo pi);
}
