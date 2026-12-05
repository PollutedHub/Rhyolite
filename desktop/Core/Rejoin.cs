namespace Rhyolite.Core;

/// sends a running Roblox to another game: with the bridge (1.37+) it teleports there inside Roblox; without it,
/// a saved account's Roblox is closed and started again in that game
public static class Rejoin {
    static readonly Version Teleport = new(1, 37);
    public static bool CanTeleport(uint pid) => Manager.DeviceFor(pid) is { } d && Version.TryParse(d.Bridge, out var v) && v >= Teleport;

    /// asks the bridge still in that Roblox to teleport it, if one answers in time; true only means the ask was
    /// delivered (the bridge's own connection drops at almost the same moment as a kick, so most of the time
    /// this quietly can't and the caller falls back to closing and starting it again)
    public static bool TrySilent(uint pid, long place, string job = "") {
        if (place <= 0 || Manager.DeviceFor(pid) is not { } d || !Version.TryParse(d.Bridge, out var v) || v < Teleport) return false;
        return Hub.Instance.SendTo(d.Id, J.Msg(new { type = "teleport", place, job }));
    }

    /// returns what it did ("Teleporting" / "Starting again"); throws when neither can be done
    public static async Task<string> Join(uint pid, long userId, long place, string job = "") {
        if (place <= 0) throw new Exception("No game picked");
        if (TrySilent(pid, place, job)) return "Teleporting";
        var acc = AccountStore.All().FirstOrDefault(a => a.UserId == userId)
            ?? throw new Exception("This Roblox needs the bridge running in it, or its account saved in Accounts, to change game");
        Manager.Kill(pid);
        await Task.Delay(1500);
        await AccountLauncher.Start(acc, place, job);
        return "Starting again";
    }
}
