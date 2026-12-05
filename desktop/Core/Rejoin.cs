namespace Rhyolite.Core;

/// sends a running Roblox to another game: with the bridge (1.37+) it teleports there inside Roblox; without it,
/// a saved account's Roblox is closed and started again in that game
public static class Rejoin {
    static readonly Version Teleport = new(1, 37);
    public static bool CanTeleport(uint pid) => Manager.DeviceFor(pid) is { } d && Version.TryParse(d.Bridge, out var v) && v >= Teleport;

    /// returns what it did ("Teleporting" / "Starting again"); throws when neither can be done
    public static async Task<string> Join(uint pid, long userId, long place, string job = "") {
        if (place <= 0) throw new Exception("No game picked");
        if (Manager.DeviceFor(pid) is { } d && Version.TryParse(d.Bridge, out var v) && v >= Teleport) {
            if (Hub.Instance.SendTo(d.Id, J.Msg(new { type = "teleport", place, job }))) return "Teleporting";
        }
        var acc = AccountStore.All().FirstOrDefault(a => a.UserId == userId)
            ?? throw new Exception("This Roblox needs the bridge running in it, or its account saved in Accounts, to change game");
        Manager.Kill(pid);
        await Task.Delay(1500);
        await AccountLauncher.Start(acc, place, job);
        return "Starting again";
    }
}
