# ObsidianLiquid

A modified [Obsidian UI Library](https://docs.mspaint.cc/obsidian) with an iOS-style **Liquid Glass** theme and a separate chatbox addon.

## Loading

```lua
local repo = "https://raw.githubusercontent.com/PollutedHub/ObsidianLiquid/main/"
local Library = loadstring(game:HttpGet(repo .. "Library.lua"))()
local ThemeManager = loadstring(game:HttpGet(repo .. "addons/ThemeManager.lua"))()
local SaveManager = loadstring(game:HttpGet(repo .. "addons/SaveManager.lua"))()
```

## Files

| File | What it is |
| --- | --- |
| `Library.lua` | The UI library |
| `addons/Chatbox.lua` | Global chat, mail/invites and chat settings. Loaded automatically by `CreateWindow` |
| `addons/ThemeManager.lua` | Themes, including **Liquid Glass** |
| `addons/SaveManager.lua` | Configs |

## Liquid Glass

Pick **Liquid Glass** in the Theme Manager, or call `Library:SetGlass(true)`.

While Liquid Glass is selected, the Theme Manager shows **Window opacity** and **Groupbox opacity** sliders (0-100, saved automatically). From code:

```lua
Library:SetGlassOpacity(55, 35) -- window, groupbox (0-100)
Library.GlassBlurSize = 20      -- 0 = no background blur, 20 = strongest
```

## Player card

The bottom of the sidebar shows your avatar, `@username` and a status: **Online**, **Sleep** (no movement or input for 60 seconds) or **Offline** (Roblox window not focused). Hide it with `ShowProfile = false` in `CreateWindow`.

The background blur uses the Glass material, so it needs Roblox graphics quality around 8 or higher. Below that, the panels are still translucent, just without the blur.

## Chatbox

- Turn it off: `Library:CreateWindow({ ..., Chatbox = false })`
- Load it from somewhere else: `getgenv().ObsidianChatboxURL = "https://.../Chatbox.lua"` before `CreateWindow`

**Original documentation:** https://docs.mspaint.cc/obsidian
