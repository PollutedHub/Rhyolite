using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
namespace Rhyolite.UI;

/// Guide (its own tab): what every tab does and how each option works, with a search
public static class Guide {
    static string query = "";
    static readonly HashSet<string> open = new() { "Getting started" };
    static Panel? host;

    record Item(string Name, string Text);
    record Section(string Title, string Icon, string Intro, Item[] Items);

    static readonly Section[] Sections = {
        new("Getting started", "sparkles", "Rhyolite runs and manages Roblox for you: many accounts at once, each in its own window, with limits so your PC keeps up.", new Item[] {
            new("The bridge", "Some features talk to the game itself: UIs on your desktop, Explorer, Remote Spy, Rhyolite Decomp, the Player page and the volume slider. For those, run the bridge line (shown on the home page) once in your executor, or put it in your executor's autoexec folder. It reconnects by itself whenever the app restarts."),
            new("Without the bridge", "Accounts, Instances, Games, limits, Multi Roblox, Anti-AFK, graphics settings and Installation all work without it."),
            new("Moving around", "Tabs are on the left. The search box at the top filters the tab you're on. The bell shows notifications, the code icon opens the script editor, and the cog opens Options."),
            new("Controller", "A game controller can drive the whole app: the left stick moves, A presses, B goes back."),
        }),
        new("Instances", "layout-grid", "Every Roblox window that's open, as live tiles. Roblox windows can be docked inside the app in a grid.", new Item[] {
            new("Tiles", "Each tile shows the account, the game, FPS, CPU, GPU and RAM. Click a tile to bring that Roblox up. The power button closes that Roblox straight away."),
            new("Volume", "The speaker button opens a slider for that Roblox's own volume, with a mute switch. On Windows it changes only that Roblox's sound; elsewhere it uses the bridge."),
            new("Shortcuts under Instances", "Each running Roblox gets a shortcut under the Instances tab. One click brings that Roblox to the front. Drag a shortcut up or down to change the order (the tiles follow)."),
            new("Control several at once", "Press Link (the chain button) on two or more tiles, or Shift+click their names. Then play in any one of them: with the bridge (1.36 or newer) running in each, the others move and jump the same way, and your other keys and clicks are pressed in them too. Roblox ignores keys sent to a window that isn't in front, so without the bridge only some input gets through. Unlink them with the button at the top of Instances."),
            new("Join another game", "The gamepad button on a tile sends that Roblox to another game: a saved game, a group's game, or a place ID / link. With the bridge (1.37+) it teleports there inside Roblox (and the bridge comes along if your executor can queue it); without it, a saved account's Roblox is closed and started again in that game. On a game's page in Games, Move running here sends every running Roblox there."),
            new("Docked grid", "Docked Robloxes sit inside the app and move with it. If one stops responding, the app carries on and lets go of it when it can."),
            new("Limits", "Per Roblox: a RAM limit (memory is trimmed when it goes over), a CPU limit or FPS cap, priority, and which CPU cores it may use. Auto clear trims RAM on a timer."),
        }),
        new("Launched", "monitor-play", "Only shows while accounts are running. A summary of each launched account: its game, how long it's been running, and quick actions.", new Item[] {
            new("Rejoin and recover", "On by default: if an account is kicked (same account elsewhere and bans aren't rejoined), stops responding, or crashes, Rhyolite notices from Roblox's own log and gets it going again in the same game — through the bridge in that Roblox if it's still there (instant, nothing closes), or by closing it and starting it again otherwise. You're told either way (in the app, and in Telegram if that's linked). Turn off Recover Roblox in the Accounts tab's settings (the cog at the top right) if you'd rather handle it yourself."),
        }),
        new("Accounts", "users", "Your Roblox accounts, saved once and encrypted on this computer. Start one or many, each signed in separately.", new Item[] {
            new("Adding accounts", "Sign in through Roblox's own page, or paste a .ROBLOSECURITY cookie. Logins are only used to sign in to Roblox."),
            new("Groups", "Make groups to sort accounts (+ Group). Move an account with the cog on its card > Move to group. Pick a group at the top to see only its accounts and launch the whole group."),
            new("A game per group", "With a group picked, the game chip at the top sets the game for that group only, so one group can join one game and another group a different one. With All picked, it sets the default game for accounts in no group (or groups without their own game). You can also open a game in Games and press Use for accounts."),
            new("Launch all", "Starts every account shown, one after another, with the launch delay from the account settings between them."),
            new("Roblox versions", "If you have several Roblox versions installed, you're asked which one to start (the newest is marked Latest)."),
            new("Lock", "Account settings can lock the tab with a PIN."),
        }),
        new("Games", "gamepad-2", "Search Roblox games, look at one, and launch it or set it as the game your accounts join.", new Item[] {
            new("Sort and filter", "Sort by Best match, Most playing (players right now) or Most liked (like rating). Filter by genre with the genre chip."),
            new("A game's page", "Launch opens it as whoever is signed in to Roblox. Use for accounts sets it as the game all accounts join, or the game of one group. Copy ID copies the place ID."),
            new("Paste a link", "Paste a place ID or a roblox.com game link into the search box to go straight to that game."),
        }),
        new("Installation", "download", "Installs and updates Roblox (and Roblox Studio), including older versions, and shows what's installed.", new Item[] {
            new("Versions", "Keep more than one Roblox version installed; launches ask which one to use when there are several."),
        }),
        new("Script Hub", "scroll-text", "Find scripts on ScriptBlox and Rscripts without leaving the app.", new Item[] {
            new("Searching", "Search by game or by what the script does. Pick the source (both, ScriptBlox or Rscripts), sort by newest, most viewed or most liked, and turn on No key to hide scripts with a key system."),
            new("Running", "Open a script and press Run: it runs on the accounts picked at the top right, through your executor (needs the bridge). Copy loadstring copies it; Open in Editor puts the code in the script editor."),
            new("Badges", "KEY means it asks for a key first; PATCHED means its writer says it no longer works; VERIFIED is the site's own check. Only run scripts you trust."),
        }),
        new("Explorer", "folder-tree", "Only while a bridge is connected. The game's instances as a tree, like Roblox Studio's Explorer.", new Item[] {
            new("Browsing", "Click the arrow (or double-click) to open an instance. Click one to see its properties and attributes on the right. Search finds instances by name or by class (for example RemoteEvent)."),
            new("Rhyolite Decomp", "Pick a Script, LocalScript or ModuleScript and press Decompile. The bridge sends the script's bytecode and the app rebuilds readable Luau from it (ifs, loops, tables, functions, with locals named after what they hold). Switch to Bytecode to see the raw instructions, copy the result, or open it in the editor. Functions it can't rebuild are shown as bytecode."),
            new("decompile() in scripts", "While the bridge runs, decompile(script) in any script you execute uses Rhyolite Decomp too, whether or not your executor has its own (your executor's comes back when the bridge stops)."),
            new("Other buttons", "Copy path gives a path you can paste into a script. Fire code / Invoke code opens a script that calls a remote. Teleport to moves your character there. Destroy deletes it on your side only (click twice)."),
        }),
        new("Remote Spy", "radar", "Only while a bridge is connected. Shows RemoteEvent and RemoteFunction calls both ways.", new Item[] {
            new("Outgoing and incoming", "Outgoing (↗) is what this game sends to the server (FireServer / InvokeServer). Incoming (↙) is what the server sends (OnClientEvent / OnClientInvoke). Repeated identical calls are counted on one row."),
            new("A call's details", "Shows the remote's path, the arguments as Lua, and which script made the call. Copy code or Fire again repeats it; Open in Editor lets you change the arguments first."),
            new("Block and hide", "Block stops the game's own calls to that remote reaching the server. Hide remote leaves it out of the list (useful for remotes fired every frame). Pause list stops the list moving while still watching."),
            new("Watching", "The switch at the top turns watching on and off. Some executors can't watch outgoing calls; you'll be told if so."),
        }),
        new("UI Builder", "layout-template", "Design a Rhyolite / Obsidian style UI by dragging elements, then export the Lua.", new Item[] {
            new("Exporting", "Export gives the script for the library you pick. Open in Editor puts it in the script editor to run or change."),
        }),
        new("Script editor", "file-code", "The code icon at the top. A Luau editor with VS Code colours, problems as you type, and Execute.", new Item[] {
            new("Executing", "Execute runs the code on the device picked next to it (through the bridge). print and warn show in the Output panel."),
            new("Tabs", "Each file is a tab; double-click a tab to rename it. Code from Explorer, Remote Spy or the Script Hub opens as a new tab."),
        }),
        new("Player page", "user", "With the bridge: your character in Roblox.", new Item[] {
            new("Movement", "Walk speed, jump power, noclip and fly. Fly speed has a slider up to 1000, and you can type any speed up to 10000 in the box next to it."),
        }),
        new("Options · Game settings", "settings", "How Roblox starts and runs. These apply to every launch.", new Item[] {
            new("Choose best settings for PC", "Looks at your PC (memory, CPU cores, graphics) and sets the RAM limit, FPS cap and graphics for each account to suit it, depending on how many you usually run."),
            new("Auto Limit", "Shares your RAM between the Robloxes that are running. When another one starts and there isn't enough free memory, the ones already running are limited a little so the new one has room. Robloxes you've given your own limit are left alone."),
            new("CPU temperature protection", "Pick a limit (70 to 90°C). When the CPU goes over it, every Roblox's CPU use is lowered a step at a time until it cools down, and put back once it's 5°C under for a while. Your own lower limits are kept. Most PCs don't give Windows a real CPU temperature, so leave Core Temp (free) running, or HWiNFO with Shared Memory Support on, and Rhyolite reads the temperature from them. Rhyolite installs no driver of its own."),
            new("Fullscreen and graphics", "Launch in fullscreen, no grass, low detail models, a plain sky and other Roblox fast-flags that make it lighter."),
            new("Headless", "Roblox starts hidden and draws nothing: very low CPU and RAM, for accounts that only need to stay in game."),
            new("Loading screens", "Replace Roblox's loading screen with Rhyolite's, and an in-game one (needs the bridge in autoexec)."),
        }),
        new("Options · Accounts and AFK", "shield", "Keeping accounts in game.", new Item[] {
            new("Anti-AFK", "Stops Roblox kicking accounts for being idle (after 20 minutes). With the bridge (1.35 or newer) it's done inside the game, so no window comes up. Without it, each Roblox gets a quick key press every few minutes; Robloxes you're playing in are left alone."),
            new("Keep desktop awake", "Stops the computer sleeping while Rhyolite is open, so accounts keep running when you're away."),
            new("Multi Roblox", "Lets several Robloxes run at once. Rhyolite takes care of it when it starts."),
        }),
        new("Options · Devices and phone", "smartphone", "Control Rhyolite from your phone, or link Robloxes on other devices.", new Item[] {
            new("Let devices on my Wi-Fi connect", "Lets the phone app and other devices on the same network connect, with the pairing code shown."),
            new("Works on hotspot but not home Wi-Fi?", "Usually Windows' firewall (your home network may be marked Public) or the router keeping devices apart (\"AP / client isolation\", common on guest networks and mesh systems). Press Fix firewall in Options > Devices to allow Rhyolite through, check the address shown is your PC's real Wi-Fi address, and turn off isolation in your router if it's on."),
        }),
        new("Options · App", "app-window", "How the app looks and behaves.", new Item[] {
            new("Themes", "Pick a colour theme or make your own. Animated backgrounds include Christmas snow and the New Year 2027 fireworks."),
            new("Spotify", "The music card shows what's playing. Lyrics adds the song's lyrics under the card, following along. Close when an ad plays restarts Spotify past the ad."),
            new("Discord", "Show what you're doing (games, Studio, scripts) on your Discord profile."),
            new("Telegram bot", "Control Rhyolite from Telegram. Make a bot with @BotFather (/newbot), paste its token in Options > App > Telegram bot, turn it on and send your bot the /pair message shown there. Then: /status, /instances, /accounts, /launch all or /launch name [place], /close, /screenshot name, /run code (through the bridge), /ram name and /update. Rhyolite's notifications can go there too. Only chats you've paired can use it."),
            new("AI apps (MCP)", "Let Claude, Cursor and other MCP apps control Rhyolite from this PC: launch accounts, see and close Robloxes, change limits and graphics, install Roblox versions, and run scripts on linked accounts through execute_script."),
        }),
    };

    public static Control Render() {
        host = new Panel();
        Draw();
        return host;
    }

    static void Draw() {
        if (host == null) return;
        var keep = host.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        host.Children.Clear();
        var box = new TextBox { Watermark = "Search the guide", Text = query, Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        box.TextChanged += (_, _) => { query = box.Text ?? ""; DrawList(); };
        list = new StackPanel { Spacing = 10 };
        var page = U.V(14, U.V(4, U.T("Guide", 20, bold: true), U.T("What each tab does and how its options work.", 13, .6)), box, list);
        page.Margin = new Thickness(0, 0, 8, 24);
        var sv = U.Scroll(page);
        host.Children.Add(sv);
        DrawList();
        if (keep is { } k) Avalonia.Threading.Dispatcher.UIThread.Post(() => sv.Offset = k, Avalonia.Threading.DispatcherPriority.Loaded);
    }
    static StackPanel? list;

    static void DrawList() {
        if (list == null) return;
        list.Children.Clear();
        var q = query.Trim();
        foreach (var s in Sections) {
            var items = q == "" ? s.Items : s.Items.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
            bool titleHit = q != "" && (s.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Intro.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (q != "" && items.Length == 0 && !titleHit) continue;
            if (titleHit && items.Length == 0) items = s.Items;
            bool isOpen = q != "" || open.Contains(s.Title);
            var head = U.Row(12, Icons.Make(s.Icon, 18, "Acc"), U.V(2, U.T(s.Title, 15, bold: true), U.T(s.Intro, 12, .6, wrap: true)).Star(), Icons.Make(isOpen ? "chevron-up" : "chevron-down", 16, "Font"));
            var col = U.V(12, head);
            if (isOpen) foreach (var it in items) {
                var row = U.V(3, U.T(it.Name, 13, bold: true), U.T(it.Text, 13, .78, wrap: true));
                row.Margin = new Thickness(30, 0, 0, 0);
                col.Children.Add(row);
            }
            var card = U.Box(col, "Main", "Out", 14, 14);
            var title = s.Title;
            head.Background = Brushes.Transparent; head.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            head.PointerPressed += (_, _) => { if (!open.Remove(title)) open.Add(title); DrawList(); };
            list.Children.Add(card);
        }
        if (list.Children.Count == 0) list.Children.Add(U.T("Nothing in the guide matches that.", 13, .55));
    }
}
