## 01.01.2027 (Rhyolite, update 83)

```diff
[RhyoliteLoader 1.48.0]
+ Native headless Roblox client (native_headless/, C++20): standalone binary, no
+ GPU, ~4 MB per instance (pooled arena), RSB1 challenge solver, replication and
+ physics, PathfindingService / CFrame / TweenService. Drop-in: if
+ rhyolite_headless[.exe] is next to the loader, the Headless toggle launches it
+ instead of hiding a real Roblox. Falls back to the old hide-and-throttle path
+ if the binary isn't present.
~ loader/roblox.go: headless launches now try the native client first
+ loader/native_headless.go: spawn / stop / log pipe for native instances
```

## 01.12.2026 (Rhyolite, update 82)

```diff
[RhyoliteLoader 1.47.0]
+ UI Builder (left, under Instances): build your own UI with tabs, groupboxes, toggles, checkboxes,
+ buttons, sliders, inputs, dropdowns, labels, dividers, keybinds and colour pickers. Click to add or
+ drag them in, drag to reorder or move between groupboxes / sides / tabs, and set each one's text, ID,
+ tooltip, default, range and the Lua that runs when it changes. Preview it as Rhyolite or Obsidian.
+ Export ready-to-run Lua for Rhyolite, Obsidian, LinoriaLib, Rayfield, Fluent or Kavo, or the layout
+ as JSON (import it again later). Copy, download, or open it in the Editor to run. Undo / redo,
+ Ctrl+D duplicate, Delete removes
- Accounts could get mixed up when several Robloxes started around the same time (an instance showed
- another account's name, and the one still finding its account took the wrong name). Each Roblox is
- now matched to the log file it actually has open; start times are only a fallback
```

## 01.12.2026 (Rhyolite, update 81)

```diff
[RhyoliteLoader 1.46.1]
- Windows: Robloxes that had already closed could stay listed as launched (1 MB RAM, 0% CPU) and
- couldn't be closed. Windows keeps a closed process around while any program still holds on to it
- (an executor, a crash handler, the Strict cap); those are no longer listed, and the app lets go of
- its own hold on them
```

## 01.12.2026 (Rhyolite, update 80)

```diff
[RhyoliteLoader 1.46.0 + Remote Bridge 1.24]
+ CPU limiter on macOS and Linux works like on Windows:
+   Strict: an exact cap. Roblox is paused for part of every 50 ms so it uses just its share (it lands on
+   the number: 40% -> 40.1%, 5% -> 5.0%, 2% -> 2.3% in testing). Like Windows, tight caps can stutter.
+   Roblox is always resumed when the cap is removed or changed, when the app quits or updates, and when
+   the app starts
+   Efficiency (macOS): runs Roblox on the Mac's efficiency cores, slower, cooler, much less power, no
+   stutter (Linux: Smooth with fewer cores, as before). The CPU cleaner uses them on a Mac too
+ RAM saver (macOS / Linux, where RAM can't be capped): a slider on each Roblox that lowers its graphics
+ live through the bridge: Low (quality, particles, effects), Lower (+ shadows, textures, water, clouds),
+ Lowest (+ plain materials, quality 1), Minimum (+ 3D off). Your own graphics settings aren't changed;
+ it's saved for that account and comes back when its Roblox opens
```

## 01.12.2026 (Rhyolite, update 79)

```diff
[RhyoliteLoader 1.45.0 + Remote Bridge 1.23]
- Updating could fail with "404 Not Found" just after a release (GitHub still pointed at the previous
- version for a few minutes). Update downloads now point at the exact version that has them
+ CPU limiter (Auto): when Roblox's FPS is already as low as it goes and it's still over your limit, it
+ also turns 3D rendering off and sets the lowest graphics, the biggest CPU saving Roblox has (the CPU
+ limit line shows "3D off"). Everything goes back when you raise or remove the limit
```

## 01.12.2026 (Rhyolite, update 78)

```diff
[RhyoliteLoader 1.44.1]
- Updating could fail with "downloaded file didn't match (checksum)" right after a release: GitHub still
- served the previous build for a few minutes. Updates now download files named after their contents
- (always the new one) from the newest commit, so this can't happen
```

## 01.12.2026 (Rhyolite, update 77)

```diff
[RhyoliteLoader 1.44.0]
+ macOS: RhyoliteLoader opens in its own app window (WebKit, Safari's engine) with its own Dock icon and
+ menu bar (Quit, Hide, Copy / Paste, Minimise, Zoom, Reload, Close). No browser or Safari tab needed;
+ the window remembers its size and place. Closing it quits RhyoliteLoader, as on Windows. If the window
+ can't open, it falls back to a browser as before
+ Links that open a new window go to your default browser; picking an image (loading screen background) or
+ a script file uses the Mac's Open panel, and the script editor's Save uses the Mac's Save panel
```

## 01.12.2026 (Rhyolite, update 76)

```diff
[RhyoliteLoader 1.43.0 + Remote Bridge 1.22]
+ The bridge can connect with plain web requests (the executor's request function) instead of a
+ WebSocket. It switches by itself when the WebSocket can't reach RhyoliteLoader or keeps dropping (some
+ macOS executors), or when the executor has no WebSocket at all. Everything works the same over it
- macOS: the bridge kept "Connecting WebSocket" without ever connecting
```

## 01.12.2026 (Rhyolite, update 75)

```diff
[RhyoliteLoader 1.42.3 + Remote Bridge 1.21]
- The bridge could fail to connect with some executors (often on macOS): their WebSocket sends its own
- Origin header, which the app took for a web page and refused. Only real web pages (http / https
- origins) are refused now
+ When a bridge is refused, the app shows a notification saying why (instead of nothing happening)
+ The bridge also tries "localhost" if 127.0.0.1 doesn't work, and the app answers on IPv6 localhost too
+ The bridge prints why it can't reach the app in the executor console / F9 (instead of trying silently)
```

## 01.12.2026 (Rhyolite, update 74)

```diff
[RhyoliteLoader 1.42.2]
- macOS: the CPU limiter (Auto) did nothing with the bridge connected. A Mac's Roblox app and its player
- both count as Roblox, so the bridge couldn't be matched to the game and the FPS was never lowered. With
- one bridge on the computer it's now used for the game (the Roblox using the most memory)
- The CPU limit line showed cores on a Mac ("0 cores"); cores only show where they can be chosen
+ CPU limit says why Auto can't work when it can't: "needs the bridge in this Roblox" or "your executor
+ can't cap FPS"
```

## 01.12.2026 (Rhyolite, update 73)

```diff
[RhyoliteLoader 1.42.1]
- macOS: Roblox wasn't found (Launched stayed empty, launching seemed to do nothing). It only looked for
- RobloxPlayer in one place; Roblox now keeps its player in ~/Library/Roblox (RobloxPlayer.app) or runs
- games inside the Roblox app itself. Both are found now (its menu bar helper, installer and Studio aren't
- counted), and graphics settings go into every Roblox player app on the Mac
```

## 01.12.2026 (Rhyolite, update 72)

```diff
[RhyoliteLoader 1.42.0]
+ RhyoliteLoader runs on macOS (Apple Silicon and Intel, as RhyoliteLoader.app) and Linux (any distro, one
+ program for x64 or ARM64; it adds itself to the app menu). The window opens in Chrome / Edge / Brave /
+ Chromium / Vivaldi in app mode (Flatpak and Snap browsers too), or your default browser
+ macOS: works with the Roblox app (launching games, Launched, its logs for accounts and games, graphics
+ settings in Roblox.app and its settings file). Linux: works with Sober (games launch in it, its logs,
+ graphics flags in Sober's config.json, FPS cap in its settings file) and Roblox under Wine
+ CPU limiter on macOS / Linux: Auto (FPS through the bridge, plus cores on Linux), Smooth on Linux,
+ priority; CPU cleaner lowers its priority. Discord Rich Presence finds Discord installed normally, as a
+ Flatpak or Snap. The Synthesiser theme hears what's playing on Linux (PulseAudio / PipeWire)
~ Things only Windows allows aren't shown on macOS / Linux: Instances, the loading screen over Roblox,
~ headless, RAM limits / clearing, render mode, exclusive fullscreen and the tray setting
~ Updates download the build for your system
```

## 01.12.2026 (Rhyolite, update 71)

```diff
[RhyoliteLoader 1.41.0]
+ Notifications when an instance goes over its RAM / CPU limit, when it settles back under, and when
+ auto clear frees RAM (at most every 2 minutes per instance). Each can be turned off in Options >
+ App settings > Notifications
- Going to the script editor (or player settings) from Instances put every Roblox back on the desktop,
- even with Keep Docked on. With Keep Docked they now stay in the app, out of sight, until you open
- Instances again, whatever tab you go to
- After an update the Instances windows showed in place before the app was ready. They now stay out of
- sight until Instances is open again (or go back to the desktop if the app isn't back within a minute).
- Only windows already in the app are kept; none are taken in while you're on another tab
- An instance in game could stay on "Finding account" when its Roblox log didn't name the account. The
- account (and game) the bridge reports is used for it now
```

## 01.12.2026 (Rhyolite, update 70)

```diff
[RhyoliteLoader 1.40.0]
- Some instances showed no account or game, and two Roblox started around the same time could both show
- the same account: they were matched to the same Roblox log. Each open Roblox now gets its own log
- (closest start time first, never shared), so every instance finds its own account and game. The
- loading screen reads the right log per instance too
~ Instances top bar is two lines: name and Active / Idle, then @username and game; on the right FPS and
~ CPU, then RAM and uptime
~ Both loading screens show in the instance's tile: RhyoliteLoader's follows the Roblox window into its
~ tile, and the in-game one is drawn by Roblox itself
```

## 01.12.2026 (Rhyolite, update 69)

```diff
[RhyoliteLoader 1.39.0]
+ Instances: Keep Docked (next to Reset sizes). When on, going to another tab or an OffLoad leaves the
+ Roblox windows in the app, out of sight, and they're back in their tiles when you return (also after
+ the app reloads / updates). When off, they go back to the desktop as before
- Opening an instance's limits (or notifications / a menu) hid every instance. They now stay where they
- are, and only the part under the popup is cut out so the popup shows on top
```

## 01.12.2026 (Rhyolite, update 68)

```diff
[RhyoliteLoader 1.38.0]
+ Instances: a chip button on each instance's top bar opens its limits: auto clear RAM, CPU cleaner, 3D
+ off, RAM / CPU limit, style, cores and priority (the Roblox windows step aside while it's open)
- Updating the app put the Instances windows back on the desktop on top of the app, so the app looked
- closed until you opened the exe again. They now stay in the app through the update and the app comes
- back on Instances
- Roblox connecting / disconnecting or a UI loading switched you away from Instances (putting every window
- back). The app no longer changes view by itself while you're on Instances
```

## 01.12.2026 (Rhyolite, update 67)

```diff
[RhyoliteLoader 1.37.0]
+ Instances scrolls (scroll bar on the right) when there are more than fit; a Roblox window that's partly
+ scrolled out of view is cut to the part that shows, and one scrolled fully away waits out of sight
+ Resize any instance by dragging its sides, top, bottom or corners, like a window. Sizes are kept per
+ account; "Reset sizes" goes back to the default
~ Default size fits three to a row when there's room (two or one in a narrow window)
- Long names / stats in an instance's top bar no longer push into its buttons
```

## 01.12.2026 (Rhyolite, update 66)

```diff
[RhyoliteLoader 1.36.0 + Remote Bridge 1.20]
+ Instances tiles show the display name and @username, Active (the one you're using, outlined) or Idle,
+ and live FPS, RAM and CPU, updated every second without rebuilding the tile
+ The bridge reports its live FPS every 2 seconds (FPS shows once the bridge runs in that Roblox)
- Tiles showed "Roblox" when the account's name hadn't been looked up yet; the bridge's name is used now
```

## 01.12.2026 (Rhyolite, update 65)

```diff
[RhyoliteLoader 1.35.3]
- Clicking the app (off a Roblox) flashed the Roblox windows black for a moment: the app came in front of
- them until they were raised again
~ While you're using the app or one of its Roblox windows they now stay on top, so clicking the app never
~ covers them; switching to another program puts them just under it
~ "Robloxes" is now called "Instances"
```

## 01.12.2026 (Rhyolite, update 64)

```diff
[RhyoliteLoader 1.35.2]
- Robloxes listed Roblox processes that had no window (left running in the system tray after their window
- was closed), as empty "Placing the Roblox window" tiles
~ Only Roblox with a window open (or headless ones) show there now
```

## 01.12.2026 (Rhyolite, update 63)

```diff
[RhyoliteLoader 1.35.1]
- Robloxes: the Roblox windows were lined up with their tiles but stayed behind the app (Windows doesn't
- let another program simply raise a window over the one in front), and Roblox wouldn't shrink below its
- minimum window size, so they were bigger than their tiles
~ They're now raised above the app whenever it's in front, and made borderless like Roblox's own
~ fullscreen, which has no minimum size, so each fits its tile
```

## 01.12.2026 (Rhyolite, update 62)

```diff
[RhyoliteLoader 1.35.0]
+ Robloxes (always at the top of the left bar): every open Roblox window shows inside the app as a tile,
+ sized to fit them all without scrolling. They're the real Roblox windows, so mouse, keyboard and
+ controller work as normal. While they're in the app they have no title bar or taskbar button, and they
+ move / resize with the app
+ Each tile: make it big (the others wait out of sight), or send it back to the desktop. "Back to the
+ desktop" puts them all back. Headless ones show a button to bring them back
+ Settings or notifications opening, or minimising the app, moves them out of the way; leaving the view or
+ closing the app puts every window back exactly how it was (even after a crash, on the next start)
~ The app's controller navigation pauses while a Roblox has focus in this view, so the controller only
~ drives the game
```

## 01.12.2026 (Rhyolite, update 61)

```diff
[RhyoliteLoader 1.34.2]
~ Settings window is much bigger (up to 1680 x 1080, nearly the whole app window), so Launched fits 3-4
~ accounts per row instead of 2
- Opening one card's limiter no longer stretches the other cards in its row
```

## 01.12.2026 (Rhyolite, update 60)

```diff
[RhyoliteLoader 1.34.1]
- Synthesiser theme: the white peak lines didn't sit exactly on their bars (bars and lines landed on
- half pixels) and hung far above them
~ Bars and peak caps are now lined up to whole pixels; caps are small rounded pills in the bar's own colour,
~ just above it, and fade as they drop back onto it
```

## 01.12.2026 (Rhyolite, update 59)

```diff
[RhyoliteLoader 1.34.0 + Remote Bridge 1.19]
+ Synthesiser theme (Options > App settings): spectrum bars rise from the bottom of the app in time with
+ whatever is playing on your PC (any app), over a scrolling synthwave grid that pulses with the bass.
+ The sound is only turned into bar heights (nothing recorded or stored), and only while the theme is on
+ and the app is open
+ CPU limiter: new Auto style (default). It checks Roblox's real CPU use every second and steers it to
+ your %: it lowers / raises the FPS (when the bridge runs in it) and the number of cores. Nothing is ever
+ paused, so no stutter. The card shows what it's using right now
+ Options > Game settings > Graphics (no executor needed, applies when Roblox starts): FPS cap, graphics
+ quality, textures, anti-aliasing, no grass, low detail models, plain grey sky
+ In-game graphics (Launched, with the bridge): particles, bloom / blur / colour effects, decals and
+ textures, plain materials, water waves, clouds, sound. Switching one back puts the game's own back
+ New 3D rendering off screen: starry black with slow aurora, the logo in a spinning ring, live FPS / ping
+ / memory / session time, and which account it is
- Updating the app while a Roblox was headless lost track of it, so its window couldn't be shown again.
- Headless Roblox are now remembered through restarts, and the eye button always finds the game window
```

## 01.12.2026 (Rhyolite, update 58)

```diff
[RhyoliteLoader 1.33.0 + Remote Bridge 1.18]
+ Launched cards: "Turn off 3D rendering" under CPU cleaner (needs the bridge running in that Roblox; if it
+ isn't yet, it turns off as soon as the bridge runs)
+ While 3D rendering is off (this switch, the graphics setting or headless) Roblox shows a black Rhyolite
+ screen instead of the white one; the game's own UI stays on top
+ Limiter, auto clear, CPU cleaner and 3D off are saved per Roblox account and set again by themselves
+ whenever that account's Roblox opens
- Buttons on the Launched page sometimes didn't respond: the cards were rebuilt every 1.5 s, so a click could
- land on a card that had just been replaced. Cards now only update their numbers in place
```

## 01.12.2026 (Rhyolite, update 57)

```diff
[RhyoliteLoader 1.32.0]
- CPU limiter: the slider jumped back (the page refresh put back the last applied value) and a 10% cap
- stuttered (Windows' hard cap pauses Roblox whenever it goes over)
+ Limits apply as you change them (no Apply button) and stay put through refreshes; CPU slider in 1% steps
+ Limit style: Smooth (default: gives Roblox only as many cores as the % allows, nothing paused, no stutter)
+ or Strict (the exact hard cap)
+ Cores: pick which CPU cores Roblox may use (or All)
+ Priority: Low, Below, Normal, Above, High
```

## 01.12.2026 (Rhyolite, update 56)

```diff
[RhyoliteLoader 1.31.1]
~ Settings have much less text: the long notes under sections are gone and switch descriptions are a few words
~ (or none); the Discord privacy tip is a tooltip on its status line
```

## 01.12.2026 (Rhyolite, update 55)

```diff
[RhyoliteLoader 1.31.0 + Remote Bridge 1.17]
+ Headless client (Options > Game settings): games you launch run hidden: window hidden, idle priority in
+ Windows' power-saving mode, RAM trimmed every 30 s; with the bridge running in it: 3D rendering off, 5 FPS,
+ lowest graphics, no sound. Launched shows it as headless; the eye button shows / hides any Roblox's window
+ Launched cards: Auto clear RAM: every 5 s to 10 min, down to a target (e.g. 200 MB) or as low as it goes;
+ a RAM limit you set comes back straight after each clear. Shows the last result
+ Launched cards: CPU cleaner: power-saving mode and below-normal priority for that Roblox
```

## 01.12.2026 (Rhyolite, update 54)

```diff
[RhyoliteLoader 1.30.0]
- The loading screen's title bar showed under Roblox's (two title bars). In a window it now covers all of
- Roblox's window, its title bar lying exactly over Roblox's; in fullscreen its title bar is cut off
~ Closing the loading screen with its X counts as Skip
```

## 01.12.2026 (Rhyolite, update 53)

```diff
[Remote Bridge 1.16 + RhyoliteLoader 1.29.0]
- In-game loading screen: the game's art didn't fill wide screens; it now fills the whole screen
- RhyoliteLoader's loading screen (smooth: it runs outside Roblox) lifted too early when the bridge's in-game
- screen was showing (that screen looked "loaded" to it). It now waits until the bridge says the game has
- finished loading, so Roblox's freezes while it loads stay hidden behind the smooth one
```

## 01.12.2026 (Rhyolite, update 52)

```diff
[Remote Bridge 1.15 + RhyoliteLoader 1.28.0]
+ New in-game loading screen: the game's art softly blurred behind, a glass card with the game's icon in a
+ spinning ring, its name and creator, a shining progress bar, steps (Joining, Loading, Character, Ready),
+ floating particles, tips and Skip. Animations run in the engine (tweens), progress 10 times a second,
+ so it doesn't slow loading down
- Live views: big UIs were cut off (only the first 1500 parts were sent, see-through layout frames included).
- Now only parts that draw something are sent, up to 3000
- Live views: circles over tab names: icons Roblox won't give a picture for were drawn as solid circles, and
- text ignored its padding. Icons are now left out (toggle tracks / knobs still drawn) and text sits in its padding
- Live views: clicks in UIs made of separate pieces (title bar / side bar) landed in the wrong place
```

## 01.12.2026 (Rhyolite, update 51)

```diff
[Remote Bridge 1.14 + RhyoliteLoader 1.27.0]
- Live views (and loaded UIs in OffLoad tabs) in the app were laggy and slow to react to clicks: the whole UI
- (up to 1500 parts) was rebuilt, encoded and sent every update, up to 30 times a second after a click
+ Only the parts that changed are sent, and drawn; the drawing order only when it changes
+ Each part's children are looked at once per update instead of five separate searches
+ After a click, a few quick updates show what it did (instead of 2 seconds of full-speed updates)
+ Big UIs are updated less often by themselves if a snapshot takes long, so the game keeps its frame rate
+ The app draws live views at most once per screen frame
```

## 01.12.2026 (Rhyolite, update 50)

```diff
[RhyoliteLoader 1.26.1]
- The Windows title bar was Edge's light blue. It's now the app's own background colour, and changes with the theme
```

## 01.12.2026 (Rhyolite, update 49)

```diff
[RhyoliteLoader 1.26.0]
+ Script editor (the notepad icon next to the bell): write Luau and press Execute (Ctrl+Enter / F5) to run it on
+ the linked device you pick (this PC, a phone, another computer)
+ VS Code style: colours, line numbers, current line, auto-indent, "end" added after then / do / function,
+ end / else line up by themselves, bracket and quote pairs, Ctrl+/ comments, Tab / Shift+Tab indent,
+ suggestions (Roblox globals, services in GetService, methods after ":", math. / string. / task. ...)
+ Problems: a quick check while typing (missing end / then / do / brackets, != && || !, = in an if), then Roblox's
+ own Luau compiler on the device for the exact error; red squiggles, the line number goes red, click to jump
+ Output: print / warn from the script, the time it took, and errors while running (with the line)
+ Several scripts in tabs (double-click to rename), Open / Save .lua files; everything saves by itself
- Removed the optional Discord Application ID box (RhyoliteLoader's own Discord app is always used)

[Remote Bridge 1.13]
+ Checks and runs code from the script editor, and sends its print / warn output back
```

## 01.12.2026 (Rhyolite, update 48)

```diff
[RhyoliteLoader 1.25.0]
- Discord Rich Presence never showed on Windows: the app waited for Discord's messages while sending, and on
- Windows that blocks the send. Now it sends, then reads Discord's answer
+ If Discord turns the status down, the reason shows in the app and it's sent again without pictures
+ Clear status line (green when connected) and a tip for Discord's "Share my activity" setting
```

## 01.12.2026 (Rhyolite, update 47)

```diff
[RhyoliteLoader 1.24.0]
+ Rich Presence works for everyone straight away with RhyoliteLoader's own Discord app (no Application ID to
+ paste; your own is optional). Switch it on in Options > App settings
+ Shows what you're doing in the app: "Using Rhyolite", "Browsing Games", "Looking at a game (name)",
+ "Managing Groups", "Checking Launched", "Changing Settings", "Changing player settings",
+ "Editing OffLoad (name of the UI loaded there)"
+ While playing: "Playing <game>" with that activity and the executor underneath, e.g.
+ "Editing OffLoad (Tap Sim Reborn) · Wave". The game comes from the bridge when it's connected (phones too)
```

## 01.12.2026 (Rhyolite, update 46)

```diff
[RhyoliteLoader 1.23.0]
+ Discord Rich Presence (Options > App settings): "Playing <game>" with the game's icon, creator, time played and
+ a "View game" button; in Roblox Studio "Editing <place>" with "Viewing script <name>", "Editing <instance>
+ (<class>)" or "Play testing". Each part can be switched off, including script and instance names
+ Uses your own Discord Application ID (steps in the app) and the Discord app on this PC; no Discord login
+ Rhyolite Presence Studio plugin (installed from the app, only when you press Install): tells the app the place,
+ the open script, the selection and play testing, and sends them only to RhyoliteLoader on this PC
```

## 01.12.2026 (Rhyolite, update 45)

```diff
[RhyoliteLoader 1.22.0]
- The loading screen's own title bar stuck out above Roblox. It's now cut to exactly Roblox's game area, and
- Roblox's title bar stays usable
- When a game moved you to another server while loading, the loading screen ended ("Left the game") and didn't
- come back for the new server. A server move or teleport now carries on the same loading screen
~ Between joins the loading window is parked off screen instead of hidden, so it always comes back
```

## 01.12.2026 (Rhyolite, update 44)

```diff
[RhyoliteLoader 1.21.0]
- The loading screen ended as soon as Roblox started joining (the log line it waited for is written at the start
- of joining, not the end), so Roblox's own loading screen showed after it
+ Now it waits until Roblox's loading screen has gone: it looks at Roblox's window behind it and lifts once the
+ game shows (Roblox's menu buttons appear at the top), or when the bridge says the game has loaded.
+ If neither can tell, it gives up after 3 minutes

[Remote Bridge 1.12]
+ Tells RhyoliteLoader when the game has finished loading
```

## 01.12.2026 (Rhyolite, update 43)

```diff
[RhyoliteLoader 1.20.0]
~ "Replace Roblox's loading screen" is on by default (it was off, so only the bridge's in-game screen showed)
+ The loading window is found by its process too, not only its title
+ RhyoliteLoader\cover.log records what the loading screen did, to find out why if it doesn't show
```

## 01.12.2026 (Rhyolite, update 42)

```diff
[RhyoliteLoader 1.19.0]
+ The loading screen goes up the moment you press Launch ("Starting Roblox"), before Roblox has opened, and
+ moves onto Roblox's window as soon as it appears. Also shows when Roblox is started from the website
~ Before Roblox has a window it shows where Roblox's window was last time (or the middle of the screen)
```

## 01.12.2026 (Rhyolite, update 41)

```diff
[RhyoliteLoader 1.18.0]
+ Loading screen: while Roblox joins a game (or teleports), the Rhyolite loading screen covers Roblox's one:
+ the game's picture (blurred) or your own image, the game's icon, name and creator, a progress bar and Skip.
+ It follows Roblox's window, goes away when the game has loaded, and needs no executor
+ Close Roblox fully when its window is closed (no system tray): turns off Roblox's own tray setting when it can
+ find it, and while RhyoliteLoader is open, a Roblox hidden to the tray is closed a few seconds later
~ Options is now four pages: Game settings, Account settings, Device linking, App settings
~ Devices moved to Options > Device linking

[Remote Bridge 1.12]
~ The in-game loading screen also hides Roblox's newer loading screen
```

## 01.12.2026 (Rhyolite, update 40)

```diff
[fixes]
- UI Loader: parts of some loaded UIs (a title bar or side bar built next to the window rather than inside it)
- were drawn outside the OffLoad box. Those parts now come into the box with the window, keep their places,
- and are included in SplitToTabs, the controller and the app's live view

[RhyoliteLoader 1.17.0]
+ Options > Launch settings: render mode (Automatic, DirectX 11, Vulkan, OpenGL), launch in fullscreen, and
+ exclusive fullscreen with Alt+Enter. Written to Roblox's settings (and Bloxstrap / Fishstrap) before each launch
+ Rhyolite loading screen in Roblox: replaces Roblox's loading screen with the Rhyolite logo, the game's name and
+ icon, and a progress bar, when the bridge runs from autoexec. On / off in Options
+ Devices page: every connected Roblox with what it's on (Windows PC, Mac, iPhone / iPad, Android), and which
+ one the app controls. A second Roblox no longer kicks the first off; pick one with "Show this one"
+ Phones and other computers on the same Wi-Fi can connect with a pairing code (off by default)

[Remote Bridge 1.12]
+ Sends what device it's on; the loading screen; switches cleanly when the app picks another device
```

## 01.12.2026 (Rhyolite, update 39)

```diff
[fixes]
- SplitToTabs: toggles like Auto Tap switched straight back off and didn't change the loaded UI (the row's hover
- effect was pressed instead of the switch). Real buttons come first now, and each switch is checked: if the loaded
- UI's toggle didn't change, the next way of pressing it is tried, and the one that works is remembered
+ SplitToTabs: sliders in the loaded UI (e.g. Taps per second) become Rhyolite sliders. Their range is found by
+ moving them to each end and back once; set by typing in their number box or pressing the bar at that spot
- SplitToTabs: buttons with nothing connected (a title like "Tap Sim Reborn") are left out
- SplitToTabs: tabs whose pages sit inside an extra frame weren't found, so everything ended up in one tab
```

## 01.12.2026 (Rhyolite, update 38)

```diff
~ SplitToTabs adds a Rhyolite tab for each of the loaded UI's tabs (Farm, Pets, Quests...), with its icon when it can;
~ each section of that tab is its own collapsible groupbox, laid out left and right like the rest of the UI
+ Finds which page each tab shows by pressing the loaded UI's tab buttons once (then goes back to the tab it was on);
+ only tab-like buttons outside the pages are pressed, and it stops if they don't switch pages
- The loaded UI's tab list and window title no longer turn into buttons
+ Rebuilding or closing removes the split tabs; errors show as a notification
```

## 01.12.2026 (Rhyolite, update 37)

```diff
[fixes]
- SplitToTabs: toggles whose whole row is the button came out as buttons (the switch inside wasn't checked)
- SplitToTabs: section headers ("Hatching", "Team"...) came out as toggles; they're skipped now
+ SplitToTabs: dropdowns the library doesn't expose are found from the layout (a header followed by a list of
+ options) and become one Rhyolite dropdown; its value is read from the header, e.g. "Rebirth button (Best affordable)"
```

## 01.12.2026 (Rhyolite, update 36)

```diff
~ SplitToTabs now makes matching Rhyolite controls, not just buttons: toggles, sliders, dropdowns and text boxes
~ that control the loaded UI's own ones and stay in sync both ways (changes in either show in the other).
+ Uses the loaded library's own element objects when it can find them (exact values, works while hidden, e.g.
+ Rayfield); otherwise reads switches from the UI, fills text boxes directly, and makes buttons for the rest
+ Split controls also show and work in RhyoliteLoader's OffLoad tab; they're never saved into configs
```

## 01.12.2026 (Rhyolite, update 35)

```diff
+ UI Loader: SplitToTabs button in OffLoad tabs. Finds the loaded UI's buttons and adds Rhyolite buttons that press
+ them, one groupbox per page of the loaded UI ("Split · Farm"...). Works while hidden; press again to rebuild.
+ RhyoliteLoader 1.16.0: Clear RAM button on each Launched card (moves that Roblox's memory out of RAM; it keeps
+ running and takes back what it needs)
+ New launch screen: the game's art blurred behind it, a glowing ring around the icon, steps that tick off
+ (Opening Roblox, Starting up, Joining game), a progress bar and a timer
```

## 01.12.2026 (Rhyolite, update 34)

```diff
+ RhyoliteLoader 1.15.0: Launched cards show the game each account is playing (icon + name, click to open it)
+ Fly on the Player page: toggle, speed, keyboard and controller binds (Space / A up, Ctrl / B down)
+ Notifications (bell left of "In game"): new versions show there; press Update to download (0-100%) and restart
+ New loading screen: moving glow, sparks, orbiting logo, letters, and a progress bar for the real startup steps
[fixes]
- Graphics switches showed off when the bridge hadn't sent them yet
+ Bridge 1.11: fly
```

## 01.12.2026 (Rhyolite, update 33)

```diff
+ RhyoliteLoader 1.14.0: controller support in the app. D-pad moves a highlight box, A selects, B goes back,
+ LB / RB switch tabs, Start opens Settings, right stick scrolls; Cursor mode: LB + RB shows a pointer for the left stick.
+ Options -> Controller: Cursor / Square mode and cursor speed. Works in live views too.
+ Controller binds for walk speed up / down, jump power up / down and noclip (one button, or a combo like LB + D-Pad Up)
+ Bridge 1.10: runs the controller binds in Roblox and saves them with the keyboard binds
```

## 01.12.2026 (Rhyolite, update 32)

```diff
+ RhyoliteLoader 1.13.0: only one at a time; opening the exe again brings the open window to the front
[fixes]
- Updates could be missed for a few minutes after release (GitHub caches its raw files); the updater now
- reads the update from the newest commit, so it's found straight away
```

## 01.12.2026 (Rhyolite, update 31)

```diff
+ RhyoliteLoader 1.12.0: Launched shows the account (display name, @username, avatar) for every Roblox window,
+ including ones not opened from the app; matched from the log Roblox writes for each window (only the user ID is read)
[fixes]
- RAM limit now trims Roblox down to the limit straight away instead of gradually
```

## 01.12.2026 (Rhyolite, update 30)

```diff
+ RhyoliteLoader 1.11.0: animated Rhyolite loading screen when the app opens, and a launching screen when you launch a game
+ Launched tab (replaces Accounts): every running Roblox with uptime, RAM and CPU; end one, or limit its RAM / CPU
+ Graphics for the bridge's game: FPS cap, graphics quality, view distance, shadows, 3D rendering on / off (saved)
+ Options: app themes (Match loaded UI, Rhyolite, Emerald, Midnight, Ocean, Crimson, animated SirMeme) and custom colours
+ Bridge 1.9: sends your user ID (avatar on the Launched card) and applies the graphics settings
```

## 01.12.2026 (Rhyolite, update 29)

```diff
+ RhyoliteLoader 1.10.0: a Settings panel (gear, top right) with Games, Groups, Accounts and Options
+ Games: browse / search Roblox games (icons, players, like %), a details page with Copy place ID -> Groups and Launch
+ Groups: save games you launch often; a launch target (place ID / link + optional job ID)
+ Close Roblox button (ends all Roblox processes); Launch opens a game as the signed-in account via Roblox's own deep link
+ No account tokens are stored or used: Accounts is an explainer pointing to Roblox's switcher / separate Windows profiles
+ Saved games and target are kept in a file on your PC only (%LOCALAPPDATA%\RhyoliteLoader)
```

## 01.12.2026 (Rhyolite, update 28)

```diff
+ RhyoliteLoader 1.9.0 / bridge 1.8: keybinds for walk speed up / down, jump power up / down and noclip,
+ with step sizes; set them on the Player page. They run in Roblox, so they work with the app minimised or closed.
+ Player settings (keys, steps, chosen speed / jump) save to the executor workspace and load next time.
```

## 01.12.2026 (Rhyolite, update 27)

```diff
[fixes]
- After RhyoliteLoader updated itself, an open window kept the old page (new features missing until reloaded)
+ 1.8.1: the window reloads itself after an update, and the page is never cached
```

## 01.12.2026 (Rhyolite, update 26)

```diff
[fixes]
- RhyoliteLoader only checked for updates when it started, so a copy left running never updated
+ RhyoliteLoader 1.8.0 checks every 10 minutes, when you open the exe again, and from
+ "check for updates" in the footer
```

## 01.12.2026 (Rhyolite, update 25)

```diff
+ RhyoliteLoader 1.7.0 / bridge 1.7: click your name (top right) for a Player page:
+ walk speed, jump power, noclip, and Reset to normal. Kept on through respawns.
```

## 01.12.2026 (Rhyolite, update 24)

```diff
+ RhyoliteLoader 1.6.0: the app's OffLoad tabs show the loaded UI inside their groupbox (live, clickable),
+ like in game; the separate live view is still there
+ Images Roblox won't hand out (toggle tracks, knobs, pills) are drawn as coloured rounded shapes
+ Ctrl+click a part of a live view to see what it's made of (with a Copy button)
+ Bridge 1.6: shows its version in the app's footer
```

## 01.12.2026 (Rhyolite, update 23)

```diff
[fixes]
- UI Loader: "The loaded UI was closed" on the first try with scripts that rebuild or move their window
- while starting up; it now waits longer for the window to settle, moves it back if the script moves it,
- and finds the new window if the old one is replaced
- Live view: fading overlays (UIGradient transparency, CanvasGroup) were drawn solid, hiding toggles
+ Live view draws scrollbars; RhyoliteLoader 1.5.0
```

## 01.12.2026 (Rhyolite, update 22)

```diff
[fixes]
- Live view: clicking toggles / buttons did nothing (now their click handlers are fired directly, so it
- works with Roblox in the background); the virtual mouse is only used for sliders and dragging
- Live view: text and sizes wrong in UIs that use UIScale (e.g. Rayfield)
- Live view: toggles / boxes drawn with 9-slice images had no colour; tinted icons showed untinted
+ RhyoliteLoader 1.4.0: draws 9-slice images as rounded shapes, tinted icons, truncated text
```

## 01.12.2026 (Rhyolite, update 21)

```diff
[fixes]
- UI Loader: OffLoad tabs could be blank in game. Saved groupbox positions are matched by name and every
- OffLoad box is "Loaded UI", so an old saved position moved it into the hidden column / another tab
+ RhyoliteLoader 1.3.0: live view fills the whole window (the loaded UI's own tabs are on its left)
+ Live view updates much faster while you use it and only redraws what changed
```

## 01.12.2026 (Rhyolite, update 20)

```diff
[fixes]
- UI Loader: loaded UIs could be invisible in their OffLoad tab (drawn under Rhyolite's backgrounds)
- UI Loader: loaded UIs got cut off (shrinking them broke libraries that size sections from their content)
- RhyoliteLoader live view: clicks did nothing when the UI wasn't really on screen
~ UI Loader: the loaded window now stays in its own ScreenGui, drawn just above Rhyolite and clipped to
~ its groupbox, at full size with scrollbars; "Shrink to fit" button to make it smaller (may cut some UIs)
+ Controller cursor and highlight live in their own top ScreenGui, above loaded UIs
+ Library:LoadExternalUI accepts a function as well as a loadstring
```

## 01.12.2026 (Rhyolite, update 19)

```diff
+ RhyoliteLoader 1.2.0: UIs in OffLoad tabs show in the app; non-Rhyolite ones as a clickable live view
+ Library.LoadedUIs: UIs embedded by the UI Loader
```

## 01.12.2026 (Rhyolite, update 18)

```diff
+ RhyoliteLoader 1.1.0 updates itself from GitHub (loader/version.json + loader/dist/RhyoliteLoader.exe)
+ Version shown in the loader's footer; "Updating..." notice while it swaps
```

## 01.12.2026 (Rhyolite, update 17)

```diff
+ Rhyolite logo: README, docs (header + favicon), RhyoliteLoader (window, loader screen, exe icon)
```

## 30.11.2026 (Rhyolite, update 16)

```diff
+ RhyoliteLoader.exe (loader/): desktop window that mirrors a Rhyolite UI, for a second monitor
+ addons/RemoteBridge.lua: links the executor to RhyoliteLoader (runs pasted loadstrings, syncs values both ways)
+ Library.WindowTitle, getgenv().RhyoliteLibraries, Tab.IconName (used by the bridge)
```

## 30.11.2026 (Rhyolite, update 15)

```diff
[fixes]
- UI Loader: loaded UIs shrank a little every time they moved and could vanish after Put back
- UI Loader: popped-out UIs looked dark (the floating window had a solid background behind them)
+ Popped-out UIs open beside the main window and have a see-through body
+ Controller works in loaded UIs: with the cursor, A presses / holds a virtual mouse (toggles, sliders, dropdowns);
+ in Square mode their buttons and text boxes join the D-pad navigation
```

## 30.11.2026 (Rhyolite, update 14)

```diff
~ UI Loader Pop out: the loaded UI floats in its own draggable window instead of going back to its old spot
+ Drag a popped-out UI back onto the main window (or press Put back) to dock it into its OffLoad tab again
```

## 30.11.2026 (Rhyolite, update 13)

```diff
+ UI Loader in Settings: paste a loadstring, its UI opens inside a new OffLoad tab with a loading bar, scaled to fit
+ Pop out / Close buttons for loaded UIs
+ Library:LoadExternalUI(Source, Options), Library:CreateUILoader(Groupbox)
```

## 30.11.2026 (Rhyolite, update 12)

```diff
+ SirMeme theme: Sir Meme logo background with small logos floating up the window
+ Library:SetFloatingImage(Image, Options) for animated floating images (any theme can use FloatingImage)
+ Themes can set BackgroundScaleType ("Stretch", "Fit", "Crop")
+ Images that fail to load by rbxassetid (e.g. Decal IDs) fall back to the asset thumbnail
[fixes]
- Theme background images did nothing unless the window was created with a BackgroundImage
```

## 30.11.2026 (Rhyolite)

```diff
~ Renamed to Rhyolite: repo is now PollutedHub/Rhyolite (old ObsidianLiquid URLs redirect)
```

## 30.11.2026 (ObsidianLiquid, update 11)

```diff
[fixes]
- Controller cursor clicked slightly above where it was drawn, so window dragging missed the title bar
- Dropdown lists / colour pickers were see-through with Liquid Glass; pop-up menus are solid now
- Changing UI Scale re-opened collapsed groupboxes (all groupboxes shared one open/closed flag)
+ Collapsible sections open / close with the controller
```

## 30.11.2026 (ObsidianLiquid, update 10)

```diff
+ Window:SetChatboxEnabled(bool), Window:OpenChat(), Window:CloseChat()
+ docs/index.html: documentation for everything new
[changes]
~ Liquid Glass is the default: on when the window is created (WindowInfo.LiquidGlass = false to opt out)
~ Theme Manager uses Liquid Glass when no default theme is saved
[fixes]
- Glass "boxes" overlapping under the player card and on the chatbox bars: backgrounds are now
-   built from seam-free pieces (Library:CreateRoundedPanel), sidebar glass runs to the window corner
```

## 30.11.2026 (ObsidianLiquid, update 9)

```diff
[features]
+ Settings > Controller > Controller mode: Cursor (L1 + R1 pointer) or Square (D-pad moves a highlight box)
+ Chatbox buttons work with the controller: X (close), mail, settings, send, accept/deny invites,
+   reply / heart / translate, avatar toggle, context menu items; A on the message box opens the keyboard
+ Library:SetGamepadMode("Cursor" | "Square")
```

## 30.11.2026 (ObsidianLiquid, update 8)

```diff
[features]
+ Controller cursor can drag windows (hold A on the title bar) and resize them (hold A on the corner)
+ Collapsible groupboxes open / close with the controller
+ Settings > Controller: change the button for Open/close menu, Click, Back, Previous tab, Next tab
+   (saved to <Folder>/controller.json; Library:SetGamepadBind(Action, KeyCode) from code)
+ Player card: "Tabbed out · 2m 13s" while the Roblox window isn't focused
+ Uptime today: counts only while Online, resets at midnight, shown on the card and profile page
```

## 30.11.2026 (ObsidianLiquid, update 7)

```diff
[features]
+ Controller cursor: L1 + R1 together turns it on/off (left stick moves, A clicks,
+   hold A on a slider and move to drag, right stick scrolls, B turns it off)
~ L1 / R1 alone switch tabs on release (so the combo doesn't also switch tabs)
- Roblox's own gamepad cursor circle is hidden while the menu is used with a controller
```

## 30.11.2026 (ObsidianLiquid, update 6)

```diff
[features]
+ Controller support: D-pad moves, A/Cross presses, B clears, left/right adjusts sliders,
+   L1/R1 switch tabs, Select/Share/View opens/closes the menu
+   (WindowInfo.GamepadSupport = false to turn off, WindowInfo.GamepadToggleKey to change/false)
+ Visible draggable scrollbars on the tab columns
+ Search looks through every tab by default (WindowInfo.GlobalSearch = false for the old way)
[changes]
~ Picking Liquid Glass keeps your current colours (and restores them next load if it's the default)
~ Toggle / checkbox / button text shrinks to fit instead of running into the switch
- "Remaining time" removed from the profile page (add it back with Window:SetProfileField)
[fixes]
- Search no longer errors on symbols like ( [ % (plain text match)
```

## 30.11.2026 (ObsidianLiquid, update 5)

```diff
[features]
+ Tab buttons grow a little on hover / select, rounded glass highlight
+ Selected tab opacity + Watermark opacity sliders (Liquid Glass)
+ Watermark / draggable labels are glass with background blur
+ Profile page: click the player card -> avatar, "Welcome to <title>, @name", Method, Executions, Remaining time
+ Window:GetProfileTab(), Window:ShowProfile(), Window:SetProfileField(name, value | function)
```

## 30.11.2026 (ObsidianLiquid, update 4)

```diff
[features]
+ Search bar is glass; new theme colours SearchColor / SearchTextColor
+ Chatbox top + bottom bars are glass; new theme colours ChatTopBarColor / ChatBottomBarColor / ChatTextColor
+ Sidebar glass layer with its own Sidebar opacity slider
~ Default opacity: window 90, groupbox 80, sidebar 100
[fixes]
- Library:SetBackgroundImage missing (Theme Manager error on every theme apply)
+ Runs in Roblox Studio (studio/Install.lua)
```

## 30.11.2026 (ObsidianLiquid, update 3)

```diff
[fixes]
- Background blur rebuilt with the Fluent acrylic technique (part 0.001 studs from the camera,
-   other DepthOfField effects paused while the UI is open)
- Outlines are no longer forced white; they follow the Outline color picker again
- Warning boxes are glass cards now (red warnings become red-tinted glass), shadow outline hidden
```

## 30.11.2026 (ObsidianLiquid, update 2)

```diff
[fixes]
- Liquid Glass showed a solid black window: the window, content area and bottom bar were never made see-through
- Background blur never showed (wrong DepthOfField focus settings)
[features]
+ Window opacity / Groupbox opacity sliders in the Theme Manager while Liquid Glass is selected
+ Library:SetGlassOpacity(window, groupbox), Library:SetGlassRole(frame, "Window" | "Card" | "Clear")
+ Player card at the bottom of the sidebar: avatar, @username, Online / Sleep / Offline
```

## 30.11.2026 (ObsidianLiquid)

```diff
[features]
+ Liquid Glass theme (Theme Manager) - iOS dark glass: translucent panels, top-down sheen,
+   bright specular rim on outlines, background blur behind the window and the chat
+ Library:SetGlass(enabled), Library.GlassBlurSize
+ WindowInfo.Chatbox = false to skip the chatbox
[changes]
~ Chatbox moved out of Library.lua into addons/Chatbox.lua (loaded by CreateWindow)
~ Library.RepoURL / getgenv().ObsidianChatboxURL control where the chatbox is loaded from
[fixes]
- Glass rim stroke was never parented (never showed) and the sheen was re-added every toggle
- Chatbox: mobile taps on Reply / Heart / Bin also toggled the action bar
- Chatbox: ChatSettings / MailOpen / SettingsOpen / SettingsPanel were read before being declared
[mobile]
~ Chat window sizes itself to fit the screen; mail panel opens over the chat instead of off-screen
~ Bigger resize handle on touch; touchscreen laptops keep the desktop layout
```

## 21.04.2026

```diff
[features]
+ SaveManager:SetLoadingOrder(enabled: boolean, order: { })
```

## 05.04.2026

```diff
[features]
+ Library.Scheme.DestructiveColor
+ Library:CreateLoading(LoadingInfo)
~ Read documentation at http://docs.mspaint.cc/obsidian/core/library/loading
```

## 03.04.2026

```diff
[features]
+ Tab:SetVisible()
```

## 28.03.2026

```diff
[features]
+ Dropdown.FormatListValue(Value)
  - Randomized formatting will not be preserved as the function is called every time the context menu is rebuilt
```

## 24.03.2026

```diff
[features]
+ Input.VerifyValue(NewValue: string): boolean
+ Input.ClearTextOnBlur
+ KeyPicker.Blacklisted, KeyPicker.BlacklistedModifiers
+ KeyPicker.Whitelisted, KeyPicker.WhitelistedModifiers

[changes]
+ CornerRadius now applies to more elements
+ Height of the slider increased by 1px
```

## 17.03.2026

```diff
[features]
+ Window:SetCornerRadius(Radius: number)

[fixes]
+ Fixed Window:SetFooter not changing the label text
+ Fixed footer background not properly resizing
+ Fixed Tab buttons not respecting corner radius
```

## 16.01.2026

```diff
[features]
+ Library:ResetCursorIcon()
+ Library:ChangeCursorIcon(ImageId: string)
+ Library:ChangeCursorIconSize(Size: UDim2)
```

## 30.12.2025

```diff
[breaking changes]
! Library.Scheme:
  .Red -> .RedColor
  .Dark -> .DarkColor
  .White -> .WhiteColor
! WindowInfo.Compact -> WindowInfo.SidebarCompacted
! WindowInfo.SidebarMinWidth -> WindowInfo.MinSidebarWidth
! WindowInfo.MinContentWidth -> WindowInfo.MinContainerWidth
- WindowInfo.SidebarCollapseThreshold
- WindowInfo.SidebarHighlightCallback function
- WindowInfo.InitialSidebarWidth
- WindowInfo.InitialSidebarScale

[fixes]
+ Fixed DPI Scaling

[features]
+ WindowInfo.DisableCompactingSnap
  -> WindowInfo.CompactWidthActivation

[changes]
+ WindowInfo.SidebarCompactWidth default value (54) to new value (48)
+ Library:SetWatermark is deprecated due to Library:AddDraggableLabel having the same functionality
```

## 18.12.2025

```diff
+ Patched static key bypass inside Key Box
    * The AddKeyBox function now only takes the callback function
    * The callback function only returns the provided key, you need to implement your own handler inside the callback
```

## 09.11.2025

```diff
+ Added Library.ImageManager (https://docs.mspaint.cc/obsidian/core/library#custom-asset-icons)
```

## 02.11.2025

```diff
+ Warning Box now follows the UI style of Obsidian (rounded corners with outlines)
+ Watermark now correctly resizes itself with new line characters
```

## 01.11.2025

```diff
+ The ignored indexes (SaveManager.SetIgnoreIndexes) are no longer applied when you load a configuration that contains them
```

## 5.10.2025

```diff
+ Added support for modifier keys in KeyPicker (for example: LCtrl + E)
+ Fixed DoClick not calling the correct callbacks
```

## 17.09.2025

```diff
+ Added support for custom icons (rbxasset, rbxassetid, rbxthumb, getcustomasset) for Tabs and Groupboxes
```

## 14.09.2025

```diff
+ Added `Press` mode to `KeyPicker`
```

## 19.08.2025

```diff
+ Fixed `KeyPicker` in Toggle mode not working properly when Key is nil
```

### 12.08.2025

```diff
+ Fixed `Tab:UpdateWarningBox()` not resizing properly
```

### 10.08.2025

```diff
+ Added a LockSize option `Tab:UpdateWarningBox()` to set the maximum size of the warning box to 3.25 size of the Tab Container (optional)
+ Added support for mouse button 3 (middle click)
```

### 17.07.2025

```diff
+ Added Description parameter to `Window:AddTab()` method to set a description for the tab
+ Updated `Window:AddTab()` method to accept a table with Name, Icon, and Description or a table with Name, Icon (optional), and Description (optional)
+ Updated `Library:CreateWindow()`'s WindowInfo parameter to include a `DisableSearch` option to disable the search box in the window
```

### 15.07.2025

```diff
+ Added watermark support to the library
+ Added `Library:SetWatermarkVisibility()` method to toggle the visibility of the watermark
+ Added `Library:SetWatermark()` method to set the watermark text
```

### 14.07.2025

```diff
+ Added `AddImage` component
```

### 13.07.2025

```diff
+ Updated lucide icons to the latest version
+ Changed lucide icons to be using `getcustomasset` to bypass ContentProvider detections
+ Added `AddViewport` component
```

### 12.07.2025

```diff
+ Added `ThemeManager:SetDefaultTheme()` method to set the default theme for the library
+ Improved `Library:SafeCallback()` to handle errors correctly and return everything correctly (previously it would only return the first return value)
+ Added `BackgroundImage` parameter to `Window` constructor to set a background image for the window
```

### 02.07.2025

```diff
+ Added dropdown support for `AddDependencyBox` and `AddDependencyGroupBox`
```

### 15.06.2025

```diff
+ Fixed Obsidian's `Library:Validate()` function to ignore arrays (setting modes option on AddKeyPicker would fail previously)
```

### 04.06.2025

```diff
+ Added Notify.Persist and Notify:Destroy() methods to make persistent notifications easier to manage
+ Added Icon parameter to Groupbox constructor that matches the accent color.
```

### 17.05.2025

```diff
+ Added a new `AddDependencyBox` and `AddDependencyGroupBox` methods to the `Groupbox` class
```

### 18.01.2024

```diff
+ Added a Hover Animation to Buttons
+ Added Risky to Buttons
+ Changed Toggle's Checkbox to Switch (Checkbox is still possible with AddCheckbox)
+ Dropdown disabled values moved to the bottom
+ Fixed DPI Scale issues (Title Wrapping, Slider Fill Bar and Dropdown Menu Size)
```
