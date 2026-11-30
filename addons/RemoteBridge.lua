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

local URL = Env.RhyoliteLoaderURL or "ws://127.0.0.1:47821/game"
local Connect = (WebSocket and WebSocket.connect)
    or (Websocket and Websocket.connect)
    or (syn and syn.websocket and syn.websocket.connect)

if not Connect then
    warn("[Rhyolite Bridge] This executor has no WebSocket support, so it can't talk to RhyoliteLoader.")
    return
end

-- only one bridge at a time
if Env.RhyoliteBridge and Env.RhyoliteBridge.Stop then
    pcall(Env.RhyoliteBridge.Stop)
end

local Bridge = { Running = true }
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
        table.insert(List, {
            id = Entry.Id,
            title = tostring(Entry.Lib.WindowTitle or ("UI " .. Entry.Id)),
        })
    end
    Send({ type = "libs", libs = List, selected = Selected and Selected.Id or nil })
end

local function Track(Lib)
    for _, Entry in Libs do
        if Entry.Lib == Lib then
            return Entry, false
        end
    end
    NextId += 1
    local Entry = { Lib = Lib, Id = NextId }
    table.insert(Libs, Entry)
    return Entry, true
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

    for _, Lib in Candidates do
        if typeof(Lib) == "table" and Lib.Window and Lib.Tabs and not Lib.Unloaded then
            local Entry, New = Track(Lib)
            if New then
                Changed = true
                Selected = Entry -- newest UI is shown
            end
        end
    end
    for Index = #Libs, 1, -1 do
        if Libs[Index].Lib.Unloaded then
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

local function Sync()
    if not Selected then
        return
    end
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

local function OnMessage(Raw)
    local Ok, Data = pcall(HttpService.JSONDecode, HttpService, Raw)
    if not Ok or typeof(Data) ~= "table" then
        return
    end
    local Type = Data.type
    if Type == "run" and typeof(Data.source) == "string" then
        task.spawn(Run, Data.source)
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
        end
        SendLibs()
    elseif Type == "refresh" then
        LastSignature = nil
        SendLibs()
    elseif Type == "showInGame" and Selected then
        pcall(function()
            Selected.Lib:Toggle(Data.shown == true)
        end)
    end
end

--// Connection \\--
local function TryConnect()
    local Ok, Result = pcall(Connect, URL)
    if not Ok or not Result then
        return false
    end
    Socket = Result
    local MessageSignal = Socket.OnMessage or Socket.Message
    if MessageSignal then
        MessageSignal:Connect(OnMessage)
    end
    local CloseSignal = Socket.OnClose or Socket.Closed
    if CloseSignal then
        CloseSignal:Connect(function()
            Socket = nil
        end)
    end
    local Player = Players.LocalPlayer
    Send({
        type = "hello",
        player = Player and Player.Name or "?",
        display = Player and Player.DisplayName or "?",
        place = game.PlaceId,
    })
    LastSignature = nil
    SendLibs()
    return true
end

function Bridge.Stop()
    Bridge.Running = false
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
        else
            Scan()
            pcall(Sync)
            task.wait(0.25)
        end
    end
end)

return Bridge
