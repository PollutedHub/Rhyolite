using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Settings inside the Accounts tab.
public static class AccountsSettings {
    static MainWindow W => MainWindow.I!;
    static AccountSettings S => AccountSettings.Get();
    static bool settingUp, changing;
    static string removeKey = ""; static DateTime removeAt;

    static Control Head(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 14, 0, 4); return x; }
    static Border Card(params Control[] rows) {
        var col = new StackPanel { Spacing = 0 };
        for (int i = 0; i < rows.Length; i++) { if (i > 0) col.Children.Add(U.Line().Margin(0, 8, 0, 8)); col.Children.Add(rows[i]); }
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static Control Row(string title, string sub, Control? input) {
        var t = sub != "" ? U.V(1, U.T(title, 13), U.T(sub, 11, .5, wrap: true)) : (Control)U.T(title, 13);
        return input == null ? t : U.Row(12, t.Star(), input);
    }
    static Control Switch(string title, string sub, bool on, Action<bool> set) {
        var sw = new SwitchView { On = on };
        var r = new Border { Child = Row(title, sub, sw), Background = Avalonia.Media.Brushes.Transparent };
        return r.Click(() => { sw.On = !sw.On; set(sw.On); });
    }
    /// a number box that saves while typing (only values inside the range)
    static TextBox Num(double value, double min, double max, Action<double> set, double width = 80) {
        var b = new TextBox { Text = value.ToString("0.##"), Width = width, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        double last = value; // the box reports its starting text once: that isn't a change
        b.TextChanged += (_, _) => { if (double.TryParse(b.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v >= min && v <= max && v != last) { last = v; set(v); } };
        return b;
    }
    static void Save() => AccountSettings.Save();

    public static Control Render(Action back, Action redraw) {
        var s = S;
        var page = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };

        /* signing in */
        page.Children.Add(Head("Signing in"));
        page.Children.Add(Card(
            Switch("Remember passwords", OperatingSystem.IsWindows() ? "Passwords typed into Add account are kept in Windows Credential Manager (not in Rhyolite's files), so an expired login can sign in again by itself"
                : OperatingSystem.IsMacOS() ? "Passwords typed into Add account are kept in your Mac's Keychain (not in Rhyolite's files), so an expired login can sign in again by itself"
                : "Passwords typed into Add account are kept in the system's password store (secret-tool), so an expired login can sign in again by itself",
                s.RememberPasswords, on => { s.RememberPasswords = on; Save(); redraw(); }),
            Switch("Sign in again by itself", "When a saved login expires and its password is remembered: the sign-in window opens and fills it in (a captcha or 2-step code still has to be done there)", s.AutoResign, on => { s.AutoResign = on; Save(); }),
            Row("Forget saved passwords", "Removes every remembered password from the system's password store", U.Btn("Forget all", () => { foreach (var a in AccountStore.All()) Keychain.Remove(a.UserId); W.Toast("Forgot every saved password"); }, risky: true, height: 30))));

        /* launching */
        page.Children.Add(Head("Launching"));
        var rows = new List<Control> {
            Row("Delay between launches", "How long to wait after starting an account before the next one, when starting several (seconds)", Num(s.LaunchDelay, 0, 120, v => { s.LaunchDelay = v; Save(); })),
            Switch("Multi Roblox", "Lets Roblox open more than once, so accounts can run at the same time (also with Roblox already open).", s.Multi, on => { s.Multi = on; Save(); Task.Run(AccountLauncher.AllowMultiple); }),
        };
        // rejoining after a disconnect / kick reads Roblox's own log (Windows and Mac); spotting a frozen Roblox
        // reads the window's state, which only Windows gives: that part (and its timer) is Windows only
        rows.Add(Switch("Recover Roblox", OperatingSystem.IsWindows()
            ? "If Roblox is disconnected or kicked (lost connection, Error Code 277, 264, 273...), crashes, or stops responding for a long time: gets it back into the same game — through the bridge in that Roblox if it's still there, closing and starting it again otherwise. On by default"
            : "If Roblox is disconnected or kicked (lost connection, Error Code 277, 264, 273...): gets it back into the same game — through the bridge in that Roblox if it's still there, closing and starting it again otherwise. On by default",
            s.Recover, on => { s.Recover = on; Save(); redraw(); }));
        if (s.Recover && OperatingSystem.IsWindows()) rows.Add(Row("Not responding for (seconds)", "How long before a frozen Roblox is closed and relaunched", Num(s.RecoverAfter, 10, 600, v => { s.RecoverAfter = (int)v; Save(); })));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            rows.Add(Switch("Unlock window size", OperatingSystem.IsMacOS()
                ? "Drag Roblox's window as small as you like: Roblox's own minimum size no longer stops it. Needs Rhyolite allowed in System Settings > Privacy & Security > Accessibility"
                : "Drag Roblox's window as small as you like: Roblox's own minimum size no longer stops it", s.UnlockSize, on => { s.UnlockSize = on; Save(); }));
        page.Children.Add(Card(rows.ToArray()));

        /* quality (the same launch settings Roblox gets from Settings) */
        page.Children.Add(Head("Roblox quality"));
        var q = Launch.Load();
        void SaveQ() { var c = q.Copy(); Task.Run(() => Launch.Save(c)); W.Toast("Saved. Applies the next time Roblox starts."); }
        var tex = Launched.Seg([("0", "Normal", ""), ("1", "Lowest", ""), ("2", "Low", ""), ("3", "Medium", ""), ("4", "High", "")], q.Textures.ToString(), v => { q.Textures = int.Parse(v); SaveQ(); });
        page.Children.Add(Card(
            Row("Graphics quality", "1 to 21. 0 leaves it to Roblox", Num(q.Quality, 0, 21, v => { q.Quality = (int)v; SaveQ(); })),
            Row("Texture quality", "", tex),
            Row("FPS cap", "0 leaves it to Roblox", Num(q.Fps, 0, 1000, v => { q.Fps = (int)v; SaveQ(); })),
            Switch("Remove grass", "Less to draw: good for running many accounts", q.NoGrass, on => { q.NoGrass = on; SaveQ(); }),
            Switch("Low mesh detail", "", q.LowMesh, on => { q.LowMesh = on; SaveQ(); })));

        /* security */
        page.Children.Add(Head("Password protection"));
        page.Children.Add(Security(redraw));

        /* cookies */
        page.Children.Add(Head("Cookies"));
        var cr = new List<Control> { Switch("Auto cookie refresh", "Gets each saved account a new login now and then, so it doesn't run out", s.AutoRefresh, on => { s.AutoRefresh = on; Save(); redraw(); }) };
        if (s.AutoRefresh) cr.Add(Row("Refresh every (hours)", "", Num(s.RefreshHours, 1, 720, v => { s.RefreshHours = (int)v; Save(); })));
        page.Children.Add(Card(cr.ToArray()));

        /* backup */
        page.Children.Add(Head("Backup"));
        page.Children.Add(Backup(redraw));

        /* import / export */
        page.Children.Add(Head("Import and export"));
        page.Children.Add(Transfer());
        return page;
    }

    /* ---------- password ---------- */
    static Control Security(Action redraw) {
        var s = S; var col = new StackPanel { Spacing = 10 };
        TextBox Pin(string mark) => new TextBox { PasswordChar = '•', Watermark = mark, Width = 220, Height = 34, MinHeight = 34, MaxLength = 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
        if (!s.LockOn) {
            col.Children.Add(Switch("Lock the Accounts tab", "Asks for a password to open it. A PIN of 4 digits, or a longer number.", settingUp, on => { settingUp = on; redraw(); }));
            if (settingUp) {
                var a = Pin("New password (4+ digits)"); var b = Pin("Type it again");
                col.Children.Add(U.V(8, a, b, U.H(8, U.Btn("Save password", () => {
                    if (!AccountSettings.ValidPin(a.Text ?? "")) { W.Toast("Use digits only, at least 4"); return; }
                    if (a.Text != b.Text) { W.Toast("The two don't match"); return; }
                    s.SetPin(a.Text!); settingUp = false; AccountsPage.Unlocked = true; W.Toast("Password set"); redraw();
                }, primary: true, height: 32), U.Btn("Cancel", () => { settingUp = false; redraw(); }, height: 32))));
            }
        } else {
            col.Children.Add(Row("The Accounts tab is locked with a password", "It's kept on this computer only, scrambled so it can't be read back", null));
            var btns = U.H(8, U.Btn("Change password", () => { changing = !changing; redraw(); }, height: 32, icon: "key-round"),
                U.Btn("Turn off", () => {
                    if (Confirm("pinoff", "Click again, then enter the password, to turn the lock off")) { changing = false; AskPin("Turn off the lock", p => { if (s.CheckPin(p)) { s.ClearPin(); W.Toast("Lock turned off"); redraw(); return true; } return false; }, redraw); }
                }, height: 32, risky: true));
            col.Children.Add(btns);
            if (changing) {
                var cur = Pin("Current password"); var n1 = Pin("New password (4+ digits)"); var n2 = Pin("New password again");
                col.Children.Add(U.V(8, cur, n1, n2, U.H(8, U.Btn("Change", () => {
                    if (!s.CheckPin(cur.Text ?? "")) { W.Toast("That's not the current password"); return; }
                    if (!AccountSettings.ValidPin(n1.Text ?? "")) { W.Toast("Use digits only, at least 4"); return; }
                    if (n1.Text != n2.Text) { W.Toast("The two don't match"); return; }
                    s.SetPin(n1.Text!); changing = false; W.Toast("Password changed"); redraw();
                }, primary: true, height: 32), U.Btn("Cancel", () => { changing = false; redraw(); }, height: 32))));
            }
            var forgot = U.T("Forgot the password?", 11, .55); forgot.Hand(); forgot.Click(() => AccountsPage.ForgotPassword(redraw));
            col.Children.Add(forgot);
        }
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static bool Confirm(string key, string ask) {
        if (removeKey == key && (DateTime.UtcNow - removeAt).TotalSeconds < 3) { removeKey = ""; return true; }
        removeKey = key; removeAt = DateTime.UtcNow; W.Toast(ask); return false;
    }
    static Action? pinAsk;
    /// asks for the password on the page (used to turn the lock off)
    static void AskPin(string title, Func<string, bool> check, Action redraw) { AccountsPage.AskPassword(title, check, redraw); }

    /* ---------- backup ---------- */
    static Control Backup(Action redraw) {
        var s = S; var col = new StackPanel { Spacing = 10 };
        col.Children.Add(Switch("Auto backup", "Keeps a copy of the saved accounts, in case logins stop saving. Only the newest 3 copies are kept.", s.AutoBackup, on => { s.AutoBackup = on; Save(); redraw(); }));
        if (s.AutoBackup) col.Children.Add(Launched.Seg([("timer", "Every 10 minutes", ""), ("change", "Every time something changes", "")], s.BackupMode, v => { s.BackupMode = v; Save(); }));
        var last = AccountServices.Backups().FirstOrDefault();
        col.Children.Add(U.T(last == null ? "No backups yet" : "Latest backup: " + last.LastWriteTime.ToString("d MMM, HH:mm") + " · " + AccountServices.Backups().Count + " kept", 11, .5));
        Border? restore = null;
        restore = U.Btn("Restore…", () => {
            var list = AccountServices.Backups(); if (list.Count == 0) { W.Toast("No backups yet"); return; }
            var map = list.ToDictionary(f => f.LastWriteTime.ToString("d MMM yyyy, HH:mm:ss"), f => f);
            Menu.Show(restore!, map.Keys.ToList(), Array.Empty<string>(), pick => {
                if (Confirm("restore", "Click again to replace the saved accounts with " + pick)) { Menu.Close(); W.Toast(AccountServices.Restore(map[pick]) ? "Restored" : "Couldn't restore"); redraw(); }
                return pick == "" ? null : Array.Empty<string>();
            });
        }, height: 32, icon: "rotate-ccw", tip: "Go back to an earlier backup");
        col.Children.Add(U.H(8, U.Btn("Back up now", () => { W.Toast(AccountServices.Backup() ? "Backed up" : "Nothing new to back up"); redraw(); }, primary: true, height: 32, icon: "save"), restore));
        return U.Box(col, "Main", "Out", 12, 14);
    }

    /* ---------- import / export ---------- */
    static Control Transfer() {
        var col = new StackPanel { Spacing = 10 };
        col.Children.Add(U.T("Export saves every account with its username and cookie into a file. Anyone with that file can use the accounts, so keep it safe. Import takes that file, or lines of username:password:cookie. An account without a cookie opens the sign-in window so it can be logged in.", 11, .55, wrap: true));
        Border? ex = null, im = null;
        ex = U.Btn("Export…", () => Export(ex!), height: 32, icon: "upload", tip: "Save the accounts, with their cookies, to a file");
        im = U.Btn("Import…", () => Import(im!), height: 32, icon: "download", tip: "Add accounts from a file");
        col.Children.Add(U.H(8, ex, im));
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static async void Export(Control from) {
        try {
            var sp = TopLevel.GetTopLevel(from)?.StorageProvider; if (sp == null) return;
            var f = await sp.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "RhyoliteAccounts-" + DateTime.Now.ToString("yyyyMMdd") + ".json", DefaultExtension = "json", FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
            if (f == null) return;
            await using var st = await f.OpenWriteAsync(); st.SetLength(0);
            await using var w = new StreamWriter(st); await w.WriteAsync(AccountServices.Export());
            W.Toast("Exported. It holds the cookies: keep it safe");
        } catch (Exception e) { W.Toast("Couldn't export: " + e.Message); }
    }
    static async void Import(Control from) {
        try {
            var sp = TopLevel.GetTopLevel(from)?.StorageProvider; if (sp == null) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
            if (files.Count == 0) return;
            await using var st = await files[0].OpenReadAsync(); using var r = new StreamReader(st);
            var entries = AccountServices.Parse(await r.ReadToEndAsync());
            if (entries.Count == 0) { W.Toast("Nothing to import in that file"); return; }
            AccountsPage.Import(entries);
        } catch (Exception e) { W.Toast("Couldn't import: " + e.Message); }
    }
}
