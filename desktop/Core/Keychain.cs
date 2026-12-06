using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// Account passwords for "Sign in again by itself", kept in the system's own password store, never in Rhyolite's
/// files: Windows Credential Manager, the macOS Keychain, or the Secret Service on Linux (secret-tool).
public static class Keychain {
    static string Target(long id) => "Rhyolite Roblox account " + id;

    public static bool Has(long id) => Get(id) != null;

    public static bool Set(long id, string password) {
        try {
            if (OperatingSystem.IsWindows()) return WinSet(Target(id), password);
            if (OperatingSystem.IsMacOS()) { MacDelete(Target(id)); return MacSet(Target(id), id.ToString(), password); }
            return LinuxRun(["store", "--label=" + Target(id), "service", "rhyolite", "account", id.ToString()], password) != null;
        } catch { return false; }
    }
    public static string? Get(long id) {
        try {
            if (OperatingSystem.IsWindows()) return WinGet(Target(id));
            if (OperatingSystem.IsMacOS()) return MacGet(Target(id), id.ToString());
            var s = LinuxRun(["lookup", "service", "rhyolite", "account", id.ToString()], null);
            return string.IsNullOrEmpty(s) ? null : s;
        } catch { return null; }
    }
    public static void Remove(long id) {
        try {
            if (OperatingSystem.IsWindows()) CredDeleteW(Target(id), 1, 0);
            else if (OperatingSystem.IsMacOS()) MacDelete(Target(id));
            else LinuxRun(["clear", "service", "rhyolite", "account", id.ToString()], null);
        } catch { }
    }

    /* ---------- Windows: Credential Manager ---------- */
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential {
        public uint Flags, Type; public string TargetName; public string? Comment; public long LastWritten;
        public uint BlobSize; public IntPtr Blob; public uint Persist, AttributeCount; public IntPtr Attributes; public string? TargetAlias; public string? UserName;
    }
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredWriteW(ref Credential c, uint flags);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredReadW(string target, uint type, uint flags, out IntPtr cred);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32")] static extern void CredFree(IntPtr p);
    static bool WinSet(string target, string pw) {
        var bytes = Encoding.Unicode.GetBytes(pw);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new Credential { Type = 1 /* generic */, TargetName = target, BlobSize = (uint)bytes.Length, Blob = blob, Persist = 2 /* this computer */, UserName = "Rhyolite" };
            return CredWriteW(ref c, 0);
        } finally { Marshal.FreeHGlobal(blob); }
    }
    static string? WinGet(string target) {
        if (!CredReadW(target, 1, 0, out var p)) return null;
        try { var c = Marshal.PtrToStructure<Credential>(p); return c.BlobSize == 0 ? null : Marshal.PtrToStringUni(c.Blob, (int)c.BlobSize / 2); } finally { CredFree(p); }
    }

    /* ---------- macOS: the login Keychain ---------- */
    const string Sec = "/System/Library/Frameworks/Security.framework/Security";
    [DllImport(Sec)] static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLen, byte[] service, uint accountLen, byte[] account, uint pwLen, byte[] pw, IntPtr item);
    [DllImport(Sec)] static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLen, byte[] service, uint accountLen, byte[]? account, out uint pwLen, out IntPtr pw, out IntPtr item);
    [DllImport(Sec)] static extern int SecKeychainItemFreeContent(IntPtr attrs, IntPtr data);
    [DllImport(Sec)] static extern int SecKeychainItemDelete(IntPtr item);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(IntPtr p);
    static bool MacSet(string service, string account, string pw) {
        var s = Encoding.UTF8.GetBytes(service); var a = Encoding.UTF8.GetBytes(account); var p = Encoding.UTF8.GetBytes(pw);
        return SecKeychainAddGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, (uint)p.Length, p, IntPtr.Zero) == 0;
    }
    static string? MacGet(string service, string account) {
        var s = Encoding.UTF8.GetBytes(service); var a = Encoding.UTF8.GetBytes(account);
        if (SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out var len, out var data, out var item) != 0) return null;
        try { var b = new byte[len]; Marshal.Copy(data, b, 0, (int)len); return Encoding.UTF8.GetString(b); }
        finally { SecKeychainItemFreeContent(IntPtr.Zero, data); if (item != IntPtr.Zero) CFRelease(item); }
    }
    static void MacDelete(string service) {
        var s = Encoding.UTF8.GetBytes(service);
        if (SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, 0, null, out _, out var data, out var item) != 0) return;
        SecKeychainItemFreeContent(IntPtr.Zero, data);
        if (item != IntPtr.Zero) { SecKeychainItemDelete(item); CFRelease(item); }
    }

    /* ---------- Linux: secret-tool (the password goes through its input, never its arguments) ---------- */
    static string? LinuxRun(string[] args, string? input) {
        var psi = new ProcessStartInfo("secret-tool") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        if (input != null) p.StandardInput.Write(input);
        p.StandardInput.Close();
        var outp = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
        return p.ExitCode == 0 ? outp : null;
    }
}
