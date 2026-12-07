--[[
    Rhyolite Remote Bridge
    Links Roblox to RhyoliteLoader.exe (the desktop app), so a Rhyolite / Obsidian UI can be
    used from a window on another monitor.

    Run once per session in your executor (or put it in autoexec):
    loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/RemoteBridge.lua"))()

    - It keeps trying to reach the app (ws://127.0.0.1:47821), so start them in any order.
    - Loadstrings pasted into the app are run here, in your executor.
    - Every loaded Rhyolite UI is mirrored to the app; changes go both ways.
]]

local cloneref = cloneref or function(Instance)
    return Instance
end
local HttpService = cloneref(game:GetService("HttpService"))
local Players = cloneref(game:GetService("Players"))
local Env = getgenv and getgenv() or shared

--// Loading screen \\--
-- When the bridge runs before the game has loaded (from your executor's autoexec folder), Roblox's
-- loading screen is swapped for a Rhyolite one. Turn it off in RhyoliteLoader > Options.
local function ShowLoadingScreen()
    if game:IsLoaded() or Env.RhyoliteLoadingShown then
        return
    end
    -- the setting is in the bridge's save file (read straight away; the game isn't loaded yet)
    local Enabled = true
    pcall(function()
        if isfile and isfile("RhyoliteLoader/player.json") then
            local Saved = HttpService:JSONDecode(readfile("RhyoliteLoader/player.json"))
            if typeof(Saved) == "table" and typeof(Saved.gfx) == "table" and Saved.gfx.loading == false then
                Enabled = false
            end
        end
    end)
    if not Enabled then
        return
    end
    Env.RhyoliteLoadingShown = true

    local TweenService = cloneref(game:GetService("TweenService"))
    local ContentProvider = cloneref(game:GetService("ContentProvider"))
    local CoreGui = cloneref(game:GetService("CoreGui"))

    local Accent = Color3.fromRGB(139, 92, 255)
    local Accent2 = Color3.fromRGB(196, 168, 255)
    local Card = Color3.fromRGB(16, 14, 24)
    local Soft = Color3.fromRGB(176, 170, 200)
    local function Make(Class, Props, Children)
        local Inst = Instance.new(Class)
        for Key, Value in Props do
            Inst[Key] = Value
        end
        for _, Child in Children or {} do
            Child.Parent = Inst
        end
        return Inst
    end
    local function Round(Radius)
        return Make("UICorner", { CornerRadius = Radius or UDim.new(1, 0) })
    end
    -- animations run in the engine (tweens), not in a script every frame
    local Forever = {}
    local function Loop(Inst, Time, Goal, Style, Reverses, Delay)
        local Tween = TweenService:Create(Inst, TweenInfo.new(Time, Style or Enum.EasingStyle.Linear, Enum.EasingDirection.InOut, -1, Reverses or false, Delay or 0), Goal)
        Tween:Play()
        table.insert(Forever, Tween)
        return Tween
    end

    local Gui = Make("ScreenGui", { Name = "RhyoliteLoading", IgnoreGuiInset = true, ResetOnSpawn = false, DisplayOrder = 2147483000, ZIndexBehavior = Enum.ZIndexBehavior.Sibling })
    pcall(function()
        Gui.ScreenInsets = Enum.ScreenInsets.None
    end)
    local Parented = pcall(function()
        Gui.Parent = (gethui and gethui()) or CoreGui
    end)
    if not Parented then
        task.spawn(function()
            local Player = Players.LocalPlayer or Players:GetPropertyChangedSignal("LocalPlayer"):Wait()
            Gui.Parent = Player:WaitForChild("PlayerGui")
        end)
    end

    -- background: the game's art, tiny and stretched (so it's soft, like a blur), slowly drifting
    local Back = Make("Frame", { BackgroundColor3 = Color3.fromRGB(8, 7, 12), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), ClipsDescendants = true, Parent = Gui })
    local Art = Make("ImageLabel", {
        AnchorPoint = Vector2.new(0.5, 0.5), BackgroundTransparency = 1, Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromScale(1.25, 1.25), ScaleType = Enum.ScaleType.Crop, ImageTransparency = 1, Parent = Back,
    })
    -- Crop fills the whole screen whatever its shape (the picture is cut, not shrunk)
    Loop(Art, 22, { Size = UDim2.fromScale(1.4, 1.4), Rotation = 3 }, Enum.EasingStyle.Sine, true)
    -- darken, more at the edges
    Make("Frame", { BackgroundColor3 = Color3.new(0, 0, 0), BackgroundTransparency = 0.35, BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Back })
    Make("Frame", { BackgroundColor3 = Color3.new(0, 0, 0), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Back }, {
        Make("UIGradient", { Rotation = 90, Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0.35), NumberSequenceKeypoint.new(0.4, 1), NumberSequenceKeypoint.new(0.65, 1), NumberSequenceKeypoint.new(1, 0.1) }) }),
    })
    Make("Frame", { BackgroundColor3 = Color3.new(0, 0, 0), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Back }, {
        Make("UIGradient", { Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0.3), NumberSequenceKeypoint.new(0.25, 1), NumberSequenceKeypoint.new(0.75, 1), NumberSequenceKeypoint.new(1, 0.3) }) }),
    })

    -- soft glow behind the card, breathing
    for Index, Size in { 760, 520, 330 } do
        local Glow = Make("Frame", {
            AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Accent, BackgroundTransparency = 0.93 - Index * 0.015,
            Position = UDim2.fromScale(0.5, 0.47), Size = UDim2.fromOffset(Size, Size), Parent = Back,
        }, { Round() })
        Loop(Glow, 3.2 + Index * 0.6, { Size = UDim2.fromOffset(Size * 1.12, Size * 1.12), BackgroundTransparency = 0.96 - Index * 0.01 }, Enum.EasingStyle.Sine, true)
    end

    -- particles drifting up
    for Index = 1, 22 do
        local Size = math.random(2, 6)
        local X = math.random()
        local Dot = Make("Frame", {
            AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Index % 4 == 0 and Color3.new(1, 1, 1) or Accent2,
            BackgroundTransparency = 0.35 + math.random() * 0.4, BorderSizePixel = 0,
            Position = UDim2.fromScale(X, 1.05), Size = UDim2.fromOffset(Size, Size), Parent = Back,
        }, { Round() })
        Loop(Dot, 9 + math.random() * 10, { Position = UDim2.fromScale(X + (math.random() - 0.5) * 0.12, -0.05), BackgroundTransparency = 1 }, Enum.EasingStyle.Linear, false, math.random() * 8)
    end

    -- the card
    local Panel = Make("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Card, BackgroundTransparency = 0.12,
        Position = UDim2.fromScale(0.5, 0.48), Size = UDim2.fromOffset(470, 330), Parent = Back,
    }, { Round(UDim.new(0, 22)) })
    Make("UIScale", { Scale = 0.94, Parent = Panel })
    local Edge = Make("UIStroke", { Color = Color3.new(1, 1, 1), Thickness = 1.5, Transparency = 0.15, Parent = Panel })
    local EdgeGlow = Make("UIGradient", {
        Color = ColorSequence.new({ ColorSequenceKeypoint.new(0, Accent), ColorSequenceKeypoint.new(0.5, Color3.fromRGB(40, 34, 60)), ColorSequenceKeypoint.new(1, Accent2) }),
        Parent = Edge,
    })
    Loop(EdgeGlow, 6, { Rotation = 360 })
    TweenService:Create(Panel.UIScale, TweenInfo.new(0.6, Enum.EasingStyle.Back), { Scale = 1 }):Play()
    -- light from above on the card
    Make("Frame", { BackgroundColor3 = Color3.new(1, 1, 1), BorderSizePixel = 0, Size = UDim2.fromScale(1, 0.5), Parent = Panel }, {
        Round(UDim.new(0, 22)),
        Make("UIGradient", { Rotation = 90, Transparency = NumberSequence.new(0.94, 1) }),
    })

    -- game icon in a spinning ring
    local Ring = Make("Frame", {
        AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0, 30),
        Size = UDim2.fromOffset(122, 122), Parent = Panel,
    }, { Round(UDim.new(0, 34)) })
    local RingStroke = Make("UIStroke", { Color = Color3.new(1, 1, 1), Thickness = 3, Parent = Ring })
    local RingSpin = Make("UIGradient", {
        Color = ColorSequence.new(Accent2, Accent),
        Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0), NumberSequenceKeypoint.new(0.45, 0.2), NumberSequenceKeypoint.new(0.7, 1), NumberSequenceKeypoint.new(1, 1) }),
        Parent = RingStroke,
    })
    Loop(RingSpin, 1.4, { Rotation = 360 })
    local Icon = Make("ImageLabel", {
        AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Color3.fromRGB(30, 26, 44), Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromOffset(104, 104), ScaleType = Enum.ScaleType.Crop, Parent = Ring,
    }, { Round(UDim.new(0, 28)) })
    local Letter = Make("TextLabel", { BackgroundTransparency = 1, Size = UDim2.fromScale(1, 1), Font = Enum.Font.GothamBlack, Text = "R", TextColor3 = Accent2, TextSize = 52, Parent = Icon })

    local Title = Make("TextLabel", {
        AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0, 166),
        Size = UDim2.new(1, -48, 0, 32), Font = Enum.Font.GothamBold, Text = "Joining game", TextColor3 = Color3.new(1, 1, 1),
        TextSize = 26, TextTruncate = Enum.TextTruncate.AtEnd, Parent = Panel,
    })
    local Creator = Make("TextLabel", {
        AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0, 198),
        Size = UDim2.new(1, -48, 0, 18), Font = Enum.Font.GothamMedium, Text = "", TextColor3 = Soft, TextSize = 14, Parent = Panel,
    })

    -- progress bar with a shine moving along it
    local Track = Make("Frame", {
        AnchorPoint = Vector2.new(0.5, 0), BackgroundColor3 = Color3.fromRGB(36, 32, 52), BorderSizePixel = 0,
        Position = UDim2.new(0.5, 0, 0, 238), Size = UDim2.new(1, -64, 0, 8), Parent = Panel,
    }, { Round() })
    local Fill = Make("Frame", { BackgroundColor3 = Color3.new(1, 1, 1), BorderSizePixel = 0, Size = UDim2.fromScale(0.03, 1), Parent = Track }, {
        Round(),
        Make("UIGradient", { Color = ColorSequence.new(Accent, Accent2) }),
    })
    local Shine = Make("Frame", { BackgroundColor3 = Color3.new(1, 1, 1), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Fill }, { Round() })
    local ShineGradient = Make("UIGradient", {
        Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 1), NumberSequenceKeypoint.new(0.45, 1), NumberSequenceKeypoint.new(0.5, 0.55), NumberSequenceKeypoint.new(0.55, 1), NumberSequenceKeypoint.new(1, 1) }),
        Offset = Vector2.new(-1, 0), Parent = Shine,
    })
    Loop(ShineGradient, 1.6, { Offset = Vector2.new(1, 0) })
    local Status = Make("TextLabel", {
        BackgroundTransparency = 1, Position = UDim2.new(0, 32, 0, 254), Size = UDim2.new(1, -110, 0, 18), Font = Enum.Font.GothamMedium,
        Text = "Connecting to the server", TextColor3 = Soft, TextSize = 13, TextXAlignment = Enum.TextXAlignment.Left, TextTruncate = Enum.TextTruncate.AtEnd, Parent = Panel,
    })
    local Percent = Make("TextLabel", {
        AnchorPoint = Vector2.new(1, 0), BackgroundTransparency = 1, Position = UDim2.new(1, -32, 0, 254), Size = UDim2.fromOffset(70, 18),
        Font = Enum.Font.GothamBold, Text = "0%", TextColor3 = Color3.new(1, 1, 1), TextSize = 13, TextXAlignment = Enum.TextXAlignment.Right, Parent = Panel,
    })

    -- steps
    local Steps = {}
    local StepRow = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0, 290), Size = UDim2.fromOffset(400, 20), Parent = Panel }, {
        Make("UIListLayout", { FillDirection = Enum.FillDirection.Horizontal, HorizontalAlignment = Enum.HorizontalAlignment.Center, Padding = UDim.new(0, 18), VerticalAlignment = Enum.VerticalAlignment.Center }),
    })
    for Index, Name in { "Joining", "Loading", "Character", "Ready" } do
        local Step = Make("Frame", { BackgroundTransparency = 1, Size = UDim2.fromOffset(84, 20), LayoutOrder = Index, Parent = StepRow })
        local Dot = Make("Frame", { AnchorPoint = Vector2.new(0, 0.5), BackgroundColor3 = Color3.fromRGB(60, 54, 82), Position = UDim2.fromScale(0, 0.5), Size = UDim2.fromOffset(8, 8), Parent = Step }, { Round() })
        local Label = Make("TextLabel", { BackgroundTransparency = 1, Position = UDim2.fromOffset(14, 0), Size = UDim2.new(1, -14, 1, 0), Font = Enum.Font.GothamMedium, Text = Name, TextColor3 = Color3.fromRGB(110, 104, 134), TextSize = 12, TextXAlignment = Enum.TextXAlignment.Left, Parent = Step })
        Steps[Index] = { Dot = Dot, Label = Label }
    end
    local StepShown = 0
    local function SetStep(Number)
        if Number == StepShown then
            return
        end
        StepShown = Number
        for Index, Step in Steps do
            local On = Index <= Number
            TweenService:Create(Step.Dot, TweenInfo.new(0.3), { BackgroundColor3 = On and Accent2 or Color3.fromRGB(60, 54, 82), Size = UDim2.fromOffset(Index == Number and 10 or 8, Index == Number and 10 or 8) }):Play()
            TweenService:Create(Step.Label, TweenInfo.new(0.3), { TextColor3 = Index == Number and Color3.new(1, 1, 1) or (On and Soft or Color3.fromRGB(110, 104, 134)) }):Play()
        end
    end

    -- corner brand and skip
    local Brand = Make("Frame", { BackgroundTransparency = 1, Position = UDim2.fromOffset(28, 24), Size = UDim2.fromOffset(200, 30), Parent = Back })
    local Logo = Make("ImageLabel", { BackgroundTransparency = 1, Size = UDim2.fromOffset(30, 30), ScaleType = Enum.ScaleType.Fit, Parent = Brand })
    Make("TextLabel", { BackgroundTransparency = 1, Position = UDim2.fromOffset(40, 0), Size = UDim2.new(1, -40, 1, 0), Font = Enum.Font.GothamBold, Text = "R H Y O L I T E", TextColor3 = Color3.new(1, 1, 1), TextTransparency = 0.25, TextSize = 13, TextXAlignment = Enum.TextXAlignment.Left, Parent = Brand })
    local Skip = Make("TextButton", {
        AnchorPoint = Vector2.new(1, 1), AutoButtonColor = false, BackgroundColor3 = Card, BackgroundTransparency = 0.2,
        Position = UDim2.new(1, -26, 1, -24), Size = UDim2.fromOffset(84, 32), Font = Enum.Font.GothamMedium, Text = "Skip",
        TextColor3 = Soft, TextSize = 13, Parent = Back,
    }, { Round(), Make("UIStroke", { Color = Color3.fromRGB(70, 62, 100), Thickness = 1 }) })
    local Tip = Make("TextLabel", {
        AnchorPoint = Vector2.new(0.5, 1), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 1, -30), Size = UDim2.new(0.6, 0, 0, 18),
        Font = Enum.Font.Gotham, Text = "", TextColor3 = Soft, TextTransparency = 0.3, TextSize = 13, Parent = Back,
    })

    -- the Rhyolite logo, downloaded once into the executor's folder
    task.spawn(function()
        pcall(function()
            local Path = "RhyoliteLoader/logo.png"
            if not (isfile and isfile(Path)) then
                local Data = game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/web/logo.png")
                if makefolder and isfolder and not isfolder("RhyoliteLoader") then
                    makefolder("RhyoliteLoader")
                end
                writefile(Path, Data)
            end
            Logo.Image = (getcustomasset or getsynasset)(Path)
        end)
    end)
    -- the game's icon, art, name and creator (public info)
    task.spawn(function()
        while game.PlaceId == 0 or game.GameId == 0 do
            task.wait(0.1)
        end
        pcall(function()
            Icon.Image = ("rbxthumb://type=GameIcon&id=%d&w=512&h=512"):format(game.GameId)
            Letter.Visible = false
            Art.Image = ("rbxthumb://type=GameIcon&id=%d&w=50&h=50"):format(game.GameId)
            TweenService:Create(Art, TweenInfo.new(1.2), { ImageTransparency = 0.25 }):Play()
        end)
        pcall(function()
            local Info = cloneref(game:GetService("MarketplaceService")):GetProductInfo(game.PlaceId)
            if Info and Info.Name and Gui.Parent then
                Title.Text = Info.Name
                if Info.Creator and Info.Creator.Name then
                    Creator.Text = "by " .. Info.Creator.Name
                end
            end
        end)
    end)
    local Tips = { "Rhyolite UIs can be loaded into OffLoad tabs to keep your screen tidy", "RhyoliteLoader can show your game on a second monitor", "Press Skip to see the game while it finishes loading", "Your settings in RhyoliteLoader save by themselves" }

    -- Roblox's own loading screen stays hidden while this one shows (its name has changed over time,
    -- so any "loading" gui of Roblox's)
    pcall(function()
        cloneref(game:GetService("ReplicatedFirst")):RemoveDefaultLoadingScreen()
    end)
    local function HideDefault()
        pcall(function()
            for _, Default in CoreGui:GetChildren() do
                if Default ~= Gui and Default:IsA("ScreenGui") and Default.Enabled and Default.Name:lower():find("loading") then
                    Default.Enabled = false
                end
            end
        end)
    end

    local Done, Started = false, os.clock()
    task.spawn(function()
        local Index = math.random(#Tips)
        while not Done do
            Tip.Text = Tips[Index]
            Index = Index % #Tips + 1
            task.wait(5)
        end
    end)
    local function Finish()
        if Done then
            return
        end
        Done = true
        for _, Tween in Forever do
            Tween:Cancel()
        end
        TweenService:Create(Fill, TweenInfo.new(0.25), { Size = UDim2.fromScale(1, 1) }):Play()
        Percent.Text = "100%"
        Status.Text = "Ready"
        SetStep(4)
        Env.RhyoliteLoadingDone = true -- tells RhyoliteLoader its loading screen can go too
        local Info = TweenInfo.new(0.6, Enum.EasingStyle.Quad)
        TweenService:Create(Panel.UIScale, Info, { Scale = 1.06 }):Play()
        task.delay(0.25, function()
            for _, Inst in Gui:GetDescendants() do
                local Goal = {}
                if Inst:IsA("GuiObject") then
                    Goal.BackgroundTransparency = 1
                end
                if Inst:IsA("TextLabel") or Inst:IsA("TextButton") then
                    Goal.TextTransparency = 1
                elseif Inst:IsA("ImageLabel") then
                    Goal.ImageTransparency = 1
                elseif Inst:IsA("UIStroke") then
                    Goal.Transparency = 1
                end
                if next(Goal) then
                    TweenService:Create(Inst, Info, Goal):Play()
                end
            end
            task.delay(0.7, function()
                Gui:Destroy()
            end)
        end)
    end
    Skip.MouseButton1Click:Connect(Finish)

    -- progress, 10 times a second: joining (0-25%), the game's assets (25-90%), character (90-100%)
    task.spawn(function()
        local Shown, MaxQueue, LoadedAt = 0.03, 1, nil
        local LastHide = 0
        while not Done do
            local Now = os.clock()
            if Now - LastHide > 0.25 then
                LastHide = Now
                HideDefault()
            end
            local Queue = 0
            pcall(function()
                Queue = ContentProvider.RequestQueueSize
            end)
            MaxQueue = math.max(MaxQueue, Queue)
            local Target
            local Player = Players.LocalPlayer
            if not game:IsLoaded() then
                Target = 0.06 + math.min((Now - Started) / 20, 1) * 0.19
                if Queue > 0 then
                    Target = math.max(Target, 0.25 + (1 - Queue / MaxQueue) * 0.6)
                    Status.Text = ("Loading the game · %d left"):format(Queue)
                    SetStep(2)
                else
                    Status.Text = "Connecting to the server"
                    SetStep(1)
                end
            elseif not (Player and Player.Character) then
                Target = 0.9
                Status.Text = "Loading your character"
                SetStep(3)
            else
                LoadedAt = LoadedAt or Now
                Target = Queue > 0 and math.max(0.9, 0.25 + (1 - Queue / MaxQueue) * 0.75) or 1
                Status.Text = Queue > 0 and ("Almost there · %d left"):format(Queue) or "Ready"
                SetStep(Queue > 0 and 3 or 4)
                if Queue == 0 or Now - LoadedAt > 6 then
                    Target = 1
                end
            end
            Shown += (math.max(Target, Shown) - Shown) * 0.35
            TweenService:Create(Fill, TweenInfo.new(0.12, Enum.EasingStyle.Linear), { Size = UDim2.fromScale(math.max(Shown, 0.03), 1) }):Play()
            Percent.Text = ("%d%%"):format(math.floor(Shown * 100 + 0.5))
            if (Target >= 1 and Shown > 0.97 and LoadedAt and Now - LoadedAt > 0.5) or Now - Started > 90 then
                Finish()
                break
            end
            task.wait(0.1)
        end
    end)
end
pcall(ShowLoadingScreen)

local URL = Env.RhyoliteLoaderURL or "ws://127.0.0.1:47821/game"
local Connect = (WebSocket and WebSocket.connect)
    or (Websocket and Websocket.connect)
    or (syn and syn.websocket and syn.websocket.connect)

-- Plain web requests: used when the executor has no WebSocket, or its WebSocket can't reach the app
-- (some macOS executors)
local HttpRequest = (syn and syn.request) or (http and http.request) or http_request or request
    or (fluxus and fluxus.request)
if not Connect and not HttpRequest then
    warn("[Rhyolite Bridge] This executor has no WebSocket or request support, so it can't talk to RhyoliteLoader.")
    return
end

-- only one bridge at a time
if Env.RhyoliteBridge and Env.RhyoliteBridge.Stop then
    pcall(Env.RhyoliteBridge.Stop)
end

local Bridge = { Running = true, Version = "1.39" }
Env.RhyoliteBridge = Bridge

local Socket = nil
local function Send(Data)
    if not Socket then
        return
    end
    local Ok, Encoded = pcall(HttpService.JSONEncode, HttpService, Data)
    if Ok then
        local Sent = pcall(function()
            Socket:Send(Encoded)
        end)
        if not Sent then
            Socket = nil -- connection dropped; the loop reconnects
        end
    end
end

-- live FPS for RhyoliteLoader's Instances tiles, every 2 seconds
task.spawn(function()
    local RunService = cloneref(game:GetService("RunService"))
    local Frames = 0
    local Conn = RunService.Heartbeat:Connect(function()
        Frames += 1
    end)
    local Last = os.clock()
    while Bridge.Running do
        task.wait(2)
        local Now = os.clock()
        if Socket then
            Send({ type = "stats", fps = math.floor(Frames / (Now - Last) + 0.5) })
        end
        Frames, Last = 0, Now
    end
    Conn:Disconnect()
end)

--// Loaded UIs \\--
local Libs = {} -- { Lib = Library, Id = number }
local NextId = 0
local Selected = nil
local LastSignature = nil
local LastValues = {}
local KeyMap = {} -- key -> element (rebuilt with each layout)
local DropdownLookup = {} -- key -> { [shown text] = real value }

local function SendLibs()
    local List = {}
    for _, Entry in Libs do
        local Title
        if Entry.Kind == "mirror" then
            Title = tostring(Entry.State.Name or "OffLoad") .. " · " .. tostring(Entry.State.Title or "UI")
        else
            Title = tostring(Entry.Lib.WindowTitle or ("UI " .. Entry.Id))
        end
        table.insert(List, { id = Entry.Id, title = Title, kind = Entry.Kind })
    end
    Send({ type = "libs", libs = List, selected = Selected and Selected.Id or nil })
end

local function Track(Key, Make)
    for _, Entry in Libs do
        if Entry.Key == Key then
            return Entry, false
        end
    end
    -- the same UI coming back (an OffLoad that swapped its loading screen for the real window) keeps its id
    Bridge.KeyIds = Bridge.KeyIds or setmetatable({}, { __mode = "k" })
    local Id = Bridge.KeyIds[Key]
    if not Id then
        NextId += 1
        Id = NextId
        Bridge.KeyIds[Key] = Id
    end
    local Entry = Make()
    Entry.Key = Key
    Entry.Id = Id
    table.insert(Libs, Entry)
    return Entry, true
end

local function Alive(Entry, Guis)
    if Entry.Kind == "mirror" then
        local State = Entry.State
        -- swapping a loading screen for the real window: still the same OffLoad
        if State.Reloading and os.clock() - State.Reloading < 60 and State.Owner and not State.Owner.Unloaded then
            return true
        end
        local Main = State.Main
        return Main ~= nil
            and Main.Parent ~= nil
            and not State.Owner.Unloaded
            and table.find(State.Owner.LoadedUIs or {}, State) ~= nil
            and not Guis[State.Gui] -- a Rhyolite / Obsidian UI is shown natively instead
    end
    return not Entry.Lib.Unloaded
end

local function Scan()
    local Changed = false
    local Candidates = {}
    if typeof(Env.RhyoliteLibraries) == "table" then
        for _, Lib in Env.RhyoliteLibraries do
            table.insert(Candidates, Lib)
        end
    end
    table.insert(Candidates, Env.Library) -- Obsidian-based scripts

    local Guis = {}
    for _, Lib in Candidates do
        -- (the bridge's own hidden Rhyolite isn't a UI of its own: only the UIs offloaded into it are shown)
        if typeof(Lib) == "table" and Lib.Window and Lib.Tabs and not Lib.Unloaded and not Lib.IsRhyoliteHost then
            if typeof(Lib.ScreenGui) == "Instance" then
                Guis[Lib.ScreenGui] = true
            end
            local Entry, New = Track(Lib, function()
                return { Kind = "lib", Lib = Lib }
            end)
            if New then
                Changed = true
                Selected = Entry -- newest UI is shown
            end
        end
    end
    -- other UIs moved into an OffLoad tab: shown as a live view
    for _, Lib in Candidates do
        if typeof(Lib) == "table" and typeof(Lib.LoadedUIs) == "table" and not Lib.Unloaded then
            for _, State in Lib.LoadedUIs do
                if State.Main and not Guis[State.Gui] then
                    local Entry, New = Track(State, function()
                        return { Kind = "mirror", State = State, Lib = Lib, Ids = setmetatable({}, { __mode = "k" }), Nodes = {} }
                    end)
                    if New then
                        Changed = true
                        Selected = Entry
                    end
                end
            end
        end
    end

    for Index = #Libs, 1, -1 do
        if not Alive(Libs[Index], Guis) then
            if Selected == Libs[Index] then
                Selected = nil
            end
            table.remove(Libs, Index)
            Changed = true
        end
    end
    if not Selected and #Libs > 0 then
        Selected = Libs[#Libs]
        Changed = true
    end
    if Changed then
        LastSignature = nil
        SendLibs()
    end
    return Changed
end

--// Live view: any UI in an OffLoad tab, drawn by the app from its frames \\--
local GuiService = cloneref(game:GetService("GuiService"))
local VirtualInputManager
pcall(function()
    VirtualInputManager = cloneref(game:GetService("VirtualInputManager"))
end)

local function Hex3(Color)
    return Color:ToHex()
end

local function ImageId(Image)
    if typeof(Image) ~= "string" or Image == "" then
        return nil
    end
    return Image:match("rbxassetid://(%d+)") or Image:match("[?&]id=(%d+)") or Image:match("^(%d+)$")
end

local function Intersect(A, B)
    local X1, Y1 = math.max(A[1], B[1]), math.max(A[2], B[2])
    local X2, Y2 = math.min(A[1] + A[3], B[1] + B[3]), math.min(A[2] + A[4], B[2] + B[4])
    if X2 <= X1 or Y2 <= Y1 then
        return nil
    end
    return { X1, Y1, X2 - X1, Y2 - Y1 }
end

local function Round(N)
    return math.floor(N * 10 + 0.5) / 10
end

-- screen pixels per "natural" pixel of the loaded window
local function MirrorScale(Main)
    local Natural = Main.Size.X.Offset
    if Main.Size.X.Scale ~= 0 or Natural <= 0 then
        return 1
    end
    return math.max(Main.AbsoluteSize.X / Natural, 0.01)
end

local MaxNodes = 3000 -- parts that draw something (invisible layout frames don't count)

-- what a live view shows: the box holding the window and its pieces (title bar, side bar...) when
-- the Library has one, else the window
local function MirrorRoot(State)
    return (State.Pieces and #State.Pieces > 0 and State.Canvas and State.Canvas.Parent and State.Canvas) or State.Main
end

local function MirrorSnapshot(Entry)
    local State = Entry.State
    local Main = MirrorRoot(State)
    local Origin = Main.AbsolutePosition
    local Scale = MirrorScale(Main)
    local Width, Height = Main.AbsoluteSize.X / Scale, Main.AbsoluteSize.Y / Scale
    local Nodes = {}
    local ById = {}
    local Ids = Entry.Ids
    Entry.NextNode = Entry.NextNode or 0

    -- Cum: how much UIScales above (and on) this frame scale it; text sizes, corner radii and
    -- stroke widths are in the frame's own units, so they're multiplied by Cum / Scale
    local function Visit(Inst, Clip, Cum, Alpha)
        if #Nodes >= MaxNodes then
            return
        end
        if Inst:IsA("CanvasGroup") then
            Alpha *= 1 - Inst.GroupTransparency
        end
        if Alpha <= 0.01 then
            return
        end
        -- see-through amount after CanvasGroup fading
        local function Fade(Transparency)
            return Round(1 - (1 - Transparency) * Alpha)
        end
        -- one pass over the children: its modifiers and its child frames (much cheaper than a
        -- FindFirstChildOfClass for each kind)
        local OwnScale, Corner, Stroke, Gradient, Padding
        local Kids = Inst:GetChildren()
        local Children = {}
        for Index, Child in Kids do
            if Child:IsA("GuiObject") then
                if Child.Visible then
                    table.insert(Children, { Child, Index })
                end
            elseif Child:IsA("UIScale") then
                OwnScale = OwnScale or Child
            elseif Child:IsA("UICorner") then
                Corner = Corner or Child
            elseif Child:IsA("UIStroke") then
                Stroke = Stroke or Child
            elseif Child:IsA("UIGradient") then
                Gradient = Gradient or Child
            elseif Child:IsA("UIPadding") then
                Padding = Padding or Child
            end
        end
        if OwnScale and OwnScale.Scale > 0 then
            Cum *= OwnScale.Scale
        end
        local Unit = Cum / Scale
        local Pos, Size = Inst.AbsolutePosition, Inst.AbsoluteSize
        local Rect = { (Pos.X - Origin.X) / Scale, (Pos.Y - Origin.Y) / Scale, Size.X / Scale, Size.Y / Scale }
        local Shown = Intersect(Rect, Clip)
        if not Shown then
            return
        end

        local Id = Ids[Inst]
        if not Id then
            Entry.NextNode += 1
            Id = Entry.NextNode
            Ids[Inst] = Id
        end
        ById[Id] = Inst

        local Node = { i = Id, x = Round(Rect[1]), y = Round(Rect[2]), w = Round(Rect[3]), h = Round(Rect[4]) }
        if Shown[1] ~= Rect[1] or Shown[2] ~= Rect[2] or Shown[3] ~= Rect[3] or Shown[4] ~= Rect[4] then
            Node.c = { Round(Shown[1]), Round(Shown[2]), Round(Shown[3]), Round(Shown[4]) }
        end
        if Inst.BackgroundTransparency < 1 then
            Node.bg = Hex3(Inst.BackgroundColor3)
            if Inst.BackgroundTransparency > 0 or Alpha < 1 then
                Node.bt = Fade(Inst.BackgroundTransparency)
            end
        end
        if Inst.Rotation ~= 0 then
            Node.ro = Round(Inst.Rotation)
        end
        if Corner then
            Node.r = Round(Corner.CornerRadius.Scale * math.min(Rect[3], Rect[4]) + Corner.CornerRadius.Offset * Unit)
        end
        if Stroke and Stroke.Enabled and Stroke.Transparency < 1 and Stroke.ApplyStrokeMode == Enum.ApplyStrokeMode.Border then
            Node.s = { Hex3(Stroke.Color), Round(math.max(Stroke.Thickness * Unit, 0.5)), Fade(Stroke.Transparency) }
        end
        if Gradient and Gradient.Enabled then
            local Stops, Fades = {}, {}
            for _, Key in Gradient.Color.Keypoints do
                table.insert(Stops, { Round(Key.Time), Hex3(Key.Value) })
            end
            local AnyFade = false
            for _, Key in Gradient.Transparency.Keypoints do
                table.insert(Fades, { Round(Key.Time), Round(Key.Value) })
                if Key.Value > 0.01 then
                    AnyFade = true
                end
            end
            -- gradients also fade (Transparency); an overlay that fades to nothing mustn't be drawn solid
            Node.g = { Round(Gradient.Rotation), Stops, AnyFade and Fades or nil, Round(Gradient.Offset.X), Round(Gradient.Offset.Y) }
        end

        if Inst:IsA("TextLabel") or Inst:IsA("TextButton") or Inst:IsA("TextBox") then
            local Text = Inst.ContentText ~= "" and Inst.ContentText or Inst.Text
            if Inst:IsA("TextBox") then
                Node.box = 1
                Node.ph = Inst.PlaceholderText
                Text = Inst.Text
            end
            if Text ~= "" and Inst.TextTransparency < 1 then
                Node.t = Text
                Node.tc = Hex3(Inst.TextColor3)
                if Alpha < 1 then
                    Node.tt = Fade(Inst.TextTransparency)
                end
                -- TextScaled text fills its box, so size it from the box
                Node.ts = Round(Inst.TextScaled and math.min(Rect[4] * 0.8, 100) or Inst.TextSize * Unit)
                if Inst.TextTransparency > 0 and Alpha >= 1 then
                    Node.tt = Round(Inst.TextTransparency)
                end
                Node.ax = Inst.TextXAlignment.Name
                Node.ay = Inst.TextYAlignment.Name
                if Padding then
                    -- the text sits inside its padding (often room for an icon on the left)
                    local function Pad(U, Along)
                        return Round(U.Scale * Along + U.Offset * Unit)
                    end
                    local L, T = Pad(Padding.PaddingLeft, Rect[3]), Pad(Padding.PaddingTop, Rect[4])
                    local R, B = Pad(Padding.PaddingRight, Rect[3]), Pad(Padding.PaddingBottom, Rect[4])
                    if L ~= 0 or T ~= 0 or R ~= 0 or B ~= 0 then
                        Node.pd = { L, T, R, B }
                    end
                end
                if Inst.TextWrapped then
                    Node.wr = 1
                end
                if Inst.TextTruncate ~= Enum.TextTruncate.None then
                    Node.tr = 1
                end
                local Ok, Weight = pcall(function()
                    return Inst.FontFace.Weight.Value
                end)
                if Ok and Weight >= 600 then
                    Node.b = 1
                end
            elseif Inst:IsA("TextBox") and Inst.PlaceholderText ~= "" then
                Node.tc = Hex3(Inst.PlaceholderColor3)
                Node.ts = Round(Inst.TextSize * Unit)
                Node.ax = Inst.TextXAlignment.Name
                Node.ay = Inst.TextYAlignment.Name
            end
        elseif Inst:IsA("ImageLabel") or Inst:IsA("ImageButton") then
            if Inst.Image ~= "" and Inst.ImageTransparency < 1 then
                local Id2 = ImageId(Inst.Image)
                Node.ic = Hex3(Inst.ImageColor3)
                if Inst.ImageTransparency > 0 or Alpha < 1 then
                    Node.it = Fade(Inst.ImageTransparency)
                end
                if Inst.ScaleType == Enum.ScaleType.Slice or not Id2 then
                    -- 9-slice images are almost always rounded boxes / pills (toggle tracks, cards):
                    -- drawn as a rounded box in ImageColor3
                    Node.sh = 1
                    local Corner = Inst.SliceCenter.Min.X * Inst.SliceScale * Unit
                    Node.sr = Round(math.min(Corner > 0 and Corner or math.min(Rect[3], Rect[4]) / 2, math.min(Rect[3], Rect[4]) / 2))
                else
                    Node.im = Id2
                    Node.sc = Inst.ScaleType.Name
                    if Inst.ImageRectSize.X > 0 then
                        Node.sp = 1 -- part of a sprite sheet (the app can't cut these yet)
                    end
                end
            end
        end
        if Inst:IsA("GuiButton") then
            Node.bn = 1
        end
        -- only parts that draw something (or can be clicked) are sent; see-through layout frames
        -- just pass their children on
        if Node.bg or Node.t or Node.tc or Node.im or Node.sh or Node.s or Node.bn or Node.box then
            table.insert(Nodes, Node)
        end

        local ChildClip = Clip
        if Inst.ClipsDescendants or Inst:IsA("ScrollingFrame") then
            ChildClip = Intersect(Clip, Rect)
            if not ChildClip then
                return
            end
        end
        table.sort(Children, function(A, B)
            if A[1].ZIndex ~= B[1].ZIndex then
                return A[1].ZIndex < B[1].ZIndex
            end
            return A[2] < B[2]
        end)
        for _, Item in Children do
            Visit(Item[1], ChildClip, Cum, Alpha)
        end

        -- scrollbar (drawn by Roblox, so it isn't a frame we'd see)
        if Inst:IsA("ScrollingFrame") and Inst.ScrollBarThickness > 0 and Inst.ScrollBarImageTransparency < 1 and Inst.ScrollingEnabled then
            local Window = Inst.AbsoluteWindowSize
            local Canvas = Inst.AbsoluteCanvasSize
            if Canvas.Y > Window.Y + 1 and Window.Y > 0 then
                local Thick = Inst.ScrollBarThickness * Unit
                local Track = Rect[4]
                local Thumb = math.max(Track * Window.Y / Canvas.Y, 12)
                local Progress = math.clamp(Inst.CanvasPosition.Y / (Canvas.Y - Window.Y), 0, 1)
                local Bar = {
                    i = -Id,
                    x = Round(Rect[1] + Rect[3] - Thick),
                    y = Round(Rect[2] + (Track - Thumb) * Progress),
                    w = Round(Thick),
                    h = Round(Thumb),
                    bg = Hex3(Inst.ScrollBarImageColor3),
                    r = Round(Thick / 2),
                }
                if Inst.ScrollBarImageTransparency > 0 or Alpha < 1 then
                    Bar.bt = Fade(Inst.ScrollBarImageTransparency)
                end
                local Shown2 = Intersect({ Bar.x, Bar.y, Bar.w, Bar.h }, Clip)
                if Shown2 then
                    table.insert(Nodes, Bar)
                end
            end
        end
    end

    local Above = 1
    local Node0 = Main.Parent
    while Node0 and Node0 ~= game do
        local S = Node0:FindFirstChildOfClass("UIScale")
        if S and S.Scale > 0 then
            Above *= S.Scale
        end
        Node0 = Node0.Parent
    end
    Visit(Main, { 0, 0, Width, Height }, Above, 1)
    Entry.Nodes = ById
    return { w = Round(Width), h = Round(Height), nodes = Nodes, title = tostring(Entry.State.Title or "UI") }
end

-- is the loaded window actually on the Roblox screen? (needed for real mouse clicks)
local function MirrorOnScreen(Entry)
    local State, Lib = Entry.State, Entry.Lib
    if State.OnScreen ~= nil then
        return State.OnScreen == true -- set by the UI Loader every frame
    end
    if not Lib.Toggled then
        return false
    end
    return State.Popout ~= nil or Lib.ActiveTab == State.Tab
end

local function SendMouse(Point, Down, Move)
    if not VirtualInputManager then
        return false
    end
    for _, Entry in Libs do
        if Entry.Kind == "lib" then
            Entry.Lib.IgnoreMouseUntil = os.clock() + 0.5 -- don't switch the controller cursor off
        end
    end
    local Inset = GuiService:GetGuiInset()
    return pcall(function()
        VirtualInputManager:SendMouseMoveEvent(Point.X + Inset.X, Point.Y + Inset.Y, game)
        if not Move then
            VirtualInputManager:SendMouseButtonEvent(Point.X + Inset.X, Point.Y + Inset.Y, 0, Down, game, 0)
        end
    end)
end

-- a signal by name, or nil when that kind of object doesn't have it (a Frame has no MouseButton1Click:
-- just reading it throws, which used to stop the whole click)
local function SignalOf(Inst, Name)
    local Ok, Signal = pcall(function()
        return Inst[Name]
    end)
    if Ok and typeof(Signal) == "RBXScriptSignal" then
        return Signal
    end
    return nil
end

local function HasConnections(Signal)
    if not Signal then
        return false
    end
    if not getconnections then
        return nil -- unknown
    end
    local Ok, Connections = pcall(getconnections, Signal)
    return Ok and Connections ~= nil and #Connections > 0
end

-- what an InputBegan / InputEnded handler expects to be given (most check it's a left click)
local function FakeInput(State, Point)
    return {
        UserInputType = Enum.UserInputType.MouseButton1,
        UserInputState = State,
        KeyCode = Enum.KeyCode.Unknown,
        Position = Vector3.new(Point and Point.X or 0, Point and Point.Y or 0, 0),
        Delta = Vector3.zero,
    }
end

-- runs a signal's handlers: straight through each connection's own function where the executor lets us
-- see them (the surest way), else its firesignal; true if something was run
local function Fire(Signal, ...)
    if not Signal then
        return false
    end
    local Args = table.pack(...)
    if getconnections then
        local Ok, List = pcall(getconnections, Signal)
        if Ok and List and #List > 0 then
            local Ran = false
            for _, Connection in List do
                local Fn = nil
                pcall(function()
                    Fn = Connection.Function
                end)
                if type(Fn) == "function" then
                    task.spawn(Fn, ...)
                    Ran = true
                elseif pcall(function()
                    Connection:Fire(table.unpack(Args, 1, Args.n))
                end) then
                    Ran = true
                end
            end
            if Ran then
                return true
            end
        end
    end
    if firesignal then
        return (pcall(firesignal, Signal, ...))
    end
    return false
end

-- fires a button's own click handlers (works with Roblox in the background and the UI hidden)
-- toggles are often a plain Frame with its own InputBegan / InputEnded listeners, not a GuiButton
local function FireButton(Button, Point)
    if not Button or not (firesignal or getconnections) then
        return false
    end
    local X, Y = Point and Point.X or 0, Point and Point.Y or 0
    for _, Name in { "MouseButton1Click", "Activated" } do
        local Signal = SignalOf(Button, Name)
        if Signal and HasConnections(Signal) ~= false and Fire(Signal) then
            return true, Name
        end
    end
    local Down = SignalOf(Button, "MouseButton1Down")
    if HasConnections(Down) then
        Fire(Down, X, Y)
        Fire(SignalOf(Button, "MouseButton1Up"), X, Y)
        return true, "MouseButton1Down"
    end
    local Began = SignalOf(Button, "InputBegan")
    if HasConnections(Began) then
        Fire(Began, FakeInput(Enum.UserInputState.Begin, Point))
        Fire(SignalOf(Button, "InputEnded"), FakeInput(Enum.UserInputState.End, Point))
        return true, "InputBegan"
    end
    return false
end

-- for Ctrl+click: how a click on this part would be handled
local function ClickReport(Button)
    local function Count(Name)
        local Signal = Button and SignalOf(Button, Name)
        if not Signal then
            return "-"
        end
        if not getconnections then
            return "?"
        end
        local Ok, List = pcall(getconnections, Signal)
        return Ok and List and tostring(#List) or "?"
    end
    local Lines = {
        "Click goes to: " .. (Button and (Button.ClassName .. " " .. Button:GetFullName()) or "nothing (no button found above it)"),
        "  handlers: MouseButton1Click=" .. Count("MouseButton1Click") .. " Activated=" .. Count("Activated") .. " MouseButton1Down=" .. Count("MouseButton1Down") .. " InputBegan=" .. Count("InputBegan"),
        "  executor: firesignal=" .. tostring(firesignal ~= nil) .. " getconnections=" .. tostring(getconnections ~= nil) .. " VirtualInputManager=" .. tostring(VirtualInputManager ~= nil),
    }
    return Lines
end

local function Big(Node, Window)
    if not Window then
        return false
    end
    local Ok, Size, Whole = pcall(function()
        return Node.AbsoluteSize, Window.AbsoluteSize
    end)
    return not Ok or (Size.X >= Whole.X * 0.6 and Size.Y >= Whole.Y * 0.4)
end

local function ButtonFor(Inst, Stop, Window)
    local Ok0, IsBox = pcall(function()
        return Inst:IsA("TextBox")
    end)
    if Ok0 and IsBox then
        return nil -- typed into from the app; clicking it does nothing here
    end
    local Node = Inst
    while Node and Node ~= Stop do
        local Ok, IsButton = pcall(function()
            return Node:IsA("GuiButton")
        end)
        if Ok and IsButton then
            return Node
        end
        -- (not a big panel or the window itself: those listen for dragging, not clicks)
        if (HasConnections(SignalOf(Node, "MouseButton1Down")) or HasConnections(SignalOf(Node, "InputBegan"))) and not Big(Node, Window) then
            return Node
        end
        local OkP, Parent = pcall(function()
            return Node.Parent
        end)
        Node = OkP and Parent or nil
    end
    return nil
end

-- sliders / drag areas track the press itself (their own MouseButton1Down, then UserInputService while
-- held), so they need a real on-screen mouse; plain buttons and toggles are just fired
local function NeedsMouse(Button)
    if not Button then
        return true
    end
    local Clicks = HasConnections(SignalOf(Button, "MouseButton1Click")) or HasConnections(SignalOf(Button, "Activated"))
    if HasConnections(SignalOf(Button, "MouseButton1Down")) then
        return not Clicks -- a press effect plus a click handler is still just a button
    end
    return HasConnections(SignalOf(Button, "MouseButton1Click")) == false and HasConnections(SignalOf(Button, "Activated")) == false
        and HasConnections(SignalOf(Button, "InputBegan")) == false
end

-- the top-most button that sits under a point (the live view's own units, from the window's corner):
-- for clicks that land on a row whose button is a clear overlay next to it, not above it
local function ButtonAt(Main, X, Y, Scale)
    local Origin = Main.AbsolutePosition
    local Best, BestZ = nil, -math.huge
    local Ok, All = pcall(function()
        return Main:GetDescendants()
    end)
    if not Ok then
        return nil
    end
    for Index, Inst in All do
        local IsButton = false
        pcall(function()
            IsButton = Inst:IsA("GuiButton")
        end)
        if IsButton then
            local Hit = false
            pcall(function()
                local P, S = (Inst.AbsolutePosition - Origin) / Scale, Inst.AbsoluteSize / Scale
                if X >= P.X and Y >= P.Y and X <= P.X + S.X and Y <= P.Y + S.Y and S.X > 0 and S.Y > 0 then
                    local Node, Shown = Inst, true
                    while Node and Node ~= Main.Parent do
                        if Node:IsA("GuiObject") and not Node.Visible then
                            Shown = false
                            break
                        end
                        Node = Node.Parent
                    end
                    Hit = Shown
                end
            end)
            -- later in the tree and higher ZIndex draw on top
            local Z = (Inst.ZIndex or 0) * 100000 + Index
            if Hit and Z > BestZ then
                Best, BestZ = Inst, Z
            end
        end
    end
    return Best
end

local function MirrorInput(Data)
    local Entry = Selected
    if Data.e then
        for _, Other in Libs do
            if Other.Id == Data.e then
                Entry = Other
            end
        end
    end
    if not Entry or Entry.Kind ~= "mirror" then
        return
    end
    local Main = MirrorRoot(Entry.State) -- the same corner the live view measures from
    if not Main then
        return
    end
    local Inst = Entry.Nodes[Data.id]

    if Data.ev == "text" then
        if Inst and Inst:IsA("TextBox") then
            Inst.Text = tostring(Data.value or "")
            if firesignal then
                pcall(firesignal, Inst.FocusLost, true)
            end
        end
        return
    elseif Data.ev == "wheel" then
        local Node = Inst
        while Node and Node ~= Main.Parent do
            if Node:IsA("ScrollingFrame") then
                local Max = Node.AbsoluteCanvasSize.Y - Node.AbsoluteWindowSize.Y
                local Y = math.clamp(Node.CanvasPosition.Y + (tonumber(Data.dy) or 0), 0, math.max(Max, 0))
                Node.CanvasPosition = Vector2.new(Node.CanvasPosition.X, Y)
                return
            end
            Node = Node.Parent
        end
        return
    end

    -- a text box is typed into in the app (sent as "text"), so pressing it here does nothing
    local OkBox, IsBox = pcall(function()
        return Inst and Inst:IsA("TextBox")
    end)
    if OkBox and IsBox then
        return
    end

    local Scale = MirrorScale(Main)
    local Point = Main.AbsolutePosition + Vector2.new(tonumber(Data.x) or 0, tonumber(Data.y) or 0) * Scale
    -- the loaded UI's ScreenGui may not leave room for the top bar; mouse events want our space
    if typeof(Entry.Lib) == "table" and Entry.Lib.ToOurSpace then
        local Ok, Ours = pcall(Entry.Lib.ToOurSpace, Entry.Lib, Main)
        if Ok then
            Point = Ours + Vector2.new(tonumber(Data.x) or 0, tonumber(Data.y) or 0) * Scale
        end
    end

    local Button = Inst and ButtonFor(Inst, Main.Parent, Main)
    if not Button and (Data.ev == "down" or Data.ev == "up") then
        Button = ButtonAt(Main, tonumber(Data.x) or 0, tonumber(Data.y) or 0, Scale)
    end

    if Data.ev == "down" then
        -- plain buttons / toggles: pressed directly when you let go
        Entry.Pressing = nil
        if not NeedsMouse(Button) then
            Entry.Pressing = Button
            return
        end
        if MirrorOnScreen(Entry) and VirtualInputManager then
            Entry.MouseDown = SendMouse(Point, true)
        end
        return
    elseif Data.ev == "move" then
        if Entry.MouseDown then
            SendMouse(Point, false, true)
        end
        return
    elseif Data.ev == "up" then
        if Entry.MouseDown then
            Entry.MouseDown = false
            SendMouse(Point, false)
            return
        end
        local Target = Entry.Pressing or Button
        Entry.Pressing = nil
        if Data.click and Target then
            local Ok, Fired = pcall(FireButton, Target, Point)
            if Ok and Fired then
                return
            end
        end
        -- nothing to fire (or it wouldn't take): a real click where it sits, when it's on screen
        if Data.click and MirrorOnScreen(Entry) and VirtualInputManager then
            if SendMouse(Point, true) then
                task.wait(0.03)
                SendMouse(Point, false)
                return
            end
        end
        if Data.click then
            Send({ type = "hint", text = "Open this UI's OffLoad tab in Roblox (or pop it out) to use this part" })
        end
    end
end

--// Layout \\--
local function Text(Value)
    if Value == nil then
        return ""
    end
    return tostring(Value)
end

local function Hex(Color)
    return typeof(Color) == "Color3" and Color:ToHex() or "ffffff"
end

-- shown inside its groupbox (collapsed groupboxes / inactive tabbox tabs still count)
local function ShownIn(Holder, Stop)
    local Node = Holder
    while Node and Node ~= Stop do
        if Node:IsA("GuiObject") and not Node.Visible then
            return false
        end
        Node = Node.Parent
    end
    return Node == Stop
end

local function Position(Inst)
    local Ok, Value = pcall(function()
        return Inst.AbsolutePosition
    end)
    return Ok and Value or Vector2.zero
end

local function CollectElements(Box, Into)
    for _, Element in Box.Elements or {} do
        table.insert(Into, Element)
    end
    for _, Depbox in Box.DependencyBoxes or {} do
        CollectElements(Depbox, Into)
    end
end

local function ValueOf(Element)
    local Type = Element.Type
    if Type == "Toggle" then
        return Element.Value == true
    elseif Type == "Slider" then
        return tonumber(Element.Value) or 0
    elseif Type == "Input" then
        return Text(Element.Value)
    elseif Type == "Dropdown" then
        if Element.Multi then
            local List = {}
            for Value, On in Element.Value or {} do
                if On then
                    table.insert(List, typeof(Value) == "Instance" and Value.Name or tostring(Value))
                end
            end
            table.sort(List)
            return List
        end
        local Value = Element.Value
        if Value == nil then
            return nil
        end
        return typeof(Value) == "Instance" and Value.Name or tostring(Value)
    elseif Type == "KeyPicker" then
        return { key = Text(Element.DisplayValue or Element.Value), mode = Text(Element.Mode), on = Element.Toggled == true }
    elseif Type == "ColorPicker" then
        return { hex = Hex(Element.Value), a = tonumber(Element.Transparency) or 0 }
    end
    return nil
end

local function BuildLayout(Lib)
    local Reverse = {}
    for Idx, Element in Lib.Toggles or {} do
        Reverse[Element] = "t:" .. tostring(Idx)
    end
    for Idx, Element in Lib.Options or {} do
        Reverse[Element] = "o:" .. tostring(Idx)
    end

    KeyMap = {}
    DropdownLookup = {}
    local Values = {}
    local Counter = 0
    local function KeyFor(Element)
        local Key = Reverse[Element]
        if not Key then
            Counter += 1
            Key = "e:" .. Counter
        end
        KeyMap[Key] = Element
        local Value = ValueOf(Element)
        if Value ~= nil or Element.Type == "Dropdown" then
            Values[Key] = Value
        end
        return Key
    end

    local function Addons(Element)
        local List = {}
        for _, Addon in Element.Addons or {} do
            local Key = KeyFor(Addon)
            if Addon.Type == "KeyPicker" then
                table.insert(List, { k = Key, t = "key", press = Addon.Mode == "Press" })
            elseif Addon.Type == "ColorPicker" then
                table.insert(List, { k = Key, t = "color", title = Text(Addon.Title) })
            end
        end
        return List
    end

    local function Serialize(Element)
        local Type = Element.Type
        local Key = KeyFor(Element)
        local Base = { k = Key, text = Text(Element.Text), disabled = Element.Disabled == true }
        if Type == "Toggle" then
            Base.t = "toggle"
            Base.variant = Element.Variant == "Checkbox" and "checkbox" or "switch"
            Base.risky = Element.Risky == true
            Base.addons = Addons(Element)
        elseif Type == "Slider" then
            Base.t = "slider"
            Base.min = tonumber(Element.Min) or 0
            Base.max = tonumber(Element.Max) or 100
            Base.rounding = tonumber(Element.Rounding) or 0
            Base.suffix = Text(Element.Suffix)
        elseif Type == "Input" then
            Base.t = "input"
            Base.numeric = Element.Numeric == true
            Base.placeholder = Text(Element.Placeholder)
        elseif Type == "Dropdown" then
            Base.t = "dropdown"
            Base.multi = Element.Multi == true
            Base.allowNull = Element.AllowNull == true
            local Shown, Lookup = {}, {}
            for _, Value in Element.Values or {} do
                local Name = typeof(Value) == "Instance" and Value.Name or tostring(Value)
                table.insert(Shown, Name)
                Lookup[Name] = Value
            end
            DropdownLookup[Key] = Lookup
            Base.values = Shown
        elseif Type == "Button" then
            Base.t = "button"
            Base.risky = Element.Risky == true
            if Element.SubButton then
                Base.sub = { text = Text(Element.SubButton.Text), risky = Element.SubButton.Risky == true }
            end
        elseif Type == "Label" then
            Base.t = "label"
            Base.wrap = Element.DoesWrap == true
            Base.addons = Addons(Element)
        elseif Type == "Divider" then
            Base.t = "divider"
        else
            Base.t = "other"
            Base.kind = Text(Type)
        end
        return Base
    end

    local function BoxElements(Box, Stop)
        local List = {}
        CollectElements(Box, List)
        local Shown = {}
        for _, Element in List do
            local Holder = Element.Holder or Element.Base
            if typeof(Holder) == "Instance" and Element.Visible ~= false and ShownIn(Holder, Stop) then
                table.insert(Shown, { Element = Element, Pos = Position(Holder) })
            end
        end
        table.sort(Shown, function(A, B)
            if math.abs(A.Pos.Y - B.Pos.Y) > 2 then
                return A.Pos.Y < B.Pos.Y
            end
            return A.Pos.X < B.Pos.X
        end)
        local Out = {}
        for _, Item in Shown do
            table.insert(Out, Serialize(Item.Element))
        end
        return Out
    end

    -- groupbox -> live view entry id (UI Loader)
    local Embeds = {}
    for _, Entry in Libs do
        if Entry.Kind == "mirror" and Entry.Lib == Lib and Entry.State.Groupbox and Entry.State.Docked ~= false then
            Embeds[Entry.State.Groupbox] = Entry.Id
        end
    end

    local Tabs = {}
    for Name, Tab in Lib.Tabs do
        local Button = Tab.Button
        if typeof(Button) == "Instance" and Button.Visible and Tab.Groupboxes then
            local Left = Tab.Sides and Tab.Sides[1]
            local Boxes = {}
            for BoxName, Groupbox in Tab.Groupboxes do
                local Holder = Groupbox.BoxHolder or Groupbox.Holder
                if typeof(Holder) == "Instance" and Holder.Visible ~= false then
                    table.insert(Boxes, {
                        name = Text(BoxName),
                        side = (Left and Holder:IsDescendantOf(Left)) and 1 or 2,
                        y = Position(Holder).Y,
                        elements = BoxElements(Groupbox, Groupbox.Container),
                        embed = Embeds[Groupbox],
                    })
                end
            end
            for TabboxName, Tabbox in Tab.Tabboxes or {} do
                for SubName, SubTab in Tabbox.Tabs or {} do
                    local Container = SubTab.Container
                    if typeof(Container) == "Instance" then
                        table.insert(Boxes, {
                            name = (typeof(TabboxName) == "string" and (TabboxName .. " · ") or "") .. Text(SubName),
                            side = (Left and Container:IsDescendantOf(Left)) and 1 or 2,
                            y = Position(Container.Parent or Container).Y,
                            elements = BoxElements(SubTab, Container),
                        })
                    end
                end
            end
            table.sort(Boxes, function(A, B)
                return A.y < B.y
            end)
            for _, Box in Boxes do
                Box.y = nil
            end
            table.insert(Tabs, {
                name = Text(Name),
                icon = (typeof(Tab.IconName) == "string" and Tab.IconName) or (typeof(Tab.Icon) == "string" and Tab.Icon) or nil,
                order = Position(Button).Y,
                boxes = Boxes,
            })
        end
    end
    table.sort(Tabs, function(A, B)
        return A.order < B.order
    end)
    for _, Tab in Tabs do
        Tab.order = nil
    end

    local Scheme = Lib.Scheme or {}
    local Layout = {
        title = Text(Lib.WindowTitle or "UI"),
        theme = {
            background = Hex(Scheme.BackgroundColor),
            main = Hex(Scheme.MainColor),
            accent = Hex(Scheme.AccentColor),
            outline = Hex(Scheme.OutlineColor),
            font = Hex(Scheme.FontColor),
        },
        tabs = Tabs,
    }
    return Layout, Values
end

-- After a click in a live view, quick updates (to show what the click did) for a moment
local MirrorBurst = {} -- times to take an extra snapshot
local function MirrorActive()
    return MirrorBurst[1] ~= nil
end
local function NoteMirrorInput()
    local Now = os.clock()
    MirrorBurst = { Now + 0.04, Now + 0.15, Now + 0.35, Now + 0.7 }
end

local function SendRaw(Text)
    if not Socket then
        return
    end
    local Sent = pcall(function()
        Socket:Send(Text)
    end)
    if not Sent then
        Socket = nil
    end
end

-- Sends what changed since last time: the parts that are new or different, the ones that went,
-- and the drawing order only when it changed. The whole thing only the first time (or on refresh).
-- Snapshots that take long are spaced out, so the game keeps its frame rate.
local function SyncMirror(Entry)
    local Now = os.clock()
    -- up to ~60 a second while it's cheap; a slow snapshot waits a few times its own cost so the game keeps its frame rate
    local Wait = math.max(1 / 60, (Entry.Cost or 0) * 4)
    local Due = Now - (Entry.LastSent or 0) >= Wait
    if not Due and MirrorBurst[1] and Now >= MirrorBurst[1] and Now - (Entry.LastSent or 0) >= math.max(0.03, (Entry.Cost or 0) * 2) then
        Due = true
    end
    if not Due then
        return
    end
    while MirrorBurst[1] and MirrorBurst[1] <= Now do
        table.remove(MirrorBurst, 1)
    end
    Entry.LastSent = Now
    local Started = os.clock()
    local Ok, Snapshot = pcall(MirrorSnapshot, Entry)
    if not Ok or not Snapshot then
        return
    end
    local Full = Entry.Signature == nil or Entry.Prev == nil
    local Prev = Full and {} or Entry.Prev
    local Next, Changed, Order = {}, {}, table.create(#Snapshot.nodes)
    for Index, Node in Snapshot.nodes do
        local Encoded = HttpService:JSONEncode(Node)
        Next[Node.i] = Encoded
        Order[Index] = Node.i
        if Prev[Node.i] ~= Encoded then
            table.insert(Changed, Encoded)
        end
    end
    local Removed = {}
    if not Full then
        for Id in Prev do
            if not Next[Id] then
                table.insert(Removed, Id)
            end
        end
    end
    local OrderKey = table.concat(Order, ",")
    local Head = HttpService:JSONEncode({ w = Snapshot.w, h = Snapshot.h, title = Snapshot.title })
    local OrderChanged = OrderKey ~= Entry.OrderKey
    Entry.Prev, Entry.Signature, Entry.OrderKey = Next, true, OrderKey
    Entry.Cost = (Entry.Cost or 0) * 0.7 + (os.clock() - Started) * 0.3
    if not Full and #Changed == 0 and #Removed == 0 and not OrderChanged and Head == Entry.Head then
        return -- nothing changed
    end
    Entry.Head = Head
    -- built by hand from the parts already encoded above (no second encode of everything)
    local Parts = {
        '{"type":"mirror","id":', tostring(Entry.Id),
        ',"full":', Full and "true" or "false",
        ',"head":', Head,
        ',"set":[', table.concat(Changed, ","), "]",
    }
    if #Removed > 0 then
        table.insert(Parts, ',"del":[' .. table.concat(Removed, ",") .. "]")
    end
    if Full or OrderChanged then
        table.insert(Parts, ',"order":[' .. OrderKey .. "]")
    end
    table.insert(Parts, "}")
    SendRaw(table.concat(Parts))
end

local function Sync()
    if not Selected then
        return
    end
    if Selected.Kind == "mirror" then
        SyncMirror(Selected)
        -- whether it's open in Roblox (the app's In game switch)
        local Lib = Selected.Lib
        local Shown = Lib and Lib.Toggled == true and Lib.ActiveTab == Selected.State.Tab
        if Bridge.LastShown ~= Shown then
            Bridge.LastShown = Shown
            Send({ type = "shown", shown = Shown == true })
        end
        return
    end
    -- UIs in the selected Rhyolite UI's OffLoad tabs are shown inside its groupboxes in the app too
    for _, Entry in Libs do
        if Entry.Kind == "mirror" and Entry.Lib == Selected.Lib then
            SyncMirror(Entry)
        end
    end
    -- the Rhyolite layout itself: no more often than before (the loop now wakes more often for live views)
    local Now = os.clock()
    if Now - (Bridge.LastLayout or 0) < 0.15 then
        return
    end
    Bridge.LastLayout = Now
    local Lib = Selected.Lib
    local Ok, Layout, Values = pcall(BuildLayout, Lib)
    if not Ok then
        return
    end
    local Signature = HttpService:JSONEncode(Layout)
    if Signature ~= LastSignature then
        LastSignature = Signature
        LastValues = {}
        for Key, Value in Values do
            LastValues[Key] = HttpService:JSONEncode({ Value })
        end
        Send({ type = "layout", id = Selected.Id, layout = Layout, values = Values, shown = Lib.Toggled == true })
        return
    end
    local Changes, Any = {}, false
    for Key, Value in Values do
        local Encoded = HttpService:JSONEncode({ Value })
        if LastValues[Key] ~= Encoded then
            LastValues[Key] = Encoded
            Changes[Key] = Value
            Any = true
        end
    end
    if Any then
        Send({ type = "values", values = Changes })
    end
    if Bridge.LastShown ~= Lib.Toggled then
        Bridge.LastShown = Lib.Toggled
        Send({ type = "shown", shown = Lib.Toggled == true })
    end
end

--// Commands from the app \\--
local function Apply(Key, Value)
    local Element = KeyMap[Key]
    if not Element or Element.Disabled then
        return
    end
    local Type = Element.Type
    if Type == "Toggle" then
        Element:SetValue(Value == true)
    elseif Type == "Slider" then
        Element:SetValue(tonumber(Value))
    elseif Type == "Input" then
        Element:SetValue(Text(Value))
    elseif Type == "Dropdown" then
        local Lookup = DropdownLookup[Key] or {}
        if Element.Multi then
            local Table = {}
            for _, Name in (typeof(Value) == "table" and Value or {}) do
                local Real = Lookup[Name]
                if Real ~= nil then
                    Table[Real] = true
                end
            end
            Element:SetValue(Table)
        else
            if Value == nil then
                Element:SetValue(nil)
            else
                Element:SetValue(Lookup[Value] ~= nil and Lookup[Value] or Value)
            end
        end
    elseif Type == "KeyPicker" and typeof(Value) == "table" then
        Element:SetValue({ Value.key or Element.Value, Value.mode or Element.Mode })
    elseif Type == "ColorPicker" and typeof(Value) == "table" then
        local Ok, Color = pcall(Color3.fromHex, tostring(Value.hex))
        if Ok then
            Element:SetValueRGB(Color, tonumber(Value.a) or Element.Transparency)
        end
    end
end

local function Press(Key, Sub)
    local Element = KeyMap[Key]
    if not Element or Element.Type ~= "Button" then
        return
    end
    local Target = Sub and Element.SubButton or Element
    if Target and not Target.Disabled and typeof(Target.Func) == "function" then
        task.spawn(pcall, Target.Func)
    end
end

--// The bridge's own Rhyolite, hidden: UIs loaded from the app go into its OffLoad tabs, so they show
--// in the app without loading a Rhyolite UI yourself, and stay hidden in Roblox until opened from the app \\--
local LibraryURL = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/Library.lua"
local function EnsureHost()
    if Bridge.Host and not Bridge.Host.Unloaded then
        return Bridge.Host
    end
    if Bridge.HostLoading then
        local Started = os.clock()
        repeat
            task.wait(0.1)
        until not Bridge.HostLoading or os.clock() - Started > 30
        return Bridge.Host
    end
    Bridge.HostLoading = true
    local Ok, Err = pcall(function()
        local Env = getgenv and getgenv() or _G
        local PreviousLibrary = Env.Library -- (the library sets this; a script's own UI keeps it)
        local Lib = loadstring(game:HttpGet(LibraryURL))()
        Env.Library = PreviousLibrary
        Lib.IsRhyoliteHost = true
        Lib:CreateWindow({
            Title = "Rhyolite",
            Footer = "UIs loaded from the app",
            AutoShow = false,
            Loading = false,
            Notch = false,
            Chatbox = false,
            GamepadSupport = false,
            ShowMobileButtons = false,
            ShowCustomCursor = false,
            ToggleKeybind = false, -- only the app opens it
        })
        Bridge.Host = Lib
    end)
    Bridge.HostLoading = false
    if not Ok then
        warn("[Rhyolite Bridge] Couldn't start the hidden Rhyolite for OffLoad: " .. tostring(Err))
    end
    return Bridge.Host
end

-- a loadstring from the app's Load UI: into an OffLoad tab of the hidden Rhyolite
local function OffLoad(Source)
    Send({ type = "run", ok = true, pending = true, text = "Getting Rhyolite ready..." })
    local Host = EnsureHost()
    if not Host then
        return Send({ type = "run", ok = false, text = "Couldn't start Rhyolite in Roblox (see the executor's console)" })
    end
    local Before = #Libs
    local Ok, Err = pcall(function()
        Host:LoadExternalUI(Source)
    end)
    if not Ok then
        return Send({ type = "run", ok = false, text = "Couldn't load it: " .. tostring(Err) })
    end
    Send({ type = "run", ok = true, pending = true, text = "Running in Roblox..." })
    local Started = os.clock()
    while os.clock() - Started < 40 and Bridge.Running do
        Scan()
        if #Libs > Before then
            Sync()
            return Send({ type = "run", ok = true, text = "Loaded" })
        end
        task.wait(0.25)
    end
    Send({ type = "run", ok = false, text = "No UI showed up (the OffLoad tab in Roblox may say why)" })
end

local function Run(Source)
    if typeof(loadstring) ~= "function" then
        return Send({ type = "run", ok = false, text = "loadstring isn't available" })
    end
    local Fn, CompileError = loadstring(Source)
    if not Fn then
        return Send({ type = "run", ok = false, text = "Script error: " .. tostring(CompileError) })
    end
    Send({ type = "run", ok = true, pending = true, text = "Running in Roblox..." })
    local Before = #Libs
    local Failed = nil
    task.spawn(function()
        local Ok, Err = pcall(Fn)
        if not Ok then
            Failed = tostring(Err)
        end
    end)
    local Started = os.clock()
    while os.clock() - Started < 30 and Bridge.Running do
        Scan()
        if #Libs > Before then
            Sync()
            return Send({ type = "run", ok = true, text = "Loaded" })
        end
        if Failed and os.clock() - Started > 3 then
            return Send({ type = "run", ok = false, text = "Script error: " .. Failed })
        end
        task.wait(0.25)
    end
    Send({ type = "run", ok = false, text = Failed and ("Script error: " .. Failed) or "No Rhyolite / Obsidian UI showed up" })
end

--// Script editor in the app: check and execute Luau \\--
-- "check": compiles only and returns Roblox's own error (with its line). "exec": runs the code; its
-- print / warn output and errors are sent back to the editor (tagged with the editor's run id).
local function CompileForEditor(Source)
    if typeof(loadstring) ~= "function" then
        return nil, "loadstring isn't available in this executor"
    end
    local Ok, Fn, Err = pcall(loadstring, Source, "=Editor")
    if not Ok then
        return nil, tostring(Fn)
    end
    return Fn, Err and tostring(Err) or nil
end

local function LineOf(Message)
    return tonumber(tostring(Message):match(":(%d+):"))
end

local function CheckForEditor(Data)
    local Fn, Err = CompileForEditor(tostring(Data.source or ""))
    Send({ type = "check", tag = Data.tag, ok = Fn ~= nil, error = Err, line = Err and LineOf(Err) or nil })
end

local function ExecForEditor(Data)
    local Tag = Data.tag
    local Fn, Err = CompileForEditor(tostring(Data.source or ""))
    if not Fn then
        return Send({ type = "exec", tag = Tag, ok = false, error = Err, line = LineOf(Err) })
    end
    -- print / warn also go to the editor's output (and still to Roblox's console)
    local Sent, Window = 0, os.clock()
    local function Out(Kind, ...)
        local Parts = table.pack(...)
        for Index = 1, Parts.n do
            Parts[Index] = tostring(Parts[Index])
        end
        if os.clock() - Window > 1 then
            Window, Sent = os.clock(), 0
        end
        Sent += 1
        if Sent <= 120 then -- a print in a fast loop can't flood the app
            Send({ type = "output", tag = Tag, kind = Kind, text = table.concat(Parts, " ", 1, Parts.n) })
        end
    end
    local Captured = false
    if typeof(setfenv) == "function" and typeof(getfenv) == "function" then
        Captured = pcall(function()
            local Base = getfenv(Fn)
            local Env = setmetatable({
                print = function(...)
                    Out("print", ...)
                    return print(...)
                end,
                warn = function(...)
                    Out("warn", ...)
                    return warn(...)
                end,
            }, {
                __index = Base,
                __newindex = function(_, Key, Value)
                    Base[Key] = Value
                end,
            })
            setfenv(Fn, Env)
        end)
    end
    Send({ type = "exec", tag = Tag, ok = true, started = true, captured = Captured })
    local Started = os.clock()
    task.spawn(function()
        local Ok, RunError = pcall(Fn)
        if Ok then
            Send({ type = "exec", tag = Tag, ok = true, done = true, ms = math.floor((os.clock() - Started) * 1000) })
        else
            Send({ type = "exec", tag = Tag, ok = false, done = true, error = tostring(RunError), line = LineOf(RunError) })
        end
    end)
end

--// Player page in the app: walk speed, jump power, noclip \\--
local RunService = cloneref(game:GetService("RunService"))
local Mods = { WalkSpeed = nil, JumpPower = nil, Noclip = false, Fly = false }
local Defaults = {}
local NoclipParts = {}

local function MyHumanoid()
    local Character = Players.LocalPlayer and Players.LocalPlayer.Character
    return Character and Character:FindFirstChildOfClass("Humanoid"), Character
end

local function CurrentJump(Humanoid)
    if Humanoid.UseJumpPower then
        return Humanoid.JumpPower
    end
    -- JumpHeight -> the JumpPower that gives the same height
    return math.sqrt(2 * workspace.Gravity * Humanoid.JumpHeight)
end

--// saved settings (executor workspace): keybinds, step sizes, chosen speed / jump \\--
local UserInputService = cloneref(game:GetService("UserInputService"))
local SaveFile = "RhyoliteLoader/player.json"
local Settings = {
    binds = { speedUp = "Equals", speedDown = "Minus", jumpUp = "RightBracket", jumpDown = "LeftBracket", noclip = "N" },
    padBinds = {}, -- controller: "ButtonL1+DPadUp" (hold the first, press the second) or a single button
    speedStep = 5,
    jumpStep = 10,
    flySpeed = 60,
    walkspeed = nil,
    jumppower = nil,
}
pcall(function()
    if isfile and isfile(SaveFile) then
        local Saved = HttpService:JSONDecode(readfile(SaveFile))
        if typeof(Saved) == "table" then
            for Key, Value in Saved do
                if (Key == "binds" or Key == "padBinds") and typeof(Value) == "table" then
                    for Name, Bind in Value do
                        Settings[Key][Name] = Bind ~= "" and Bind or nil
                    end
                else
                    Settings[Key] = Value
                end
            end
        end
    end
end)
local GfxDefaults = {
    fps = 0,
    distance = 0,
    quality = 0,
    shadows = true,
    render3d = true,
    loading = true,
    particles = true,
    effects = true,
    textures = true,
    plastic = false,
    water = true,
    clouds = true,
    sound = true,
}
if typeof(Settings.gfx) ~= "table" then
    Settings.gfx = {}
end
for Key, Value in GfxDefaults do
    if Settings.gfx[Key] == nil then
        Settings.gfx[Key] = Value
    end
end
Mods.WalkSpeed = tonumber(Settings.walkspeed)
Mods.JumpPower = tonumber(Settings.jumppower)

local SavePending = false
local function SaveSettings()
    if SavePending or not writefile then
        return
    end
    SavePending = true
    task.delay(0.5, function()
        SavePending = false
        pcall(function()
            if makefolder and isfolder and not isfolder("RhyoliteLoader") then
                makefolder("RhyoliteLoader")
            end
            local Out = table.clone(Settings)
            Out.binds, Out.padBinds = {}, {}
            for Name, Bind in Settings.binds do
                Out.binds[Name] = Bind or ""
            end
            for Name, Bind in Settings.padBinds do
                Out.padBinds[Name] = Bind or ""
            end
            writefile(SaveFile, HttpService:JSONEncode(Out))
        end)
    end)
end

local function PlayerState()
    local Humanoid = MyHumanoid()
    local Values = {
        ["p:walkspeed"] = Mods.WalkSpeed or (Humanoid and Round(Humanoid.WalkSpeed)) or 16,
        ["p:jumppower"] = Mods.JumpPower or (Humanoid and Round(CurrentJump(Humanoid))) or 50,
        ["p:noclip"] = Mods.Noclip,
        ["p:fly"] = Mods.Fly,
        ["p:flySpeed"] = tonumber(Settings.flySpeed) or 60,
        ["p:speedStep"] = Settings.speedStep,
        ["p:jumpStep"] = Settings.jumpStep,
    }
    for Key, Value in Settings.gfx do
        Values["g:" .. Key] = Value
    end
    for _, Name in { "speedUp", "speedDown", "jumpUp", "jumpDown", "noclip", "fly" } do
        Values["p:key_" .. Name] = { key = Settings.binds[Name] or "None" }
        Values["p:pad_" .. Name] = { key = Settings.padBinds[Name] or "None" }
    end
    return { type = "playerState", values = Values }
end

local LastPlayerState
local function SendPlayerState(Force)
    local State = PlayerState()
    local Encoded = HttpService:JSONEncode(State)
    if Force or Encoded ~= LastPlayerState then
        LastPlayerState = Encoded
        Send(State)
    end
end

-- keep the chosen values (games and respawns reset them)
local function ApplyMods()
    local Humanoid = MyHumanoid()
    if not Humanoid then
        return
    end
    if Defaults.WalkSpeed == nil then
        Defaults.WalkSpeed = Humanoid.WalkSpeed
        Defaults.UseJumpPower = Humanoid.UseJumpPower
        Defaults.JumpPower = Humanoid.JumpPower
        Defaults.JumpHeight = Humanoid.JumpHeight
    end
    if Mods.WalkSpeed and Humanoid.WalkSpeed ~= Mods.WalkSpeed then
        Humanoid.WalkSpeed = Mods.WalkSpeed
    end
    if Mods.JumpPower then
        if not Humanoid.UseJumpPower then
            Humanoid.UseJumpPower = true
        end
        if Humanoid.JumpPower ~= Mods.JumpPower then
            Humanoid.JumpPower = Mods.JumpPower
        end
    end
end

local NoclipConnection
local function SetNoclip(On)
    Mods.Noclip = On
    if NoclipConnection then
        NoclipConnection:Disconnect()
        NoclipConnection = nil
    end
    if On then
        NoclipConnection = RunService.Stepped:Connect(function()
            local _, Character = MyHumanoid()
            if not Character then
                return
            end
            for _, Part in Character:GetDescendants() do
                if Part:IsA("BasePart") and Part.CanCollide then
                    Part.CanCollide = false
                    NoclipParts[Part] = true
                end
            end
        end)
    else
        for Part in NoclipParts do
            if Part.Parent and Part.Name ~= "HumanoidRootPart" then
                Part.CanCollide = true
            end
        end
        table.clear(NoclipParts)
    end
end

--// fly: move where the camera points; Space / A up, Ctrl / B down \\--
local FlyConnection, FlyVelocity, FlyGyro
local function ClearFlyMovers()
    for _, Mover in { FlyVelocity, FlyGyro } do
        if Mover then
            Mover:Destroy()
        end
    end
    FlyVelocity, FlyGyro = nil, nil
end

local function SetFly(On)
    Mods.Fly = On
    if FlyConnection then
        FlyConnection:Disconnect()
        FlyConnection = nil
    end
    ClearFlyMovers()
    local Humanoid = MyHumanoid()
    if not On then
        if Humanoid then
            Humanoid.PlatformStand = false
        end
        return
    end
    FlyConnection = RunService.Heartbeat:Connect(function()
        local Humanoid, Character = MyHumanoid()
        local Root = Character and Character:FindFirstChild("HumanoidRootPart")
        local Camera = workspace.CurrentCamera
        if not (Humanoid and Root and Camera) or Humanoid.Health <= 0 then
            ClearFlyMovers()
            return
        end
        -- recreated after a respawn
        if not FlyVelocity or FlyVelocity.Parent ~= Root then
            ClearFlyMovers()
            FlyVelocity = Instance.new("BodyVelocity")
            FlyVelocity.MaxForce = Vector3.new(1e9, 1e9, 1e9)
            FlyVelocity.Velocity = Vector3.zero
            FlyVelocity.Parent = Root
            FlyGyro = Instance.new("BodyGyro")
            FlyGyro.MaxTorque = Vector3.new(1e9, 1e9, 1e9)
            FlyGyro.P = 9e4
            FlyGyro.Parent = Root
        end
        Humanoid.PlatformStand = true
        local Look, Right = Camera.CFrame.LookVector, Camera.CFrame.RightVector
        local FlatLook = Vector3.new(Look.X, 0, Look.Z)
        local FlatRight = Vector3.new(Right.X, 0, Right.Z)
        local Move = Humanoid.MoveDirection
        local Direction = Vector3.zero
        if FlatLook.Magnitude > 0 then
            Direction += Look * Move:Dot(FlatLook.Unit)
        end
        if FlatRight.Magnitude > 0 then
            Direction += Right * Move:Dot(FlatRight.Unit)
        end
        local Typing = UserInputService:GetFocusedTextBox() ~= nil
        if not Typing then
            if UserInputService:IsKeyDown(Enum.KeyCode.Space) or UserInputService:IsGamepadButtonDown(Enum.UserInputType.Gamepad1, Enum.KeyCode.ButtonA) then
                Direction += Vector3.yAxis
            end
            if UserInputService:IsKeyDown(Enum.KeyCode.LeftControl) or UserInputService:IsGamepadButtonDown(Enum.UserInputType.Gamepad1, Enum.KeyCode.ButtonB) then
                Direction -= Vector3.yAxis
            end
        end
        if Direction.Magnitude > 1 then
            Direction = Direction.Unit
        end
        FlyVelocity.Velocity = Direction * (tonumber(Settings.flySpeed) or 60)
        FlyGyro.CFrame = Camera.CFrame
    end)
end

--// graphics (Launched tab in the app) \\--
local Lighting = cloneref(game:GetService("Lighting"))
local GfxApplied = {}
local FogOriginal, AtmosphereStash, ShadowOriginal = nil, {}, nil

-- headless (set by RhyoliteLoader for a Roblox it runs hidden): nothing drawn, 5 FPS, no sound.
-- No3D: 3D rendering off for this Roblox, set from RhyoliteLoader's Launched page.
-- CpuFps: an FPS cap from RhyoliteLoader's CPU limiter (Auto), which tunes it to hit the CPU %
-- CpuLean: the limiter's FPS is at its lowest and still over: 3D off and lowest graphics too
-- RamSaver: RhyoliteLoader's RAM saver level (macOS / Linux, where RAM can't be capped), 0-4
local Headless = { On = false, No3D = false, CpuFps = 0, CpuLean = false, RamSaver = 0, UserFps = 0, Fx = nil }
-- a Roblox that closed while muted by the app: put its volume back (a new Roblox starts unmuted)
pcall(function()
    if isfile and readfile and isfile("rhyolite_mute_restore.txt") then
        local Before = tonumber(readfile("rhyolite_mute_restore.txt"))
        local Settings = UserSettings():GetService("UserGameSettings")
        if Before and Before > 0 and Settings.MasterVolume == 0 then Settings.MasterVolume = Before end
        if delfile then delfile("rhyolite_mute_restore.txt") end
    end
end)

-- your graphics settings with the RAM saver on top (your saved settings aren't changed)
local SaverLevels = {
    { quality = 4, particles = false, effects = false },
    { quality = 2, particles = false, effects = false, shadows = false, clouds = false, water = false, textures = false },
    { quality = 1, particles = false, effects = false, shadows = false, clouds = false, water = false, textures = false, plastic = true },
    { quality = 1, particles = false, effects = false, shadows = false, clouds = false, water = false, textures = false, plastic = true, render3d = false },
}
local function SaverGfx(G)
    local Level = SaverLevels[Headless.RamSaver or 0]
    if not Level then
        return G
    end
    local Out = table.clone(G)
    for Key, Value in Level do
        if Key == "quality" then
            local Own = tonumber(G.quality) or 0
            Out.quality = (Own == 0 or Own > Value) and Value or Own
        else
            Out[Key] = Value
        end
    end
    return Out
end

-- While 3D rendering is off, Roblox shows a plain white screen: a Rhyolite standby screen instead
-- (the game's own UI stays on top of it). Everything moving is a tween run by the engine; the
-- stats update once a second.
local NoRender
local function NoRenderScreen(On)
    if not On then
        if NoRender then
            NoRender.Alive = false
            for _, Tween in NoRender.Tweens do
                pcall(function()
                    Tween:Cancel()
                end)
            end
            for _, Conn in NoRender.Conns do
                Conn:Disconnect()
            end
            pcall(function()
                NoRender.Gui:Destroy()
            end)
            NoRender = nil
        end
        return
    end
    if NoRender and NoRender.Gui.Parent then
        return
    end
    pcall(function()
        local TweenService = cloneref(game:GetService("TweenService"))
        local Stats = cloneref(game:GetService("Stats"))
        local State = { Alive = true, Tweens = {}, Conns = {} }
        local Accent = Color3.fromRGB(139, 92, 255)
        local Accent2 = Color3.fromRGB(196, 168, 255)
        local Soft = Color3.fromRGB(150, 142, 178)
        local function Make(Class, Props, Children)
            local Inst = Instance.new(Class)
            for Key, Value in Props do
                Inst[Key] = Value
            end
            for _, Child in Children or {} do
                Child.Parent = Inst
            end
            return Inst
        end
        local function Round(Radius)
            return Make("UICorner", { CornerRadius = Radius or UDim.new(1, 0) })
        end
        local function Loop(Inst, Time, Goal, Style, Reverses, Delay)
            local Tween = TweenService:Create(Inst, TweenInfo.new(Time, Style or Enum.EasingStyle.Linear, Enum.EasingDirection.InOut, -1, Reverses or false, Delay or 0), Goal)
            Tween:Play()
            table.insert(State.Tweens, Tween)
        end
        local function Fade(Inst, Time, Goal, Delay)
            local Tween = TweenService:Create(Inst, TweenInfo.new(Time, Enum.EasingStyle.Quint, Enum.EasingDirection.Out, 0, false, Delay or 0), Goal)
            Tween:Play()
        end

        local Gui = Make("ScreenGui", { Name = "RhyoliteNo3D", IgnoreGuiInset = true, ResetOnSpawn = false, DisplayOrder = -1000, ZIndexBehavior = Enum.ZIndexBehavior.Sibling })
        pcall(function()
            Gui.ScreenInsets = Enum.ScreenInsets.None
        end)
        State.Gui = Gui

        -- background: near-black, a deep purple floor, a vignette
        local Back = Make("Frame", { BackgroundColor3 = Color3.fromRGB(5, 4, 9), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), ClipsDescendants = true, Parent = Gui })
        Make("Frame", { BackgroundColor3 = Color3.fromRGB(34, 18, 70), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Back }, {
            Make("UIGradient", { Rotation = 90, Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 1), NumberSequenceKeypoint.new(0.55, 0.92), NumberSequenceKeypoint.new(1, 0.45) }) }),
        })
        -- slow aurora blobs
        for Index, Blob in {
            { 0.22, 0.3, 700, Accent, 0.9, 0.62, 0.42 },
            { 0.8, 0.72, 640, Color3.fromRGB(70, 110, 255), 0.92, 0.6, 0.58 },
            { 0.55, 0.12, 520, Color3.fromRGB(200, 80, 255), 0.94, 0.35, 0.22 },
        } do
            local Frame = Make("Frame", {
                AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Blob[4], BackgroundTransparency = Blob[5], BorderSizePixel = 0,
                Position = UDim2.fromScale(Blob[1], Blob[2]), Size = UDim2.fromOffset(Blob[3], Blob[3]), Parent = Back,
            }, {
                Round(),
                Make("UIGradient", { Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0), NumberSequenceKeypoint.new(1, 1) }), Rotation = 45 }),
            })
            Loop(Frame, 14 + Index * 5, { Position = UDim2.fromScale(Blob[6], Blob[7]), Size = UDim2.fromOffset(Blob[3] * 1.2, Blob[3] * 1.2) }, Enum.EasingStyle.Sine, true)
        end
        -- twinkling stars
        local Rng = Random.new()
        for Index = 1, 46 do
            local Size = Rng:NextInteger(1, 3)
            local Star = Make("Frame", {
                AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Index % 5 == 0 and Accent2 or Color3.new(1, 1, 1),
                BackgroundTransparency = 0.85, BorderSizePixel = 0, Position = UDim2.fromScale(Rng:NextNumber(), Rng:NextNumber()),
                Size = UDim2.fromOffset(Size, Size), Parent = Back,
            }, { Round() })
            Loop(Star, Rng:NextNumber(1.8, 4.5), { BackgroundTransparency = Rng:NextNumber(0.1, 0.45) }, Enum.EasingStyle.Sine, true, Rng:NextNumber(0, 3))
        end
        -- vignette
        Make("Frame", { BackgroundColor3 = Color3.new(0, 0, 0), BorderSizePixel = 0, Size = UDim2.fromScale(1, 1), Parent = Back }, {
            Make("UIGradient", { Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0.25), NumberSequenceKeypoint.new(0.22, 1), NumberSequenceKeypoint.new(0.78, 1), NumberSequenceKeypoint.new(1, 0.25) }) }),
        })

        -- centre: logo in a spinning comet ring
        local Center = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundTransparency = 1, Position = UDim2.fromScale(0.5, 0.45), Size = UDim2.fromOffset(176, 176), Parent = Back })
        local Halo = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Accent, BackgroundTransparency = 0.88, Position = UDim2.fromScale(0.5, 0.5), Size = UDim2.fromOffset(150, 150), Parent = Center }, { Round() })
        Loop(Halo, 2.6, { Size = UDim2.fromOffset(200, 200), BackgroundTransparency = 0.97 }, Enum.EasingStyle.Sine, true)
        Make("Frame", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundTransparency = 1, Position = UDim2.fromScale(0.5, 0.5), Size = UDim2.fromOffset(168, 168), Parent = Center }, {
            Round(), Make("UIStroke", { Color = Color3.fromRGB(60, 50, 96), Thickness = 1, Transparency = 0.3 }),
        })
        local Ring = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundTransparency = 1, Position = UDim2.fromScale(0.5, 0.5), Size = UDim2.fromOffset(140, 140), Parent = Center }, { Round() })
        local RingStroke = Make("UIStroke", { Color = Color3.new(1, 1, 1), Thickness = 3, Parent = Ring })
        local RingGrad = Make("UIGradient", {
            Color = ColorSequence.new({ ColorSequenceKeypoint.new(0, Accent2), ColorSequenceKeypoint.new(1, Accent) }),
            Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 1), NumberSequenceKeypoint.new(0.45, 1), NumberSequenceKeypoint.new(0.9, 0), NumberSequenceKeypoint.new(1, 0) }),
            Parent = RingStroke,
        })
        Loop(RingGrad, 2.4, { Rotation = 360 })
        local Disc = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundColor3 = Color3.fromRGB(14, 12, 22), Position = UDim2.fromScale(0.5, 0.5), Size = UDim2.fromOffset(112, 112), Parent = Center }, {
            Round(), Make("UIStroke", { Color = Color3.fromRGB(80, 64, 130), Thickness = 1, Transparency = 0.4 }),
        })
        local Logo = Make("ImageLabel", { AnchorPoint = Vector2.new(0.5, 0.5), BackgroundTransparency = 1, Position = UDim2.fromScale(0.5, 0.5), Size = UDim2.fromOffset(70, 70), ScaleType = Enum.ScaleType.Fit, ImageTransparency = 1, Parent = Disc })
        local Letter = Make("TextLabel", { BackgroundTransparency = 1, Size = UDim2.fromScale(1, 1), Font = Enum.Font.GothamBlack, Text = "R", TextColor3 = Accent2, TextSize = 54, TextTransparency = 1, Parent = Disc })
        task.spawn(function()
            local Ok = pcall(function()
                local Path = "RhyoliteLoader/logo.png"
                if not (isfile and isfile(Path)) then
                    local Data = game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/web/logo.png")
                    if makefolder and isfolder and not isfolder("RhyoliteLoader") then
                        makefolder("RhyoliteLoader")
                    end
                    writefile(Path, Data)
                end
                Logo.Image = (getcustomasset or getsynasset)(Path)
            end)
            if Ok and Logo.Image ~= "" then
                Fade(Logo, 0.8, { ImageTransparency = 0 })
            else
                Fade(Letter, 0.8, { TextTransparency = 0 })
            end
        end)

        -- title
        local Title = Make("TextLabel", {
            AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0.45, 108), Size = UDim2.fromOffset(500, 30),
            Font = Enum.Font.GothamBold, Text = "3D rendering off", TextColor3 = Color3.new(1, 1, 1), TextSize = 24, TextTransparency = 1, Parent = Back,
        })
        local Sub = Make("TextLabel", {
            AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0.45, 140), Size = UDim2.fromOffset(500, 18),
            Font = Enum.Font.GothamMedium, Text = "Saving GPU and CPU", TextColor3 = Soft, TextSize = 13, TextTransparency = 1, Parent = Back,
        })
        Fade(Title, 0.9, { TextTransparency = 0 }, 0.15)
        Fade(Sub, 0.9, { TextTransparency = 0.1 }, 0.3)

        -- live stats
        local Row = Make("Frame", { AnchorPoint = Vector2.new(0.5, 0), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 0.45, 180), Size = UDim2.fromOffset(560, 54), Parent = Back }, {
            Make("UIListLayout", { FillDirection = Enum.FillDirection.Horizontal, HorizontalAlignment = Enum.HorizontalAlignment.Center, Padding = UDim.new(0, 10), SortOrder = Enum.SortOrder.LayoutOrder }),
        })
        local Values = {}
        for Index, Name in { "FPS", "Ping", "Memory", "Session" } do
            local Pill = Make("Frame", { BackgroundColor3 = Color3.fromRGB(16, 13, 26), BackgroundTransparency = 1, Size = UDim2.fromOffset(112, 54), LayoutOrder = Index, Parent = Row }, {
                Round(UDim.new(0, 12)), Make("UIStroke", { Color = Color3.fromRGB(64, 52, 104), Thickness = 1, Transparency = 1 }),
            })
            Make("TextLabel", { BackgroundTransparency = 1, Position = UDim2.fromOffset(0, 9), Size = UDim2.new(1, 0, 0, 12), Font = Enum.Font.GothamMedium, Text = Name:upper(), TextColor3 = Soft, TextSize = 10, Parent = Pill })
            Values[Name] = Make("TextLabel", { BackgroundTransparency = 1, Position = UDim2.fromOffset(0, 24), Size = UDim2.new(1, 0, 0, 20), Font = Enum.Font.GothamBold, Text = "-", TextColor3 = Color3.new(1, 1, 1), TextSize = 16, Parent = Pill })
            Fade(Pill, 0.8, { BackgroundTransparency = 0.25 }, 0.35 + Index * 0.07)
            Fade(Pill:FindFirstChildOfClass("UIStroke"), 0.8, { Transparency = 0.2 }, 0.35 + Index * 0.07)
        end

        -- corners: brand, account, how to turn it back on
        local Brand = Make("Frame", { BackgroundTransparency = 1, Position = UDim2.fromOffset(28, 24), Size = UDim2.fromOffset(220, 28), Parent = Back })
        Make("Frame", { AnchorPoint = Vector2.new(0, 0.5), BackgroundColor3 = Accent2, Position = UDim2.new(0, 0, 0.5, 0), Size = UDim2.fromOffset(8, 8), Parent = Brand }, { Round() })
        Make("TextLabel", { BackgroundTransparency = 1, Position = UDim2.fromOffset(18, 0), Size = UDim2.new(1, -18, 1, 0), Font = Enum.Font.GothamBold, Text = "R H Y O L I T E", TextColor3 = Color3.new(1, 1, 1), TextTransparency = 0.2, TextSize = 13, TextXAlignment = Enum.TextXAlignment.Left, Parent = Brand })
        local Player = Players.LocalPlayer
        if Player then
            local Chip = Make("Frame", { AnchorPoint = Vector2.new(1, 0), BackgroundColor3 = Color3.fromRGB(16, 13, 26), BackgroundTransparency = 0.25, Position = UDim2.new(1, -24, 0, 20), Size = UDim2.fromOffset(0, 36), AutomaticSize = Enum.AutomaticSize.X, Parent = Back }, {
                Round(), Make("UIStroke", { Color = Color3.fromRGB(64, 52, 104), Thickness = 1, Transparency = 0.2 }),
                Make("UIPadding", { PaddingLeft = UDim.new(0, 4), PaddingRight = UDim.new(0, 14) }),
                Make("UIListLayout", { FillDirection = Enum.FillDirection.Horizontal, VerticalAlignment = Enum.VerticalAlignment.Center, Padding = UDim.new(0, 8) }),
            })
            Make("ImageLabel", { BackgroundColor3 = Color3.fromRGB(30, 26, 44), Size = UDim2.fromOffset(28, 28), Image = ("rbxthumb://type=AvatarHeadShot&id=%d&w=150&h=150"):format(Player.UserId), Parent = Chip }, { Round() })
            Make("TextLabel", { BackgroundTransparency = 1, AutomaticSize = Enum.AutomaticSize.X, Size = UDim2.fromOffset(0, 28), Font = Enum.Font.GothamMedium, Text = "@" .. Player.Name, TextColor3 = Color3.new(1, 1, 1), TextSize = 13, Parent = Chip })
        end
        Make("TextLabel", {
            AnchorPoint = Vector2.new(0.5, 1), BackgroundTransparency = 1, Position = UDim2.new(0.5, 0, 1, -24), Size = UDim2.fromOffset(500, 16),
            Font = Enum.Font.Gotham, Text = "Turn it back on in RhyoliteLoader", TextColor3 = Soft, TextTransparency = 0.45, TextSize = 12, Parent = Back,
        })

        -- stats once a second
        local Frames = 0
        table.insert(State.Conns, RunService.Heartbeat:Connect(function()
            Frames += 1
        end))
        task.spawn(function()
            local Last = os.clock()
            while State.Alive do
                task.wait(1)
                local Now = os.clock()
                pcall(function()
                    Values.FPS.Text = tostring(math.floor(Frames / (Now - Last) + 0.5))
                    Frames, Last = 0, Now
                    local Ping = Player and Player:GetNetworkPing() or 0
                    Values.Ping.Text = math.floor(Ping * 2000 + 0.5) .. " ms" -- round trip
                    Values.Memory.Text = math.floor(Stats:GetTotalMemoryUsageMb() + 0.5) .. " MB"
                    local Up = math.floor(time())
                    Values.Session.Text = Up >= 3600 and ("%d:%02d:%02d"):format(Up // 3600, Up % 3600 // 60, Up % 60) or ("%d:%02d"):format(Up // 60, Up % 60)
                end)
            end
        end)

        Gui.Parent = Player and Player:FindFirstChildOfClass("PlayerGui") or (gethui and gethui()) or game:GetService("CoreGui")
        NoRender = State
    end)
end

-- Particles, post effects, textures, plain materials, water, clouds and sound: what's changed is
-- remembered, so switching an option back puts the game's own values back
local DetailStash = {
    particles = setmetatable({}, { __mode = "k" }),
    textures = setmetatable({}, { __mode = "k" }),
    plastic = setmetatable({}, { __mode = "k" }),
}
local DetailOn = {} -- options currently applied (false = turned off)
local DetailConn
local ParticleClasses = { ParticleEmitter = true, Trail = true, Beam = true, Smoke = true, Fire = true, Sparkles = true }

local function DetailOne(Inst)
    if DetailOn.particles == false and ParticleClasses[Inst.ClassName] then
        if DetailStash.particles[Inst] == nil then
            DetailStash.particles[Inst] = Inst.Enabled
        end
        Inst.Enabled = false
    elseif DetailOn.textures == false and (Inst:IsA("Decal") or Inst:IsA("SurfaceAppearance")) then
        if Inst:IsA("Decal") then
            if DetailStash.textures[Inst] == nil then
                DetailStash.textures[Inst] = Inst.Transparency
            end
            Inst.Transparency = 1
        end
    elseif DetailOn.plastic == true and Inst:IsA("BasePart") and not Inst:IsA("Terrain") then
        if DetailStash.plastic[Inst] == nil then
            DetailStash.plastic[Inst] = { Inst.Material, Inst.Reflectance }
        end
        Inst.Material = Enum.Material.SmoothPlastic
        Inst.Reflectance = 0
    end
end

local DetailScan = 0
local function DetailRescan()
    DetailScan += 1
    local Scan = DetailScan
    task.spawn(function()
        local List = workspace:GetDescendants()
        for Index, Inst in List do
            if Scan ~= DetailScan then
                return -- a newer pass started
            end
            pcall(DetailOne, Inst)
            if Index % 1500 == 0 then
                task.wait() -- big games: spread over frames so nothing freezes
            end
        end
    end)
end

local function DetailRestore(Kind)
    for Inst, Old in DetailStash[Kind] do
        pcall(function()
            if Kind == "particles" then
                Inst.Enabled = Old
            elseif Kind == "textures" then
                Inst.Transparency = Old
            else
                Inst.Material, Inst.Reflectance = Old[1], Old[2]
            end
        end)
    end
    table.clear(DetailStash[Kind])
end

local EffectStash, WaterStash, CloudStash, VolumeStash = {}, nil, {}, nil
local function ApplyDetail(G)
    local Rescan = false
    for _, Kind in { "particles", "textures", "plastic" } do
        local Want = G[Kind]
        if Kind == "plastic" then
            Want = Want == true
        else
            Want = Want ~= false
        end
        if DetailOn[Kind] ~= Want then
            local Was = DetailOn[Kind]
            DetailOn[Kind] = Want
            if (Kind == "plastic" and Want) or (Kind ~= "plastic" and not Want) then
                Rescan = true
            elseif Was ~= nil then
                DetailRestore(Kind)
            end
        end
    end
    local Active = DetailOn.particles == false or DetailOn.textures == false or DetailOn.plastic == true
    if Active and not DetailConn then
        DetailConn = workspace.DescendantAdded:Connect(function(Inst)
            pcall(DetailOne, Inst)
        end)
    elseif not Active and DetailConn then
        DetailConn:Disconnect()
        DetailConn = nil
    end
    if Rescan then
        DetailRescan()
    end
    -- post effects (bloom, blur, colour correction, sun rays, depth of field)
    pcall(function()
        local Off = G.effects == false
        for _, Holder in { Lighting, workspace.CurrentCamera } do
            for _, Child in Holder:GetChildren() do
                if Child:IsA("PostEffect") then
                    if Off then
                        if EffectStash[Child] == nil then
                            EffectStash[Child] = Child.Enabled
                        end
                        Child.Enabled = false
                    elseif EffectStash[Child] ~= nil then
                        Child.Enabled = EffectStash[Child]
                    end
                end
            end
        end
        if not Off then
            EffectStash = {}
        end
    end)
    -- water waves and reflections
    pcall(function()
        local Terrain = workspace.Terrain
        if G.water == false then
            if not WaterStash then
                WaterStash = { Terrain.WaterWaveSize, Terrain.WaterWaveSpeed, Terrain.WaterReflectance }
            end
            Terrain.WaterWaveSize, Terrain.WaterWaveSpeed, Terrain.WaterReflectance = 0, 0, 0
        elseif WaterStash then
            Terrain.WaterWaveSize, Terrain.WaterWaveSpeed, Terrain.WaterReflectance = table.unpack(WaterStash)
            WaterStash = nil
        end
    end)
    -- clouds
    pcall(function()
        for _, Clouds in workspace.Terrain:GetChildren() do
            if Clouds:IsA("Clouds") then
                if G.clouds == false then
                    if CloudStash[Clouds] == nil then
                        CloudStash[Clouds] = Clouds.Enabled
                    end
                    Clouds.Enabled = false
                elseif CloudStash[Clouds] ~= nil then
                    Clouds.Enabled = CloudStash[Clouds]
                    CloudStash[Clouds] = nil
                end
            end
        end
    end)
    -- sound
    pcall(function()
        local UGS = UserSettings():GetService("UserGameSettings")
        if G.sound == false then
            if VolumeStash == nil then
                VolumeStash = UGS.MasterVolume
            end
            UGS.MasterVolume = 0
        elseif VolumeStash ~= nil then
            UGS.MasterVolume = VolumeStash
            VolumeStash = nil
        end
    end)
end

local function ApplyGfx()
    if Headless.On then
        return -- headless overrides the graphics settings until it's turned off
    end
    local G = SaverGfx(Settings.gfx)
    -- Headless settings from the app (while this Roblox is headless): the lightest graphics on top of yours
    local Fx = Headless.Fx
    if Fx then
        G = table.clone(G)
        if Fx.quality then
            G.quality = 1
        end
        for _, Key in { "particles", "effects", "shadows", "clouds", "water", "textures", "sound" } do
            if Fx[Key] == false then
                G[Key] = false
            end
        end
        if Fx.plastic then
            G.plastic = true
        end
        if Fx.render3d == false then
            G.render3d = false
        end
    end
    -- FPS cap (executor function; 0 = no cap)
    local Fps = math.floor(tonumber(G.fps) or 0)
    if (Headless.UserFps or 0) > 0 then
        Fps = Headless.UserFps -- the live FPS cap from the app's Limits
    end
    if Fx and (tonumber(Fx.fps) or 0) > 0 then
        Fps = math.floor(tonumber(Fx.fps)) -- headless: its own FPS
    end
    local CpuFps = Headless.CpuFps or 0
    if CpuFps > 0 and (Fps == 0 or CpuFps < Fps) then
        Fps = CpuFps
    end
    if GfxApplied.fps ~= Fps and (Fps > 0 or GfxApplied.fps ~= nil) then
        GfxApplied.fps = Fps
        if setfpscap then
            pcall(setfpscap, Fps)
        end
    end
    -- graphics quality, same as Roblox's own slider (0 = automatic)
    local Quality = math.clamp(math.floor(tonumber(G.quality) or 0), 0, 10)
    if Headless.CpuLean then
        Quality = 1
    end
    if GfxApplied.quality ~= Quality and (Quality > 0 or GfxApplied.quality ~= nil) then
        GfxApplied.quality = Quality
        pcall(function()
            UserSettings():GetService("UserGameSettings").SavedQualityLevel = Quality > 0
                    and Enum.SavedQualitySetting["QualityLevel" .. Quality]
                or Enum.SavedQualitySetting.Automatic
        end)
    end
    -- view distance: fog hides things past it (Atmosphere overrides fog, so it's set aside)
    local Distance = tonumber(G.distance) or 0
    pcall(function()
        if Distance > 0 then
            if not FogOriginal then
                FogOriginal = { Lighting.FogStart, Lighting.FogEnd }
                for _, Child in Lighting:GetChildren() do
                    if Child:IsA("Atmosphere") then
                        table.insert(AtmosphereStash, Child)
                        Child.Parent = nil
                    end
                end
            end
            if Lighting.FogEnd ~= Distance then
                Lighting.FogStart = Distance * 0.5
                Lighting.FogEnd = Distance
            end
        elseif FogOriginal then
            Lighting.FogStart, Lighting.FogEnd = FogOriginal[1], FogOriginal[2]
            for _, Atmosphere in AtmosphereStash do
                Atmosphere.Parent = Lighting
            end
            FogOriginal, AtmosphereStash = nil, {}
        end
    end)
    -- shadows
    pcall(function()
        if G.shadows == false then
            if ShadowOriginal == nil then
                ShadowOriginal = Lighting.GlobalShadows
            end
            if Lighting.GlobalShadows then
                Lighting.GlobalShadows = false
            end
        elseif ShadowOriginal ~= nil then
            Lighting.GlobalShadows = ShadowOriginal
            ShadowOriginal = nil
        end
    end)
    ApplyDetail(G)
    -- 3D rendering off: a blank screen that saves CPU / GPU (handy for AFK); also set for this
    -- Roblox from RhyoliteLoader's Launched page
    local Render = G.render3d ~= false and not Headless.No3D and not Headless.CpuLean
    if GfxApplied.render3d ~= Render then
        GfxApplied.render3d = Render
        pcall(function()
            RunService:Set3dRenderingEnabled(Render)
        end)
        NoRenderScreen(not Render and not Fx) -- (headless: nobody sees it, so no standby screen to animate)
    end
end

local function SetHeadless(On)
    if On == Headless.On then
        return
    end
    Headless.On = On
    local RunService = cloneref(game:GetService("RunService"))
    if On then
        pcall(function()
            RunService:Set3dRenderingEnabled(false)
        end)
        NoRenderScreen(true)
        if setfpscap then
            pcall(setfpscap, 5)
        end
        pcall(function()
            local Game = UserSettings():GetService("UserGameSettings")
            Headless.Volume, Headless.Quality = Game.MasterVolume, Game.SavedQualityLevel
            Game.MasterVolume = 0
            Game.SavedQualityLevel = Enum.SavedQualitySetting.QualityLevel1
        end)
        print("[Rhyolite Bridge] Headless: rendering off, 5 FPS, no sound")
    else
        pcall(function()
            RunService:Set3dRenderingEnabled(true)
        end)
        if setfpscap then
            pcall(setfpscap, 0)
        end
        pcall(function()
            local Game = UserSettings():GetService("UserGameSettings")
            if Headless.Volume then
                Game.MasterVolume = Headless.Volume
            end
            if Headless.Quality then
                Game.SavedQualityLevel = Headless.Quality
            end
        end)
        for Key in GfxApplied do
            GfxApplied[Key] = nil -- your own graphics settings apply again
        end
    end
end

local function GfxCommand(Data)
    local Key, Value = Data.key, Data.value
    if GfxDefaults[Key] == nil then
        return
    end
    if typeof(GfxDefaults[Key]) == "boolean" then
        Settings.gfx[Key] = Value == true
    else
        Settings.gfx[Key] = math.max(tonumber(Value) or 0, 0)
    end
    ApplyGfx()
    SendPlayerState(true)
    SaveSettings()
end

local function PlayerCommand(Data)
    local Key, Value = Data.key, Data.value
    if Key == "walkspeed" then
        Mods.WalkSpeed = math.clamp(tonumber(Value) or 16, 0, 1000)
        Settings.walkspeed = Mods.WalkSpeed
    elseif Key == "jumppower" then
        Mods.JumpPower = math.clamp(tonumber(Value) or 50, 0, 1000)
        Settings.jumppower = Mods.JumpPower
    elseif Key == "noclip" then
        SetNoclip(Value == true)
    elseif Key == "fly" then
        SetFly(Value == true)
    elseif Key == "flySpeed" then
        Settings.flySpeed = math.clamp(tonumber(Value) or 60, 1, 10000)
    elseif Key == "speedStep" then
        Settings.speedStep = math.clamp(tonumber(Value) or 5, 1, 100)
    elseif Key == "jumpStep" then
        Settings.jumpStep = math.clamp(tonumber(Value) or 10, 1, 100)
    elseif typeof(Key) == "string" and Key:sub(1, 4) == "key_" then
        local Bind = typeof(Value) == "table" and Value.key or Value
        -- mouse buttons would fire on every click, so they can't be used here
        if typeof(Bind) ~= "string" or Bind == "None" or Bind:sub(1, 2) == "MB" or not pcall(function()
            return Enum.KeyCode[Bind]
        end) then
            Bind = nil
        end
        Settings.binds[Key:sub(5)] = Bind
    elseif typeof(Key) == "string" and Key:sub(1, 4) == "pad_" then
        local Bind = typeof(Value) == "table" and Value.key or Value
        -- one or two controller buttons, e.g. "ButtonL1+DPadUp"
        local Valid = typeof(Bind) == "string" and Bind ~= "None"
        if Valid then
            local Parts = string.split(Bind, "+")
            Valid = #Parts <= 2
            for _, Part in Parts do
                local Ok, Code = pcall(function()
                    return Enum.KeyCode[Part]
                end)
                if not Ok or not Code or not (Part:sub(1, 6) == "Button" or Part:sub(1, 4) == "DPad") then
                    Valid = false
                end
            end
        end
        Settings.padBinds[Key:sub(5)] = Valid and Bind or nil
    elseif Key == "reset" then
        Mods.WalkSpeed, Mods.JumpPower = nil, nil
        Settings.walkspeed, Settings.jumppower = nil, nil
        SetNoclip(false)
        SetFly(false)
        local Humanoid = MyHumanoid()
        if Humanoid and Defaults.WalkSpeed ~= nil then
            Humanoid.WalkSpeed = Defaults.WalkSpeed
            Humanoid.UseJumpPower = Defaults.UseJumpPower
            Humanoid.JumpPower = Defaults.JumpPower
            Humanoid.JumpHeight = Defaults.JumpHeight
        end
    end
    ApplyMods()
    SendPlayerState(true)
    SaveSettings()
end

--// keybinds (work in Roblox whether the app is open, minimised or closed) \\--
local function Notify(Text)
    for _, Entry in Libs do
        if Entry.Kind == "lib" and Entry.Lib.Notify then
            pcall(function()
                Entry.Lib:Notify(Text, 1.5)
            end)
            return
        end
    end
end

local function Humanoid0()
    local Humanoid = MyHumanoid()
    return Humanoid
end

local function RunBind(Name)
    local Humanoid = Humanoid0()
    if Name == "speedUp" or Name == "speedDown" then
        local Current = Mods.WalkSpeed or (Humanoid and Humanoid.WalkSpeed) or 16
        local Step = (Name == "speedUp" and 1 or -1) * (tonumber(Settings.speedStep) or 5)
        Mods.WalkSpeed = math.clamp(Round(Current + Step), 0, 1000)
        Settings.walkspeed = Mods.WalkSpeed
        Notify("Walk speed: " .. Mods.WalkSpeed)
    elseif Name == "jumpUp" or Name == "jumpDown" then
        local Current = Mods.JumpPower or (Humanoid and CurrentJump(Humanoid)) or 50
        local Step = (Name == "jumpUp" and 1 or -1) * (tonumber(Settings.jumpStep) or 10)
        Mods.JumpPower = math.clamp(Round(Current + Step), 0, 1000)
        Settings.jumppower = Mods.JumpPower
        Notify("Jump power: " .. Mods.JumpPower)
    elseif Name == "noclip" then
        SetNoclip(not Mods.Noclip)
        Notify("Noclip " .. (Mods.Noclip and "on" or "off"))
    elseif Name == "fly" then
        SetFly(not Mods.Fly)
        Notify("Fly " .. (Mods.Fly and "on" or "off"))
    end
    ApplyMods()
    SendPlayerState(true)
    SaveSettings()
end

local Held = {}
local function FireBind(Name, KeyCode)
    RunBind(Name)
    -- hold the speed / jump keys to keep changing
    if Name ~= "noclip" and Name ~= "fly" then
        local Token = {}
        Held[KeyCode] = Token
        task.delay(0.35, function()
            while Held[KeyCode] == Token and Bridge.Running do
                RunBind(Name)
                task.wait(0.12)
            end
        end)
    end
end

Bridge.InputConnection = UserInputService.InputBegan:Connect(function(Input, Processed)
    if UserInputService:GetFocusedTextBox() then
        return
    end
    local Type = Input.UserInputType
    if Type == Enum.UserInputType.Keyboard then
        if Processed then
            return
        end
        for Name, Bind in Settings.binds do
            if Bind and Input.KeyCode.Name == Bind then
                FireBind(Name, Input.KeyCode)
            end
        end
    elseif Type.Name:sub(1, 7) == "Gamepad" then
        for Name, Bind in Settings.padBinds do
            if Bind then
                local Modifier, Button = Bind:match("^(.-)%+(.+)$")
                Button = Button or Bind
                if Input.KeyCode.Name == Button then
                    local Ok, Down = true, true
                    if Modifier then
                        Ok, Down = pcall(function()
                            return UserInputService:IsGamepadButtonDown(Type, Enum.KeyCode[Modifier])
                        end)
                    end
                    if Ok and Down then
                        FireBind(Name, Input.KeyCode)
                    end
                end
            end
        end
    end
end)
Bridge.InputEndedConnection = UserInputService.InputEnded:Connect(function(Input)
    Held[Input.KeyCode] = nil
end)

-- Ctrl+click in a live view: what that part is made of, to paste when something looks wrong
local function Describe(Inst, Depth, Lines, Indent)
    if #Lines > 220 then
        return
    end
    local Parts = { Indent .. Inst.ClassName .. ' "' .. Inst.Name .. '"' }
    local function Add(Name, Value)
        table.insert(Parts, Name .. "=" .. tostring(Value))
    end
    pcall(function()
        if Inst:IsA("GuiObject") then
            Add("Visible", Inst.Visible)
            Add("AbsSize", math.floor(Inst.AbsoluteSize.X) .. "x" .. math.floor(Inst.AbsoluteSize.Y))
            Add("Bg", Inst.BackgroundColor3:ToHex() .. "@" .. Round(Inst.BackgroundTransparency))
            Add("Z", Inst.ZIndex)
            if Inst.ClipsDescendants then
                Add("Clips", true)
            end
        end
        if Inst:IsA("ImageLabel") or Inst:IsA("ImageButton") then
            Add("Image", Inst.Image)
            Add("Tint", Inst.ImageColor3:ToHex() .. "@" .. Round(Inst.ImageTransparency))
            Add("Scale", Inst.ScaleType.Name)
            if Inst.ImageRectSize.X > 0 then
                Add("Rect", tostring(Inst.ImageRectOffset) .. "+" .. tostring(Inst.ImageRectSize))
            end
        end
        if Inst:IsA("TextLabel") or Inst:IsA("TextButton") or Inst:IsA("TextBox") then
            Add("Text", string.format("%q", Inst.Text:sub(1, 40)))
            Add("TextSize", Inst.TextSize)
        end
        if Inst:IsA("ScrollingFrame") then
            Add("Bar", Inst.ScrollBarThickness .. "@" .. Round(Inst.ScrollBarImageTransparency) .. " " .. Inst.ScrollBarImageColor3:ToHex())
            Add("Canvas", tostring(Inst.AbsoluteCanvasSize))
            Add("Window", tostring(Inst.AbsoluteWindowSize))
        end
        if Inst:IsA("CanvasGroup") then
            Add("Group", Inst.GroupColor3:ToHex() .. "@" .. Round(Inst.GroupTransparency))
        end
        if Inst:IsA("UIStroke") then
            Add("Stroke", Inst.Color:ToHex() .. "@" .. Round(Inst.Transparency) .. " " .. Inst.Thickness .. " " .. Inst.ApplyStrokeMode.Name)
        end
        if Inst:IsA("UIGradient") then
            local C, T = {}, {}
            for _, K in Inst.Color.Keypoints do
                table.insert(C, Round(K.Time) .. ":" .. K.Value:ToHex())
            end
            for _, K in Inst.Transparency.Keypoints do
                table.insert(T, Round(K.Time) .. ":" .. Round(K.Value))
            end
            Add("Colors", table.concat(C, ","))
            Add("Fade", table.concat(T, ","))
            Add("Rot", Inst.Rotation)
            Add("Offset", tostring(Inst.Offset))
        end
        if Inst:IsA("UIScale") then
            Add("Scale", Inst.Scale)
        end
    end)
    table.insert(Lines, table.concat(Parts, " "))
    if Depth > 0 then
        for _, Child in Inst:GetChildren() do
            Describe(Child, Depth - 1, Lines, Indent .. "  ")
        end
    end
end

local function Inspect(Data)
    local Entry
    for _, Other in Libs do
        if Other.Id == Data.e then
            Entry = Other
        end
    end
    local Inst = Entry and Entry.Nodes and Entry.Nodes[Data.id]
    if not Inst then
        return Send({ type = "inspect", text = "Couldn't find that part (it may have changed). Try again." })
    end
    local Start = Inst.Parent and Inst.Parent ~= Entry.State.Main.Parent and Inst.Parent or Inst
    local Lines = { "Rhyolite bridge " .. Bridge.Version .. " · " .. tostring(Entry.State.Title) .. " · clicked: " .. Inst:GetFullName() }
    pcall(function()
        local Main = MirrorRoot(Entry.State)
        local Target = ButtonFor(Inst, Main and Main.Parent, Main)
        if not Target and Main and Data.x then
            Target = ButtonAt(Main, tonumber(Data.x) or 0, tonumber(Data.y) or 0, MirrorScale(Main))
        end
        for _, Line in ClickReport(Target) do
            table.insert(Lines, Line)
        end
        table.insert(Lines, "  on screen in Roblox: " .. tostring(MirrorOnScreen(Entry)))
    end)
    Describe(Start, 3, Lines, "")
    Send({ type = "inspect", text = table.concat(Lines, "\n") })
end

-- loaded, and the in-game loading screen finished if it was showing
local function FullyLoaded()
    return game:IsLoaded() and (not Env.RhyoliteLoadingShown or Env.RhyoliteLoadingDone == true)
end

-- what this device is, for the app's Devices page
local function DeviceInfo()
    local Info = {}
    local UIS = game:GetService("UserInputService")
    pcall(function()
        Info.platform = UIS:GetPlatform().Name
    end)
    pcall(function()
        Info.executor = tostring((identifyexecutor or getexecutorname)())
    end)
    pcall(function()
        Info.touch = UIS.TouchEnabled
        Info.keyboard = UIS.KeyboardEnabled
    end)
    pcall(function()
        Info.console = game:GetService("GuiService"):IsTenFootInterface()
    end)
    return Info
end

-- everything the app needs, sent on connecting (and when the app switches to this device)
local function Greet()
    if not Bridge.Host and not Bridge.HostLoading then
        task.spawn(EnsureHost)
    end
    Bridge.LastHeard = os.clock()
    Bridge.Pinged = false
    local Player = Players.LocalPlayer
    local Hello = {
        type = "hello",
        player = Player and Player.Name or "?",
        userId = Player and Player.UserId or 0,
        display = Player and Player.DisplayName or "?",
        place = game.PlaceId,
        bridge = Bridge.Version,
        loaded = FullyLoaded(), -- RhyoliteLoader's loading screen waits for this
        fpscap = setfpscap ~= nil, -- RhyoliteLoader's CPU limiter can lower the FPS
    }
    for Key, Value in DeviceInfo() do
        Hello[Key] = Value
    end
    Send(Hello)
    LastPlayerState = nil
    pcall(SendPlayerState, true)
    LastSignature = nil
    for _, Entry in Libs do
        Entry.Signature = nil
    end
    SendLibs()
end

-- tells the app when the game has finished loading (its loading screen goes away then): loaded,
-- and the in-game loading screen finished if it was showing
if not FullyLoaded() then
    task.spawn(function()
        repeat
            task.wait(0.2)
        until FullyLoaded()
        Send({ type = "loaded", place = game.PlaceId })
    end)
end

--// Explorer, Rhyolite Decomp and Remote Spy (shown in RhyoliteLoader while this bridge is connected) \\--
local Base64Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
local function Base64(Text)
    local Native = (crypt and (crypt.base64encode or (crypt.base64 and crypt.base64.encode))) or base64_encode or (base64 and base64.encode)
    if Native then
        local Ok, Out = pcall(Native, Text)
        if Ok and typeof(Out) == "string" then
            return Out
        end
    end
    local Out, Len = table.create(math.ceil(#Text / 3)), #Text
    for Index = 1, Len, 3 do
        local A, B, C = string.byte(Text, Index, Index + 2)
        local N = A * 65536 + (B or 0) * 256 + (C or 0)
        local D1, D2, D3, D4 = bit32.extract(N, 18, 6), bit32.extract(N, 12, 6), bit32.extract(N, 6, 6), bit32.extract(N, 0, 6)
        table.insert(Out, Base64Chars:sub(D1 + 1, D1 + 1) .. Base64Chars:sub(D2 + 1, D2 + 1)
            .. (B and Base64Chars:sub(D3 + 1, D3 + 1) or "=") .. (C and Base64Chars:sub(D4 + 1, D4 + 1) or "="))
        if Index % 30000 == 1 then
            task.wait()
        end
    end
    return table.concat(Out)
end

-- a path you can paste into a script: game:GetService("Workspace").Map["Spawn Point"]
local function Index(Name)
    if Name:match("^[%a_][%w_]*$") then
        return "." .. Name
    end
    return "[" .. string.format("%q", Name) .. "]"
end
local function PathOf(Inst)
    if typeof(Inst) ~= "Instance" then
        return "nil"
    end
    if Inst == game then
        return "game"
    end
    local Parts, Current = {}, Inst
    local LocalPlayer = Players.LocalPlayer
    while Current and Current ~= game do
        local Parent = Current.Parent
        if Parent == nil then
            return "nil --[[ " .. Inst:GetFullName() .. " (not in the game) ]]"
        end
        if Current == LocalPlayer then
            table.insert(Parts, 1, ".LocalPlayer")
        elseif Parent == game then
            local Ok, Service = pcall(game.FindService, game, Current.ClassName)
            if Ok and Service == Current then
                table.insert(Parts, 1, ':GetService("' .. Current.ClassName .. '")')
            else
                table.insert(Parts, 1, Index(Current.Name))
            end
        else
            table.insert(Parts, 1, Index(Current.Name))
        end
        Current = Parent
    end
    return "game" .. table.concat(Parts)
end

-- any value as Lua you could paste back into a script
local function Literal(Value, Depth, Seen)
    Depth, Seen = Depth or 0, Seen or {}
    local Kind = typeof(Value)
    if Kind == "nil" then
        return "nil"
    elseif Kind == "boolean" then
        return tostring(Value)
    elseif Kind == "number" then
        if Value ~= Value then
            return "0/0"
        elseif Value == math.huge then
            return "math.huge"
        elseif Value == -math.huge then
            return "-math.huge"
        elseif Value == math.floor(Value) and math.abs(Value) < 1e15 then
            return string.format("%d", Value)
        end
        return string.format("%.14g", Value)
    elseif Kind == "string" then
        if #Value > 2000 then
            Value = Value:sub(1, 2000)
        end
        return (string.format("%q", Value):gsub("\\\n", "\\n"))
    elseif Kind == "Instance" then
        return PathOf(Value)
    elseif Kind == "Vector3" then
        return string.format("Vector3.new(%s, %s, %s)", Literal(Value.X), Literal(Value.Y), Literal(Value.Z))
    elseif Kind == "Vector2" then
        return string.format("Vector2.new(%s, %s)", Literal(Value.X), Literal(Value.Y))
    elseif Kind == "CFrame" then
        local C = { Value:GetComponents() }
        for I, N in C do
            C[I] = Literal(N)
        end
        return "CFrame.new(" .. table.concat(C, ", ") .. ")"
    elseif Kind == "Color3" then
        return string.format("Color3.fromRGB(%d, %d, %d)", math.floor(Value.R * 255 + 0.5), math.floor(Value.G * 255 + 0.5), math.floor(Value.B * 255 + 0.5))
    elseif Kind == "UDim2" then
        return string.format("UDim2.new(%s, %s, %s, %s)", Literal(Value.X.Scale), Literal(Value.X.Offset), Literal(Value.Y.Scale), Literal(Value.Y.Offset))
    elseif Kind == "UDim" then
        return string.format("UDim.new(%s, %s)", Literal(Value.Scale), Literal(Value.Offset))
    elseif Kind == "EnumItem" then
        return tostring(Value)
    elseif Kind == "BrickColor" then
        return "BrickColor.new(" .. string.format("%q", Value.Name) .. ")"
    elseif Kind == "buffer" then
        return "buffer.fromstring(" .. string.format("%q", buffer.tostring(Value):sub(1, 500)) .. ")"
    elseif Kind == "table" then
        if Seen[Value] then
            return "{ --[[ itself ]] }"
        end
        if Depth > 5 then
            return "{ --[[ deeper ]] }"
        end
        Seen[Value] = true
        local Parts, Count, Pad = {}, 0, string.rep("    ", Depth + 1)
        local Len = #Value
        for I = 1, Len do
            Count += 1
            if Count > 200 then
                table.insert(Parts, Pad .. "-- ...")
                break
            end
            table.insert(Parts, Pad .. Literal(Value[I], Depth + 1, Seen))
        end
        for K, V in Value do
            if not (typeof(K) == "number" and K >= 1 and K <= Len and K % 1 == 0) then
                Count += 1
                if Count > 200 then
                    table.insert(Parts, Pad .. "-- ...")
                    break
                end
                local Key = typeof(K) == "string" and K:match("^[%a_][%w_]*$") and K or "[" .. Literal(K, Depth + 1, Seen) .. "]"
                table.insert(Parts, Pad .. Key .. " = " .. Literal(V, Depth + 1, Seen))
            end
        end
        Seen[Value] = nil
        if #Parts == 0 then
            return "{}"
        end
        return "{\n" .. table.concat(Parts, ",\n") .. "\n" .. string.rep("    ", Depth) .. "}"
    end
    return "nil --[[ " .. Kind .. ": " .. tostring(Value) .. " ]]"
end

-- instances get a number the app can ask about (weak: nothing is kept alive for it)
local ExplorerIds = setmetatable({}, { __mode = "v" })
local ExplorerRev = setmetatable({}, { __mode = "k" })
local ExplorerNext = 0
local function IdOf(Inst)
    local Id = ExplorerRev[Inst]
    if not Id then
        ExplorerNext += 1
        Id = ExplorerNext
        ExplorerIds[Id] = Inst
        ExplorerRev[Inst] = Id
    end
    return Id
end
local function NodeOf(Inst)
    local Count = 0
    pcall(function()
        Count = #Inst:GetChildren()
    end)
    return { id = IdOf(Inst), name = Inst.Name, class = Inst.ClassName, n = Count }
end

local CommonProps = {
    "Name", "ClassName", "Archivable", "Enabled", "Disabled", "Visible", "Value", "Text", "Position", "Size", "CFrame", "Orientation",
    "Anchored", "CanCollide", "CanTouch", "Transparency", "Color", "BrickColor", "Material", "Shape", "Mass", "Health", "MaxHealth",
    "WalkSpeed", "JumpPower", "JumpHeight", "DisplayName", "UserId", "Team", "TeamColor", "Image", "SoundId", "Volume", "Playing",
    "Looped", "AnimationId", "MeshId", "TextureID", "Texture", "BackgroundColor3", "BackgroundTransparency", "TextColor3", "ZIndex",
    "AnchorPoint", "Brightness", "Range", "RunContext", "PrimaryPart", "WorldPivot", "Adornee", "MaxDistance", "Character",
}
local function Props(Inst)
    local Out = {}
    local Seen = {}
    local function Add(Name, Value)
        if Seen[Name] then
            return
        end
        Seen[Name] = true
        local Text = Literal(Value)
        if #Text > 600 then
            Text = Text:sub(1, 600) .. " …"
        end
        table.insert(Out, { k = Name, v = Text, t = typeof(Value) })
    end
    if getproperties then
        pcall(function()
            for Name, Value in getproperties(Inst) do
                Add(tostring(Name), Value)
            end
        end)
    end
    for _, Name in CommonProps do
        local Ok, Value = pcall(function()
            return Inst[Name]
        end)
        if Ok and typeof(Value) ~= "RBXScriptSignal" and typeof(Value) ~= "function" then
            Add(Name, Value)
        end
    end
    pcall(function()
        for Name, Value in Inst:GetAttributes() do
            Add("@" .. Name, Value)
        end
    end)
    return Out
end

local function ExplorerCommand(Data)
    local Op = Data.op
    local Inst = Data.id and ExplorerIds[Data.id] or (Data.id == nil and game) or nil
    if Op == "children" then
        if not Inst then
            return Send({ type = "explorer", op = "gone", id = Data.id })
        end
        local List = {}
        local Ok, Kids = pcall(Inst.GetChildren, Inst)
        if Ok then
            for I, Kid in Kids do
                if I > 3000 then
                    break
                end
                table.insert(List, NodeOf(Kid))
            end
        end
        return Send({ type = "explorer", op = "children", id = Data.id, items = List })
    elseif Op == "props" then
        if not Inst then
            return Send({ type = "explorer", op = "gone", id = Data.id })
        end
        local IsScript = Inst:IsA("LuaSourceContainer")
        return Send({ type = "explorer", op = "props", id = Data.id, path = PathOf(Inst), full = Inst:GetFullName(), class = Inst.ClassName,
            name = Inst.Name, script = IsScript, props = Props(Inst) })
    elseif Op == "search" then
        local Query = tostring(Data.query or ""):lower()
        if Query == "" then
            return
        end
        local Found = {}
        local Ok, All = pcall(game.GetDescendants, game)
        if Ok then
            for I, Item in All do
                if I % 5000 == 0 then
                    task.wait()
                end
                local Okn, Name = pcall(function()
                    return Item.Name
                end)
                if Okn and (Name:lower():find(Query, 1, true) or Item.ClassName:lower() == Query) then
                    local Node = NodeOf(Item)
                    Node.path = Item:GetFullName()
                    table.insert(Found, Node)
                    if #Found >= 300 then
                        break
                    end
                end
            end
        end
        return Send({ type = "explorer", op = "search", query = Data.query, items = Found })
    elseif Op == "bytecode" then
        if not Inst then
            return Send({ type = "explorer", op = "gone", id = Data.id })
        end
        local Reader = getscriptbytecode or dumpstring
        if not Reader then
            return Send({ type = "explorer", op = "bytecode", id = Data.id, error = "This executor can't read script bytecode (no getscriptbytecode)." })
        end
        local Ok, Code = pcall(Reader, Inst)
        if not Ok or typeof(Code) ~= "string" or Code == "" then
            return Send({ type = "explorer", op = "bytecode", id = Data.id, error = "Couldn't read this script's bytecode" .. (Ok and " (it's empty)." or ": " .. tostring(Code)) })
        end
        return Send({ type = "explorer", op = "bytecode", id = Data.id, name = Inst.Name, path = PathOf(Inst), b64 = Base64(Code) })
    elseif Op == "destroy" then
        if Inst and Inst ~= game then
            pcall(Inst.Destroy, Inst)
        end
        return Send({ type = "explorer", op = "destroyed", id = Data.id })
    elseif Op == "teleport" then
        local Root = Players.LocalPlayer.Character and Players.LocalPlayer.Character:FindFirstChild("HumanoidRootPart")
        local Where
        pcall(function()
            if Inst:IsA("BasePart") then
                Where = Inst.CFrame
            elseif Inst:IsA("Model") then
                Where = Inst:GetPivot()
            elseif Inst:IsA("Attachment") then
                Where = Inst.WorldCFrame
            end
        end)
        if Root and Where then
            Root.CFrame = Where + Vector3.new(0, 4, 0)
        else
            Send({ type = "hint", text = "Can't teleport to that" })
        end
    end
end

-- Rhyolite Decomp: scripts asking for decompile() get RhyoliteLoader's decompiler (the old one is put back when the bridge stops)
local DecompWaiting = {}
local function AppDecompile(Script)
    if typeof(Script) ~= "Instance" then
        return "-- Rhyolite Decomp: give it a script"
    end
    local Reader = getscriptbytecode or dumpstring
    if not Reader then
        return "-- Rhyolite Decomp: this executor can't read script bytecode"
    end
    local Ok, Code = pcall(Reader, Script)
    if not Ok or typeof(Code) ~= "string" or Code == "" then
        return "-- Rhyolite Decomp: couldn't read the bytecode of " .. Script:GetFullName()
    end
    if not Socket then
        if Bridge.OldDecompile then
            return Bridge.OldDecompile(Script)
        end
        return "-- Rhyolite Decomp needs RhyoliteLoader open"
    end
    local Tag = HttpService:GenerateGUID(false)
    DecompWaiting[Tag] = false
    Send({ type = "decomp", tag = Tag, name = Script:GetFullName(), b64 = Base64(Code) })
    local Started = os.clock()
    while DecompWaiting[Tag] == false and os.clock() - Started < 30 do
        task.wait()
    end
    local Text = DecompWaiting[Tag]
    DecompWaiting[Tag] = nil
    return Text or "-- Rhyolite Decomp: RhyoliteLoader didn't answer"
end
if not Bridge.OldDecompile then
    local Old = Env.decompile
    if Old and Old ~= Env.RhyoliteDecompile then
        Bridge.OldDecompile = Old
    end
end
Env.RhyoliteDecompile = AppDecompile
Env.decompile = AppDecompile

-- Remote Spy: RemoteEvent / RemoteFunction calls both ways, sent to the app in batches
local Spy = Env.RhyoliteSpy or {}
Env.RhyoliteSpy = Spy
Spy.On = false
Spy.Queue = {}
Spy.Blocked = {}
Spy.Conns = Spy.Conns or {}
Spy.Wrapped = Spy.Wrapped or {}
local SpyClasses = { RemoteEvent = "event", UnreliableRemoteEvent = "event", RemoteFunction = "function" }
local function SpyRecord(Dir, Remote, Method, ...)
    if #Spy.Queue > 400 then
        return
    end
    local Script
    if Dir == "out" and getcallingscript then
        pcall(function()
            Script = getcallingscript()
        end)
    end
    table.insert(Spy.Queue, { Dir = Dir, Remote = Remote, Method = Method, Args = table.pack(...), Script = Script, At = os.clock() })
end
Spy.Record = function(Remote, Method, ...)
    local Kind = SpyClasses[Remote.ClassName]
    if not Kind then
        return false
    end
    pcall(SpyRecord, "out", Remote, Method, ...)
    return Spy.Blocked[Remote] == true
end
local function SpyWatch(Remote)
    local Kind = SpyClasses[Remote.ClassName]
    if Kind == "event" and not Spy.Conns[Remote] then
        -- a remote nothing listens to yet keeps its events for the game's own script: don't take them first
        if getconnections then
            local Okc, List = pcall(getconnections, Remote.OnClientEvent)
            if Okc and typeof(List) == "table" and #List == 0 then
                return
            end
        end
        local Ok, Conn = pcall(function()
            return Remote.OnClientEvent:Connect(function(...)
                if Spy.On then
                    pcall(SpyRecord, "in", Remote, "OnClientEvent", ...)
                end
            end)
        end)
        if Ok then
            Spy.Conns[Remote] = Conn
        end
    elseif Kind == "function" and getcallbackvalue and not Spy.Wrapped[Remote] then
        local Ok, Callback = pcall(getcallbackvalue, Remote, "OnClientInvoke")
        if Ok and typeof(Callback) == "function" then
            Spy.Wrapped[Remote] = Callback
            pcall(function()
                Remote.OnClientInvoke = function(...)
                    if Spy.On then
                        pcall(SpyRecord, "in", Remote, "OnClientInvoke", ...)
                    end
                    return Callback(...)
                end
            end)
        end
    end
end
local function SpyHook()
    if Env.RhyoliteSpyHooked then
        return true
    end
    if not hookmetamethod or not getnamecallmethod then
        return false
    end
    local Wrap = newcclosure or function(F)
        return F
    end
    local Old
    local Ok = pcall(function()
        Old = hookmetamethod(game, "__namecall", Wrap(function(Self, ...)
            local State = Env.RhyoliteSpy
            if State and State.On then
                local Method = getnamecallmethod()
                if (Method == "FireServer" or Method == "InvokeServer" or Method == "fireServer" or Method == "invokeServer") and typeof(Self) == "Instance" then
                    local Fine, Blocked = pcall(State.Record, Self, Method, ...)
                    if Fine and Blocked then
                        return nil
                    end
                end
            end
            return Old(Self, ...)
        end))
    end)
    Env.RhyoliteSpyHooked = Ok
    return Ok
end
local function SetSpy(On)
    Spy.On = On
    if On then
        local Hooked = SpyHook()
        if not Hooked then
            Send({ type = "spy", error = "This executor can't watch outgoing calls (no hookmetamethod); only incoming ones show." })
        end
        task.spawn(function()
            for I, Item in game:GetDescendants() do
                if I % 4000 == 0 then
                    task.wait()
                end
                if SpyClasses[Item.ClassName] then
                    SpyWatch(Item)
                end
            end
        end)
        if not Spy.Added then
            Spy.Added = game.DescendantAdded:Connect(function(Item)
                if Spy.On and SpyClasses[Item.ClassName] then
                    task.delay(1, SpyWatch, Item)
                end
            end)
        end
    else
        for Remote, Conn in Spy.Conns do
            pcall(function()
                Conn:Disconnect()
            end)
        end
        table.clear(Spy.Conns)
        for Remote, Callback in Spy.Wrapped do
            pcall(function()
                Remote.OnClientInvoke = Callback
            end)
        end
        table.clear(Spy.Wrapped)
        if Spy.Added then
            Spy.Added:Disconnect()
            Spy.Added = nil
        end
        table.clear(Spy.Queue)
    end
end
task.spawn(function()
    while Bridge.Running do
        task.wait(0.25)
        if Spy.On and #Spy.Queue > 0 and Socket then
            local Items = {}
            local Queue = Spy.Queue
            Spy.Queue = {}
            for _, Call in Queue do
                local Args = {}
                for I = 1, Call.Args.n do
                    Args[I] = Literal(Call.Args[I], 1)
                end
                local Text = table.concat(Args, ", ")
                if #Text > 6000 then
                    Text = Text:sub(1, 6000) .. " --[[ … ]]"
                end
                table.insert(Items, {
                    dir = Call.Dir, kind = SpyClasses[Call.Remote.ClassName] or "event", method = Call.Method, name = Call.Remote.Name,
                    path = PathOf(Call.Remote), args = Text, n = Call.Args.n, script = Call.Script and PathOf(Call.Script) or nil,
                    blocked = Spy.Blocked[Call.Remote] == true or nil,
                })
            end
            Send({ type = "spy", items = Items })
        end
    end
end)
local function SpyCommand(Data)
    if Data.on ~= nil then
        SetSpy(Data.on == true)
    end
    if typeof(Data.block) == "string" then
        -- the app names remotes by path; find it again
        local Fn = loadstring and loadstring("return " .. Data.block)
        local Ok, Remote = pcall(Fn or function() end)
        if Ok and typeof(Remote) == "Instance" then
            Spy.Blocked[Remote] = Data.blocked == true or nil
        end
    end
end

-- anti-AFK without switching windows: Roblox's idle kick is answered inside the game
local function SetAntiAfk(On)
    if Bridge.AfkConn then
        Bridge.AfkConn:Disconnect()
        Bridge.AfkConn = nil
    end
    if On then
        local VirtualUser = cloneref(game:GetService("VirtualUser"))
        Bridge.AfkConn = Players.LocalPlayer.Idled:Connect(function()
            pcall(function()
                VirtualUser:CaptureController()
                VirtualUser:ClickButton2(Vector2.new())
            end)
        end)
    end
end

-- Linked in RhyoliteLoader (Instances > Link): the Roblox you play sends how its character moves, the others
-- move the same way (inside the game, so it works with their windows behind); keys and clicks are pressed in each
local Link = { Role = "off", Dir = Vector3.zero, Jump = false, At = 0 }
local function LinkHumanoid()
    local Char = Players.LocalPlayer.Character
    return Char and Char:FindFirstChildOfClass("Humanoid")
end
local function SetLinkRole(Role)
    if Role == Link.Role then
        return
    end
    Link.Role = Role
    pcall(function()
        RunService:UnbindFromRenderStep("RhyoliteLink")
    end)
    if Role == "follow" then
        -- after Roblox's own controls (which would set the movement back to nothing every frame)
        RunService:BindToRenderStep("RhyoliteLink", Enum.RenderPriority.Input.Value + 2, function()
            if os.clock() - Link.At > 0.6 then
                return
            end
            local Hum = LinkHumanoid()
            if Hum then
                Hum:Move(Link.Dir, false)
                if Link.Jump then
                    Hum.Jump = true
                end
            end
        end)
    elseif Role == "lead" then
        task.spawn(function()
            local LastDir, LastJump, LastSent = nil, nil, 0
            while Bridge.Running and Link.Role == "lead" do
                local Hum = LinkHumanoid()
                if Hum and Socket then
                    local Dir = Hum.MoveDirection
                    local Jump = Hum.Jump or Hum:GetState() == Enum.HumanoidStateType.Jumping
                    if Dir ~= LastDir or Jump ~= LastJump or os.clock() - LastSent > 0.3 then
                        LastDir, LastJump, LastSent = Dir, Jump, os.clock()
                        Send({ type = "linkmove", x = math.floor(Dir.X * 1000) / 1000, y = 0, z = math.floor(Dir.Z * 1000) / 1000, jump = Jump })
                    end
                end
                task.wait(1 / 30)
            end
        end)
    end
end
local function LinkInput(Data)
    local Vim = cloneref(game:GetService("VirtualInputManager"))
    if Data.type == "linkkey" then
        local Key = Enum.KeyCode[tostring(Data.key)]
        if Key then
            Vim:SendKeyEvent(Data.down == true, Key, false, game)
        end
    elseif Data.type == "linkclick" then
        local Size = workspace.CurrentCamera.ViewportSize
        Vim:SendMouseButtonEvent(math.floor((tonumber(Data.x) or 0) * Size.X), math.floor((tonumber(Data.y) or 0) * Size.Y), tonumber(Data.button) or 0, Data.down == true, game, 0)
    end
end

local function OnMessage(Raw)
    local Ok, Data = pcall(HttpService.JSONDecode, HttpService, Raw)
    if not Ok or typeof(Data) ~= "table" then
        return
    end
    local Type = Data.type
    Bridge.LastHeard = os.clock()
    if Type == "ping" then
        Bridge.Pinged = true -- this app checks in, so going quiet means it's gone
        return
    end
    if Type == "run" and typeof(Data.source) == "string" then
        task.spawn(Run, Data.source)
    elseif Type == "offload" and typeof(Data.source) == "string" then
        task.spawn(OffLoad, Data.source)
    elseif Type == "set" then
        pcall(Apply, Data.k, Data.v)
    elseif Type == "press" then
        Press(Data.k, Data.sub == true)
    elseif Type == "select" then
        for _, Entry in Libs do
            if Entry.Id == Data.id then
                Selected = Entry
                LastSignature = nil
            end
            Entry.Signature = nil
        end
        SendLibs()
    elseif Type == "player" then
        pcall(PlayerCommand, Data)
    elseif Type == "gfx" then
        pcall(GfxCommand, Data)
    elseif Type == "inspect" then
        pcall(Inspect, Data)
    elseif Type == "mirrorInput" then
        NoteMirrorInput()
        -- a click that fails partway (a locked / tamper-protected third-party UI, usually) used to just
        -- do nothing with no clue why; now it always says something back instead of going silent
        local Ok = pcall(MirrorInput, Data)
        if not Ok and Data.click then
            Send({ type = "hint", text = "Couldn't interact with that part" })
        end
    elseif Type == "headless" then
        pcall(SetHeadless, Data.on == true)
    elseif Type == "ramsaver" then
        Headless.RamSaver = math.clamp(math.floor(tonumber(Data.level) or 0), 0, 4)
        pcall(ApplyGfx)
    elseif Type == "cpulimit" then
        Headless.CpuFps = math.max(math.floor(tonumber(Data.fps) or 0), 0)
        Headless.CpuLean = Data.lean == true
        pcall(ApplyGfx)
    elseif Type == "headlessfx" then
        -- the app's Headless settings, while this Roblox is headless (on = false: back to normal)
        Headless.Fx = Data.on == true and Data or nil
        pcall(ApplyGfx)
    elseif Type == "fpscap" then
        Headless.UserFps = math.max(math.floor(tonumber(Data.fps) or 0), 0)
        pcall(ApplyGfx)
    elseif Type == "mute" then
        -- the app's speaker button (on Mac / Linux, where it can't mute one Roblox by itself)
        pcall(function()
            local Settings = UserSettings():GetService("UserGameSettings")
            if Data.on == true then
                if Settings.MasterVolume > 0 then Bridge.VolumeBeforeMute = Settings.MasterVolume end
                Settings.MasterVolume = 0
                -- Roblox saves this setting: remember the old volume so it comes back next time even if Roblox closes muted
                if writefile then pcall(writefile, "rhyolite_mute_restore.txt", tostring(Bridge.VolumeBeforeMute or 1)) end
            else
                Settings.MasterVolume = Bridge.VolumeBeforeMute or 1
                if delfile and isfile and isfile("rhyolite_mute_restore.txt") then pcall(delfile, "rhyolite_mute_restore.txt") end
            end
        end)
    elseif Type == "no3d" then
        Headless.No3D = Data.on == true
        GfxApplied.render3d = nil -- applies on the next settings pass
        pcall(ApplyGfx)
    elseif Type == "exec" then
        task.spawn(ExecForEditor, Data)
    elseif Type == "explorer" then
        task.spawn(function()
            local Ok, Err = pcall(ExplorerCommand, Data)
            if not Ok then
                Send({ type = "explorer", op = "error", id = Data.id, error = tostring(Err) })
            end
        end)
    elseif Type == "decompiled" and typeof(Data.tag) == "string" and DecompWaiting[Data.tag] == false then
        DecompWaiting[Data.tag] = tostring(Data.text or "")
    elseif Type == "spy" then
        pcall(SpyCommand, Data)
    elseif Type == "teleport" then
        -- RhyoliteLoader moving this account to another game: the bridge comes along if the executor can queue it
        pcall(function()
            local Queue = queue_on_teleport or (syn and syn.queue_on_teleport) or (fluxus and fluxus.queue_on_teleport)
            if Queue then
                Queue('loadstring(game:HttpGet("https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/RemoteBridge.lua"))()')
            end
        end)
        task.spawn(function()
            local Teleports = cloneref(game:GetService("TeleportService"))
            local Place, Job = tonumber(Data.place), tostring(Data.job or "")
            local Ok, Err = pcall(function()
                if Job ~= "" then
                    Teleports:TeleportToPlaceInstance(Place, Job, Players.LocalPlayer)
                else
                    Teleports:Teleport(Place, Players.LocalPlayer)
                end
            end)
            if not Ok then
                Send({ type = "hint", text = "Couldn't teleport: " .. tostring(Err) })
            end
        end)
    elseif Type == "link" then
        pcall(SetLinkRole, tostring(Data.role or "off"))
    elseif Type == "linkmove" then
        Link.Dir = Vector3.new(tonumber(Data.x) or 0, 0, tonumber(Data.z) or 0)
        Link.Jump = Data.jump == true
        Link.At = os.clock()
    elseif Type == "linkkey" or Type == "linkclick" then
        pcall(LinkInput, Data)
    elseif Type == "antiafk" then
        pcall(SetAntiAfk, Data.on == true)
    elseif Type == "volume" then
        pcall(function()
            local Settings = UserSettings():GetService("UserGameSettings")
            Settings.MasterVolume = math.clamp(tonumber(Data.level) or 1, 0, 1)
        end)
    elseif Type == "check" then
        task.spawn(CheckForEditor, Data)
    elseif Type == "activate" then
        Greet()
    elseif Type == "refresh" then
        LastSignature = nil
        for _, Entry in Libs do
            Entry.Signature = nil
        end
        SendLibs()
    elseif Type == "showInGame" and Selected and Selected.Lib then
        pcall(function()
            Selected.Lib:Toggle(Data.shown == true)
            -- an offloaded UI: its own OffLoad tab opens with it
            if Data.shown == true and Selected.Kind == "mirror" and Selected.State.Tab then
                Selected.State.Tab:Show()
            end
        end)
    end
end

--// Connection \\--
-- a connection over web requests that works like a WebSocket (Send / Close / OnMessage / OnClose)
local HttpBase = URL:gsub("^ws", "http"):gsub("/game$", "")
local function HttpSocket()
    local Ok, Res = pcall(HttpRequest, {
        Url = HttpBase .. "/bridge/open",
        Method = "POST",
        Headers = { ["Content-Type"] = "application/json" },
        Body = "{}",
    })
    if not Ok or type(Res) ~= "table" or Res.StatusCode ~= 200 then
        return nil, Ok and (type(Res) == "table" and ("HTTP " .. tostring(Res.StatusCode)) or tostring(Res)) or tostring(Res)
    end
    local Decoded, Info = pcall(HttpService.JSONDecode, HttpService, Res.Body)
    if not Decoded or type(Info) ~= "table" or not Info.id then
        return nil, "bad reply"
    end
    local Id = Info.id
    local Sock = { Open = true, Queue = {}, Handlers = {}, CloseHandlers = {} }
    local function Shut()
        if Sock.Open then
            Sock.Open = false
            for _, F in Sock.CloseHandlers do
                task.spawn(F)
            end
        end
    end
    function Sock:Send(Text)
        if not Sock.Open then
            error("closed")
        end
        table.insert(Sock.Queue, Text)
    end
    function Sock:Close()
        Shut()
    end
    Sock.OnMessage = {
        Connect = function(_, F)
            table.insert(Sock.Handlers, F)
        end,
    }
    Sock.OnClose = {
        Connect = function(_, F)
            table.insert(Sock.CloseHandlers, F)
        end,
    }
    -- our messages, in batches
    task.spawn(function()
        while Sock.Open and Bridge.Running do
            if #Sock.Queue > 0 then
                local Batch = Sock.Queue
                Sock.Queue = {}
                local SentOk, Sent = pcall(HttpRequest, {
                    Url = HttpBase .. "/bridge/send?id=" .. Id,
                    Method = "POST",
                    Headers = { ["Content-Type"] = "application/json" },
                    Body = "[" .. table.concat(Batch, ",") .. "]",
                })
                if not SentOk or type(Sent) ~= "table" or (Sent.StatusCode ~= 204 and Sent.StatusCode ~= 200) then
                    break
                end
            end
            task.wait() -- (a frame: live views can go out up to 60 times a second)
        end
        Shut()
    end)
    -- the app's messages (it holds each request until it has some)
    task.spawn(function()
        while Sock.Open and Bridge.Running do
            local PollOk, Got = pcall(HttpRequest, {
                Url = HttpBase .. "/bridge/poll?id=" .. Id,
                Method = "POST",
                Body = "",
            })
            if not PollOk or type(Got) ~= "table" or Got.StatusCode ~= 200 then
                break
            end
            for Line in string.gmatch(Got.Body or "", "[^\n]+") do
                for _, F in Sock.Handlers do
                    task.spawn(F, Line)
                end
            end
        end
        Shut()
    end)
    return Sock
end

local Tries = 0
local QuickDrops = 0 -- WebSocket connected but dropped at once (it can't really reach the app)
local UseHttp = not Connect
local function TryConnect()
    if UseHttp then
        local Sock, Why = HttpSocket()
        if not Sock then
            Tries += 1
            if Tries == 1 or Tries % 30 == 0 then
                warn("[Rhyolite Bridge] Can't reach RhyoliteLoader (is it open?): " .. tostring(Why))
            end
            return false
        end
        Tries = 0
        Socket = Sock
        Sock.OnMessage:Connect(OnMessage)
        Sock.OnClose:Connect(function()
            if Socket == Sock then
                Socket = nil
            end
        end)
        print("[Rhyolite Bridge] Connected to RhyoliteLoader with web requests")
        Greet()
        return true
    end
    local Ok, Result
    if typeof(Env.RhyoliteLoaderAlt) == "table" and #Env.RhyoliteLoaderAlt > 0 then
        -- a phone: the PC's address on the network it was copied on, and its name (rhyolite-<pc>.local), which
        -- also works on other networks (another Wi-Fi, a phone's hotspot). All tried at once; the first in wins
        local Urls = { URL }
        for _, Alt in Env.RhyoliteLoaderAlt do
            if typeof(Alt) == "string" and Alt ~= URL then
                table.insert(Urls, Alt)
            end
        end
        local Got, Pending, Started = nil, #Urls, os.clock()
        for _, Url in Urls do
            task.spawn(function()
                local GotOk, Sock = pcall(Connect, Url)
                if GotOk and Sock then
                    if Got then
                        pcall(function()
                            Sock:Close()
                        end)
                    else
                        Got = Sock
                        URL = Url
                    end
                end
                Pending -= 1
            end)
        end
        while not Got and Pending > 0 and os.clock() - Started < 20 do
            task.wait(0.05)
        end
        Ok, Result = Got ~= nil, Got
    else
        Ok, Result = pcall(Connect, URL)
    end
    if (not Ok or not Result) and not Env.RhyoliteLoaderURL then
        -- some executors only reach the app as "localhost"
        local Ok2, Result2 = pcall(Connect, "ws://localhost:47821/game")
        if Ok2 and Result2 then
            Ok, Result = Ok2, Result2
        end
    end
    if not Ok or not Result then
        Tries += 1
        if Tries == 1 or Tries % 30 == 0 then
            -- shows in the executor's console / Roblox's F9 console, so it isn't a silent failure
            warn("[Rhyolite Bridge] Can't reach RhyoliteLoader (is it open?): " .. tostring(Result))
        end
        if Tries >= 2 and HttpRequest then
            UseHttp = true -- the WebSocket can't get through: use web requests
            warn("[Rhyolite Bridge] WebSocket can't reach RhyoliteLoader, using web requests instead")
        end
        return false
    end
    Tries = 0
    local OpenedAt = os.clock()
    Socket = Result
    local MessageSignal = Socket.OnMessage or Socket.Message
    if MessageSignal then
        MessageSignal:Connect(OnMessage)
    end
    local CloseSignal = Socket.OnClose or Socket.Closed
    local Mine = Socket
    local function Dropped()
        if Socket == Mine then
            Socket = nil
        end
        -- dropped straight away: this executor's WebSocket can't really talk to the app
        if os.clock() - OpenedAt < 3 then
            QuickDrops += 1
            if QuickDrops >= 2 and HttpRequest and not UseHttp then
                UseHttp = true
                warn("[Rhyolite Bridge] WebSocket keeps dropping, using web requests instead")
            end
        else
            QuickDrops = 0
        end
    end
    if CloseSignal then
        CloseSignal:Connect(Dropped)
    end
    Greet()
    -- some executors hand back a WebSocket that never opens: sending fails at once
    task.delay(2.5, function()
        if Socket ~= Mine and Socket == nil and os.clock() - OpenedAt < 3.5 then
            Dropped()
        end
    end)
    return true
end

function Bridge.Stop()
    Bridge.Running = false
    pcall(SetSpy, false)
    pcall(SetAntiAfk, false)
    pcall(SetLinkRole, "off")
    if Env.decompile == AppDecompile then
        Env.decompile = Bridge.OldDecompile
    end
    pcall(SetNoclip, false)
    pcall(SetFly, false)
    pcall(function()
        RunService:Set3dRenderingEnabled(true)
    end)
    for _, Name in { "InputConnection", "InputEndedConnection" } do
        if Bridge[Name] then
            Bridge[Name]:Disconnect()
        end
    end
    if Socket then
        pcall(function()
            Socket:Close()
        end)
        Socket = nil
    end
end

task.spawn(function()
    local Warned = false
    while Bridge.Running do
        if not Socket then
            if TryConnect() then
                print("[Rhyolite Bridge] Connected to RhyoliteLoader")
                Warned = false
            elseif not Warned then
                Warned = true
                print("[Rhyolite Bridge] Waiting for RhyoliteLoader.exe to open...")
            end
            task.wait(2)
        elseif Bridge.Pinged and os.clock() - (Bridge.LastHeard or os.clock()) > 9 then
            -- the app went quiet (closed, restarted or updated) without the connection noticing: start
            -- again, so the UIs and OffLoads show up again when it's back
            local Old = Socket
            Socket = nil
            Bridge.Pinged = false
            pcall(function()
                Old:Close()
            end)
        else
            if os.clock() - (Bridge.LastScan or 0) > 0.5 then
                Bridge.LastScan = os.clock()
                Scan()
                pcall(ApplyMods)
                pcall(ApplyGfx)
                pcall(SendPlayerState)
            end
            pcall(Sync)
            if MirrorActive() then
                task.wait() -- every frame while a live view is open
            else
                task.wait(0.05)
            end
        end
    end
end)

return Bridge
