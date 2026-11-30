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

Tweak it before or after enabling:

```lua
Library.GlassTransparency = 0.3       -- window base
Library.GlassLayerTransparency = 0.55 -- inner panels
Library.GlassBlurSize = 14            -- 0 = no background blur
Library:SetGlass(true)
```

The background blur uses the Glass material, so it needs Roblox graphics quality around 8 or higher. Below that, the panels are still translucent, just without the blur.

## Chatbox

- Turn it off: `Library:CreateWindow({ ..., Chatbox = false })`
- Load it from somewhere else: `getgenv().ObsidianChatboxURL = "https://.../Chatbox.lua"` before `CreateWindow`

**Original documentation:** https://docs.mspaint.cc/obsidian
