--[[
    Rhyolite Presence (Roblox Studio plugin)
    Tells RhyoliteLoader what you're doing in Studio, for Discord Rich Presence.

    Sent to RhyoliteLoader on this PC only (http://127.0.0.1:47821), never anywhere else:
      - the place's name (and id, if it's published)
      - the name of the script open in the script editor
      - the name and class of what you have selected
      - whether you're play testing
    What Discord actually shows is chosen in RhyoliteLoader > Options > App settings.
    RhyoliteLoader installs this into your local Plugins folder; delete the file to remove it.
]]

local HttpService = game:GetService("HttpService")
local RunService = game:GetService("RunService")

local URL = "http://127.0.0.1:47821/studio"
local Editing = RunService:IsEdit()

local function Gather()
    local Info = { place = game.Name, placeId = game.PlaceId }
    if not Editing then
        Info.playing = true -- this copy of the plugin runs inside a play test
        return Info
    end
    pcall(function()
        local Script = game:GetService("StudioService").ActiveScript
        if Script then
            Info.script = Script.Name
            Info.scriptClass = Script.ClassName
        end
    end)
    pcall(function()
        local Selected = game:GetService("Selection"):Get()
        Info.selectedCount = #Selected
        if Selected[1] then
            Info.selected = Selected[1].Name
            Info.selectedClass = Selected[1].ClassName
        end
    end)
    return Info
end

local Failures = 0
local Last, LastSent = nil, 0
local function Report(Force)
    local Body = HttpService:JSONEncode(Gather())
    -- unchanged: only a keep-alive every 10 seconds
    if not Force and Body == Last and os.clock() - LastSent < 10 then
        return
    end
    local Ok = pcall(function()
        HttpService:RequestAsync({
            Url = URL,
            Method = "POST",
            Headers = { ["Content-Type"] = "application/json", ["X-Rhyolite"] = "1" },
            Body = Body,
        })
    end)
    Last, LastSent = Body, os.clock()
    Failures = Ok and 0 or Failures + 1
end

local Pending = false
local function Soon()
    if Pending then
        return
    end
    Pending = true
    task.delay(0.6, function()
        Pending = false
        Report(false)
    end)
end

if Editing then
    pcall(function()
        game:GetService("Selection").SelectionChanged:Connect(Soon)
    end)
    pcall(function()
        game:GetService("StudioService"):GetPropertyChangedSignal("ActiveScript"):Connect(Soon)
    end)
elseif not RunService:IsClient() then
    return -- in a play test, only the client side reports
end

task.spawn(function()
    while true do
        Report(false)
        -- RhyoliteLoader isn't open: check less often
        task.wait(Failures > 2 and 20 or 3)
    end
end)
