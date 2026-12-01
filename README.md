<p align="center"><img src="assets/rhyolite-logo.png" width="160" alt="Rhyolite"></p>

# Rhyolite

A Roblox UI library with an iOS-style **Liquid Glass** theme, a player card and profile page, a chatbox addon, full controller support and mobile fixes.

**Docs:** open `docs/index.html`, or the GitHub Pages site for this repo (every element has a live playground).

**Based on Obsidian.** Rhyolite is built on [Obsidian](https://github.com/deividcomsono/Obsidian) by deivid (made for the mspaint script hub), by way of [Obsidianmodified](https://github.com/PollutedHub/Obsidianmodified). Scripts written for Obsidian work the same way. Original documentation: https://docs.mspaint.cc/obsidian

## Loading

```lua
local Library = loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/Library.lua"))()
local ThemeManager = loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/ThemeManager.lua"))()
local SaveManager = loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/SaveManager.lua"))()
```

## Files

| File | What it is |
| --- | --- |
| `Library.lua` | The UI library |
| `addons/Chatbox.lua` | Global chat, mail/invites and chat settings. Loaded automatically by `CreateWindow` |
| `addons/ThemeManager.lua` | Themes, including **Liquid Glass** and the animated **SirMeme** |
| `addons/SaveManager.lua` | Configs |

## RhyoliteLoader (desktop app)

`loader/` is a desktop app (Windows, macOS and Linux) that shows a Rhyolite UI in its own window, e.g. on a second monitor. Run the bridge in your executor (`addons/RemoteBridge.lua`), paste a loadstring into the app, and toggles in the app change the game (and the other way round). See [loader/README.md](loader/README.md).

## UI Loader

Settings has a **UI Loader** box: paste a loadstring and press **Load UI**. The script runs, a new **OffLoad** tab opens (then OffLoad2, OffLoad3...) with a loading bar, and the window the script makes is moved inside that tab, scaled down to fit. Good for small screens. **Pop out** lifts it into its own small floating window you can drag around; drag it back onto the main window (or press **Put back**) to dock it again. **Close** closes it. **SplitToTabs** turns the loaded UI's controls into matching Rhyolite toggles, sliders, dropdowns, text boxes and buttons (one groupbox per page) that control the originals and stay in sync. From code: `Library:LoadExternalUI(Source)`. Hide the box with `ThemeManager.NoUILoader = true`.

## SirMeme theme

Pick **SirMeme** in the Theme Manager: the Sir Meme logo is the window background and small Sir Meme logos float slowly up the window. Any theme can do this, see `Library:SetFloatingImage(Image, Options)`; a custom theme saved while it's on keeps the floating image.

## Liquid Glass

Pick **Liquid Glass** in the Theme Manager, or call `Library:SetGlass(true)`.

While Liquid Glass is selected, the Theme Manager shows **Window opacity**, **Groupbox opacity** and **Sidebar opacity** sliders (0-100, saved automatically; defaults 90 / 80 / 100). The search bar and the chatbox top/bottom bars are glass too and follow Groupbox opacity. From code:

```lua
Library:SetGlassOpacity(90, 80, 100) -- window, groupbox, sidebar (0-100)
Library.GlassBlurSize = 20      -- 0 = no background blur, 20 = strongest
```

Background blur needs Roblox **Graphics Quality 8 or higher** (not Automatic).

## Extra theme colours

The Theme Manager has pickers for **Search bar color**, **Search text/icon color**, **Chat top bar color**, **Chat bottom bar color** and **Chat text/icon color**. Themes that don't set them use their Main / Font colours.

## Player card

The bottom of the sidebar shows your avatar, `@username` and a status: **Online**, **Sleep** (no movement or input for 60 seconds) or **Offline** (Roblox window not focused). Hide it with `ShowProfile = false` in `CreateWindow`.

Click the card to open the **profile page**: your avatar, "Welcome to <title>, @name" and info lines (Method, Executions, Remaining time). It is a tab without a sidebar button, so you can add groupboxes to it:

```lua
Window:SetProfileField("Remaining time", function() return "3d 4h" end) -- string or function (refreshed every second)
Window:SetProfileField("Key", "Lifetime")                             -- adds a new line
local Profile = Window:GetProfileTab()
Profile:AddLeftGroupbox("Credits"):AddLabel("Made by ...")
```

The background blur uses the Glass material, so it needs Roblox graphics quality around 8 or higher. Below that, the panels are still translucent, just without the blur.

## Chatbox

- Turn it off: `Library:CreateWindow({ ..., Chatbox = false })`
- Load it from somewhere else: `getgenv().ObsidianChatboxURL = "https://.../Chatbox.lua"` before `CreateWindow`

