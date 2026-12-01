# RhyoliteLoader

A desktop window for Rhyolite UIs: put your script's UI on a second monitor, with every
toggle, slider and dropdown linked to the game both ways.

## Use it

1. Download it for your system and open it. Its window opens (it uses Edge / Chrome / Brave / Chromium in app mode, so no install):
   - **Windows**: [RhyoliteLoader.exe](https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader.exe)
   - **macOS**: [Apple Silicon (M1 and newer)](https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader-macOS-AppleSilicon.zip) or [Intel](https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader-macOS-Intel.zip). Unzip, move **RhyoliteLoader.app** to Applications. It isn't signed by Apple, so the first time run this once in Terminal, then open it normally:
     ```sh
     xattr -cr /Applications/RhyoliteLoader.app
     ```
   - **Linux** (any distro): [x64](https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader-Linux-x64.tar.gz) or [ARM64](https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader-Linux-ARM64.tar.gz). Unpack it somewhere to keep (e.g. `~/Applications`) and run `./RhyoliteLoader`; it adds itself to your app menu. Roblox on Linux is [Sober](https://sober.vinegarhq.org) (games launch in it).

   On macOS and Linux, a few things Windows allows aren't possible, so the app doesn't show them: Roblox
   windows inside the app (**Instances**), the app's loading screen over Roblox, headless, and RAM limits /
   clearing. CPU limits (Auto uses the bridge's FPS cap), priority, cores (Linux), graphics settings,
   Discord, notifications and everything else work. The **Synthesiser** theme hears what's playing on
   Linux (PulseAudio / PipeWire); on macOS its bars just move gently.
2. In your executor, run the bridge once (or put it in your autoexec folder):
   ```lua
   loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/RemoteBridge.lua"))()
   ```
   The dot in the top right turns green when Roblox is connected.
3. Paste a loadstring for a Rhyolite (or Obsidian) UI into **Load a UI** and press **Load**.
   It runs in Roblox through your executor and its UI appears in the window.

UIs you load in the executor yourself show up too, and so do UIs in **OffLoad** tabs (the in-game UI Loader):
Rhyolite / Obsidian ones with all their controls, and any other UI library as a **live view**: a copy
drawn from its frames, where clicks, typing and scrolling go to the real UI. Dragging (sliders) in a live
view needs its OffLoad tab open in Roblox; buttons work either way. Sprite-sheet icons aren't shown yet. If more than one is loaded, pick one at the top.
The **notepad** icon (next to the bell) opens the **script editor**: write Luau with VS Code style colours, suggestions and error checking (Roblox's own compiler on the device), pick a linked device and press **Execute**; print / warn output comes back. **In game** shows / hides the UI inside Roblox. Click your name (top right) for the **Player** page: walk speed, jump power and noclip. The **gear** opens Settings: browse Roblox **Games**, save **Groups**, **Launch** a game as the signed-in account, and **Close Roblox**. **Launched** shows each running Roblox (uptime, RAM, CPU) with end and RAM / CPU limit buttons, plus graphics options (FPS cap, quality, view distance, shadows, 3D rendering). **Options** has four pages. **Game settings**: render mode (DirectX 11, Vulkan or OpenGL), launch in fullscreen, exclusive fullscreen with Alt+Enter, close Roblox fully instead of leaving it in the system tray, a headless client (launches run hidden and draw nothing, at low CPU / RAM), and the loading screen (the Rhyolite one covers Roblox's while it joins a game, with the game's picture or your own image; no executor needed). **Account settings**: the Roblox accounts in use on this PC. **Device linking**: every Roblox connected through the bridge and what it's on (Windows PC, Mac, iPhone / iPad, Android), which one the app controls, and pairing a phone or another computer over Wi-Fi with a code. **App settings**: Discord Rich Presence (what you're doing in the app, the game you're playing and the executor, or what you're doing in Roblox Studio with the Rhyolite Presence plugin), themes, custom colours, the controller and updates. RhyoliteLoader never stores Roblox account logins. Close the window to quit.

## Updates

RhyoliteLoader finds its own updates and shows them under the **bell**; press **Update** to install (with progress) and restart. When it opens, every 10 minutes while open, when you open the exe again, and from "check for updates" in the footer, it checks `loader/version.json` on GitHub; if
there's a newer build it downloads the one for your system (`loader/dist/`), checks its SHA-256, swaps
itself out and restarts (the window reconnects by itself). The version is shown at the bottom.

To release: set `Version` in `update.go`, run `./release.sh <version> "notes"`, commit, run `./pin.sh`, commit again and push.

## How it works

The exe serves the window on `http://127.0.0.1:47821` and passes messages between the window and
the bridge (`ws://127.0.0.1:47821/game`). Only this computer can connect, and web pages you visit
can't (connections from browsers must come from the app's own page).

## Build

Needs Go 1.24+. No other dependencies.

```
cd loader
GOOS=windows GOARCH=amd64 go build -trimpath -ldflags "-H windowsgui -s -w" -o RhyoliteLoader.exe .
```
