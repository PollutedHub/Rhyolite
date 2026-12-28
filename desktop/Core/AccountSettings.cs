using System.Security.Cryptography;
using System.Text.Json;
namespace Rhyolite.Core;

/// Settings of the Accounts tab (launcher_settings.json in Rhyolite's own folder).
public sealed class AccountSettings {
    public double LaunchDelay { get; set; } = 3.5;     // seconds between accounts when starting several
    public bool Multi { get; set; } = true;            // let Roblox open more than once
    public bool Recover { get; set; } = true;           // relaunch a Roblox that crashed, was kicked, or stopped responding
    public int RecoverAfter { get; set; } = 60;        // seconds not responding before it is closed and relaunched
    public bool UnlockSize { get; set; }               // set launched Roblox windows to any size
    public bool AntiAfk { get; set; }                  // a moment of input to each Roblox every few minutes (no AFK kick)
    public int AntiAfkMinutes { get; set; } = 15;
    public string AntiAfkAction { get; set; } = "jump"; // jump, turn (camera), both
    public bool AntiAfkQuiet { get; set; }               // sent to the window where it is, without bringing it up (some games ignore it)
    public int WinW { get; set; } = 800;
    public int WinH { get; set; } = 600;
    public bool AutoRefresh { get; set; }              // refresh saved cookies now and then
    public int RefreshHours { get; set; } = 12;
    public bool AutoBackup { get; set; }
    public string BackupMode { get; set; } = "timer";  // timer: every 10 minutes, change: after each change
    // password protection: only a salted hash is kept, never the password itself
    public bool LockOn { get; set; }
    public string PinSalt { get; set; } = "";
    public string PinHash { get; set; } = "";
    public bool RememberPasswords { get; set; }        // passwords typed into Add account go to the system's password store
    public bool AutoResign { get; set; }                // an expired login signs in again by itself with that password
    public bool LinksPinned { get; set; }               // Windows: Roblox links always open the version picked with "Use for Roblox links" (off: Rhyolite opens them in the current version)
    public bool RecoverDefaulted { get; set; }          // Recover used to default off; turned on once for installs from before it did, so an explicit "off" after that sticks

    static readonly object mu = new();
    static AccountSettings? cur;
    static string FilePath => Paths.File("launcher_settings.json");
    public static AccountSettings Get() { lock (mu) return cur ??= Read(); }
    static AccountSettings Read() {
        AccountSettings s; try { s = JsonSerializer.Deserialize<AccountSettings>(File.ReadAllText(FilePath)) ?? new(); } catch { return new(); }
        if (!s.RecoverDefaulted) { s.Recover = true; s.RecoverDefaulted = true; }
        return s;
    }
    public static void Save() { lock (mu) { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Get(), new JsonSerializerOptions { WriteIndented = true })); } catch { } } }

    /// digits only, 4 or more (a 4 digit PIN is the shortest)
    public static bool ValidPin(string p) => p.Length >= 4 && p.Length <= 32 && p.All(char.IsAsciiDigit);
    static string Hash(string pin, byte[] salt) => Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(pin, salt, 150_000, HashAlgorithmName.SHA256, 32));
    public void SetPin(string pin) {
        var salt = RandomNumberGenerator.GetBytes(16);
        PinSalt = Convert.ToBase64String(salt); PinHash = Hash(pin, salt); LockOn = true; Save();
    }
    public bool CheckPin(string pin) {
        if (PinHash == "") return true;
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(Hash(pin, Convert.FromBase64String(PinSalt))), Convert.FromBase64String(PinHash)); } catch { return false; }
    }
    public void ClearPin() { LockOn = false; PinHash = PinSalt = ""; Save(); }
}
