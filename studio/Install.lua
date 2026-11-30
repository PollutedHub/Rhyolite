--[[
    ObsidianLiquid - Roblox Studio installer
    ---------------------------------------
    Paste this whole file into Studio's Command Bar (View > Command Bar) and press Enter
    while NOT play-testing.

    It creates:
        ReplicatedStorage.ObsidianLiquid              (Folder)
            Library, ThemeManager, SaveManager,       (ModuleScripts, downloaded from GitHub)
            Chatbox, Icons
        StarterPlayer.StarterPlayerScripts.ObsidianLiquidTest   (LocalScript demo window)

    Run it again any time to update to the newest version on GitHub.
    To remove everything: delete those two objects.

    Studio needs "Allow HTTP Requests" for the download. If it is off, this script turns it
    on just for the download and turns it back off afterwards.
]]

local HttpService = game:GetService("HttpService")
local ReplicatedStorage = game:GetService("ReplicatedStorage")
local StarterPlayerScripts = game:GetService("StarterPlayer"):WaitForChild("StarterPlayerScripts")

local Repo = "https://raw.githubusercontent.com/PollutedHub/ObsidianLiquid/main/"
local Files = {
    Library = Repo .. "Library.lua",
    ThemeManager = Repo .. "addons/ThemeManager.lua",
    SaveManager = Repo .. "addons/SaveManager.lua",
    Chatbox = Repo .. "addons/Chatbox.lua",
    Icons = "https://raw.githubusercontent.com/deividcomsono/lucide-roblox-direct/refs/heads/main/source.lua",
}

local HttpWasEnabled = HttpService.HttpEnabled
HttpService.HttpEnabled = true

local Downloaded = {}
local Failed = false
for Name, Url in Files do
    local Ok, Body = pcall(HttpService.GetAsync, HttpService, Url .. "?t=" .. os.time(), true)
    if Ok and typeof(Body) == "string" and #Body > 0 then
        Downloaded[Name] = Body
    else
        warn("[ObsidianLiquid] Download failed for " .. Name .. ": " .. tostring(Body))
        Failed = true
    end
end

HttpService.HttpEnabled = HttpWasEnabled

if Failed then
    warn("[ObsidianLiquid] Nothing was changed.")
    return
end

local Folder = ReplicatedStorage:FindFirstChild("ObsidianLiquid") or Instance.new("Folder")
Folder.Name = "ObsidianLiquid"
Folder.Parent = ReplicatedStorage

local ScriptEditorService = game:GetService("ScriptEditorService")
local function SetSource(Script, Source)
    local Ok, Err = pcall(function()
        Script.Source = Source
    end)
    if not Ok then
        -- very large sources: go through the script editor API instead
        Ok, Err = pcall(function()
            ScriptEditorService:UpdateSourceAsync(Script, function()
                return Source
            end)
        end)
    end
    if not Ok then
        warn("[ObsidianLiquid] Could not write " .. Script.Name .. ": " .. tostring(Err))
    end
end

for Name, Source in Downloaded do
    local Module = Folder:FindFirstChild(Name) or Instance.new("ModuleScript")
    Module.Name = Name
    Module.Parent = Folder
    SetSource(Module, Source)
end

local Test = StarterPlayerScripts:FindFirstChild("ObsidianLiquidTest") or Instance.new("LocalScript")
Test.Name = "ObsidianLiquidTest"
Test.Parent = StarterPlayerScripts
SetSource(Test, [==[
-- ObsidianLiquid demo for Studio play-testing (made by studio/Install.lua)
local Folder = game:GetService("ReplicatedStorage"):WaitForChild("ObsidianLiquid")
local Library = require(Folder:WaitForChild("Library"))
local ThemeManager = require(Folder:WaitForChild("ThemeManager"))
local SaveManager = require(Folder:WaitForChild("SaveManager"))

local Window = Library:CreateWindow({
    Title = "ObsidianLiquid",
    Footer = "Studio test",
    Center = true,
    AutoShow = true,
    ToggleKeybind = Enum.KeyCode.RightControl,
})

local Tabs = {
    Main = Window:AddTab("Main", "house"),
    ["UI Settings"] = Window:AddTab("UI Settings", "settings"),
}

Tabs.Main:UpdateWarningBox({
    Visible = true,
    IsNormal = true,
    Title = "Fps/Settings",
    Text = "Script Settings/Config Saving",
})

local Left = Tabs.Main:AddLeftGroupbox("Groupbox", "boxes")
Left:AddToggle("TestToggle", { Text = "Toggle", Default = true })
Left:AddSlider("TestSlider", { Text = "Slider", Default = 50, Min = 0, Max = 100, Rounding = 0 })
Left:AddButton("Button", function() Library:Notify("Button pressed") end)
Left:AddInput("TestInput", { Text = "Input", Default = "" })
Left:AddDropdown("TestDropdown", { Text = "Dropdown", Values = { "One", "Two", "Three" }, Default = 1 })

local Right = Tabs.Main:AddRightGroupbox("Another groupbox", "layers")
Right:AddLabel("Some text in a glass card")
Right:AddToggle("TestToggle2", { Text = "Another toggle", Default = false })

local Menu = Tabs["UI Settings"]:AddLeftGroupbox("Menu", "wrench")
Menu:AddLabel("Menu bind"):AddKeyPicker("MenuKeybind", { Default = "RightControl", NoUI = true, Text = "Menu keybind" })
Library.ToggleKeybind = Library.Options.MenuKeybind

ThemeManager:SetLibrary(Library)
SaveManager:SetLibrary(Library)
SaveManager:IgnoreThemeSettings()
ThemeManager:SetFolder("ObsidianLiquid")
SaveManager:SetFolder("ObsidianLiquid/test")
ThemeManager:ApplyToTab(Tabs["UI Settings"])
SaveManager:BuildConfigSection(Tabs["UI Settings"])

ThemeManager:ApplyTheme("Liquid Glass")
]==])

print("[ObsidianLiquid] Installed. Press Play to test (RightControl toggles the window).")
