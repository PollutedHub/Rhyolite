local cloneref = (cloneref or clonereference or function(instance: any)
    return instance
end)
local CoreGui: CoreGui = cloneref(game:GetService("CoreGui"))
local Players: Players = cloneref(game:GetService("Players"))
local RunService: RunService = cloneref(game:GetService("RunService"))
local SoundService: SoundService = cloneref(game:GetService("SoundService"))
local UserInputService: UserInputService = cloneref(game:GetService("UserInputService"))
local TextService: TextService = cloneref(game:GetService("TextService"))
local Teams: Teams = cloneref(game:GetService("Teams"))
local TweenService: TweenService = cloneref(game:GetService("TweenService"))
local ContentProvider: ContentProvider = cloneref(game:GetService("ContentProvider"))

local getgenv = getgenv or function()
    return shared
end
local setclipboard = setclipboard or nil
local protectgui = protectgui or (syn and syn.protect_gui) or function() end
local gethui = gethui or function()
    return CoreGui
end

local LocalPlayer = Players.LocalPlayer or Players.PlayerAdded:Wait()
local Mouse = cloneref(LocalPlayer:GetMouse())

local Labels = {}
local Buttons = {}
local Toggles = {}
local Options = {}
local Tooltips = {}

local BaseURL = "https://raw.githubusercontent.com/deividcomsono/Obsidian/refs/heads/main/"
local CustomImageManager = {}
local CustomImageManagerAssets = {
    TransparencyTexture = {
        RobloxId = 139785960036434,
        Path = "Obsidian/assets/TransparencyTexture.png",
        URL = BaseURL .. "assets/TransparencyTexture.png",

        Id = nil,
    },

    SaturationMap = {
        RobloxId = 4155801252,
        Path = "Obsidian/assets/SaturationMap.png",
        URL = BaseURL .. "assets/SaturationMap.png",

        Id = nil,
    },

    LoadingIcon = {
        RobloxId = 97544096941083,
        Path = "Obsidian/assets/LoadingIcon.png",
        URL = BaseURL .. "assets/LoadingIcon.png",

        Id = nil,
    },

    CheckIcon = {
        RobloxId = 97682394690683,
        Path = "Obsidian/assets/CheckIcon.png",
        URL = BaseURL .. "assets/CheckIcon.png",

        Id = nil,
    },
}
do
    local function RecursiveCreatePath(Path: string, IsFile: boolean?)
        if not isfolder or not makefolder then
            return
        end

        local Segments = Path:split("/")
        local TraversedPath = ""

        if IsFile then
            table.remove(Segments, #Segments)
        end

        for _, Segment in ipairs(Segments) do
            if not isfolder(TraversedPath .. Segment) then
                makefolder(TraversedPath .. Segment)
            end

            TraversedPath = TraversedPath .. Segment .. "/"
        end

        return TraversedPath
    end

    function CustomImageManager.AddAsset(
        AssetName: string,
        RobloxAssetId: number,
        URL: string,
        ForceRedownload: boolean?
    )
        if CustomImageManagerAssets[AssetName] ~= nil then
            error(string.format("Asset %q already exists", AssetName))
        end

        assert(typeof(RobloxAssetId) == "number", "RobloxAssetId must be a number")

        CustomImageManagerAssets[AssetName] = {
            RobloxId = RobloxAssetId,
            Path = string.format("Obsidian/custom_assets/%s", AssetName),
            URL = URL,

            Id = nil,
        }

        CustomImageManager.DownloadAsset(AssetName, ForceRedownload)
    end

    function CustomImageManager.GetAsset(AssetName: string)
        if not CustomImageManagerAssets[AssetName] then
            return nil
        end

        local AssetData = CustomImageManagerAssets[AssetName]
        if AssetData.Id then
            return AssetData.Id
        end

        local AssetID = string.format("rbxassetid://%s", AssetData.RobloxId)

        if getcustomasset then
            local Success, NewID = pcall(getcustomasset, AssetData.Path)

            if Success and NewID then
                AssetID = NewID
            end
        end

        AssetData.Id = AssetID
        return AssetID
    end

    function CustomImageManager.DownloadAsset(AssetName: string, ForceRedownload: boolean?)
        if not getcustomasset or not writefile or not isfile then
            return false, "missing functions"
        end

        local AssetData = CustomImageManagerAssets[AssetName]

        RecursiveCreatePath(AssetData.Path, true)

        if ForceRedownload ~= true and isfile(AssetData.Path) then
            return true, nil
        end

        local success, errorMessage = pcall(function()
            writefile(AssetData.Path, game:HttpGet(AssetData.URL))
        end)

        return success, errorMessage
    end

    for AssetName, _ in CustomImageManagerAssets do
        CustomImageManager.DownloadAsset(AssetName)
    end
end

local Library = {
    -- Where addons (Chatbox, ThemeManager, SaveManager) are downloaded from.
    RepoURL = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/",

    LocalPlayer = LocalPlayer,
    DevicePlatform = nil,
    IsMobile = false,
    IsRobloxFocused = true,

    ScreenGui = nil,

    SearchText = "",
    Searching = false,
    GlobalSearch = false,
    LastSearchTab = nil,

    ActiveTab = nil,
    Tabs = {},
    TabButtons = {},
    DependencyBoxes = {},
    GroupboxDragTargets = {},
    NotchPillSelections = {},
    KeybindFrame = nil,
    KeybindContainer = nil,
    KeybindToggles = {},

    Notifications = {},
    Dialogues = {},
    ActiveLoading = nil,
    ActiveDialog = nil,

    Corners = {},

    ToggleKeybind = Enum.KeyCode.RightControl,
    TweenInfo = TweenInfo.new(0.1, Enum.EasingStyle.Quad, Enum.EasingDirection.Out),
    NotifyTweenInfo = TweenInfo.new(0.25, Enum.EasingStyle.Quad, Enum.EasingDirection.Out),

    Toggled = false,
    Unloaded = false,

    Labels = Labels,
    Buttons = Buttons,
    Toggles = Toggles,
    Options = Options,

    NotifySide = "Right",
    ShowCustomCursor = true,
    ForceCheckbox = false,
    ShowToggleFrameInKeybinds = true,
    NotifyOnError = false,

    CantDragForced = false,

    Signals = {},
    UnloadSignals = {},

    OriginalMinSize = Vector2.new(480, 360),
    MinSize = Vector2.new(480, 360),
    DPIScale = 1,
    CornerRadius = 4,
    CornerRadiusDropdown = false, -- Temporary

    --// Liquid Glass \\--
    GlassEnabled = false,
    GlassWindowOpacity = 90, -- 0-100, window base tint (lower = more see-through)
    GlassGroupboxOpacity = 80, -- 0-100, groupbox / card tint (also search bar + chat bars)
    GlassSidebarOpacity = 100, -- 0-100, left sidebar (tab list) tint
    GlassTabOpacity = 60, -- 0-100, selected tab highlight
    GlassWatermarkOpacity = 80, -- 0-100, watermark / draggable labels
    GlassCornerRadius = 12,
    GlassBlurSize = 20, -- 0 turns the background blur off, 20 = strongest
    GlassOriginals = setmetatable({}, { __mode = "k" }),
    GlassBlurTargets = {}, -- extra frames (e.g. the chat window) that get background blur
    GlassBlur = nil,
    Window = nil,

    IsLightTheme = false,
    Scheme = {
        BackgroundColor = Color3.fromRGB(15, 15, 15),
        MainColor = Color3.fromRGB(25, 25, 25),
        AccentColor = Color3.fromRGB(125, 85, 255),
        OutlineColor = Color3.fromRGB(40, 40, 40),
        FontColor = Color3.new(1, 1, 1),
        Font = Font.fromEnum(Enum.Font.Code),

        RedColor = Color3.fromRGB(255, 50, 50),
        DestructiveColor = Color3.fromRGB(220, 38, 38),
        DarkColor = Color3.new(0, 0, 0),
        WhiteColor = Color3.new(1, 1, 1),

        --// Extra colours (Theme Manager shows a picker for each)
        SearchColor = Color3.fromRGB(25, 25, 25), -- search bar background
        SearchTextColor = Color3.new(1, 1, 1), -- search bar text + icon
        ChatTopBarColor = Color3.fromRGB(25, 25, 25), -- chatbox title bar
        ChatBottomBarColor = Color3.fromRGB(25, 25, 25), -- chatbox message bar
        ChatTextColor = Color3.new(1, 1, 1), -- chatbox bar text + icons
    },

    Registry = {},
	Scales = {},
	ScalesOffset = {},

    ImageManager = CustomImageManager,
    ShowCursorBinding = string.sub(tostring({}), 10),
}

--// Notch Pill Persistence Setup \\--
local HttpService = game:GetService("HttpService")
local NotchPillFile = "ObsidianNotchPills.json"

local function LoadNotchPills()
    if not readfile or not isfile then
        return {}
    end

    local ok, data = pcall(function()
        if not isfile(NotchPillFile) then
            return "{}"
        end
        return readfile(NotchPillFile)
    end)

    if not ok or not data then
        return {}
    end

    local decodedOk, result = pcall(function()
        return HttpService:JSONDecode(data)
    end)

    return decodedOk and result or {}
end

local function SaveNotchPills()
    if not writefile then
        return
    end

    pcall(function()
        writefile(
            NotchPillFile,
            HttpService:JSONEncode(Library.NotchPillSelections)
        )
    end)
end

Library.NotchPillSelections = LoadNotchPills()

if RunService:IsStudio() then
    if UserInputService.TouchEnabled and not UserInputService.MouseEnabled then
        Library.IsMobile = true
        Library.OriginalMinSize = Vector2.new(480, 240)
    else
        Library.IsMobile = false
        Library.OriginalMinSize = Vector2.new(480, 360)
    end
else
    pcall(function()
        Library.DevicePlatform = UserInputService:GetPlatform()
    end)
    Library.IsMobile = (Library.DevicePlatform == Enum.Platform.Android or Library.DevicePlatform == Enum.Platform.IOS)
    Library.OriginalMinSize = Library.IsMobile and Vector2.new(480, 240) or Vector2.new(480, 360)
end

local Templates = {
    --// UI \\-
    Frame = {
        BorderSizePixel = 0,
    },
    ImageLabel = {
        BackgroundTransparency = 1,
        BorderSizePixel = 0,
    },
    ImageButton = {
        AutoButtonColor = false,
        BorderSizePixel = 0,
    },
    ScrollingFrame = {
        BorderSizePixel = 0,
    },
    TextLabel = {
        BorderSizePixel = 0,
        FontFace = "Font",
        RichText = true,
        TextColor3 = "FontColor",
    },
    TextButton = {
        AutoButtonColor = false,
        BorderSizePixel = 0,
        FontFace = "Font",
        RichText = true,
        TextColor3 = "FontColor",
    },
    TextBox = {
        BorderSizePixel = 0,
        FontFace = "Font",
        PlaceholderColor3 = function()
            local H, S, V = Library.Scheme.FontColor:ToHSV()
            return Color3.fromHSV(H, S, V / 2)
        end,
        Text = "",
        TextColor3 = "FontColor",
    },
    UIListLayout = {
        SortOrder = Enum.SortOrder.LayoutOrder,
    },
    UIStroke = {
        ApplyStrokeMode = Enum.ApplyStrokeMode.Border,
    },

    --// Library \\--
    Window = {
        Title = "No Title",
        Footer = "No Footer",
        Position = UDim2.fromOffset(6, 6),
        Size = UDim2.fromOffset(580, 460),
        IconSize = UDim2.fromOffset(30, 30),
        AutoShow = true,
        Center = true,
        Resizable = true,
        SearchbarSize = UDim2.fromScale(1, 1),
        GlobalSearch = true, -- search every tab, not just the open one
        CornerRadius = 4,
        NotifySide = "Right",
        ShowCustomCursor = true,
        Font = Enum.Font.Code,
        ToggleKeybind = Enum.KeyCode.RightControl,
        GreenExecutors = {},
        OrangeExecutors = {"xeno", "solara"},
        RedExecutors = {"jjsploit"},

        ShowMobileButtons = true,
        MobileButtonsSide = "Left",

        UnlockMouseWhileOpen = true,

        EnableSidebarResize = false,
        EnableCompacting = true,
        DisableCompactingSnap = false,
        SidebarCompacted = false,
        MinContainerWidth = 256,

        --// Snapping \\--
        MinSidebarWidth = 128,
        SidebarCompactWidth = 48,
        SidebarCollapseThreshold = 0.5,

        --// Dragging \\--
        CompactWidthActivation = 128,
    },
    Dialog = {
        Title = "Dialog",
        Description = "Description",
        AutoDismiss = true,
        OutsideClickDismiss = true,
        FooterButtons = {}
    },
    Loading = {
        Title = "mspaint",
        Icon = 95816097006870,
        IconSize = UDim2.fromOffset(30, 30),

        LoadingIcon = CustomImageManager.GetAsset("LoadingIcon"),
        LoadingIconColor = nil,
        LoadingIconTweenTime = 1,

        CurrentStep = 0,
        TotalSteps = 10,

        ShowSidebar = false,
        AutoResizeHeight = false,

        WindowWidth = 450,
        WindowHeight = 275,

        ContentWidth = 450,
        SidebarWidth = 250,
    },
    Toggle = {
        Text = "Toggle",
        Default = false,

        Callback = function() end,
        Changed = function() end,

        Risky = false,
        Disabled = false,
        Visible = true,
    },
    Input = {
        Text = "Input",
        Default = "",
        Finished = false,
        Numeric = false,
        ClearTextOnFocus = true,
        ClearTextOnBlur = false,
        Placeholder = "",
        AllowEmpty = true,
        EmptyReset = "---",

        Callback = function() end,
        Changed = function() end,
        VerifyValue = nil,

        Disabled = false,
        Visible = true,
    },
    Slider = {
        Text = "Slider",
        Default = 0,
        Min = 0,
        Max = 100,
        Rounding = 0,

        Prefix = "",
        Suffix = "",

        Callback = function() end,
        Changed = function() end,

        Disabled = false,
        Visible = true,
    },
    Dropdown = {
        Values = {},
        DisabledValues = {},
        ValueImages = {},

        Multi = false,
        MaxVisibleDropdownItems = 8,

        Callback = function() end,
        Changed = function() end,

        Disabled = false,
        Visible = true,
    },
    Viewport = {
        Object = nil,
        Camera = nil,
        Clone = true,
        AutoFocus = true,
        Interactive = false,
        Height = 200,
        Visible = true,
    },
    Image = {
        Image = "",
        Transparency = 0,
        BackgroundTransparency = 0,
        Color = Color3.new(1, 1, 1),
        RectOffset = Vector2.zero,
        RectSize = Vector2.zero,
        ScaleType = Enum.ScaleType.Fit,
        Height = 200,
        Visible = true,
    },
    Video = {
        Video = "",
        Looped = false,
        Playing = false,
        Volume = 1,
        Height = 200,
        Visible = true,
    },
    UIPassthrough = {
        Instance = nil,
        Height = 24,
        Visible = true,
    },

    --// Addons \\-
    KeyPicker = {
        Text = "KeyPicker",

        Default = "None",
        DefaultModifiers = {},

        Blacklisted = {},
        BlacklistedModifiers = {},
        Whitelisted = {},
        WhitelistedModifiers = {},

        Mode = "Toggle",
        Modes = { "Always", "Toggle", "Hold" },
        SyncToggleState = false,

        Callback = function() end,
        ChangedCallback = function() end,
        Changed = function() end,
        Clicked = function() end,
    },
    ColorPicker = {
        Default = Color3.new(1, 1, 1),

        Callback = function() end,
        Changed = function() end,
    },
}

local Places = {
    Bottom = { 0, 1 },
    Right = { 1, 0 },
}
local Sizes = {
    Left = { 0.5, 1 },
    Right = { 0.5, 1 },
}

--// Scheme Functions \\--
local SchemeReplaceAlias = {
    RedColor = "Red",
    WhiteColor = "White",
    DarkColor = "Dark"
}

local SchemeAlias = {
    Red = "RedColor",
    White = "WhiteColor",
    Dark = "DarkColor"
}

local function GetSchemeValue(Index)
    if not Index then
        return nil
    end

    local ReplaceAliasIndex = SchemeReplaceAlias[Index]
    if ReplaceAliasIndex and Library.Scheme[ReplaceAliasIndex] ~= nil then
        Library.Scheme[Index] = Library.Scheme[ReplaceAliasIndex]
        Library.Scheme[ReplaceAliasIndex] = nil

        return Library.Scheme[Index]
    end

    local AliasIndex = SchemeAlias[Index]
    if AliasIndex and Library.Scheme[AliasIndex] ~= nil then
        warn(string.format("Scheme Value %q is deprecated, please use %q instead.", Index, AliasIndex))
        return Library.Scheme[AliasIndex]
    end

    return Library.Scheme[Index]
end

--// Basic Functions \\--
local function WaitForEvent(Event, Timeout, Condition)
    local Bindable = Instance.new("BindableEvent")
    local Connection = Event:Once(function(...)
        if not Condition or typeof(Condition) == "function" and Condition(...) then
            Bindable:Fire(true)
        else
            Bindable:Fire(false)
        end
    end)
    task.delay(Timeout, function()
        Connection:Disconnect()
        Bindable:Fire(false)
    end)

    local Result = Bindable.Event:Wait()
    Bindable:Destroy()

    return Result
end

local function IsMouseInput(Input: InputObject, IncludeM2: boolean?)
    return Input.UserInputType == Enum.UserInputType.MouseButton1
        or (IncludeM2 == true and Input.UserInputType == Enum.UserInputType.MouseButton2)
        or Input.UserInputType == Enum.UserInputType.Touch
end
local function IsClickInput(Input: InputObject, IncludeM2: boolean?)
    return IsMouseInput(Input, IncludeM2)
        and Input.UserInputState == Enum.UserInputState.Begin
        and Library.IsRobloxFocused
end
local function IsHoverInput(Input: InputObject)
    return (Input.UserInputType == Enum.UserInputType.MouseMovement or Input.UserInputType == Enum.UserInputType.Touch)
        and Input.UserInputState == Enum.UserInputState.Change
end
local function IsDragInput(Input: InputObject, IncludeM2: boolean?)
    return IsMouseInput(Input, IncludeM2)
        and (Input.UserInputState == Enum.UserInputState.Begin or Input.UserInputState == Enum.UserInputState.Change)
        and Library.IsRobloxFocused
end

local function GetTableSize(Table: { [any]: any })
    local Size = 0

    for _, _ in Table do
        Size += 1
    end

    return Size
end
local function StopTween(Tween: TweenBase)
    if not (Tween and Tween.PlaybackState == Enum.PlaybackState.Playing) then
        return
    end

    Tween:Cancel()
end
local function Trim(Text: string)
    return Text:match("^%s*(.-)%s*$")
end
local function Round(Value, Rounding)
    assert(Rounding >= 0, "Invalid rounding number.")

    if Rounding == 0 then
        return math.floor(Value)
    end

    return tonumber(string.format("%." .. Rounding .. "f", Value))
end

local function GetPlayers(ExcludeLocalPlayer: boolean?)
    local PlayerList = Players:GetPlayers()

    if ExcludeLocalPlayer then
        local Idx = table.find(PlayerList, LocalPlayer)
        if Idx then
            table.remove(PlayerList, Idx)
        end
    end

    table.sort(PlayerList, function(Player1, Player2)
        return Player1.Name:lower() < Player2.Name:lower()
    end)

    return PlayerList
end
local function GetTeams()
    local TeamList = Teams:GetTeams()

    table.sort(TeamList, function(Team1, Team2)
        return Team1.Name:lower() < Team2.Name:lower()
    end)

    return TeamList
end

function Library:UpdateDependencyBoxes()
    for _, Depbox in Library.DependencyBoxes do
        Depbox:Update(true)
    end

    if Library.Searching then
        Library:UpdateSearch(Library.SearchText)
    end
end

local function CheckDepbox(Box, Search)
    local VisibleElements = 0

    for _, ElementInfo in Box.Elements do
        if ElementInfo.Type == "Divider" then
            ElementInfo.Holder.Visible = false
            continue
        elseif ElementInfo.SubButton then
            --// Check if any of the Buttons Name matches with Search
            local Visible = false

            --// Check if Search matches Element's Name and if Element is Visible
            if ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
                Visible = true
            else
                ElementInfo.Base.Visible = false
            end
            if ElementInfo.SubButton.Text:lower():find(Search, 1, true) and ElementInfo.SubButton.Visible then
                Visible = true
            else
                ElementInfo.SubButton.Base.Visible = false
            end
            ElementInfo.Holder.Visible = Visible
            if Visible then
                VisibleElements += 1
            end

            continue
        end

        --// Check if Search matches Element's Name and if Element is Visible
        if ElementInfo.Text and ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
            ElementInfo.Holder.Visible = true
            VisibleElements += 1
        else
            ElementInfo.Holder.Visible = false
        end
    end

    for _, Depbox in Box.DependencyBoxes do
        if not Depbox.Visible then
            continue
        end

        VisibleElements += CheckDepbox(Depbox, Search)
    end

    Box.Holder.Visible = VisibleElements > 0
    return VisibleElements
end
local function RestoreDepbox(Box)
    for _, ElementInfo in Box.Elements do
        ElementInfo.Holder.Visible = typeof(ElementInfo.Visible) == "boolean" and ElementInfo.Visible or true

        if ElementInfo.SubButton then
            ElementInfo.Base.Visible = ElementInfo.Visible
            ElementInfo.SubButton.Base.Visible = ElementInfo.SubButton.Visible
        end
    end

    Box:Resize()
    Box.Holder.Visible = true

    for _, Depbox in Box.DependencyBoxes do
        if not Depbox.Visible then
            continue
        end

        RestoreDepbox(Depbox)
    end
end

local function ApplySearchToTab(Tab, Search)
    if not Tab then
        return
    end

    local HasVisible = false

    --// Loop through Groupboxes to get Elements Info
    for _, Groupbox in Tab.Groupboxes do
        local VisibleElements = 0

        for _, ElementInfo in Groupbox.Elements do
            if ElementInfo.Type == "Divider" then
                ElementInfo.Holder.Visible = false
                continue
            elseif ElementInfo.SubButton then
                --// Check if any of the Buttons Name matches with Search
                local Visible = false

                --// Check if Search matches Element's Name and if Element is Visible
                if ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
                    Visible = true
                else
                    ElementInfo.Base.Visible = false
                end
                if ElementInfo.SubButton.Text:lower():find(Search, 1, true) and ElementInfo.SubButton.Visible then
                    Visible = true
                else
                    ElementInfo.SubButton.Base.Visible = false
                end
                ElementInfo.Holder.Visible = Visible
                if Visible then
                    VisibleElements += 1
                end

                continue
            end

            --// Check if Search matches Element's Name and if Element is Visible
            if ElementInfo.Text and ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
                ElementInfo.Holder.Visible = true
                VisibleElements += 1
            else
                ElementInfo.Holder.Visible = false
            end
        end

        for _, Depbox in Groupbox.DependencyBoxes do
            if not Depbox.Visible then
                continue
            end

            VisibleElements += CheckDepbox(Depbox, Search)
        end

        --// Update Groupbox Size and Visibility if found any element
        if VisibleElements > 0 then
            Groupbox:Resize()
            HasVisible = true
        end
        Groupbox.BoxHolder.Visible = VisibleElements > 0
    end

    for _, Tabbox in Tab.Tabboxes do
        local VisibleTabs = 0
        local VisibleElements = {}

        for _, SubTab in Tabbox.Tabs do
            VisibleElements[SubTab] = 0

            for _, ElementInfo in SubTab.Elements do
                if ElementInfo.Type == "Divider" then
                    ElementInfo.Holder.Visible = false
                    continue
                elseif ElementInfo.SubButton then
                    --// Check if any of the Buttons Name matches with Search
                    local Visible = false

                    --// Check if Search matches Element's Name and if Element is Visible
                    if ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
                        Visible = true
                    else
                        ElementInfo.Base.Visible = false
                    end
                    if ElementInfo.SubButton.Text:lower():find(Search, 1, true) and ElementInfo.SubButton.Visible then
                        Visible = true
                    else
                        ElementInfo.SubButton.Base.Visible = false
                    end
                    ElementInfo.Holder.Visible = Visible
                    if Visible then
                        VisibleElements[SubTab] += 1
                    end

                    continue
                end

                --// Check if Search matches Element's Name and if Element is Visible
                if ElementInfo.Text and ElementInfo.Text:lower():find(Search, 1, true) and ElementInfo.Visible then
                    ElementInfo.Holder.Visible = true
                    VisibleElements[SubTab] += 1
                else
                    ElementInfo.Holder.Visible = false
                end
            end

            for _, Depbox in SubTab.DependencyBoxes do
                if not Depbox.Visible then
                    continue
                end

                VisibleElements[SubTab] += CheckDepbox(Depbox, Search)
            end
        end

        for SubTab, Visible in VisibleElements do
            SubTab.ButtonHolder.Visible = Visible > 0
            if Visible > 0 then
                VisibleTabs += 1
                HasVisible = true

                if Tabbox.ActiveTab == SubTab then
                    SubTab:Resize()
                elseif Tabbox.ActiveTab and VisibleElements[Tabbox.ActiveTab] == 0 then
                    SubTab:Show()
                end
            end
        end

        --// Update Tabbox Visibility if any visible
        Tabbox.BoxHolder.Visible = VisibleTabs > 0
    end

    return HasVisible
end
local function ResetTab(Tab)
    if not Tab then
        return
    end

    for _, Groupbox in Tab.Groupboxes do
        for _, ElementInfo in Groupbox.Elements do
            ElementInfo.Holder.Visible = typeof(ElementInfo.Visible) == "boolean" and ElementInfo.Visible or true

            if ElementInfo.SubButton then
                ElementInfo.Base.Visible = ElementInfo.Visible
                ElementInfo.SubButton.Base.Visible = ElementInfo.SubButton.Visible
            end
        end

        for _, Depbox in Groupbox.DependencyBoxes do
            if not Depbox.Visible then
                continue
            end

            RestoreDepbox(Depbox)
        end

        Groupbox:Resize()
        Groupbox.BoxHolder.Visible = true
    end

    for _, Tabbox in Tab.Tabboxes do
        for _, SubTab in Tabbox.Tabs do
            for _, ElementInfo in SubTab.Elements do
                ElementInfo.Holder.Visible = typeof(ElementInfo.Visible) == "boolean" and ElementInfo.Visible or true

                if ElementInfo.SubButton then
                    ElementInfo.Base.Visible = ElementInfo.Visible
                    ElementInfo.SubButton.Base.Visible = ElementInfo.SubButton.Visible
                end
            end

            for _, Depbox in SubTab.DependencyBoxes do
                if not Depbox.Visible then
                    continue
                end

                RestoreDepbox(Depbox)
            end

            SubTab.ButtonHolder.Visible = true
        end

        if Tabbox.ActiveTab then
            Tabbox.ActiveTab:Resize()
        end
        Tabbox.BoxHolder.Visible = true
    end
end

function Library:UpdateSearch(SearchText)
    Library.SearchText = SearchText

    local TabsToReset = {}

    if Library.GlobalSearch then
        for _, Tab in Library.Tabs do
            if typeof(Tab) == "table" and not Tab.IsKeyTab then
                table.insert(TabsToReset, Tab)
            end
        end
    elseif Library.LastSearchTab and typeof(Library.LastSearchTab) == "table" then
        table.insert(TabsToReset, Library.LastSearchTab)
    end

    for _, Tab in ipairs(TabsToReset) do
        ResetTab(Tab)
    end

    local Search = SearchText:lower()
    if Trim(Search) == "" then
        Library.Searching = false
        Library.LastSearchTab = nil
        return
    end
    if not Library.GlobalSearch and Library.ActiveTab and Library.ActiveTab.IsKeyTab then
        Library.Searching = false
        Library.LastSearchTab = nil
        return
    end

    Library.Searching = true

    local TabsToSearch = {}

    if Library.GlobalSearch then
        TabsToSearch = TabsToReset
        if #TabsToSearch == 0 then
            for _, Tab in Library.Tabs do
                if typeof(Tab) == "table" and not Tab.IsKeyTab then
                    table.insert(TabsToSearch, Tab)
                end
            end
        end
    elseif Library.ActiveTab then
        table.insert(TabsToSearch, Library.ActiveTab)
    end

    local FirstVisibleTab = nil
    local ActiveHasVisible = false

    for _, Tab in ipairs(TabsToSearch) do
        local HasVisible = ApplySearchToTab(Tab, Search)
        if HasVisible then
            if not FirstVisibleTab then
                FirstVisibleTab = Tab
            end
            if Tab == Library.ActiveTab then
                ActiveHasVisible = true
            end
        end
    end

    if Library.GlobalSearch then
        if ActiveHasVisible and Library.ActiveTab then
            Library.ActiveTab:RefreshSides()
        elseif FirstVisibleTab then
            local SearchMarker = SearchText
            task.defer(function()
                if Library.SearchText ~= SearchMarker then
                    return
                end

                if Library.ActiveTab ~= FirstVisibleTab then
                    FirstVisibleTab:Show()
                end
            end)
        end
        Library.LastSearchTab = nil
    else
        Library.LastSearchTab = Library.ActiveTab
    end
end

function Library:AddToRegistry(Instance, Properties)
    Library.Registry[Instance] = Properties
end

function Library:RemoveFromRegistry(Instance)
    Library.Registry[Instance] = nil
end

function Library:UpdateColorsUsingRegistry()
    for Instance, Properties in Library.Registry do
        for Property, Index in Properties do
            local SchemeValue = GetSchemeValue(Index)

            if SchemeValue or typeof(Index) == "function" then
                Instance[Property] = SchemeValue or Index()
            end
        end

    end
end

--// Liquid Glass \\--
-- iOS style glass: translucent dark panels, a soft top-down sheen, a bright specular
-- rim (light catches the top-left and bottom-right edges) and real blur of the world
-- behind the window. Everything is undone by Library:SetGlass(false).

local GlassSheenColor = ColorSequence.new({
    ColorSequenceKeypoint.new(0, Color3.new(1, 1, 1)),
    ColorSequenceKeypoint.new(1, Color3.fromRGB(205, 205, 215)),
})
local GlassSheenTransparency = NumberSequence.new({
    NumberSequenceKeypoint.new(0, 0),
    NumberSequenceKeypoint.new(1, 0.08),
})
local function HasOtherGradient(Inst, Name)
    for _, Child in Inst:GetChildren() do
        if Child:IsA("UIGradient") and Child.Name ~= Name then
            return true -- Roblox only renders one UIGradient per object; never override the element's own
        end
    end
    return false
end

-- How see-through a frame becomes. Big structural frames are tagged with a GlassRole
-- attribute (Library:SetGlassRole) so the window reads as ONE pane of glass instead of
-- several dark layers stacked into black.
--   Window = the window base (Window opacity slider)
--   Card   = groupboxes / tabboxes (Groupbox opacity slider)
--   Clear  = sidebar, content area, bottom bar: no tint of their own
local function GetGlassTarget(Inst, Color)
    if Inst:GetAttribute("GlassSolid") then
        return nil -- pop-up menus stay solid so what's behind them doesn't show through
    end
    local Role = Inst:GetAttribute("GlassRole")
    if Role == "Window" then
        return 1 - math.clamp(Library.GlassWindowOpacity, 0, 100) / 100
    elseif Role == "Card" then
        return 1 - math.clamp(Library.GlassGroupboxOpacity, 0, 100) / 100
    elseif Role == "Sidebar" then
        return 1 - math.clamp(Library.GlassSidebarOpacity, 0, 100) / 100
    elseif Role == "Watermark" then
        return 1 - math.clamp(Library.GlassWatermarkOpacity, 0, 100) / 100
    elseif Role == "Clear" then
        return 1
    elseif Color == "BackgroundColor" then
        return 0.55 -- inputs, dropdowns, etc. inside groupboxes
    elseif Color == "MainColor" then
        return 0.45 -- buttons and raised controls
    elseif Color == "OutlineColor" then
        return 0.5 -- divider lines
    end
    return nil -- accents, toggles, text: stay solid
end

function Library:ApplyGlass(Inst, Props)
    if not Library.GlassEnabled or typeof(Inst) ~= "Instance" then
        return
    end

    if Inst:IsA("UIStroke") then
        -- Outlines keep the Outline colour from the theme (so it can be changed);
        -- only the black drop-shadow outline is hidden, it makes glass look like a dark box.
        if (Props and Props.Color == "DarkColor") or Inst:GetAttribute("GlassShadow") then
            if Library.GlassOriginals[Inst] == nil then
                Library.GlassOriginals[Inst] = Inst.Transparency
            end
            Inst.Transparency = 1
        end
        return
    end

    if not Inst:IsA("GuiObject") then
        return
    end

    local Color = Props and Props.BackgroundColor3
    local Target = GetGlassTarget(Inst, Color)
    if not Target then
        return
    end

    local Original = Library.GlassOriginals[Inst]
    if Original == nil then
        Original = Inst.BackgroundTransparency
        Library.GlassOriginals[Inst] = Original
    end
    local Role = Inst:GetAttribute("GlassRole")
    if Original >= 1 and Role ~= "Sidebar" then
        return -- invisible by design (hover-only buttons etc.)
    end

    local IsRole = Role == "Window" or Role == "Card" or Role == "Clear" or Role == "Sidebar" or Role == "Watermark"
    Inst.BackgroundTransparency = IsRole and Target or math.max(Original, Target)

    -- soft top-down sheen on the window and the cards only
    if (Role == "Window" or Role == "Card" or Role == "Watermark") and not Inst:GetAttribute("GlassNoSheen") and not Inst:FindFirstChild("GlassSheen") and not HasOtherGradient(Inst, "GlassSheen") then
        local Sheen = Instance.new("UIGradient")
        Sheen.Name = "GlassSheen"
        Sheen.Rotation = 90
        Sheen.Color = GlassSheenColor
        Sheen.Transparency = GlassSheenTransparency
        Sheen.Parent = Inst
    end
end

function Library:RemoveGlass(Inst)
    local Original = Library.GlassOriginals[Inst]
    if Original ~= nil then
        if Inst:IsA("UIStroke") then
            Inst.Transparency = Original
        elseif Inst:IsA("GuiObject") then
            Inst.BackgroundTransparency = Original
        end
        Library.GlassOriginals[Inst] = nil
    end

    for _, Name in { "GlassSheen", "GlassRim", "GlassEdge" } do
        local Child = Inst:FindFirstChild(Name)
        if Child then
            Child:Destroy()
        end
    end
end

-- Tag a frame with a glass role ("Window", "Card" or "Clear") and restyle it right away.
function Library:SetGlassRole(Inst, Role)
    Inst:SetAttribute("GlassRole", Role)
    if Library.GlassEnabled and Library.Registry[Inst] then
        Library:RemoveGlass(Inst)
        Library:ApplyGlass(Inst, Library.Registry[Inst])
    end
end

-- Change the Liquid Glass opacity (0-100 each). Any value can be nil to keep it.
function Library:SetGlassOpacity(WindowOpacity, GroupboxOpacity, SidebarOpacity, TabOpacity, WatermarkOpacity)
    Library.GlassWindowOpacity = math.clamp(tonumber(WindowOpacity) or Library.GlassWindowOpacity, 0, 100)
    Library.GlassGroupboxOpacity = math.clamp(tonumber(GroupboxOpacity) or Library.GlassGroupboxOpacity, 0, 100)
    Library.GlassSidebarOpacity = math.clamp(tonumber(SidebarOpacity) or Library.GlassSidebarOpacity, 0, 100)
    Library.GlassTabOpacity = math.clamp(tonumber(TabOpacity) or Library.GlassTabOpacity, 0, 100)
    Library.GlassWatermarkOpacity = math.clamp(tonumber(WatermarkOpacity) or Library.GlassWatermarkOpacity, 0, 100)
    if not Library.GlassEnabled then
        return
    end
    Library:RefreshTabButtons()
    for Inst, Props in Library.Registry do
        local Role = typeof(Inst) == "Instance" and Inst:GetAttribute("GlassRole")
        if (Role == "Window" or Role == "Card" or Role == "Sidebar" or Role == "Watermark") and Library.GlassOriginals[Inst] ~= nil then
            Inst.BackgroundTransparency = GetGlassTarget(Inst, Props.BackgroundColor3)
        end
    end
end

--// Tab buttons: glass highlight that grows a little on hover / select \\--
-- State: "Selected", "Hover" or "Idle". Idle buttons are slightly narrower, so hovering or
-- selecting one makes it expand to the full sidebar width.
local StyledTabButtons = setmetatable({}, { __mode = "k" })
local TabIdleInset, TabHoverInset = 10, 4

function Library:StyleTabButton(Button, State)
    StyledTabButtons[Button] = State

    local Selected = Library.GlassEnabled and (1 - math.clamp(Library.GlassTabOpacity, 0, 100) / 100) or 0
    local Transparency = 1
    local Inset = TabIdleInset
    if State == "Selected" then
        Transparency = Selected
        Inset = 0
    elseif State == "Hover" then
        Transparency = 1 - (1 - Selected) * 0.4
        Inset = TabHoverInset
    end

    TweenService:Create(Button, Library.TweenInfo, {
        BackgroundTransparency = Transparency,
        Size = UDim2.new(1, -Inset, 0, Button.Size.Y.Offset),
    }):Play()
end

function Library:RefreshTabButtons()
    for Button, State in StyledTabButtons do
        if Button.Parent then
            Library:StyleTabButton(Button, State)
        end
    end
end

-- Background blur (same technique as Fluent's acrylic): a nearly invisible Glass part sits
-- 0.001 studs in front of the camera exactly behind each glass frame, and a
-- DepthOfField effect blurs what the Glass material shows through it.
-- Roblox only renders this at graphics quality 8 or higher (Glass material + DoF);
-- below that the panels are still translucent, just not blurred.
local GlassBlurDistance = 0.001

local function ScreenToWorld(Camera, Point)
    local Ray = Camera:ScreenPointToRay(Point.X, Point.Y)
    return Ray.Origin + Ray.Direction * GlassBlurDistance
end

local function CreateBlurPane()
    local Part = Instance.new("Part")
    Part.Name = "ObsidianGlassPane"
    Part.Color = Color3.new(0, 0, 0)
    Part.Material = Enum.Material.Glass
    Part.Size = Vector3.new(1, 1, 0)
    Part.Anchored = true
    Part.CanCollide = false
    Part.CanQuery = false
    Part.CanTouch = false
    Part.Locked = true
    Part.CastShadow = false
    Part.Transparency = 0.98

    local Mesh = Instance.new("SpecialMesh")
    Mesh.MeshType = Enum.MeshType.Brick
    Mesh.Offset = Vector3.new(0, 0, -0.000001)
    Mesh.Parent = Part

    return Part
end

function Library:UpdateGlassBlur()
    local Active = Library.GlassEnabled and Library.Toggled and Library.GlassBlurSize > 0 and not Library.Unloaded

    if not Active then
        if Library.GlassBlurConn then
            Library.GlassBlurConn:Disconnect()
            Library.GlassBlurConn = nil
        end
        if Library.GlassBlur then
            Library.GlassBlur:Destroy()
            Library.GlassBlur = nil
        end
        for _, Part in Library.GlassBlurParts or {} do
            Part:Destroy()
        end
        Library.GlassBlurParts = {}
        -- give back any DepthOfField effects the game had
        for Effect, WasEnabled in Library.GlassDisabledEffects or {} do
            if Effect.Parent then
                Effect.Enabled = WasEnabled
            end
        end
        Library.GlassDisabledEffects = {}
        return
    end

    if Library.GlassBlurConn then
        if Library.GlassBlur then
            Library.GlassBlur.NearIntensity = math.clamp(Library.GlassBlurSize / 20, 0, 1)
        end
        return
    end

    local Lighting = cloneref(game:GetService("Lighting"))

    -- Games often have their own DepthOfField (and some turn it back on, or add new ones,
    -- from their scripts). Any other DoF wins over ours, so keep them off while the UI is open.
    Library.GlassDisabledEffects = {}
    local function PauseOtherDoF()
        local Containers = { Lighting, workspace.CurrentCamera }
        for _, Container in Containers do
            if not Container then
                continue
            end
            for _, Effect in Container:GetChildren() do
                if Effect:IsA("DepthOfFieldEffect") and Effect ~= Library.GlassBlur and Effect.Enabled then
                    if Library.GlassDisabledEffects[Effect] == nil then
                        Library.GlassDisabledEffects[Effect] = true
                    end
                    Effect.Enabled = false
                end
            end
        end
    end

    -- (Re)create our DoF if it is missing; some games clean Lighting from their scripts
    local function EnsureDoF()
        local DoF = Library.GlassBlur
        if DoF and DoF.Parent == Lighting then
            if not DoF.Enabled then
                DoF.Enabled = true
            end
            return
        end
        if DoF then
            pcall(DoF.Destroy, DoF)
        end
        DoF = Instance.new("DepthOfFieldEffect")
        DoF.Name = "ObsidianGlassDoF"
        DoF.FarIntensity = 0
        DoF.InFocusRadius = 0.1
        DoF.NearIntensity = math.clamp(Library.GlassBlurSize / 20, 0, 1)
        DoF.Parent = Lighting
        Library.GlassBlur = DoF
    end

    EnsureDoF()
    PauseOtherDoF()

    Library.GlassBlurParts = {}
    local FrameCount = 0

    Library.GlassBlurConn = RunService.RenderStepped:Connect(function()
        FrameCount += 1
        if FrameCount % 15 == 0 then
            EnsureDoF()
            PauseOtherDoF()
        end

        local CurrentCamera = workspace.CurrentCamera
        local Targets = {}
        local Main = Library.ScreenGui and Library.ScreenGui:FindFirstChild("Main")
        if Main then
            table.insert(Targets, Main)
        end
        for _, Frame in Library.GlassBlurTargets do
            table.insert(Targets, Frame)
        end

        for Frame, Part in Library.GlassBlurParts do
            if not table.find(Targets, Frame) then
                Part:Destroy()
                Library.GlassBlurParts[Frame] = nil
            end
        end

        for _, Frame in Targets do
            local Part = Library.GlassBlurParts[Frame]
            -- recreate panes that a game script destroyed
            if Part and Part.Parent == nil and not pcall(function()
                Part.Parent = nil
            end) then
                Part = nil
            end
            if not Part then
                Part = CreateBlurPane()
                Library.GlassBlurParts[Frame] = Part
            end

            if not (CurrentCamera and Frame.Parent and Frame.Visible and Frame.AbsoluteSize.X > 0) then
                Part.Parent = nil
                continue
            end

            -- inset a little so the blur stays inside the rounded corners
            local Inset = math.min(Library.CornerRadius or 4, 12) * 0.5
            local Position = Frame.AbsolutePosition + Vector2.new(Inset, Inset)
            local Size = Frame.AbsoluteSize - Vector2.new(Inset * 2, Inset * 2)

            local TopLeft = ScreenToWorld(CurrentCamera, Position)
            local TopRight = ScreenToWorld(CurrentCamera, Position + Vector2.new(Size.X, 0))
            local BottomRight = ScreenToWorld(CurrentCamera, Position + Size)

            local CamCFrame = CurrentCamera.CFrame
            Part.CFrame = CFrame.fromMatrix((TopLeft + BottomRight) / 2, CamCFrame.XVector, CamCFrame.YVector, CamCFrame.ZVector)
            local Mesh = Part:FindFirstChildOfClass("SpecialMesh")
            if not Mesh then
                Part:Destroy()
                Library.GlassBlurParts[Frame] = nil
                continue
            end
            Mesh.Scale = Vector3.new((TopRight - TopLeft).Magnitude, (TopRight - BottomRight).Magnitude, 0)
            -- Under the camera: still rendered, but out of reach of games that clean workspace
            if Part.Parent ~= CurrentCamera then
                local Ok = pcall(function()
                    Part.Parent = CurrentCamera
                end)
                if not Ok then
                    Library.GlassBlurParts[Frame] = nil
                end
            end
        end
    end)
end

function Library:SetGlass(Enabled: boolean)
    if Enabled and not Library.GlassEnabled then
        Library.PreGlassCornerRadius = Library.CornerRadius
    end
    Library.GlassEnabled = Enabled

    for Inst, Props in Library.Registry do
        if typeof(Inst) == "Instance" and Inst.Parent then
            Library:RemoveGlass(Inst) -- always reset so new settings are picked up
            if Enabled then
                Library:ApplyGlass(Inst, Props)
            end
        end
    end

    if Library.Window and Library.Window.SetCornerRadius then
        Library.Window:SetCornerRadius(Enabled and Library.GlassCornerRadius or (Library.PreGlassCornerRadius or 4))
    end
    Library:RefreshTabButtons()

    Library:UpdateGlassBlur()
end

--// Text that shrinks to fit (like the search bar) instead of spilling into toggles \\--
function Library:FitText(Label, MaxSize)
    Label.TextScaled = true
    local Constraint = Label:FindFirstChildOfClass("UITextSizeConstraint") or Instance.new("UITextSizeConstraint")
    Constraint.MaxTextSize = MaxSize or 14
    Constraint.MinTextSize = 6
    Constraint.Parent = Label
end

--// Controller support: things the D-pad can select \\--
-- Actions = { Activate = function() end, Adjust = function(Direction: number) end }
Library.GamepadActions = setmetatable({}, { __mode = "k" })
function Library:SetGamepadAction(Inst, Actions)
    -- merge, so a frame can be both clickable and draggable
    local Existing = Library.GamepadActions[Inst] or {}
    for Name, Callback in Actions do
        Existing[Name] = Callback
    end
    Library.GamepadActions[Inst] = Existing
end

--// Controller buttons for each action (D-pad always moves). Cursor = PreviousTab + NextTab.
Library.GamepadBinds = {
    ToggleMenu = Enum.KeyCode.ButtonSelect,
    Click = Enum.KeyCode.ButtonA,
    Back = Enum.KeyCode.ButtonB,
    PreviousTab = Enum.KeyCode.ButtonL1,
    NextTab = Enum.KeyCode.ButtonR1,
}

-- "Cursor": L1 + R1 brings up a pointer moved with the left stick.
-- "Square": the D-pad moves a highlight box between controls.
Library.GamepadMode = "Cursor"
function Library:SetGamepadMode(Mode: string)
    Library.GamepadMode = (Mode == "Square") and "Square" or "Cursor"
    if Library.OnGamepadModeChanged then
        Library.OnGamepadModeChanged()
    end
end

function Library:SetGamepadBind(Action: string, KeyCode: Enum.KeyCode?)
    if Library.GamepadBinds[Action] == nil and KeyCode == nil then
        return
    end
    Library.GamepadBinds[Action] = KeyCode
    if Library.RebindGamepad then
        Library.RebindGamepad()
    end
end

-- 75 -> "1m 15s", 3700 -> "1h 01m"
function Library.FormatDuration(Seconds: number): string
    Seconds = math.max(math.floor(Seconds or 0), 0)
    local Hours = Seconds // 3600
    local Minutes = (Seconds % 3600) // 60
    local Secs = Seconds % 60
    if Hours > 0 then
        return string.format("%dh %02dm", Hours, Minutes)
    elseif Minutes > 0 then
        return string.format("%dm %02ds", Minutes, Secs)
    end
    return string.format("%ds", Secs)
end

-- Images uploaded as Decals give a decal ID, which rbxassetid:// can't show in a live game.
-- If an rbxassetid:// image fails to load, it is retried as the asset's thumbnail instead.
-- A bare number is treated as rbxassetid://<number>.
local ResolvedImages = {}
function Library:ResolveImage(Image: string, Callback: (string) -> ())
    if typeof(Image) ~= "string" then
        return
    end
    if Image:match("^%d+$") then
        Image = "rbxassetid://" .. Image
    end
    local Id = Image:match("^rbxassetid://(%d+)$")
    if not Id then
        Callback(Image)
        return
    end
    if ResolvedImages[Image] then
        Callback(ResolvedImages[Image])
        return
    end

    task.spawn(function()
        local Probe = Instance.new("ImageLabel")
        Probe.Image = Image
        local Loaded = true
        pcall(function()
            ContentProvider:PreloadAsync({ Probe }, function(_, Status)
                if Status ~= Enum.AssetFetchStatus.Success then
                    Loaded = false
                end
            end)
        end)
        Probe:Destroy()

        local Final = Loaded and Image or ("rbxthumb://type=Asset&id=%s&w=420&h=420"):format(Id)
        ResolvedImages[Image] = Final
        Callback(Final)
    end)
end

-- The Theme Manager sets the window background image through the library.
-- ScaleType: "Stretch", "Fit" or "Crop"; leave it out to keep the current one.
function Library:SetBackgroundImage(Image: string, ScaleType: string?)
    if ScaleType ~= nil then
        Library.BackgroundScaleType = ScaleType
    end
    if Library.Window and Library.Window.SetBackgroundImage then
        Library.Window:SetBackgroundImage(typeof(Image) == "string" and Image or "", ScaleType)
    end
end

-- Small copies of Image float up the window. Pass "" to turn it off. See Window:SetFloatingImage for Options.
function Library:SetFloatingImage(Image: string?, Options: { [string]: any }?)
    Library.FloatingImage = typeof(Image) == "string" and Image or ""
    Library.FloatingImageOptions = Options
    if Library.Window and Library.Window.SetFloatingImage then
        Library.Window:SetFloatingImage(Library.FloatingImage, Options)
    end
end

function Library:SetDPIScale(DPIScale: number)
    Library.DPIScale = DPIScale / 70
    Library.MinSize = Library.OriginalMinSize * Library.DPIScale

	for _, UIScale in Library.Scales do
        UIScale.Scale = Library.DPIScale - (tonumber(Library.ScalesOffset[UIScale]) or 0)
    end

    for _, Option in Options do
        if Option.Type == "Dropdown" then
            Option:RecalculateListSize()
        end
    end

    for _, Notification in Library.Notifications do
        Notification:Resize()
    end
end

function Library:GiveSignal(Connection: RBXScriptConnection | RBXScriptSignal)
    local ConnectionType = typeof(Connection)
    if Connection and (ConnectionType == "RBXScriptConnection" or ConnectionType == "RBXScriptSignal") then
        table.insert(Library.Signals, Connection)
    end

    return Connection
end

function IsValidCustomIcon(Icon: string)
    return typeof(Icon) == "string" and (Icon:match("rbxasset") or Icon:match("roblox%.com/asset/%?id=") or Icon:match("rbxthumb://type="))
end

type Icon = {
    Url: string,
    Id: number,
    IconName: string,
    ImageRectOffset: Vector2,
    ImageRectSize: Vector2,
}

type IconModule = {
    Icons: { string },
    GetAsset: (Name: string) -> Icon?,
}

--// Roblox Studio support: when Library is a ModuleScript, the icon pack and the chatbox
--// are required from ModuleScripts next to it ("Icons", "Chatbox") instead of downloaded.
local StudioModules = (typeof(script) == "Instance" and script:IsA("ModuleScript")) and script.Parent or nil
local function RequireSibling(Name: string): any
    local Module = StudioModules and StudioModules:FindFirstChild(Name)
    if Module and Module:IsA("ModuleScript") then
        return require(Module)
    end
    return nil
end
Library.RequireSibling = RequireSibling

local FetchIcons, Icons = pcall(function()
    local StudioIcons = RequireSibling("Icons")
    if StudioIcons then
        return StudioIcons
    end
    return (loadstring(
        game:HttpGet("https://raw.githubusercontent.com/deividcomsono/lucide-roblox-direct/refs/heads/main/source.lua")
    ) :: () -> IconModule)()
end)

function Library:GetIcon(IconName: string)
    if not FetchIcons then
        return
    end

    local Success, Icon = pcall(Icons.GetAsset, IconName)
    if not Success then
        return
    end
    return Icon
end

function Library:GetCustomIcon(IconName: string): any
    if not IconName then
        return nil
    end

    if tonumber(IconName) then
        IconName = string.format("rbxassetid://%s", tostring(IconName))
    end

    local CustomIcon = IsValidCustomIcon(IconName)
    if CustomIcon then
        return {
            Url = IconName,
            ImageRectOffset = Vector2.zero,
            ImageRectSize = Vector2.zero,
            Custom = true,
        }
    end

    local LucideIcon = Library:GetIcon(IconName)
    if LucideIcon then
        return LucideIcon
    end

    return nil
end

function Library:Validate(Table: { [string]: any }, Template: { [string]: any }): { [string]: any }
    if typeof(Table) ~= "table" then
        return Template
    end

    for k, v in Template do
        if typeof(k) == "number" then
            continue
        end

        if typeof(v) == "table" then
            Table[k] = Library:Validate(Table[k], v)
        elseif Table[k] == nil then
            Table[k] = v
        end
    end

    return Table
end

--// Creator Functions \\--
local function FillInstance(Table: { [string]: any }, Instance: GuiObject)
    local ThemeProperties = Library.Registry[Instance] or {}

    for key, value in Table do
        if key ~= "Text" then
            local SchemeValue = GetSchemeValue(value)

            if SchemeValue or typeof(value) == "function" then
                ThemeProperties[key] = value
                value = SchemeValue or value()
            else
                ThemeProperties[key] = nil
            end
        end

        Instance[key] = value
    end

    if GetTableSize(ThemeProperties) > 0 then
        Library.Registry[Instance] = ThemeProperties
    end
end

local function New(ClassName: string, Properties: { [string]: any }): any
    local Instance = Instance.new(ClassName)

    if Templates[ClassName] then
        FillInstance(Templates[ClassName], Instance)
    end
    FillInstance(Properties, Instance)

    if Properties["Parent"] and not Properties["ZIndex"] then
        pcall(function()
            Instance.ZIndex = Properties.Parent.ZIndex
        end)
    end

    --// Liquid Glass: style newly created elements too \\--
    if Library.GlassEnabled and Library.Registry[Instance] then
        Library:ApplyGlass(Instance, Library.Registry[Instance])
    end

    return Instance
end

--// Main Instances \\-
local function SafeParentUI(Instance: Instance, Parent: Instance | () -> Instance)
    local success, _error = pcall(function()
        if not Parent then
            Parent = CoreGui
        end

        local DestinationParent
        if typeof(Parent) == "function" then
            DestinationParent = Parent()
        else
            DestinationParent = Parent
        end

        Instance.Parent = DestinationParent
    end)

    if not (success and Instance.Parent) then
        Instance.Parent = Library.LocalPlayer:WaitForChild("PlayerGui", math.huge)
    end
end

local function ParentUI(UI: Instance, SkipHiddenUI: boolean?)
    if SkipHiddenUI then
        SafeParentUI(UI, CoreGui)
        return
    end

    pcall(protectgui, UI)
    SafeParentUI(UI, gethui)
end

local ScreenGui = New("ScreenGui", {
    Name = "Obsidian",
    DisplayOrder = 998,
    ResetOnSpawn = false,
})
ParentUI(ScreenGui)
Library.ScreenGui = ScreenGui

-- controller cursor / highlight: above everything, including UIs shown by the UI Loader
local TopGui = New("ScreenGui", {
    Name = "ObsidianTop",
    DisplayOrder = 1000,
    ResetOnSpawn = false,
})
ParentUI(TopGui)
Library.TopGui = TopGui

ScreenGui.DescendantRemoving:Connect(function(Instance)
    task.defer(function()
        if Instance and Instance.Parent then
            return
        end

        Library:RemoveFromRegistry(Instance)
    end)
end)

local ModalElement = New("TextButton", {
    BackgroundTransparency = 1,
    Modal = false,
    Size = UDim2.fromScale(0, 0),
    AnchorPoint = Vector2.zero,
    Text = "",
    ZIndex = -999,
    Parent = ScreenGui,
})

--// Cursor
local Cursor, CursorCustomImage
do
    Cursor = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "WhiteColor",
        Size = UDim2.fromOffset(9, 1),
        Visible = false,
        ZIndex = 11000,
        Parent = ScreenGui,
    })
    New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "DarkColor",
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.new(1, 2, 1, 2),
        ZIndex = 10999,
        Parent = Cursor,
    })

    local CursorV = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "WhiteColor",
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromOffset(1, 9),
        ZIndex = 11000,
        Parent = Cursor,
    })
    New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "DarkColor",
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.new(1, 2, 1, 2),
        ZIndex = 10999,
        Parent = CursorV,
    })

    CursorCustomImage = New("ImageLabel", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundTransparency = 1,
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromOffset(20, 20),
        ZIndex = 11000,
        Visible = false,
        Parent = Cursor
    })
end

--// Notification
local NotificationArea
local NotificationList
do
    NotificationArea = New("Frame", {
        AnchorPoint = Vector2.new(1, 0),
        BackgroundTransparency = 1,
        Position = UDim2.new(1, -6, 0, 6),
        Size = UDim2.new(0, 300, 1, -6),
        Parent = ScreenGui,
    })
    table.insert(
        Library.Scales,
        New("UIScale", {
            Parent = NotificationArea,
        })
    )

    NotificationList = New("UIListLayout", {
        HorizontalAlignment = Enum.HorizontalAlignment.Right,
        Padding = UDim.new(0, 8),
        Parent = NotificationArea,
    })
end

--// Lib Functions \\--
function Library:ResetCursorIcon()
    CursorCustomImage.Visible = false
    CursorCustomImage.Size = UDim2.fromOffset(20, 20)
end

function Library:ChangeCursorIcon(ImageId: string)
    if not ImageId or ImageId == "" then
        Library:ResetCursorIcon()
        return
    end

    local Icon = Library:GetCustomIcon(ImageId)
    assert(Icon, "Image must be a valid Roblox asset or a valid URL or a valid lucide icon.")

    CursorCustomImage.Visible = true
    CursorCustomImage.Image = Icon.Url
    CursorCustomImage.ImageRectOffset = Icon.ImageRectOffset
    CursorCustomImage.ImageRectSize = Icon.ImageRectSize
end

function Library:ChangeCursorIconSize(Size: UDim2)
    assert(typeof(Size) == "UDim2", "UDim2 expected.")
    CursorCustomImage.Size = Size
end

function Library:GetBetterColor(Color: Color3, Add: number): Color3
    Add = Add * (Library.IsLightTheme and -4 or 2)
    return Color3.fromRGB(
        math.clamp(Color.R * 255 + Add, 0, 255),
        math.clamp(Color.G * 255 + Add, 0, 255),
        math.clamp(Color.B * 255 + Add, 0, 255)
    )
end

function Library:GetLighterColor(Color: Color3): Color3
    local H, S, V = Color:ToHSV()
    return Color3.fromHSV(H, math.max(0, S - 0.1), math.min(1, V + 0.1))
end

function Library:GetDarkerColor(Color: Color3): Color3
    local H, S, V = Color:ToHSV()
    return Color3.fromHSV(H, S, V / 2)
end

function Library:GetKeyString(KeyCode: Enum.KeyCode)
    if KeyCode.EnumType == Enum.KeyCode and KeyCode.Value > 33 and KeyCode.Value < 127 then
        return string.char(KeyCode.Value)
    end

    return KeyCode.Name
end

function Library:GetTextBounds(Text: string, Font: Font, Size: number, Width: number?): (number, number)
    local Params = Instance.new("GetTextBoundsParams")
    Params.Text = Text
    Params.RichText = true
    Params.Font = Font
    Params.Size = Size
    Params.Width = Width or workspace.CurrentCamera.ViewportSize.X - 32

    local Bounds = TextService:GetTextBoundsAsync(Params)
    return Bounds.X, Bounds.Y
end

function Library:MouseIsOverFrame(Frame: GuiObject, Mouse: Vector2): boolean
    local AbsPos, AbsSize = Frame.AbsolutePosition, Frame.AbsoluteSize
    return Mouse.X >= AbsPos.X
        and Mouse.X <= AbsPos.X + AbsSize.X
        and Mouse.Y >= AbsPos.Y
        and Mouse.Y <= AbsPos.Y + AbsSize.Y
end

function Library:SafeCallback(Func: (...any) -> ...any, ...: any)
    if not (Func and typeof(Func) == "function") then
        return
    end

    local Result = table.pack(xpcall(Func, function(Error)
        task.defer(error, debug.traceback(Error, 2))
        if Library.NotifyOnError then
            Library:Notify(Error)
        end

        return Error
    end, ...))

    if not Result[1] then
        return nil
    end

    return table.unpack(Result, 2, Result.n)
end

--// Controller support \\--
-- D-pad moves a highlight between controls, A (Cross on PlayStation) presses, B clears the
-- highlight, left/right adjusts sliders, L1 or R1 switches tabs, L1 + R1 together turns on a
-- cursor (left stick moves, A clicks / drags sliders, right stick scrolls, B turns it off),
-- and the toggle key (default: the Select / Share / View button) opens and closes the menu.
-- Uses its own navigation because executor UIs live outside PlayerGui, where Roblox's
-- built-in gamepad selection can't reach.
function Library:SetupGamepad(ToggleKey)
    if Library.GamepadReady then
        return
    end
    Library.GamepadReady = true
    if ToggleKey ~= nil then
        Library.GamepadBinds.ToggleMenu = ToggleKey or nil
    end

    local ContextActionService = cloneref(game:GetService("ContextActionService"))
    local Selected
    local VirtualHeld = false -- A held down inside a loaded UI (UI Loader)

    local Highlight = New("Frame", {
        BackgroundTransparency = 1,
        Name = "GamepadHighlight",
        Visible = false,
        ZIndex = 10000,
        Parent = TopGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = Highlight })
    New("UIStroke", { Color = "AccentColor", Thickness = 2, Parent = Highlight })

    local function IsShown(Inst)
        local Current = Inst
        while Current and Current ~= game do
            if Current:IsA("GuiObject") and not Current.Visible then
                return false
            end
            if Current:IsA("LayerCollector") then
                return Current.Enabled
            end
            Current = Current.Parent
        end
        return false
    end

    -- ForCursor: include drag-only areas (window title bar, resize corner); the D-pad skips them
    local function GetCandidates(ForCursor)
        local List = {}
        for Inst, Actions in Library.GamepadActions do
            if Inst.Parent and IsShown(Inst) and Inst.AbsoluteSize.X > 0 then
                if ForCursor or Actions.Activate or Actions.Adjust then
                    table.insert(List, Inst)
                end
            end
        end
        return List
    end

    local function Center(Inst)
        return Library:ToOurSpace(Inst) + Inst.AbsoluteSize / 2
    end

    local function ScrollIntoView(Inst)
        local Parent = Inst.Parent
        local Scale = math.max(Library.DPIScale or 1, 0.1)
        while Parent and Parent ~= ScreenGui do
            if Parent:IsA("ScrollingFrame") then
                local Top = Parent.AbsolutePosition.Y
                local Bottom = Top + Parent.AbsoluteWindowSize.Y
                local ItemTop = Inst.AbsolutePosition.Y
                local ItemBottom = ItemTop + Inst.AbsoluteSize.Y
                if ItemTop < Top then
                    Parent.CanvasPosition -= Vector2.new(0, (Top - ItemTop + 8) / Scale)
                elseif ItemBottom > Bottom then
                    Parent.CanvasPosition += Vector2.new(0, (ItemBottom - Bottom + 8) / Scale)
                end
            end
            Parent = Parent.Parent
        end
    end

    local function Move(Direction)
        local List = GetCandidates()
        if #List == 0 then
            return
        end
        if not (Selected and table.find(List, Selected)) then
            table.sort(List, function(A, B)
                local PA, PB = A.AbsolutePosition, B.AbsolutePosition
                if math.abs(PA.Y - PB.Y) > 4 then
                    return PA.Y < PB.Y
                end
                return PA.X < PB.X
            end)
            Selected = List[1]
            ScrollIntoView(Selected)
            return
        end

        local From = Center(Selected)
        local Best, BestScore
        for _, Inst in List do
            if Inst ~= Selected then
                local Offset = Center(Inst) - From
                local Along = Offset.X * Direction.X + Offset.Y * Direction.Y
                if Along > 2 then
                    local Across = math.abs(Offset.X * Direction.Y - Offset.Y * Direction.X)
                    local Score = Along + Across * 2
                    if not BestScore or Score < BestScore then
                        Best, BestScore = Inst, Score
                    end
                end
            end
        end
        if Best then
            Selected = Best
            ScrollIntoView(Selected)
        end
    end

    local function SwitchTab(Step)
        local Ordered = {}
        for _, Tab in Library.Tabs do
            if typeof(Tab) == "table" and Tab.Button and Tab.Button.Visible then
                table.insert(Ordered, Tab)
            end
        end
        table.sort(Ordered, function(A, B)
            return A.Button.AbsolutePosition.Y < B.Button.AbsolutePosition.Y
        end)
        if #Ordered == 0 then
            return
        end
        local Index = table.find(Ordered, Library.ActiveTab) or 0
        local Next = Ordered[((Index - 1 + Step) % #Ordered) + 1]
        Next:Show()
        Selected = nil
    end

    local Directions = {
        [Enum.KeyCode.DPadUp] = Vector2.new(0, -1),
        [Enum.KeyCode.DPadDown] = Vector2.new(0, 1),
        [Enum.KeyCode.DPadLeft] = Vector2.new(-1, 0),
        [Enum.KeyCode.DPadRight] = Vector2.new(1, 0),
    }

    --// Controller cursor (L1 + R1 together turns it on / off) \\--
    local GamepadService = cloneref(game:GetService("GamepadService"))
    local CursorOn = false
    local CursorPos = Vector2.zero
    local MoveStick, ScrollStick = Vector2.zero, Vector2.zero
    local DragActions -- slider / window / resize corner being dragged with A held
    local DragStart

    local Cursor = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "WhiteColor",
        BackgroundTransparency = 0.15,
        Name = "GamepadCursor",
        Size = UDim2.fromOffset(16, 16),
        Visible = false,
        ZIndex = 10001,
        Parent = TopGui,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = Cursor })
    New("UIStroke", { Color = "AccentColor", Thickness = 2, Parent = Cursor })

    -- The point under the cursor, read from the cursor frame itself so it is always in the same
    -- coordinate space as the controls (ScreenGui.AbsolutePosition can differ by the top-bar inset).
    local function CursorPoint()
        return Cursor.AbsolutePosition + Cursor.AbsoluteSize / 2
    end

    local function HideRobloxCursor()
        pcall(function()
            GamepadService:DisableGamepadCursor()
        end)
    end

    local function SetCursor(On)
        CursorOn = On and Library.Toggled or false
        DragActions = nil
        if VirtualHeld and not CursorOn then
            VirtualHeld = false
            Library:VirtualMouseButton(Cursor.AbsolutePosition + Cursor.AbsoluteSize / 2, false)
        end
        if CursorOn then
            local View = workspace.CurrentCamera and workspace.CurrentCamera.ViewportSize or Vector2.new(800, 600)
            CursorPos = View / 2 - ScreenGui.AbsolutePosition
            HideRobloxCursor()
        end
        Cursor.Visible = CursorOn
    end

    -- topmost registered control under the cursor (smallest one wins, e.g. a dropdown item over its list)
    local function ControlAt(Point)
        local Best, BestArea
        for _, Inst in GetCandidates(true) do
            local Pos, Size = Inst.AbsolutePosition, Inst.AbsoluteSize
            if Point.X >= Pos.X and Point.X <= Pos.X + Size.X and Point.Y >= Pos.Y and Point.Y <= Pos.Y + Size.Y then
                local Area = Size.X * Size.Y
                if not BestArea or Area < BestArea then
                    Best, BestArea = Inst, Area
                end
            end
        end
        return Best
    end

    -- scroll the innermost ScrollingFrame under the cursor
    local function ScrollAt(Point, Amount)
        local Best, BestArea
        for _, Inst in ScreenGui:GetDescendants() do
            if Inst:IsA("ScrollingFrame") and Inst.ScrollingEnabled and IsShown(Inst) then
                local Pos, Size = Inst.AbsolutePosition, Inst.AbsoluteSize
                if Point.X >= Pos.X and Point.X <= Pos.X + Size.X and Point.Y >= Pos.Y and Point.Y <= Pos.Y + Size.Y then
                    local Area = Size.X * Size.Y
                    if not BestArea or Area < BestArea then
                        Best, BestArea = Inst, Area
                    end
                end
            end
        end
        if Best then
            local MaxY = math.max(Best.AbsoluteCanvasSize.Y - Best.AbsoluteWindowSize.Y, 0)
            Best.CanvasPosition = Vector2.new(Best.CanvasPosition.X, math.clamp(Best.CanvasPosition.Y + Amount, 0, MaxY))
        end
    end

    local BumperDown = { Prev = false, Next = false }
    local ComboUsed = false

    -- Which controller button does what (changeable in Settings > Controller, or
    -- Library:SetGamepadBind(Action, KeyCode)). The cursor is PreviousTab + NextTab together.
    local Binds = Library.GamepadBinds

    local Pass, Sink = Enum.ContextActionResult.Pass, Enum.ContextActionResult.Sink
    local function HandleInput(_, State, Input)
        if Library.Unloaded then
            return Pass
        end
        local Key = Input.KeyCode

        -- sticks: move the cursor / scroll (only while the cursor is on, so walking still works)
        if Key == Enum.KeyCode.Thumbstick1 or Key == Enum.KeyCode.Thumbstick2 then
            if not CursorOn then
                MoveStick, ScrollStick = Vector2.zero, Vector2.zero
                return Pass
            end
            local Value = Vector2.new(Input.Position.X, -Input.Position.Y)
            if Value.Magnitude < 0.15 or State == Enum.UserInputState.End then
                Value = Vector2.zero
            end
            if Key == Enum.KeyCode.Thumbstick1 then
                MoveStick = Value
            else
                ScrollStick = Value
            end
            return Sink
        end

        -- tab buttons: both together toggle the cursor; one alone (on release) switches tab
        if Key == Binds.PreviousTab or Key == Binds.NextTab then
            local Side = Key == Binds.PreviousTab and "Prev" or "Next"
            local Other = Side == "Prev" and "Next" or "Prev"
            if State == Enum.UserInputState.Begin then
                BumperDown[Side] = true
                if BumperDown[Other] and Library.Toggled and Library.GamepadMode == "Cursor" then
                    ComboUsed = true
                    SetCursor(not CursorOn)
                end
            elseif State == Enum.UserInputState.End then
                BumperDown[Side] = false
                if not ComboUsed and not BumperDown[Other] and Library.Toggled then
                    SwitchTab(Side == "Next" and 1 or -1)
                end
                if not BumperDown.Prev and not BumperDown.Next then
                    ComboUsed = false
                end
            end
            return Library.Toggled and Sink or Pass
        end

        -- click released: stop dragging
        if Key == Binds.Click and State == Enum.UserInputState.End then
            if VirtualHeld then
                VirtualHeld = false
                Library:VirtualMouseButton(CursorPoint(), false)
                return Sink
            end
            if DragActions then
                DragActions = nil
                return Sink
            end
            return Pass
        end

        if State ~= Enum.UserInputState.Begin then
            return Pass
        end

        if Key == Binds.ToggleMenu then
            Library:Toggle()
            if not Library.Toggled then
                SetCursor(false)
            end
            return Sink
        end
        if not Library.Toggled then
            return Pass
        end
        HideRobloxCursor()

        if Key == Binds.Click then
            local Screen = CursorPoint()
            local Target = CursorOn and ControlAt(Screen) or Selected
            local Actions = Target and Library.GamepadActions[Target]
            -- inside a loaded UI (UI Loader): press a virtual mouse there, so toggles, sliders
            -- and anything else work like a real click / drag; let go of A to release
            if CursorOn and (not Actions or Actions.Embedded) and Library:IsEmbeddedPoint(Screen) then
                if Library:VirtualMouseButton(Screen, true) then
                    VirtualHeld = true
                    return Sink
                end
            end
            if Actions then
                if CursorOn and Actions.SetFromX then
                    DragActions = Actions
                    Actions.SetFromX(Screen.X)
                elseif Actions.Activate then
                    task.spawn(Actions.Activate)
                elseif CursorOn and Actions.DragMove then
                    DragActions = Actions
                    DragStart = Screen
                    if Actions.DragBegin then
                        Actions.DragBegin()
                    end
                end
                return Sink
            end
            return CursorOn and Sink or Pass
        elseif Key == Binds.Back then
            if CursorOn then
                SetCursor(false)
                return Sink
            end
            if Selected then
                Selected = nil
                return Sink
            end
            return Pass
        end

        local Direction = Directions[Key]
        if Direction then
            if Library.GamepadMode ~= "Square" then
                return Pass -- Cursor mode: the D-pad is left to the game
            end
            local Actions = Selected and Library.GamepadActions[Selected]
            if Direction.Y == 0 and Actions and Actions.Adjust then
                Actions.Adjust(Direction.X) -- sliders: left / right changes the value
            else
                Move(Direction)
            end
            return Sink
        end
        return Pass
    end

    local function BindKeys()
        pcall(ContextActionService.UnbindAction, ContextActionService, "ObsidianGamepad")
        local Keys = {
            Enum.KeyCode.DPadUp,
            Enum.KeyCode.DPadDown,
            Enum.KeyCode.DPadLeft,
            Enum.KeyCode.DPadRight,
            Enum.KeyCode.Thumbstick1,
            Enum.KeyCode.Thumbstick2,
        }
        for _, KeyCode in Binds do
            if typeof(KeyCode) == "EnumItem" and not table.find(Keys, KeyCode) then
                table.insert(Keys, KeyCode)
            end
        end
        ContextActionService:BindActionAtPriority(
            "ObsidianGamepad",
            HandleInput,
            false,
            Enum.ContextActionPriority.High.Value + 50,
            table.unpack(Keys)
        )
    end
    BindKeys()
    Library.RebindGamepad = BindKeys
    Library.OnGamepadModeChanged = function()
        Selected = nil
        if Library.GamepadMode ~= "Cursor" then
            SetCursor(false)
        end
    end

    -- keep the highlight on the selected control; hide it when the mouse / touch is used
    Library:GiveSignal(RunService.RenderStepped:Connect(function(DeltaTime)
        if CursorOn and not Library.Toggled then
            SetCursor(false)
        end

        if CursorOn then
            local View = ScreenGui.AbsoluteSize
            -- curve so small tilts are precise and full tilt is fast
            local Speed = 900 * MoveStick.Magnitude ^ 2
            if MoveStick.Magnitude > 0 then
                CursorPos += MoveStick.Unit * Speed * DeltaTime
            end
            CursorPos = Vector2.new(math.clamp(CursorPos.X, 0, View.X), math.clamp(CursorPos.Y, 0, View.Y))
            Cursor.Position = UDim2.fromOffset(CursorPos.X, CursorPos.Y)

            if ScrollStick.Magnitude > 0 then
                ScrollAt(CursorPoint(), ScrollStick.Y * 900 * DeltaTime)
            end

            local Screen = CursorPoint()
            if VirtualHeld then
                Library:VirtualMouseMove(Screen) -- dragging a slider / scrollbar in a loaded UI
            end
            if DragActions then
                if DragActions.SetFromX then
                    DragActions.SetFromX(Screen.X)
                elseif DragActions.DragMove and DragStart then
                    DragActions.DragMove(Screen - DragStart)
                end
            end
            Selected = DragActions and Selected or ControlAt(Screen)
        end

        if Selected and (not Library.Toggled or not Selected.Parent or not IsShown(Selected)) then
            Selected = nil
        end
        if not Selected then
            Highlight.Visible = false
            return
        end
        local Origin = ScreenGui.AbsolutePosition
        local SelectedPosition = Library:ToOurSpace(Selected)
        Highlight.Position = UDim2.fromOffset(SelectedPosition.X - Origin.X - 3, SelectedPosition.Y - Origin.Y - 3)
        Highlight.Size = UDim2.fromOffset(Selected.AbsoluteSize.X + 6, Selected.AbsoluteSize.Y + 6)
        Highlight.Visible = true
    end))
    Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input)
        local Type = Input.UserInputType
        if os.clock() < (Library.IgnoreMouseUntil or 0) and Type ~= Enum.UserInputType.Keyboard then
            return -- our own virtual mouse (controller clicking inside a loaded UI)
        end
        if Type == Enum.UserInputType.MouseButton1 or Type == Enum.UserInputType.Touch or Type == Enum.UserInputType.Keyboard then
            Selected = nil
            if CursorOn then
                SetCursor(false)
            end
        end
    end))

    Library:OnUnload(function()
        pcall(ContextActionService.UnbindAction, ContextActionService, "ObsidianGamepad")
    end)
end

--// Rounded panels without overlapping pieces \\--
-- A background whose chosen corners are rounded, built from a straight body plus clipped
-- caps. Nothing overlaps, so translucent glass shows no darker seams or "boxes".
-- Info = { Color = "SchemeName", Role = "Card" | "Sidebar" | ..., Corners = { TopLeft = true, ... },
--          Transparency = 0, Radius = number?, Static = boolean?, ZIndex = number?, Name = string? }
Library.RoundedPanelUpdaters = {}
function Library:CreateRoundedPanel(Parent: GuiObject, Info)
    local Corners = Info.Corners or {}
    local HasTop = Corners.TopLeft or Corners.TopRight
    local HasBottom = Corners.BottomLeft or Corners.BottomRight
    local ZIndex = Info.ZIndex or 1

    local Panel = Instance.new("Frame")
    Panel.Name = Info.Name or "RoundedPanel"
    Panel.BackgroundTransparency = 1
    Panel.Size = UDim2.fromScale(1, 1)
    Panel.ZIndex = ZIndex
    Panel.Parent = Parent

    local function Piece(PieceParent)
        local Frame = New("Frame", {
            BackgroundColor3 = Info.Color,
            BackgroundTransparency = Info.Transparency or 0,
            BorderSizePixel = 0,
            ZIndex = ZIndex,
            Parent = PieceParent,
        })
        Frame:SetAttribute("GlassNoSheen", true) -- one gradient per piece would show seams
        if Info.Role then
            Library:SetGlassRole(Frame, Info.Role)
        end
        return Frame
    end

    local Body = Piece(Panel)
    local Caps = {}
    local function AddCap(IsTop, Left, Right)
        local Clip = Instance.new("Frame")
        Clip.BackgroundTransparency = 1
        Clip.ClipsDescendants = true
        Clip.ZIndex = ZIndex
        Clip.Parent = Panel
        local Fill = Piece(Clip)
        local Corner = Instance.new("UICorner")
        Corner.Parent = Fill
        table.insert(Caps, { Clip = Clip, Fill = Fill, Corner = Corner, IsTop = IsTop, Left = Left, Right = Right })
    end
    if HasTop then
        AddCap(true, Corners.TopLeft, Corners.TopRight)
    end
    if HasBottom then
        AddCap(false, Corners.BottomLeft, Corners.BottomRight)
    end

    local function Update(Radius)
        Radius = math.max(tonumber(Radius) or 0, 0)
        local TopRadius = HasTop and Radius or 0
        local BottomRadius = HasBottom and Radius or 0
        Body.Position = UDim2.fromOffset(0, TopRadius)
        Body.Size = UDim2.new(1, 0, 1, -(TopRadius + BottomRadius))
        for _, Cap in Caps do
            Cap.Clip.Position = Cap.IsTop and UDim2.fromScale(0, 0) or UDim2.new(0, 0, 1, -Radius)
            Cap.Clip.Size = UDim2.new(1, 0, 0, Radius)
            Cap.Corner.CornerRadius = UDim.new(0, Radius)
            -- stretch past the clip on sides that must stay square
            local ExtraLeft = Cap.Left and 0 or Radius
            local ExtraRight = Cap.Right and 0 or Radius
            Cap.Fill.Position = UDim2.new(0, -ExtraLeft, 0, Cap.IsTop and 0 or -Radius)
            Cap.Fill.Size = UDim2.new(1, ExtraLeft + ExtraRight, 0, Radius * 2)
        end
    end
    Update(Info.Radius or Library.CornerRadius)
    if not Info.Static then
        table.insert(Library.RoundedPanelUpdaters, Update) -- follows Window:SetCornerRadius
    end

    return Panel
end

function Library:MakeDraggable(UI: GuiObject, DragFrame: GuiObject, IgnoreToggled: boolean?, IsMainWindow: boolean?)
    local StartPos
    local FramePos
    local Dragging = false
    local Changed
    DragFrame.InputBegan:Connect(function(Input: InputObject)
        if not IsClickInput(Input) or IsMainWindow and Library.CantDragForced then
            return
        end

        StartPos = Input.Position
        FramePos = UI.Position
        Dragging = true

        Changed = Input.Changed:Connect(function()
            if Input.UserInputState ~= Enum.UserInputState.End then
                return
            end

            Dragging = false
            if Changed and Changed.Connected then
                Changed:Disconnect()
                Changed = nil
            end
        end)
    end)
    Library:GiveSignal(UserInputService.InputChanged:Connect(function(Input: InputObject)
        if
            (not IgnoreToggled and not Library.Toggled)
            or (IsMainWindow and Library.CantDragForced)
            or not (ScreenGui and ScreenGui.Parent)
        then
            Dragging = false
            if Changed and Changed.Connected then
                Changed:Disconnect()
                Changed = nil
            end

            return
        end

        if Dragging and IsHoverInput(Input) then
            local Delta = Input.Position - StartPos
            UI.Position =
                UDim2.new(FramePos.X.Scale, FramePos.X.Offset + Delta.X, FramePos.Y.Scale, FramePos.Y.Offset + Delta.Y)
        end
    end))

    -- controller cursor: hold A on the drag area and move
    local PadStart
    Library:SetGamepadAction(DragFrame, {
        DragBegin = function()
            PadStart = UI.Position
        end,
        DragMove = function(Delta)
            if not PadStart or (IsMainWindow and Library.CantDragForced) then
                return
            end
            UI.Position = UDim2.new(PadStart.X.Scale, PadStart.X.Offset + Delta.X, PadStart.Y.Scale, PadStart.Y.Offset + Delta.Y)
        end,
    })
end

function Library:MakeResizable(UI: GuiObject, DragFrame: GuiObject, Callback: () -> ()?)
    local StartPos
    local FrameSize
    local Dragging = false
    local Changed

    DragFrame.InputBegan:Connect(function(Input: InputObject)
        if not IsClickInput(Input) then
            return
        end

        StartPos = Input.Position
        FrameSize = UI.Size
        Dragging = true

        Changed = Input.Changed:Connect(function()
            if Input.UserInputState ~= Enum.UserInputState.End then
                return
            end

            Dragging = false
            if Changed and Changed.Connected then
                Changed:Disconnect()
                Changed = nil
            end
        end)
    end)

    Library:GiveSignal(UserInputService.InputChanged:Connect(function(Input: InputObject)
        if not UI.Visible or not (ScreenGui and ScreenGui.Parent) then
            Dragging = false
            if Changed and Changed.Connected then
                Changed:Disconnect()
                Changed = nil
            end

            return
        end

        if Dragging and IsHoverInput(Input) then
            local Delta = Input.Position - StartPos
            UI.Size = UDim2.new(
                FrameSize.X.Scale,
                math.clamp(FrameSize.X.Offset + Delta.X, Library.MinSize.X, math.huge),
                FrameSize.Y.Scale,
                math.clamp(FrameSize.Y.Offset + Delta.Y, Library.MinSize.Y, math.huge)
            )
            if Callback then
                Library:SafeCallback(Callback)
            end
        end
    end))

    -- controller cursor: hold A on the resize corner and move
    local PadStart
    Library:SetGamepadAction(DragFrame, {
        DragBegin = function()
            PadStart = UI.Size
        end,
        DragMove = function(Delta)
            if not PadStart then
                return
            end
            UI.Size = UDim2.new(
                PadStart.X.Scale,
                math.clamp(PadStart.X.Offset + Delta.X, Library.MinSize.X, math.huge),
                PadStart.Y.Scale,
                math.clamp(PadStart.Y.Offset + Delta.Y, Library.MinSize.Y, math.huge)
            )
            if Callback then
                Library:SafeCallback(Callback)
            end
        end,
    })
end

function Library:MakeCover(Holder: GuiObject, Place: string)
    local Pos = Places[Place] or { 0, 0 }
    local Size = Sizes[Place] or { 1, 0.5 }

    local Cover = New("Frame", {
        AnchorPoint = Vector2.new(Pos[1], Pos[2]),
        BackgroundColor3 = Holder.BackgroundColor3,
        Position = UDim2.fromScale(Pos[1], Pos[2]),
        Size = UDim2.fromScale(Size[1], Size[2]),
        Parent = Holder,
    })

    return Cover
end

function Library:MakeLine(Frame: GuiObject, Info)
    local Line = New("Frame", {
        AnchorPoint = Info.AnchorPoint or Vector2.zero,
        BackgroundColor3 = "OutlineColor",
        Position = Info.Position,
        Size = Info.Size,
        ZIndex = Info.ZIndex or Frame.ZIndex,
        Parent = Frame,
    })

    return Line
end

function Library:AddOutline(Frame: GuiObject)
    local OutlineStroke = New("UIStroke", {
        Color = "OutlineColor",
        Thickness = 1,
        ZIndex = 2,
        Parent = Frame,
    })
    local ShadowStroke = New("UIStroke", {
        Color = "DarkColor",
        Thickness = 1.5,
        ZIndex = 1,
        Parent = Frame,
    })
    ShadowStroke:SetAttribute("GlassShadow", true) -- hidden while Liquid Glass is on
    return OutlineStroke, ShadowStroke
end

function Library:AddBlank(Frame: GuiObject, Size: UDim2)
    return New("Frame", {
        BackgroundTransparency = 1,
        Size = Size or UDim2.fromScale(0, 0),
        Parent = Frame,
    })
end

--// Deprecated \\--
function Library:MakeOutline(Frame: GuiObject, Corner: number?, ZIndex: number?)
    warn("Obsidian:MakeOutline is deprecated, please use Obsidian:AddOutline instead.")
    local Holder = New("Frame", {
        BackgroundColor3 = "DarkColor",
        Position = UDim2.fromOffset(-2, -2),
        Size = UDim2.new(1, 4, 1, 4),
        ZIndex = ZIndex,
        Parent = Frame,
    })

    local Outline = New("Frame", {
        BackgroundColor3 = "OutlineColor",
        Position = UDim2.fromOffset(1, 1),
        Size = UDim2.new(1, -2, 1, -2),
        ZIndex = ZIndex,
        Parent = Holder,
    })

    if Corner and Corner > 0 then
        New("UICorner", {
            CornerRadius = UDim.new(0, Corner + 1),
            Parent = Holder,
        })
        New("UICorner", {
            CornerRadius = UDim.new(0, Corner),
            Parent = Outline,
        })
    end

    return Holder, Outline
end

function Library:AddDraggableLabel(Text: string)
    local Table = {}

    local Label = New("TextLabel", {
        AutomaticSize = Enum.AutomaticSize.XY,
        BackgroundColor3 = "BackgroundColor",
        Size = UDim2.fromOffset(0, 0),
        Position = UDim2.fromOffset(6, 6),
        Text = Text,
        TextSize = 15,
        ZIndex = 10,
        Parent = ScreenGui,
    })
    table.insert(
        Library.Corners,
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = Label,
        })
    )
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 6),
        PaddingLeft = UDim.new(0, 12),
        PaddingRight = UDim.new(0, 12),
        PaddingTop = UDim.new(0, 6),
        Parent = Label,
    })
    table.insert(
        Library.Scales,
        New("UIScale", {
            Parent = Label,
        })
    )
    Library:AddOutline(Label)
    Library:SetGlassRole(Label, "Watermark") -- Liquid Glass: Watermark opacity slider
    table.insert(Library.GlassBlurTargets, Label)

    Library:MakeDraggable(Label, Label, true)

    Table.Label = Label

    function Table:SetText(Text: string)
        Label.Text = Text
    end

    function Table:SetVisible(Visible: boolean)
        Label.Visible = Visible
    end

    return Table
end

function Library:AddDraggableButton(Text: string, Func, ExcludeScaling: boolean?, ExcludeDragging: boolean?)
    local Table = {}

    local Button: TextButton = New("TextButton", {
        BackgroundColor3 = "BackgroundColor",
        Position = UDim2.fromOffset(6, 6),
        TextSize = 16,
        ZIndex = 10,
        Parent = ScreenGui,
    })

    table.insert(
        Library.Corners,
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = Button,
        })
    )

    if not ExcludeScaling then
        table.insert(
            Library.Scales,
            New("UIScale", {
                Parent = Button,
            })
        )
    end

    Library:AddOutline(Button)

    local DragThreshold = if ExcludeDragging then 0.25 else math.huge
    local TouchHoldThread = nil
    local TouchCancelled = false
    local DragAllowed = false

    -- Minimum pixel movement before considering it a scroll/swipe attempt
    local ScrollThreshold = 8

    Button.InputBegan:Connect(function(Input: InputObject)
        if not IsClickInput(Input) then
            return
        end

        local StartTime = tick()
        local StartPos = Input.Position
        local IsTouch = (Input.UserInputType == Enum.UserInputType.Touch)

        local ChangedConnection
        local MovedConnection

        local function CleanupConnections()
            TouchCancelled = true
            if TouchHoldThread then
                task.cancel(TouchHoldThread)
                TouchHoldThread = nil
            end
            if ChangedConnection then
                ChangedConnection:Disconnect()
                ChangedConnection = nil
            end
            if MovedConnection then
                MovedConnection:Disconnect()
                MovedConnection = nil
            end
        end

                if (Library.IsMobile or IsTouch) and not ExcludeDragging then
            DragAllowed = false
            TouchCancelled = false

            -- Cancel drag timer if finger moves before 3s (user is scrolling)
            MovedConnection = Input.Changed:Connect(function()
                if Input.UserInputState == Enum.UserInputState.Change then
                    local Distance = (Input.Position - StartPos).Magnitude
                    if Distance > ScrollThreshold and not DragAllowed then
                        CleanupConnections()
                    end
                end
            end)

            -- Require finger to stay stationary for 3 seconds before picking up tab
            TouchHoldThread = task.delay(3, function()
                if not TouchCancelled then
                    DragAllowed = true
                end
            end)
        else
            -- ExcludeDragging (or not mobile/touch): no hold-to-drag story here,
            -- so DragAllowed must stay false — click detection is purely time-based.
            DragAllowed = false
        end

        ChangedConnection = Input.Changed:Connect(function()
            if Input.UserInputState ~= Enum.UserInputState.End then
                return
            end

            local IsLikelyDragging = (tick() - StartTime > DragThreshold) or DragAllowed

            CleanupConnections()

            if IsLikelyDragging then
                return
            end

            Library:SafeCallback(Func, Table)
        end)
    end)

    Library:MakeDraggable(Button, Button, true)

    Table.Button = Button

    function Table:SetText(Text: string)
        local X, Y = Library:GetTextBounds(Text, Library.Scheme.Font, 16)

        Button.Text = Text
        Button.Size = UDim2.fromOffset(X * 2, Y * 2)
    end
    Table:SetText(Text)

    return Table
end

function Library:AddDraggableMenu(Name: string)
    local Holder = New("Frame", {
        AutomaticSize = Enum.AutomaticSize.XY,
        BackgroundColor3 = "BackgroundColor",
        Position = UDim2.fromOffset(6, 6),
        Size = UDim2.fromOffset(0, 0),
        ZIndex = 10,
        Parent = ScreenGui,
    })
    table.insert(
        Library.Corners,
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = Holder,
        })
    )
    table.insert(
        Library.Scales,
        New("UIScale", {
            Parent = Holder,
        })
    )
    Library:AddOutline(Holder)

    Library:MakeLine(Holder, {
        Position = UDim2.fromOffset(0, 34),
        Size = UDim2.new(1, 0, 0, 1),
    })

    local Label = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 34),
        Text = Name,
        TextSize = 15,
        TextXAlignment = Enum.TextXAlignment.Left,
        Parent = Holder,
    })
    New("UIPadding", {
        PaddingLeft = UDim.new(0, 12),
        PaddingRight = UDim.new(0, 12),
        Parent = Label,
    })

    local Container = New("Frame", {
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(0, 35),
        Size = UDim2.new(1, 0, 1, -35),
        Parent = Holder,
    })
    New("UIListLayout", {
        Padding = UDim.new(0, 7),
        Parent = Container,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 7),
        PaddingLeft = UDim.new(0, 7),
        PaddingRight = UDim.new(0, 7),
        PaddingTop = UDim.new(0, 7),
        Parent = Container,
    })

    Library:MakeDraggable(Holder, Label, true)
    return Holder, Container
end

--// Watermark - Deprecated \\--
do
    local WatermarkLabel = Library:AddDraggableLabel("")
    WatermarkLabel:SetVisible(false)

    function Library:SetWatermark(Text: string)
        warn("Watermark is deprecated, please use Library:AddDraggableLabel instead.")
        WatermarkLabel:SetText(Text)
    end

    function Library:SetWatermarkVisibility(Visible: boolean)
        warn("Watermark is deprecated, please use Library:AddDraggableLabel instead.")
        WatermarkLabel:SetVisible(Visible)
    end
end

--// Context Menu \\--
local CurrentMenu
function Library:AddContextMenu(
    Holder: GuiObject,
    Size: UDim2 | () -> (),
    Offset: { [number]: number } | () -> {},
    List: number?,
    ActiveCallback: (Active: boolean) -> ()?,
    IgnoreCornerRadius: boolean?
)
    local Menu
    local ParentGui = Holder:FindFirstAncestorOfClass("ScreenGui")
    if ParentGui ~= ScreenGui and (Library.ActiveLoading and ParentGui ~= Library.ActiveLoading.ScreenGui) then
        ParentGui = ScreenGui
    end

    if List then
        Menu = New("ScrollingFrame", {
            AutomaticCanvasSize = List == 2 and Enum.AutomaticSize.Y or Enum.AutomaticSize.None,
            AutomaticSize = List == 1 and Enum.AutomaticSize.Y or Enum.AutomaticSize.None,
            BackgroundColor3 = "BackgroundColor",
            BottomImage = "rbxasset://textures/ui/Scroll/scroll-middle.png",
            CanvasSize = UDim2.fromOffset(0, 0),
            ScrollBarImageColor3 = "OutlineColor",
            ScrollBarThickness = List == 2 and 2 or 0,
            Size = typeof(Size) == "function" and Size() or Size,
            TopImage = "rbxasset://textures/ui/Scroll/scroll-middle.png",
            Visible = false,
            ZIndex = 10,
            Parent = ParentGui,
        })
    else
        Menu = New("Frame", {
            BackgroundColor3 = "BackgroundColor",
            Size = typeof(Size) == "function" and Size() or Size,
            Visible = false,
            ZIndex = 10,
            Parent = ParentGui,
        })
    end
    -- dropdown lists, colour pickers etc. stay solid with Liquid Glass
    Menu:SetAttribute("GlassSolid", true)
    Library:RemoveGlass(Menu)
    table.insert(
        Library.Scales,
        New("UIScale", {
            Parent = Menu,
        })
    )

    New("UIStroke", {
        Color = "OutlineColor",
        Parent = Menu,
    })

    if IgnoreCornerRadius ~= true then
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Menu,
            })
        )
    end

    local Table = {
        Active = false,
        Holder = Holder,
        Menu = Menu,
        List = nil,
        Signal = nil,

        Size = Size,
    }

    if List then
        Table.List = New("UIListLayout", {
            Parent = Menu,
        })
    end

    function Table:Open()
        if CurrentMenu == Table then
            return
        elseif CurrentMenu then
            CurrentMenu:Close()
        end

        CurrentMenu = Table
        Table.Active = true

        if typeof(Offset) == "function" then
            Menu.Position = UDim2.fromOffset(
                math.floor(Holder.AbsolutePosition.X + Offset()[1]),
                math.floor(Holder.AbsolutePosition.Y + Offset()[2])
            )
        else
            Menu.Position = UDim2.fromOffset(
                math.floor(Holder.AbsolutePosition.X + Offset[1]),
                math.floor(Holder.AbsolutePosition.Y + Offset[2])
            )
        end
        Menu.Size = typeof(Table.Size) == "function" and Table.Size() or Table.Size
        if typeof(ActiveCallback) == "function" then
            Library:SafeCallback(ActiveCallback, true)
        end

        Menu.Visible = true

        Table.Signal = Holder:GetPropertyChangedSignal("AbsolutePosition"):Connect(function()
            if typeof(Offset) == "function" then
                Menu.Position = UDim2.fromOffset(
                    math.floor(Holder.AbsolutePosition.X + Offset()[1]),
                    math.floor(Holder.AbsolutePosition.Y + Offset()[2])
                )
            else
                Menu.Position = UDim2.fromOffset(
                    math.floor(Holder.AbsolutePosition.X + Offset[1]),
                    math.floor(Holder.AbsolutePosition.Y + Offset[2])
                )
            end
        end)
    end

    function Table:Close()
        if CurrentMenu ~= Table then
            return
        end
        Menu.Visible = false

        if Table.Signal then
            Table.Signal:Disconnect()
            Table.Signal = nil
        end
        Table.Active = false
        CurrentMenu = nil
        if typeof(ActiveCallback) == "function" then
            Library:SafeCallback(ActiveCallback, false)
        end
    end

    function Table:Toggle()
        if Table.Active then
            Table:Close()
        else
            Table:Open()
        end
    end

    function Table:SetSize(Size)
        Table.Size = Size
        Menu.Size = typeof(Size) == "function" and Size() or Size
    end

    return Table
end

Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input: InputObject)
    if Library.Unloaded then
        return
    end

    if IsClickInput(Input, true) then
        local Location = Input.Position

        if
            CurrentMenu
            and not (
                Library:MouseIsOverFrame(CurrentMenu.Menu, Location)
                or Library:MouseIsOverFrame(CurrentMenu.Holder, Location)
            )
        then
            CurrentMenu:Close()
        end
    end
end))

--// Tooltip \\--
local TooltipLabel = New("TextLabel", {
    AutomaticSize = Enum.AutomaticSize.Y,
    BackgroundColor3 = "BackgroundColor",
    TextSize = 14,
    TextWrapped = true,
    Visible = false,
    ZIndex = 20,
    Parent = ScreenGui,
})
New("UIPadding", {
    PaddingBottom = UDim.new(0, 2),
    PaddingLeft = UDim.new(0, 4),
    PaddingRight = UDim.new(0, 4),
    PaddingTop = UDim.new(0, 2),
    Parent = TooltipLabel,
})
table.insert(
    Library.Scales,
    New("UIScale", {
        Parent = TooltipLabel,
    })
)
New("UIStroke", {
    Color = "OutlineColor",
    Parent = TooltipLabel,
})
table.insert(
    Library.Corners,
    New("UICorner", {
        CornerRadius = UDim.new(0, Library.CornerRadius / 2),
        Parent = TooltipLabel,
    })
)
TooltipLabel:GetPropertyChangedSignal("AbsolutePosition"):Connect(function()
    if Library.Unloaded then
        return
    end

    local X, _ = Library:GetTextBounds(
        TooltipLabel.Text,
        TooltipLabel.FontFace,
        TooltipLabel.TextSize,
        (workspace.CurrentCamera.ViewportSize.X - TooltipLabel.AbsolutePosition.X - 8) / Library.DPIScale
    )

    TooltipLabel.Size = UDim2.fromOffset(X + 8)
end)

local CurrentHoverInstance
function Library:AddTooltip(InfoStr: string, DisabledInfoStr: string, HoverInstance: GuiObject)
    local TooltipTable = {
        Disabled = false,
        Hovering = false,
        Signals = {},
    }

    local function DoHover()
        if
            CurrentHoverInstance == HoverInstance
            or Library.ActiveDialog
            or (CurrentMenu and Library:MouseIsOverFrame(CurrentMenu.Menu, Mouse))
            or (TooltipTable.Disabled and typeof(DisabledInfoStr) ~= "string")
            or (not TooltipTable.Disabled and typeof(InfoStr) ~= "string")
        then
            return
        end
        CurrentHoverInstance = HoverInstance

        local ParentGui = HoverInstance:FindFirstAncestorOfClass("ScreenGui")
        if ParentGui ~= ScreenGui and (Library.ActiveLoading and ParentGui ~= Library.ActiveLoading.ScreenGui) then
            ParentGui = ScreenGui
        end
        TooltipLabel.Parent = ParentGui

        TooltipLabel.Text = TooltipTable.Disabled and DisabledInfoStr or InfoStr
        TooltipLabel.Visible = true

        while
            (Library.Toggled or Library.ActiveLoading)
            and not Library.ActiveDialog
            and Library:MouseIsOverFrame(HoverInstance, Mouse)
            and not (CurrentMenu and Library:MouseIsOverFrame(CurrentMenu.Menu, Mouse))
        do
            TooltipLabel.Position = UDim2.fromOffset(
                Mouse.X + (Library.ShowCustomCursor and 8 or 14),
                Mouse.Y + (Library.ShowCustomCursor and 8 or 12)
            )

            RunService.RenderStepped:Wait()
        end

        TooltipLabel.Visible = false
        CurrentHoverInstance = nil
    end

    local function GiveSignal(Connection: RBXScriptConnection | RBXScriptSignal)
        local ConnectionType = typeof(Connection)
        if Connection and (ConnectionType == "RBXScriptConnection" or ConnectionType == "RBXScriptSignal") then
            table.insert(TooltipTable.Signals, Connection)
        end

        return Connection
    end

    GiveSignal(HoverInstance.MouseEnter:Connect(DoHover))
    GiveSignal(HoverInstance.MouseMoved:Connect(DoHover))
    GiveSignal(HoverInstance.MouseLeave:Connect(function()
        if CurrentHoverInstance ~= HoverInstance then
            return
        end

        TooltipLabel.Visible = false
        CurrentHoverInstance = nil
    end))

    function TooltipTable:Destroy()
        for Index = #TooltipTable.Signals, 1, -1 do
            local Connection = table.remove(TooltipTable.Signals, Index)
            if Connection and Connection.Connected then
                Connection:Disconnect()
            end
        end

        if CurrentHoverInstance == HoverInstance then
            if TooltipLabel then
                TooltipLabel.Visible = false
            end

            CurrentHoverInstance = nil
        end
    end

    table.insert(Tooltips, TooltipLabel)
    return TooltipTable
end

function Library:OnUnload(Callback)
    table.insert(Library.UnloadSignals, Callback)
end

function Library:Unload()

    -- Turn off every active toggle first
    for Idx, Toggle in pairs(Toggles) do
        if Toggle and Toggle.Value then
            pcall(function()
                Toggle:SetValue(false)
            end)
        end
    end

    -- Disconnect library connections
    for Index = #Library.Signals, 1, -1 do
        local Connection = table.remove(Library.Signals, Index)

        if Connection and Connection.Connected then
            Connection:Disconnect()
        end
    end

    -- Run unload callbacks
    for _, Callback in Library.UnloadSignals do
        Library:SafeCallback(Callback)
    end

    -- Destroy tooltips
    for _, Tooltip in Tooltips do
        Library:SafeCallback(Tooltip.Destroy, Tooltip)
    end

    Library.GlassEnabled = false
    Library:UpdateGlassBlur()

    Library.Unloaded = true

    if Library.ActiveLoading then
        Library.ActiveLoading:Destroy()
    end

    if ScreenGui then
        ScreenGui:Destroy()
    end
    if TopGui then
        TopGui:Destroy()
    end

    getgenv().Library = nil
end

local CheckIcon = Library:GetIcon("check")
local ArrowIcon = Library:GetIcon("chevron-up")
local ResizeIcon = Library:GetIcon("move-diagonal-2")
local KeyIcon = Library:GetIcon("key")
local MoveIcon = Library:GetIcon("move")

function Library:SetIconModule(module: IconModule)
    FetchIcons = true
    Icons = module

    -- Top ten fixes 🚀
    CheckIcon = Library:GetIcon("check")
    ArrowIcon = Library:GetIcon("chevron-up")
    ResizeIcon = Library:GetIcon("move-diagonal-2")
    KeyIcon = Library:GetIcon("key")
    MoveIcon = Library:GetIcon("move")
end

local BaseAddons = {}
do
    local Funcs = {}

    function Funcs:AddKeyPicker(Idx, Info)
        Info = Library:Validate(Info, Templates.KeyPicker)

        local ParentObj = self
        local ToggleLabel = ParentObj.TextLabel

        local KeyPicker = {
            Text = Info.Text,
            Value = Info.Default, -- Key
            Modifiers = Info.DefaultModifiers, -- Modifiers
            DisplayValue = Info.Default, -- Picker Text

            Blacklisted = Info.Blacklisted,
            BlacklistedModifiers = Info.BlacklistedModifiers,
            Whitelisted = Info.Whitelisted,
            WhitelistedModifiers = Info.WhitelistedModifiers,

            Toggled = false,
            Mode = Info.Mode,
            SyncToggleState = Info.SyncToggleState,

            Callback = Info.Callback,
            ChangedCallback = Info.ChangedCallback,
            Changed = Info.Changed,
            Clicked = Info.Clicked,

            Type = "KeyPicker",
        }

        if KeyPicker.Mode == "Press" then
            assert(ParentObj.Type == "Label", "KeyPicker with the mode 'Press' can be only applied on Labels.")

            KeyPicker.SyncToggleState = false
            Info.Modes = { "Press" }
            Info.Mode = "Press"
        end

        if KeyPicker.SyncToggleState then
            Info.Modes = { "Toggle", "Hold" }

            if not table.find(Info.Modes, Info.Mode) then
                Info.Mode = "Toggle"
            end
        end

        local Picking = false

        -- Special Keys
        local SpecialKeys = {
            ["MB1"] = Enum.UserInputType.MouseButton1,
            ["MB2"] = Enum.UserInputType.MouseButton2,
            ["MB3"] = Enum.UserInputType.MouseButton3,
        }

        local SpecialKeysInput = {
            [Enum.UserInputType.MouseButton1] = "MB1",
            [Enum.UserInputType.MouseButton2] = "MB2",
            [Enum.UserInputType.MouseButton3] = "MB3",
        }

        -- Modifiers
        local Modifiers = {
            ["LAlt"] = Enum.KeyCode.LeftAlt,
            ["RAlt"] = Enum.KeyCode.RightAlt,

            ["LCtrl"] = Enum.KeyCode.LeftControl,
            ["RCtrl"] = Enum.KeyCode.RightControl,

            ["LShift"] = Enum.KeyCode.LeftShift,
            ["RShift"] = Enum.KeyCode.RightShift,

            ["Tab"] = Enum.KeyCode.Tab,
            ["CapsLock"] = Enum.KeyCode.CapsLock,
        }

        local ModifiersInput = {
            [Enum.KeyCode.LeftAlt] = "LAlt",
            [Enum.KeyCode.RightAlt] = "RAlt",

            [Enum.KeyCode.LeftControl] = "LCtrl",
            [Enum.KeyCode.RightControl] = "RCtrl",

            [Enum.KeyCode.LeftShift] = "LShift",
            [Enum.KeyCode.RightShift] = "RShift",

            [Enum.KeyCode.Tab] = "Tab",
            [Enum.KeyCode.CapsLock] = "CapsLock",
        }

        local IsModifierInput = function(Input)
            return Input.UserInputType == Enum.UserInputType.Keyboard and ModifiersInput[Input.KeyCode] ~= nil
        end

        local GetActiveModifiers = function()
            local ActiveModifiers = {}

            for Name, Input in Modifiers do
                if table.find(ActiveModifiers, Name) then
                    continue
                end
                if not UserInputService:IsKeyDown(Input) then
                    continue
                end

                table.insert(ActiveModifiers, Name)
            end

            return ActiveModifiers
        end

        local AreModifiersHeld = function(Required)
            if not (typeof(Required) == "table" and GetTableSize(Required) > 0) then
                return true
            end

            local ActiveModifiers = GetActiveModifiers()
            local Holding = true

            for _, Name in Required do
                if table.find(ActiveModifiers, Name) then
                    continue
                end

                Holding = false
                break
            end

            return Holding
        end

        local IsInputDown = function(Input)
            if not Input then
                return false
            end

            if SpecialKeysInput[Input.UserInputType] ~= nil then
                return UserInputService:IsMouseButtonPressed(Input.UserInputType)
                    and not UserInputService:GetFocusedTextBox()
            elseif Input.UserInputType == Enum.UserInputType.Keyboard then
                return UserInputService:IsKeyDown(Input.KeyCode) and not UserInputService:GetFocusedTextBox()
            else
                return false
            end
        end

        local ConvertToInputModifiers = function(CurrentModifiers)
            local InputModifiers = {}

            for _, name in CurrentModifiers do
                table.insert(InputModifiers, Modifiers[name])
            end

            return InputModifiers
        end

        local VerifyModifiers = function(CurrentModifiers)
            if typeof(CurrentModifiers) ~= "table" then
                return {}
            end

            local ValidModifiers = {}

            for _, name in CurrentModifiers do
                if not Modifiers[name] then
                    continue
                end

                table.insert(ValidModifiers, name)
            end

            return ValidModifiers
        end

        KeyPicker.Modifiers = VerifyModifiers(KeyPicker.Modifiers)

        local Picker = New("TextButton", {
            BackgroundColor3 = "MainColor",
            Size = UDim2.fromOffset(18, 18),
            Text = KeyPicker.Value,
            TextSize = 14,
            Parent = ToggleLabel,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = Picker,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Picker,
            })
        )

        local KeybindsToggle = { Normal = KeyPicker.Mode ~= "Toggle" }
        do
            local Holder = New("TextButton", {
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 16),
                Text = "",
                Visible = not Info.NoUI,
                Parent = Library.KeybindContainer,
            })

            local Label = New("TextLabel", {
                AutomaticSize = Enum.AutomaticSize.X,
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(0, 1),
                Text = "",
                TextSize = 14,
                TextTransparency = 0.5,
                Parent = Holder,
            })

            local Checkbox = New("Frame", {
                AnchorPoint = Vector2.new(0, 0.5),
                BackgroundColor3 = "MainColor",
                Position = UDim2.fromScale(0, 0.5),
                Size = UDim2.fromOffset(14, 14),
                SizeConstraint = Enum.SizeConstraint.RelativeYY,
                Parent = Holder,
            })
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                    Parent = Checkbox,
                })
            )
            New("UIStroke", {
                Color = "OutlineColor",
                Parent = Checkbox,
            })

            local CheckImage = New("ImageLabel", {
                Image = CheckIcon and CheckIcon.Url or "",
                ImageColor3 = "FontColor",
                ImageRectOffset = CheckIcon and CheckIcon.ImageRectOffset or Vector2.zero,
                ImageRectSize = CheckIcon and CheckIcon.ImageRectSize or Vector2.zero,
                ImageTransparency = 1,
                Position = UDim2.fromOffset(2, 2),
                Size = UDim2.new(1, -4, 1, -4),
                Parent = Checkbox,
            })

            function KeybindsToggle:Display(State)
                Label.TextTransparency = State and 0 or 0.5
                CheckImage.ImageTransparency = State and 0 or 1
            end

            function KeybindsToggle:SetText(Text)
                Label.Text = Text
            end

            function KeybindsToggle:SetVisibility(Visibility)
                Holder.Visible = Visibility
            end

            function KeybindsToggle:SetNormal(Normal)
                KeybindsToggle.Normal = Normal

                Holder.Active = not Normal
                Label.Position = Normal and UDim2.fromOffset(0, 0) or UDim2.fromOffset(22, 0)
                Checkbox.Visible = not Normal
            end

            KeyPicker.DoClick = function(...) end --// make luau lsp shut up
            Holder.MouseButton1Click:Connect(function()
                if KeybindsToggle.Normal then
                    return
                end

                KeyPicker.Toggled = not KeyPicker.Toggled
                KeyPicker:DoClick()
            end)

            KeybindsToggle.Holder = Holder
            KeybindsToggle.Label = Label
            KeybindsToggle.Checkbox = Checkbox
            KeybindsToggle.Loaded = true
            table.insert(Library.KeybindToggles, KeybindsToggle)
        end

        local MenuTable = Library:AddContextMenu(Picker, UDim2.fromOffset(62, 0), function()
            return { Picker.AbsoluteSize.X + 1.5, 0.5 }
        end, 1, nil, true)
        KeyPicker.Menu = MenuTable

        local ModeButtons = {}
        for _, Mode in Info.Modes do
            local ModeButton = {}

            local Button = New("TextButton", {
                BackgroundColor3 = "MainColor",
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 21),
                Text = Mode,
                TextSize = 14,
                TextTransparency = 0.5,
                Parent = MenuTable.Menu,
            })

            function ModeButton:Select()
                for _, Button in ModeButtons do
                    Button:Deselect()
                end

                KeyPicker.Mode = Mode

                Button.BackgroundTransparency = 0
                Button.TextTransparency = 0

                MenuTable:Close()
            end

            function ModeButton:Deselect()
                KeyPicker.Mode = nil

                Button.BackgroundTransparency = 1
                Button.TextTransparency = 0.5
            end

            Button.MouseButton1Click:Connect(function()
                ModeButton:Select()
            end)

            if KeyPicker.Mode == Mode then
                ModeButton:Select()
            end

            ModeButtons[Mode] = ModeButton
        end

        function KeyPicker:Display(PickerText)
            if Library.Unloaded then
                return
            end

            local X, Y = Library:GetTextBounds(
                PickerText or KeyPicker.DisplayValue,
                Picker.FontFace,
                Picker.TextSize,
                ToggleLabel.AbsoluteSize.X
            )
            Picker.Text = PickerText or KeyPicker.DisplayValue
            Picker.Size = UDim2.fromOffset((X + 9), (Y + 4))
        end

        function KeyPicker:Update()
            KeyPicker:Display()

            if Info.NoUI then
                return
            end

            if KeyPicker.Mode == "Toggle" and ParentObj.Type == "Toggle" and ParentObj.Disabled then
                KeybindsToggle:SetVisibility(false)
                return
            end

            local State = KeyPicker:GetState()
            local ShowToggle = Library.ShowToggleFrameInKeybinds and KeyPicker.Mode == "Toggle"

            if KeyPicker.SyncToggleState and ParentObj.Value ~= State then
                ParentObj:SetValue(State)
            end

            if KeybindsToggle.Loaded then
                if ShowToggle then
                    KeybindsToggle:SetNormal(false)
                else
                    KeybindsToggle:SetNormal(true)
                end

                KeybindsToggle:SetText(("[%s] %s (%s)"):format(KeyPicker.DisplayValue, KeyPicker.Text, KeyPicker.Mode))
                KeybindsToggle:SetVisibility(true)
                KeybindsToggle:Display(State)
            end
        end

        function KeyPicker:GetState()
            if KeyPicker.Mode == "Always" then
                return true
            elseif KeyPicker.Mode == "Hold" then
                local Key = KeyPicker.Value
                if Key == "None" then
                    return false
                end

                if not AreModifiersHeld(KeyPicker.Modifiers) then
                    return false
                end

                if SpecialKeys[Key] ~= nil then
                    return UserInputService:IsMouseButtonPressed(SpecialKeys[Key])
                        and not UserInputService:GetFocusedTextBox()
                else
                    return UserInputService:IsKeyDown(Enum.KeyCode[Key]) and not UserInputService:GetFocusedTextBox()
                end
            else
                return KeyPicker.Toggled
            end
        end

        function KeyPicker:OnChanged(Func)
            KeyPicker.Changed = Func
        end

        function KeyPicker:OnClick(Func)
            KeyPicker.Clicked = Func
        end

        function KeyPicker:DoClick()
            if KeyPicker.Mode == "Press" then
                if KeyPicker.Toggled and Info.WaitForCallback == true then
                    return
                end

                KeyPicker.Toggled = true
            end

            Library:SafeCallback(KeyPicker.Callback, KeyPicker.Toggled)
            Library:SafeCallback(KeyPicker.Clicked, KeyPicker.Toggled)

            if KeyPicker.Mode == "Press" then
                KeyPicker.Toggled = false
            end
        end

        function KeyPicker:SetValue(Data)
            local Key, Mode, Modifiers = Data[1], Data[2], Data[3]

            local IsKeyValid, KeyCode = pcall(function()
                if Key == "None" then
                    Key = nil
                    return nil
                end

                if SpecialKeys[Key] == nil then
                    return Enum.KeyCode[Key]
                end

                return SpecialKeys[Key]
            end)

            if Key == nil then
                KeyPicker.Value = "None"
            elseif IsKeyValid then
                KeyPicker.Value = Key
            else
                KeyPicker.Value = "Unknown"
            end

            KeyPicker.Modifiers =
                VerifyModifiers(if typeof(Modifiers) == "table" then Modifiers else KeyPicker.Modifiers)
            KeyPicker.DisplayValue = if GetTableSize(KeyPicker.Modifiers) > 0
                then (table.concat(KeyPicker.Modifiers, " + ") .. " + " .. KeyPicker.Value)
                else KeyPicker.Value

            if ModeButtons[Mode] then
                ModeButtons[Mode]:Select()
            end

            local NewModifiers = ConvertToInputModifiers(KeyPicker.Modifiers)
            Library:SafeCallback(KeyPicker.ChangedCallback, KeyCode, NewModifiers)
            Library:SafeCallback(KeyPicker.Changed, KeyCode, NewModifiers)

            KeyPicker:Update()
        end

        function KeyPicker:SetText(Text)
            KeybindsToggle:SetText(Text)
            KeyPicker:Update()
        end

        Picker.MouseButton1Click:Connect(function()
            if Picking then
                return
            end

            Picking = true

            Picker.Text = "..."
            Picker.Size = UDim2.fromOffset(29, 18)

            -- Wait for an non modifier key --
            local Input
            local ActiveModifiers = {}

            local GetInput = nil; GetInput = function()
                Input = UserInputService.InputBegan:Wait()
                if UserInputService:GetFocusedTextBox() ~= nil then
                    return true
                end

                if Input.KeyCode == Enum.KeyCode.Escape then
                    return false
                end

                local IsMod = IsModifierInput(Input)
                local KeyName
                if SpecialKeysInput[Input.UserInputType] ~= nil then
                    KeyName = SpecialKeysInput[Input.UserInputType]
                elseif Input.UserInputType == Enum.UserInputType.Keyboard then
                    if IsMod then
                        KeyName = ModifiersInput[Input.KeyCode]
                    else
                        KeyName = Input.KeyCode.Name
                    end
                end

                if KeyName then
                    if IsMod then
                        if KeyPicker.WhitelistedModifiers and #KeyPicker.WhitelistedModifiers > 0 and not table.find(KeyPicker.WhitelistedModifiers, KeyName) then
                            return GetInput()
                        end

                        if KeyPicker.BlacklistedModifiers and table.find(KeyPicker.BlacklistedModifiers, KeyName) then
                            return GetInput()
                        end
                    else
                        if KeyPicker.Whitelisted and #KeyPicker.Whitelisted > 0 and not table.find(KeyPicker.Whitelisted, KeyName) then
                            return GetInput()
                        end

                        if KeyPicker.Blacklisted and table.find(KeyPicker.Blacklisted, KeyName) then
                            return GetInput()
                        end
                    end
                end

                return false
            end

            repeat
                task.wait()

                -- Wait for any input --
                Picker.Text = "..."
                Picker.Size = UDim2.fromOffset(29, 18)

                if GetInput() then
                    Picking = false
                    KeyPicker:Update()
                    return
                end

                -- Escape --
                if Input.KeyCode == Enum.KeyCode.Escape then
                    break
                end

                -- Handle modifier keys --
                if IsModifierInput(Input) then
                    local StopLoop = false

                    repeat
                        task.wait()
                        if UserInputService:IsKeyDown(Input.KeyCode) then
                            task.wait(0.075)

                            if UserInputService:IsKeyDown(Input.KeyCode) then
                                -- Add modifier to the key list --
                                if not table.find(ActiveModifiers, ModifiersInput[Input.KeyCode]) then
                                    ActiveModifiers[#ActiveModifiers + 1] = ModifiersInput[Input.KeyCode]
                                    KeyPicker:Display(table.concat(ActiveModifiers, " + ") .. " + ...")
                                end

                                -- Wait for another input --
                                if GetInput() then
                                    StopLoop = true
                                    break -- Invalid Input
                                end

                                -- Escape --
                                if Input.KeyCode == Enum.KeyCode.Escape then
                                    break
                                end

                                -- Stop loop if its a normal key --
                                if not IsModifierInput(Input) then
                                    break
                                end
                            else
                                if not table.find(ActiveModifiers, ModifiersInput[Input.KeyCode]) then
                                    break -- Modifier is meant to be used as a normal key --
                                end
                            end
                        end
                    until false

                    if StopLoop then
                        Picking = false
                        KeyPicker:Update()
                        return
                    end
                end

                break -- Input found, end loop
            until false

            local Key = "Unknown"
            if SpecialKeysInput[Input.UserInputType] ~= nil then
                Key = SpecialKeysInput[Input.UserInputType]
            elseif Input.UserInputType == Enum.UserInputType.Keyboard then
                Key = Input.KeyCode == Enum.KeyCode.Escape and "None" or Input.KeyCode.Name
            end

            ActiveModifiers = if Input.KeyCode == Enum.KeyCode.Escape or Key == "Unknown" then {} else ActiveModifiers

            KeyPicker.Toggled = false
            KeyPicker:SetValue({ Key, KeyPicker.Mode, ActiveModifiers })

            -- RunService.RenderStepped:Wait()
            repeat
                task.wait()
            until not IsInputDown(Input) or UserInputService:GetFocusedTextBox()
            Picking = false
        end)
        Picker.MouseButton2Click:Connect(MenuTable.Toggle)

        Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input: InputObject)
            if Library.Unloaded then
                return
            end

            if
                KeyPicker.Mode == "Always"
                or KeyPicker.Value == "Unknown"
                or KeyPicker.Value == "None"
                or Picking
                or UserInputService:GetFocusedTextBox()
            then
                return
            end

            local Key = KeyPicker.Value
            local HoldingModifiers = AreModifiersHeld(KeyPicker.Modifiers)
            local HoldingKey = false

            if
                Key
                and HoldingModifiers == true
                and (
                    SpecialKeysInput[Input.UserInputType] == Key
                    or (Input.UserInputType == Enum.UserInputType.Keyboard and Input.KeyCode.Name == Key)
                )
            then
                HoldingKey = true
            end

            if KeyPicker.Mode == "Toggle" then
                if HoldingKey then
                    KeyPicker.Toggled = not KeyPicker.Toggled
                    KeyPicker:DoClick()
                end
            elseif KeyPicker.Mode == "Press" then
                if HoldingKey then
                    KeyPicker:DoClick()
                end
            end

            KeyPicker:Update()
        end))

        Library:GiveSignal(UserInputService.InputEnded:Connect(function()
            if Library.Unloaded then
                return
            end

            if
                KeyPicker.Value == "Unknown"
                or KeyPicker.Value == "None"
                or Picking
                or UserInputService:GetFocusedTextBox()
            then
                return
            end

            KeyPicker:Update()
        end))

        KeyPicker:Update()

        if ParentObj.Addons then
            table.insert(ParentObj.Addons, KeyPicker)
        end

        KeyPicker.Default = KeyPicker.Value
        KeyPicker.DefaultModifiers = table.clone(KeyPicker.Modifiers or {})

        Options[Idx] = KeyPicker

        return self
    end

    local HueSequenceTable = {}
    for Hue = 0, 1, 0.1 do
        table.insert(HueSequenceTable, ColorSequenceKeypoint.new(Hue, Color3.fromHSV(Hue, 1, 1)))
    end
    function Funcs:AddColorPicker(Idx, Info)
        Info = Library:Validate(Info, Templates.ColorPicker)

        local ParentObj = self
        local ToggleLabel = ParentObj.TextLabel

        local ColorPicker = {
            Value = Info.Default,

            Transparency = Info.Transparency or 0,
            Title = Info.Title,

            Callback = Info.Callback,
            Changed = Info.Changed,

            Type = "ColorPicker",
        }
        ColorPicker.Hue, ColorPicker.Sat, ColorPicker.Vib = ColorPicker.Value:ToHSV()

        local Holder = New("TextButton", {
            BackgroundColor3 = ColorPicker.Value,
            Size = UDim2.fromOffset(18, 18),
            Text = "",
            Parent = ToggleLabel,
        })

        local HolderStroke = New("UIStroke", {
            Color = Library:GetDarkerColor(ColorPicker.Value),
            Parent = Holder,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Holder,
            })
        )

        local HolderTransparency = New("ImageLabel", {
            Image = CustomImageManager.GetAsset("TransparencyTexture"),
            ImageTransparency = (1 - ColorPicker.Transparency),
            ScaleType = Enum.ScaleType.Tile,
            Position = UDim2.new(0, -1, 0, -1),
            Size = UDim2.new(1, 2, 1, 2),
            TileSize = UDim2.fromOffset(9, 9),
            Parent = Holder,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = HolderTransparency,
            })
        )

        --// Color Menu \\--
        local ColorMenu = Library:AddContextMenu(
            Holder,
            UDim2.fromOffset(Info.Transparency and 256 or 234, 0),
            function()
                return { 0.5, Holder.AbsoluteSize.Y + 1.5 }
            end,
            1
        )
        ColorMenu.List.Padding = UDim.new(0, 8)
        ColorPicker.ColorMenu = ColorMenu

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 6),
            PaddingLeft = UDim.new(0, 6),
            PaddingRight = UDim.new(0, 6),
            PaddingTop = UDim.new(0, 6),
            Parent = ColorMenu.Menu,
        })

        if typeof(ColorPicker.Title) == "string" then
            New("TextLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 8),
                Text = ColorPicker.Title,
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = ColorMenu.Menu,
            })
        end

        local ColorHolder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 200),
            Parent = ColorMenu.Menu,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            Padding = UDim.new(0, 6),
            Parent = ColorHolder,
        })

        --// Sat Map
        local SatVipMap = New("ImageButton", {
            BackgroundColor3 = ColorPicker.Value,
            Image = CustomImageManager.GetAsset("SaturationMap"),
            Size = UDim2.fromOffset(200, 200),
            Parent = ColorHolder,
        })

        local SatVibCursor = New("Frame", {
            AnchorPoint = Vector2.new(0.5, 0.5),
            BackgroundColor3 = "WhiteColor",
            Size = UDim2.fromOffset(6, 6),
            Parent = SatVipMap,
        })
        New("UICorner", {
            CornerRadius = UDim.new(1, 0),
            Parent = SatVibCursor,
        })
        New("UIStroke", {
            Color = "DarkColor",
            Parent = SatVibCursor,
        })

        --// Hue
        local HueSelector = New("TextButton", {
            Size = UDim2.fromOffset(16, 200),
            Text = "",
            Parent = ColorHolder,
        })
        New("UIGradient", {
            Color = ColorSequence.new(HueSequenceTable),
            Rotation = 90,
            Parent = HueSelector,
        })

        local HueCursor = New("Frame", {
            AnchorPoint = Vector2.new(0.5, 0.5),
            BackgroundColor3 = "WhiteColor",
            BorderColor3 = "DarkColor",
            BorderSizePixel = 1,
            Position = UDim2.fromScale(0.5, ColorPicker.Hue),
            Size = UDim2.new(1, 2, 0, 1),
            Parent = HueSelector,
        })

        --// Alpha
        local TransparencySelector, TransparencyColor, TransparencyCursor
        if Info.Transparency then
            TransparencySelector = New("ImageButton", {
                Image = CustomImageManager.GetAsset("TransparencyTexture"),
                ScaleType = Enum.ScaleType.Tile,
                Size = UDim2.fromOffset(16, 200),
                TileSize = UDim2.fromOffset(8, 8),
                Parent = ColorHolder,
            })

            TransparencyColor = New("Frame", {
                BackgroundColor3 = ColorPicker.Value,
                Size = UDim2.fromScale(1, 1),
                Parent = TransparencySelector,
            })
            New("UIGradient", {
                Rotation = 90,
                Transparency = NumberSequence.new({
                    NumberSequenceKeypoint.new(0, 0),
                    NumberSequenceKeypoint.new(1, 1),
                }),
                Parent = TransparencyColor,
            })

            TransparencyCursor = New("Frame", {
                AnchorPoint = Vector2.new(0.5, 0.5),
                BackgroundColor3 = "WhiteColor",
                BorderColor3 = "DarkColor",
                BorderSizePixel = 1,
                Position = UDim2.fromScale(0.5, ColorPicker.Transparency),
                Size = UDim2.new(1, 2, 0, 1),
                Parent = TransparencySelector,
            })
        end

        local InfoHolder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 20),
            Parent = ColorMenu.Menu,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalFlex = Enum.UIFlexAlignment.Fill,
            Padding = UDim.new(0, 8),
            Parent = InfoHolder,
        })

        local HueBox = New("TextBox", {
            BackgroundColor3 = "MainColor",
            ClearTextOnFocus = false,
            Size = UDim2.fromScale(1, 1),
            Text = "#??????",
            TextSize = 14,
            Parent = InfoHolder,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = HueBox,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = HueBox,
            })
        )

        local RgbBox = New("TextBox", {
            BackgroundColor3 = "MainColor",
            ClearTextOnFocus = false,
            Size = UDim2.fromScale(1, 1),
            Text = "?, ?, ?",
            TextSize = 14,
            Parent = InfoHolder,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = RgbBox,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = RgbBox,
            })
        )

        --// Context Menu \\--
        local ContextMenu = Library:AddContextMenu(Holder, UDim2.fromOffset(93, 0), function()
            return { Holder.AbsoluteSize.X + 1.5, 0.5 }
        end, 1)
        ColorPicker.ContextMenu = ContextMenu
        ContextMenu.List.Padding = UDim.new(0, 6)
        do
            local function CreateButton(Text, Func)
                local Button = New("TextButton", {
                    BackgroundTransparency = 1,
                    Size = UDim2.new(1, 0, 0, 21),
                    Text = Text,
                    TextSize = 14,
                    Parent = ContextMenu.Menu,
                })

                Button.MouseButton1Click:Connect(function()
                    Library:SafeCallback(Func)
                    ContextMenu:Close()
                end)
            end

            CreateButton("Copy color", function()
                Library.CopiedColor = { ColorPicker.Value, ColorPicker.Transparency }
            end)

            ColorPicker.SetValueRGB = function(...) end --// make luau lsp shut up
            CreateButton("Paste color", function()
                ColorPicker:SetValueRGB(Library.CopiedColor[1], Library.CopiedColor[2])
            end)

            if setclipboard then
                CreateButton("Copy Hex", function()
                    setclipboard(tostring(ColorPicker.Value:ToHex()))
                end)

                CreateButton("Copy RGB", function()
                    setclipboard(table.concat({
                        math.floor(ColorPicker.Value.R * 255),
                        math.floor(ColorPicker.Value.G * 255),
                        math.floor(ColorPicker.Value.B * 255),
                    }, ", "))
                end)
            end
        end

        --// End \\--
        function ColorPicker:SetHSVFromRGB(Color)
            ColorPicker.Hue, ColorPicker.Sat, ColorPicker.Vib = Color:ToHSV()
        end

        function ColorPicker:Display()
            if Library.Unloaded then
                return
            end

            ColorPicker.Value = Color3.fromHSV(ColorPicker.Hue, ColorPicker.Sat, ColorPicker.Vib)

            Holder.BackgroundColor3 = ColorPicker.Value
            HolderStroke.Color = Library:GetDarkerColor(ColorPicker.Value)
            HolderTransparency.ImageTransparency = (1 - ColorPicker.Transparency)

            SatVipMap.BackgroundColor3 = Color3.fromHSV(ColorPicker.Hue, 1, 1)
            if TransparencyColor then
                TransparencyColor.BackgroundColor3 = ColorPicker.Value
            end

            SatVibCursor.Position = UDim2.fromScale(ColorPicker.Sat, 1 - ColorPicker.Vib)
            HueCursor.Position = UDim2.fromScale(0.5, ColorPicker.Hue)
            if TransparencyCursor then
                TransparencyCursor.Position = UDim2.fromScale(0.5, ColorPicker.Transparency)
            end

            HueBox.Text = "#" .. ColorPicker.Value:ToHex()
            RgbBox.Text = table.concat({
                math.floor(ColorPicker.Value.R * 255),
                math.floor(ColorPicker.Value.G * 255),
                math.floor(ColorPicker.Value.B * 255),
            }, ", ")
        end

        function ColorPicker:Update()
            ColorPicker:Display()

            Library:SafeCallback(ColorPicker.Callback, ColorPicker.Value)
            Library:SafeCallback(ColorPicker.Changed, ColorPicker.Value)
        end

        function ColorPicker:OnChanged(Func)
            ColorPicker.Changed = Func
        end

        function ColorPicker:SetValue(HSV, Transparency)
            if typeof(HSV) == "Color3" then
                ColorPicker:SetValueRGB(HSV, Transparency)
                return
            end

            local Color = Color3.fromHSV(HSV[1], HSV[2], HSV[3])
            ColorPicker.Transparency = Info.Transparency and Transparency or 0
            ColorPicker:SetHSVFromRGB(Color)
            ColorPicker:Update()
        end

        function ColorPicker:SetValueRGB(Color, Transparency)
            ColorPicker.Transparency = Info.Transparency and Transparency or 0
            ColorPicker:SetHSVFromRGB(Color)
            ColorPicker:Update()
        end

        Holder.MouseButton1Click:Connect(ColorMenu.Toggle)
        Holder.MouseButton2Click:Connect(ContextMenu.Toggle)

        SatVipMap.InputBegan:Connect(function(Input: InputObject)
            while IsDragInput(Input) do
                local MinX = SatVipMap.AbsolutePosition.X
                local MaxX = MinX + SatVipMap.AbsoluteSize.X
                local LocationX = math.clamp(Mouse.X, MinX, MaxX)

                local MinY = SatVipMap.AbsolutePosition.Y
                local MaxY = MinY + SatVipMap.AbsoluteSize.Y
                local LocationY = math.clamp(Mouse.Y, MinY, MaxY)

                local OldSat = ColorPicker.Sat
                local OldVib = ColorPicker.Vib
                ColorPicker.Sat = (LocationX - MinX) / (MaxX - MinX)
                ColorPicker.Vib = 1 - ((LocationY - MinY) / (MaxY - MinY))

                if ColorPicker.Sat ~= OldSat or ColorPicker.Vib ~= OldVib then
                    ColorPicker:Update()
                end

                RunService.RenderStepped:Wait()
            end
        end)
        HueSelector.InputBegan:Connect(function(Input: InputObject)
            while IsDragInput(Input) do
                local Min = HueSelector.AbsolutePosition.Y
                local Max = Min + HueSelector.AbsoluteSize.Y
                local Location = math.clamp(Mouse.Y, Min, Max)

                local OldHue = ColorPicker.Hue
                ColorPicker.Hue = (Location - Min) / (Max - Min)

                if ColorPicker.Hue ~= OldHue then
                    ColorPicker:Update()
                end

                RunService.RenderStepped:Wait()
            end
        end)
        if TransparencySelector then
            TransparencySelector.InputBegan:Connect(function(Input: InputObject)
                while IsDragInput(Input) do
                    local Min = TransparencySelector.AbsolutePosition.Y
                    local Max = TransparencySelector.AbsolutePosition.Y + TransparencySelector.AbsoluteSize.Y
                    local Location = math.clamp(Mouse.Y, Min, Max)

                    local OldTransparency = ColorPicker.Transparency
                    ColorPicker.Transparency = (Location - Min) / (Max - Min)

                    if ColorPicker.Transparency ~= OldTransparency then
                        ColorPicker:Update()
                    end

                    RunService.RenderStepped:Wait()
                end
            end)
        end

        HueBox.FocusLost:Connect(function(Enter)
            if not Enter then
                return
            end

            local Success, Color = pcall(Color3.fromHex, HueBox.Text)
            if Success and typeof(Color) == "Color3" then
                ColorPicker.Hue, ColorPicker.Sat, ColorPicker.Vib = Color:ToHSV()
            end

            ColorPicker:Update()
        end)
        RgbBox.FocusLost:Connect(function(Enter)
            if not Enter then
                return
            end

            local R, G, B = RgbBox.Text:match("(%d+),%s*(%d+),%s*(%d+)")
            if R and G and B then
                ColorPicker:SetHSVFromRGB(Color3.fromRGB(R, G, B))
            end

            ColorPicker:Update()
        end)

        ColorPicker:Display()

        if ParentObj.Addons then
            table.insert(ParentObj.Addons, ColorPicker)
        end

        ColorPicker.Default = ColorPicker.Value

        Options[Idx] = ColorPicker

        return self
    end

    BaseAddons.__index = Funcs
    BaseAddons.__namecall = function(_, Key, ...)
        return Funcs[Key](...)
    end
end

local BaseGroupbox = {}
do
    local Funcs = {}

    function Funcs:AddDivider(...)
        local Params = select(1, ...)
        local Text
        local MarginTop = 0
        local MarginBottom = 0

        if typeof(Params) == "table" then
            Text = Params.Text
            MarginTop = Params.MarginTop or Params.Margin or 0
            MarginBottom = Params.MarginBottom or Params.Margin or 0
        elseif typeof(Params) == "string" then
            Text = Params
        end

        local Groupbox = self
        local Container = Groupbox.Container

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 6 + MarginTop + MarginBottom),
            Parent = Container,
        })

        local InnerHolder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 1, 0),
            Parent = Holder,
        })

        New("UIPadding", {
            PaddingTop = UDim.new(0, MarginTop),
            PaddingBottom = UDim.new(0, MarginBottom),
            Parent = Holder,
        })

        if Text then
            local TextLabel = New("TextLabel", {
                AutomaticSize = Enum.AutomaticSize.X,
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 0),
                Text = Text,
                TextSize = 14,
                TextTransparency = 0.5,
                TextXAlignment = Enum.TextXAlignment.Center,
                Parent = InnerHolder,
            })

            local X, _ = Library:GetTextBounds(Text, TextLabel.FontFace, TextLabel.TextSize, TextLabel.AbsoluteSize.X)
            local SizeX = X // 2 + 10

            New("Frame", {
                AnchorPoint = Vector2.new(0, 0.5),
                BackgroundColor3 = "MainColor",
                BorderColor3 = "OutlineColor",
                BorderSizePixel = 1,
                Position = UDim2.fromScale(0, 0.5),
                Size = UDim2.new(0.5, -SizeX, 0, 2),
                Parent = InnerHolder,
            })
            New("Frame", {
                AnchorPoint = Vector2.new(1, 0.5),
                BackgroundColor3 = "MainColor",
                BorderColor3 = "OutlineColor",
                BorderSizePixel = 1,
                Position = UDim2.fromScale(1, 0.5),
                Size = UDim2.new(0.5, -SizeX, 0, 2),
                Parent = InnerHolder,
            })
        else
            New("Frame", {
                AnchorPoint = Vector2.new(0, 0.5),
                BackgroundColor3 = "MainColor",
                BorderColor3 = "OutlineColor",
                BorderSizePixel = 1,
                Position = UDim2.fromScale(0, 0.5),
                Size = UDim2.new(1, 0, 0, 2),
                Parent = InnerHolder,
            })
        end

        Groupbox:Resize()

        local Divider = {
            Holder = Holder,
            Text = Text,
            MarginTop = MarginTop,
            MarginBottom = MarginBottom,
            Type = "Divider",
        }

        table.insert(Groupbox.Elements, Divider)
        return Divider
    end

    function Funcs:AddLabel(...)
        local Data = {}
        local Addons = {}

        local First = select(1, ...)
        local Second = select(2, ...)

        if typeof(First) == "table" or typeof(Second) == "table" then
            local Params = typeof(First) == "table" and First or Second

            Data.Text = Params.Text or ""
            Data.DoesWrap = Params.DoesWrap or false
            Data.Size = Params.Size or 14
            Data.Visible = Params.Visible or true
            Data.Idx = typeof(Second) == "table" and First or nil
        else
            Data.Text = First or ""
            Data.DoesWrap = Second or false
            Data.Size = 14
            Data.Visible = true
            Data.Idx = select(3, ...) or nil
        end

        local Groupbox = self
        local Container = Groupbox.Container

        local Label = {
            Text = Data.Text,
            DoesWrap = Data.DoesWrap,

            Addons = Addons,

            Visible = Data.Visible,
            Type = "Label",
        }

        local TextLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 18),
            Text = Label.Text,
            TextSize = Data.Size,
            TextWrapped = Label.DoesWrap,
            TextXAlignment = Groupbox.IsKeyTab and Enum.TextXAlignment.Center or Enum.TextXAlignment.Left,
            Parent = Container,
        })

        function Label:SetVisible(Visible: boolean)
            Label.Visible = Visible

            TextLabel.Visible = Label.Visible
            Groupbox:Resize()
        end

        function Label:SetText(Text: string)
            Label.Text = Text
            TextLabel.Text = Text

            if Label.DoesWrap then
                local _, Y =
                    Library:GetTextBounds(Label.Text, TextLabel.FontFace, TextLabel.TextSize, TextLabel.AbsoluteSize.X)
                TextLabel.Size = UDim2.new(1, 0, 0, Y + 4)
            end

            Groupbox:Resize()
        end

        if Label.DoesWrap then
            local _, Y =
                Library:GetTextBounds(Label.Text, TextLabel.FontFace, TextLabel.TextSize, TextLabel.AbsoluteSize.X)
            TextLabel.Size = UDim2.new(1, 0, 0, Y + 4)

            local Last = TextLabel.AbsoluteSize
            TextLabel:GetPropertyChangedSignal("AbsoluteSize"):Connect(function()
                if TextLabel.AbsoluteSize == Last then
                    return
                end

                local _, Y =
                    Library:GetTextBounds(Label.Text, TextLabel.FontFace, TextLabel.TextSize, TextLabel.AbsoluteSize.X)
                TextLabel.Size = UDim2.new(1, 0, 0, Y + 4)

                Last = TextLabel.AbsoluteSize
                Groupbox:Resize()
            end)
        else
            New("UIListLayout", {
                FillDirection = Enum.FillDirection.Horizontal,
                HorizontalAlignment = Enum.HorizontalAlignment.Right,
                Padding = UDim.new(0, 6),
                Parent = TextLabel,
            })
        end

        Groupbox:Resize()

        Label.TextLabel = TextLabel
        Label.Container = Container
        if not Data.DoesWrap then
            setmetatable(Label, BaseAddons)
        end

        Label.Holder = TextLabel
        table.insert(Groupbox.Elements, Label)

        if Data.Idx then
            Labels[Data.Idx] = Label
        else
            table.insert(Labels, Label)
        end

        return Label
    end

    function Funcs:AddButton(...)
        local function GetInfo(...)
            local Info = {}

            local First = select(1, ...)
            local Second = select(2, ...)

            if typeof(First) == "table" or typeof(Second) == "table" then
                local Params = typeof(First) == "table" and First or Second

                Info.Text = Params.Text or ""
                Info.Func = Params.Func or Params.Callback or function() end
                Info.DoubleClick = Params.DoubleClick

                Info.Tooltip = Params.Tooltip
                Info.DisabledTooltip = Params.DisabledTooltip

                Info.Risky = Params.Risky or false
                Info.Disabled = Params.Disabled or false
                Info.Visible = Params.Visible or true
                Info.Idx = typeof(Second) == "table" and First or nil
            else
                Info.Text = First or ""
                Info.Func = Second or function() end
                Info.DoubleClick = false

                Info.Tooltip = nil
                Info.DisabledTooltip = nil

                Info.Risky = false
                Info.Disabled = false
                Info.Visible = true
                Info.Idx = select(3, ...) or nil
            end

            return Info
        end
        local Info = GetInfo(...)

        local Groupbox = self
        local Container = Groupbox.Container

        local Button = {
            Text = Info.Text,
            Func = Info.Func,
            DoubleClick = Info.DoubleClick,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Risky = Info.Risky,
            Disabled = Info.Disabled,
            Visible = Info.Visible,

            Tween = nil,
            Type = "Button",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 21),
            Parent = Container,
        })

        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalFlex = Enum.UIFlexAlignment.Fill,
            Padding = UDim.new(0, 9),
            Parent = Holder,
        })

        local function CreateButton(Button)
            local Base = New("TextButton", {
                Active = not Button.Disabled,
                BackgroundColor3 = Button.Disabled and "BackgroundColor" or "MainColor",
                Size = UDim2.fromScale(1, 1),
                Text = Button.Text,
                TextSize = 14,
                TextTransparency = 0.4,
                Visible = Button.Visible,
                Parent = Holder,
            })
            Library:FitText(Base, 14)
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 3),
                PaddingLeft = UDim.new(0, 6),
                PaddingRight = UDim.new(0, 6),
                PaddingTop = UDim.new(0, 3),
                Parent = Base,
            })

            local Stroke = New("UIStroke", {
                Color = "OutlineColor",
                Transparency = Button.Disabled and 0.5 or 0,
                Parent = Base,
            })

            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                    Parent = Base,
                })
            )

            return Base, Stroke
        end

        local function InitEvents(Button)
            Button.Base.MouseEnter:Connect(function()
                if Button.Disabled then
                    return
                end

                Button.Tween = TweenService:Create(Button.Base, Library.TweenInfo, {
                    TextTransparency = 0,
                })
                Button.Tween:Play()
            end)
            Button.Base.MouseLeave:Connect(function()
                if Button.Disabled then
                    return
                end

                Button.Tween = TweenService:Create(Button.Base, Library.TweenInfo, {
                    TextTransparency = 0.4,
                })
                Button.Tween:Play()
            end)

            Button.Base.MouseButton1Click:Connect(function()
                if Button.Disabled or Button.Locked then
                    return
                end

                if Button.DoubleClick then
                    Button.Locked = true

                    Button.Base.Text = "Are you sure?"
                    Button.Base.TextColor3 = Library.Scheme.AccentColor
                    Library.Registry[Button.Base].TextColor3 = "AccentColor"

                    local Clicked = WaitForEvent(Button.Base.MouseButton1Click, 0.5)

                    Button.Base.Text = Button.Text
                    Button.Base.TextColor3 = Button.Risky and Library.Scheme.RedColor or Library.Scheme.FontColor
                    Library.Registry[Button.Base].TextColor3 = Button.Risky and "RedColor" or "FontColor"

                    if Clicked then
                        Library:SafeCallback(Button.Func)
                    end

                    RunService.RenderStepped:Wait() --// Mouse Button fires without waiting (i hate roblox)
                    Button.Locked = false
                    return
                end

                Library:SafeCallback(Button.Func)
            end)

            -- Controller: A presses it (double-click buttons need A twice within 2 seconds)
            local ConfirmUntil = 0
            Library:SetGamepadAction(Button.Base, {
                Activate = function()
                    if Button.Disabled or Button.Locked then
                        return
                    end
                    if Button.DoubleClick and tick() > ConfirmUntil then
                        ConfirmUntil = tick() + 2
                        Button.Base.Text = "Are you sure?"
                        task.delay(2, function()
                            if tick() >= ConfirmUntil then
                                Button.Base.Text = Button.Text
                            end
                        end)
                        return
                    end
                    ConfirmUntil = 0
                    Button.Base.Text = Button.Text
                    Library:SafeCallback(Button.Func)
                end,
            })
        end

        Button.Base, Button.Stroke = CreateButton(Button)
        InitEvents(Button)

        function Button:AddButton(...)
            local Info = GetInfo(...)

            local SubButton = {
                Text = Info.Text,
                Func = Info.Func,
                DoubleClick = Info.DoubleClick,

                Tooltip = Info.Tooltip,
                DisabledTooltip = Info.DisabledTooltip,
                TooltipTable = nil,

                Risky = Info.Risky,
                Disabled = Info.Disabled,
                Visible = Info.Visible,

                Tween = nil,
                Type = "SubButton",
            }

            Button.SubButton = SubButton
            SubButton.Base, SubButton.Stroke = CreateButton(SubButton)
            InitEvents(SubButton)

            function SubButton:UpdateColors()
                if Library.Unloaded then
                    return
                end

                StopTween(SubButton.Tween)

                SubButton.Base.BackgroundColor3 = SubButton.Disabled and Library.Scheme.BackgroundColor
                    or Library.Scheme.MainColor
                SubButton.Base.TextTransparency = SubButton.Disabled and 0.8 or 0.4
                SubButton.Stroke.Transparency = SubButton.Disabled and 0.5 or 0

                Library.Registry[SubButton.Base].BackgroundColor3 = SubButton.Disabled and "BackgroundColor"
                    or "MainColor"
            end

            function SubButton:SetDisabled(Disabled: boolean)
                SubButton.Disabled = Disabled

                if SubButton.TooltipTable then
                    SubButton.TooltipTable.Disabled = SubButton.Disabled
                end

                SubButton.Base.Active = not SubButton.Disabled
                SubButton:UpdateColors()
            end

            function SubButton:SetVisible(Visible: boolean)
                SubButton.Visible = Visible

                SubButton.Base.Visible = SubButton.Visible
                Groupbox:Resize()
            end

            function SubButton:SetText(Text: string)
                SubButton.Text = Text
                SubButton.Base.Text = Text
            end

            if typeof(SubButton.Tooltip) == "string" or typeof(SubButton.DisabledTooltip) == "string" then
                SubButton.TooltipTable =
                    Library:AddTooltip(SubButton.Tooltip, SubButton.DisabledTooltip, SubButton.Base)
                SubButton.TooltipTable.Disabled = SubButton.Disabled
            end

            if SubButton.Risky then
                SubButton.Base.TextColor3 = Library.Scheme.RedColor
                Library.Registry[SubButton.Base].TextColor3 = "RedColor"
            end

            SubButton:UpdateColors()

            if Info.Idx then
                Buttons[Info.Idx] = SubButton
            else
                table.insert(Buttons, SubButton)
            end

            return SubButton
        end

        function Button:UpdateColors()
            if Library.Unloaded then
                return
            end

            StopTween(Button.Tween)

            Button.Base.BackgroundColor3 = Button.Disabled and Library.Scheme.BackgroundColor
                or Library.Scheme.MainColor
            Button.Base.TextTransparency = Button.Disabled and 0.8 or 0.4
            Button.Stroke.Transparency = Button.Disabled and 0.5 or 0

            Library.Registry[Button.Base].BackgroundColor3 = Button.Disabled and "BackgroundColor" or "MainColor"
        end

        function Button:SetDisabled(Disabled: boolean)
            Button.Disabled = Disabled

            if Button.TooltipTable then
                Button.TooltipTable.Disabled = Button.Disabled
            end

            Button.Base.Active = not Button.Disabled
            Button:UpdateColors()
        end

        function Button:SetVisible(Visible: boolean)
            Button.Visible = Visible

            Holder.Visible = Button.Visible
            Groupbox:Resize()
        end

        function Button:SetText(Text: string)
            Button.Text = Text
            Button.Base.Text = Text
        end

        if typeof(Button.Tooltip) == "string" or typeof(Button.DisabledTooltip) == "string" then
            Button.TooltipTable = Library:AddTooltip(Button.Tooltip, Button.DisabledTooltip, Button.Base)
            Button.TooltipTable.Disabled = Button.Disabled
        end

        if Button.Risky then
            Button.Base.TextColor3 = Library.Scheme.RedColor
            Library.Registry[Button.Base].TextColor3 = "RedColor"
        end

        Button:UpdateColors()
        Groupbox:Resize()

        Button.Holder = Holder
        table.insert(Groupbox.Elements, Button)

        if Info.Idx then
            Buttons[Info.Idx] = Button
        else
            table.insert(Buttons, Button)
        end

        return Button
    end

    function Funcs:AddCheckbox(Idx, Info)
        Info = Library:Validate(Info, Templates.Toggle)

        local Groupbox = self
        local Container = Groupbox.Container

        local Toggle = {
            Text = Info.Text,
            Value = Info.Default,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Callback = Info.Callback,
            Changed = Info.Changed,

            Risky = Info.Risky,
            Disabled = Info.Disabled,
            Visible = Info.Visible,
            Addons = {},

            Variant = "Checkbox",
            Type = "Toggle",
        }

        local Button = New("TextButton", {
            Active = not Toggle.Disabled,
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 18),
            Text = "",
            Visible = Toggle.Visible,
            Parent = Container,
        })

        local Label = New("TextLabel", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(26, 0),
            Size = UDim2.new(1, -26, 1, 0),
            Text = Toggle.Text,
            TextSize = 14,
            TextTransparency = 0.4,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = Button,
        })
        Library:FitText(Label, 14)

        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalAlignment = Enum.HorizontalAlignment.Right,
            Padding = UDim.new(0, 6),
            Parent = Label,
        })

        local Checkbox = New("Frame", {
            BackgroundColor3 = "MainColor",
            Size = UDim2.fromScale(1, 1),
            SizeConstraint = Enum.SizeConstraint.RelativeYY,
            Parent = Button,
        })
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Checkbox,
            })
        )

        local CheckboxStroke = New("UIStroke", {
            Color = "OutlineColor",
            Parent = Checkbox,
        })

        local CheckImage = New("ImageLabel", {
            Image = CheckIcon and CheckIcon.Url or "",
            ImageColor3 = "FontColor",
            ImageRectOffset = CheckIcon and CheckIcon.ImageRectOffset or Vector2.zero,
            ImageRectSize = CheckIcon and CheckIcon.ImageRectSize or Vector2.zero,
            ImageTransparency = 1,
            Position = UDim2.fromOffset(2, 2),
            Size = UDim2.new(1, -4, 1, -4),
            Parent = Checkbox,
        })

        function Toggle:UpdateColors()
            Toggle:Display()
        end

        function Toggle:Display()
            if Library.Unloaded then
                return
            end

            CheckboxStroke.Transparency = Toggle.Disabled and 0.5 or 0

            if Toggle.Disabled then
                Label.TextTransparency = 0.8
                CheckImage.ImageTransparency = Toggle.Value and 0.8 or 1

                Checkbox.BackgroundColor3 = Library.Scheme.BackgroundColor
                Library.Registry[Checkbox].BackgroundColor3 = "BackgroundColor"

                return
            end

            TweenService:Create(Label, Library.TweenInfo, {
                TextTransparency = Toggle.Value and 0 or 0.4,
            }):Play()
            TweenService:Create(CheckImage, Library.TweenInfo, {
                ImageTransparency = Toggle.Value and 0 or 1,
            }):Play()

            Checkbox.BackgroundColor3 = Library.Scheme.MainColor
            Library.Registry[Checkbox].BackgroundColor3 = "MainColor"
        end

        function Toggle:OnChanged(Func)
            Toggle.Changed = Func
        end

        function Toggle:SetValue(Value)
            if Toggle.Disabled then
                return
            end

            Toggle.Value = Value
            Toggle:Display()

            for _, Addon in Toggle.Addons do
                if Addon.Type == "KeyPicker" and Addon.SyncToggleState then
                    Addon.Toggled = Toggle.Value
                    Addon:Update()
                end
            end

            Library:UpdateDependencyBoxes()
            Library:SafeCallback(Toggle.Callback, Toggle.Value)
            Library:SafeCallback(Toggle.Changed, Toggle.Value)
        end

        function Toggle:SetDisabled(Disabled: boolean)
            Toggle.Disabled = Disabled

            if Toggle.TooltipTable then
                Toggle.TooltipTable.Disabled = Toggle.Disabled
            end

            for _, Addon in Toggle.Addons do
                if Addon.Type == "KeyPicker" and Addon.SyncToggleState then
                    Addon:Update()
                end
            end

            Button.Active = not Toggle.Disabled
            Toggle:Display()
        end

        function Toggle:SetVisible(Visible: boolean)
            Toggle.Visible = Visible

            Button.Visible = Toggle.Visible
            Groupbox:Resize()
        end

        function Toggle:SetText(Text: string)
            Toggle.Text = Text
            Label.Text = Text
        end

        Button.MouseButton1Click:Connect(function()
            if Toggle.Disabled then
                return
            end

            Toggle:SetValue(not Toggle.Value)
        end)
        Library:SetGamepadAction(Button, {
            Activate = function()
                if not Toggle.Disabled then
                    Toggle:SetValue(not Toggle.Value)
                end
            end,
        })

        if typeof(Toggle.Tooltip) == "string" or typeof(Toggle.DisabledTooltip) == "string" then
            Toggle.TooltipTable = Library:AddTooltip(Toggle.Tooltip, Toggle.DisabledTooltip, Button)
            Toggle.TooltipTable.Disabled = Toggle.Disabled
        end

        if Toggle.Risky then
            Label.TextColor3 = Library.Scheme.RedColor
            Library.Registry[Label].TextColor3 = "RedColor"
        end

        Toggle:Display()
        Groupbox:Resize()

        Toggle.TextLabel = Label
        Toggle.Container = Container
        setmetatable(Toggle, BaseAddons)

        Toggle.Holder = Button
        table.insert(Groupbox.Elements, Toggle)

        Toggle.Default = Toggle.Value

        Toggles[Idx] = Toggle

        return Toggle
    end

    function Funcs:AddToggle(Idx, Info)
        if Library.ForceCheckbox then
            return Funcs.AddCheckbox(self, Idx, Info)
        end

        Info = Library:Validate(Info, Templates.Toggle)

        local Groupbox = self
        local Container = Groupbox.Container

        local Toggle = {
            Text = Info.Text,
            Value = Info.Default,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Callback = Info.Callback,
            Changed = Info.Changed,

            Risky = Info.Risky,
            Disabled = Info.Disabled,
            Visible = Info.Visible,
            Addons = {},

            Variant = "Switch",
            Type = "Toggle",
        }

        local Button = New("TextButton", {
            Active = not Toggle.Disabled,
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 18),
            Text = "",
            Visible = Toggle.Visible,
            Parent = Container,
        })

        local Label = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, -58, 1, 0),
            Text = Toggle.Text,
            TextSize = 14,
            TextTransparency = 0.4,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = Button,
        })
        Library:FitText(Label, 14)

        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalAlignment = Enum.HorizontalAlignment.Right,
            Padding = UDim.new(0, 6),
            Parent = Label,
        })

        local Switch = New("Frame", {
            AnchorPoint = Vector2.new(1, 0),
            BackgroundColor3 = "MainColor",
            Position = UDim2.fromScale(1, 0),
            Size = UDim2.fromOffset(32, 18),
            Parent = Button,
        })

--// PC-only Notch pill
local NotchToggle = nil
local InNotch = Library.NotchPillSelections[tostring(Idx)] == true

local NotchPill = New("TextButton", {
    AnchorPoint = Vector2.new(1, 0),
    BackgroundColor3 = Color3.fromRGB(55, 55, 55),
    Position = UDim2.new(1, -38, 0, 4),
    Size = UDim2.fromOffset(14, 10),
    Text = "",
    Visible = UserInputService.MouseEnabled
        and not UserInputService.TouchEnabled,
    ZIndex = Button.ZIndex + 2,
    Parent = Button,
})

New("UICorner", {
    CornerRadius = UDim.new(1, 0),
    Parent = NotchPill,
})

local NotchPillStroke = New("UIStroke", {
    Color = Library.Scheme.OutlineColor,
    Thickness = 1,
    Parent = NotchPill,
})

local function UpdateNotchPill()
    local Color = InNotch
        and Color3.fromRGB(40, 200, 100)
        or Color3.fromRGB(55, 55, 55)

    NotchPill.BackgroundColor3 = Color
    NotchPillStroke.Color = InNotch
        and Color
        or Library.Scheme.OutlineColor
end

-- Auto-add to the notch on startup if previously saved as selected
if InNotch then
    task.defer(function()
        local Notch = Library.Notch
        if Notch then
            NotchToggle = Notch:AddLinkedToggle(Idx)
            NotchToggle.Button.Visible = true
        end
    end)
end

UpdateNotchPill()

NotchPill.MouseButton1Click:Connect(function()
    if not (UserInputService.MouseEnabled
        and not UserInputService.TouchEnabled) then
        return
    end

    local Notch = Library.Notch
    if not Notch then
        warn("Create the Notch before selecting toggles.")
        return
    end

    InNotch = not InNotch

    if not NotchToggle then
        NotchToggle = Notch:AddLinkedToggle(Idx)
    end
    NotchToggle.Button.Visible = InNotch

    Library.NotchPillSelections[tostring(Idx)] = InNotch
    SaveNotchPills()

    UpdateNotchPill()
end)

        New("UICorner", {
            CornerRadius = UDim.new(1, 0),
            Parent = Switch,
        })
        New("UIPadding", {
            PaddingBottom = UDim.new(0, 2),
            PaddingLeft = UDim.new(0, 2),
            PaddingRight = UDim.new(0, 2),
            PaddingTop = UDim.new(0, 2),
            Parent = Switch,
        })
        local SwitchStroke = New("UIStroke", {
            Color = "OutlineColor",
            Parent = Switch,
        })

        local Ball = New("Frame", {
            BackgroundColor3 = "FontColor",
            Size = UDim2.fromScale(1, 1),
            SizeConstraint = Enum.SizeConstraint.RelativeYY,
            Parent = Switch,
        })
        New("UICorner", {
            CornerRadius = UDim.new(1, 0),
            Parent = Ball,
        })

        function Toggle:UpdateColors()
            Toggle:Display()
        end

        function Toggle:Display()
            if Library.Unloaded then
                return
            end

            local Offset = Toggle.Value and 1 or 0

            Switch.BackgroundTransparency = Toggle.Disabled and 0.75 or 0
            SwitchStroke.Transparency = Toggle.Disabled and 0.75 or 0

            Switch.BackgroundColor3 = Toggle.Value and Library.Scheme.AccentColor or Library.Scheme.MainColor
            SwitchStroke.Color = Toggle.Value and Library.Scheme.AccentColor or Library.Scheme.OutlineColor

            if Library.Registry[Switch] then
    Library.Registry[Switch].BackgroundColor3 = Toggle.Value and "AccentColor" or "MainColor"
end
            if Library.Registry[SwitchStroke] then
    Library.Registry[SwitchStroke].Color = Toggle.Value and "AccentColor" or "OutlineColor"
end

            if Toggle.Disabled then
                Label.TextTransparency = 0.8
                Ball.AnchorPoint = Vector2.new(Offset, 0)
                Ball.Position = UDim2.fromScale(Offset, 0)

Ball.BackgroundColor3 = Library:GetDarkerColor(Library.Scheme.FontColor)

Library.Registry[Ball] = Library.Registry[Ball] or {}
Library.Registry[Ball].BackgroundColor3 = function()
    return Library:GetDarkerColor(Library.Scheme.FontColor)
end

                return
            end

TweenService:Create(Label, Library.TweenInfo, {
    TextTransparency = Toggle.Value and 0 or 0.4,
}):Play()
Ball.AnchorPoint = Vector2.new(Offset, 0)
Ball.Position = UDim2.fromScale(Offset, 0)

Ball.BackgroundColor3 = Library.Scheme.FontColor

Library.Registry[Ball] = Library.Registry[Ball] or {}
Library.Registry[Ball].BackgroundColor3 = "FontColor"
        end

        function Toggle:OnChanged(Func)
            Toggle.Changed = Func
        end

        function Toggle:SetValue(Value)
            if Toggle.Disabled then
                return
            end

            Toggle.Value = Value
            Toggle:Display()

            for _, Addon in Toggle.Addons do
                if Addon.Type == "KeyPicker" and Addon.SyncToggleState then
                    Addon.Toggled = Toggle.Value
                    Addon:Update()
                end
            end

            Library:UpdateDependencyBoxes()
            Library:SafeCallback(Toggle.Callback, Toggle.Value)
            Library:SafeCallback(Toggle.Changed, Toggle.Value)
        end

        function Toggle:SetDisabled(Disabled: boolean)
            Toggle.Disabled = Disabled

            if Toggle.TooltipTable then
                Toggle.TooltipTable.Disabled = Toggle.Disabled
            end

            for _, Addon in Toggle.Addons do
                if Addon.Type == "KeyPicker" and Addon.SyncToggleState then
                    Addon:Update()
                end
            end

            Button.Active = not Toggle.Disabled
            Toggle:Display()
        end

        function Toggle:SetVisible(Visible: boolean)
            Toggle.Visible = Visible

            Button.Visible = Toggle.Visible
            Groupbox:Resize()
        end

        function Toggle:SetText(Text: string)
            Toggle.Text = Text
            Label.Text = Text
        end

        Button.MouseButton1Click:Connect(function()
            if Toggle.Disabled then
                return
            end

            Toggle:SetValue(not Toggle.Value)
        end)
        Library:SetGamepadAction(Button, {
            Activate = function()
                if not Toggle.Disabled then
                    Toggle:SetValue(not Toggle.Value)
                end
            end,
        })

        if typeof(Toggle.Tooltip) == "string" or typeof(Toggle.DisabledTooltip) == "string" then
            Toggle.TooltipTable = Library:AddTooltip(Toggle.Tooltip, Toggle.DisabledTooltip, Button)
            Toggle.TooltipTable.Disabled = Toggle.Disabled
        end

        if Toggle.Risky then
            Label.TextColor3 = Library.Scheme.RedColor
            Library.Registry[Label].TextColor3 = "RedColor"
        end

        Toggle:Display()
        Groupbox:Resize()

        Toggle.TextLabel = Label
        Toggle.Container = Container
        setmetatable(Toggle, BaseAddons)

        Toggle.Holder = Button
        table.insert(Groupbox.Elements, Toggle)

        Toggle.Default = Toggle.Value

        Toggles[Idx] = Toggle

        return Toggle
    end

    function Funcs:AddInput(Idx, Info)
        if typeof(Info) == "table" and (typeof(Info.VerifyValue) == "function" and Info.Finished ~= true) then
            Info.Finished = true
        end

        Info = Library:Validate(Info, Templates.Input)

        local Groupbox = self
        local Container = Groupbox.Container

        local Input = {
            Text = Info.Text,
            Value = Info.Default,

            Finished = Info.Finished,
            Numeric = Info.Numeric,
            ClearTextOnFocus = Info.ClearTextOnFocus,
            ClearTextOnBlur = Info.ClearTextOnBlur,
            Placeholder = Info.Placeholder,
            AllowEmpty = Info.AllowEmpty,
            EmptyReset = Info.EmptyReset,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Callback = Info.Callback,
            Changed = Info.Changed,
            VerifyValue = Info.VerifyValue,

            Disabled = Info.Disabled,
            Visible = Info.Visible,

            Type = "Input",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 39),
            Visible = Input.Visible,
            Parent = Container,
        })

        local Label = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 14),
            Text = Input.Text,
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = Holder,
        })

        local Box = New("TextBox", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            ClearTextOnFocus = not Input.Disabled and Input.ClearTextOnFocus,
            PlaceholderText = Input.Placeholder,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 21),
            Text = Input.Value,
            TextEditable = not Input.Disabled,
            TextScaled = true,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = Holder,
        })
        Library:SetGamepadAction(Box, {
            Activate = function()
                if not Input.Disabled then
                    Box:CaptureFocus()
                end
            end,
        })

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 3),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 4),
            Parent = Box,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = Box,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Box,
            })
        )

        function Input:UpdateColors()
            if Library.Unloaded then
                return
            end

            Label.TextTransparency = Input.Disabled and 0.8 or 0
            Box.TextTransparency = Input.Disabled and 0.8 or 0
        end

        function Input:OnChanged(Func)
            Input.Changed = Func
        end

        function Input:SetValue(Text)
            if not Input.AllowEmpty and Trim(Text) == "" then
                Text = Input.EmptyReset
            end

            if Info.MaxLength and #Text > Info.MaxLength then
                Text = Text:sub(1, Info.MaxLength)
            end

            if Input.Numeric then
                if #tostring(Text) > 0 and not tonumber(Text) then
                    Text = Input.Value
                end
            end

            if typeof(Info.VerifyValue) == "function" and (Text ~= Input.EmptyReset and Info.VerifyValue(Text) ~= true) then
                Text = Input.EmptyReset
            end

            Input.Value = Text
            Box.Text = Text

            if not Input.Disabled then
                Library:SafeCallback(Input.Callback, Input.Value)
                Library:SafeCallback(Input.Changed, Input.Value)
            end
        end

        function Input:SetDisabled(Disabled: boolean)
            Input.Disabled = Disabled

            if Input.TooltipTable then
                Input.TooltipTable.Disabled = Input.Disabled
            end

            Box.ClearTextOnFocus = not Input.Disabled and Input.ClearTextOnFocus
            Box.TextEditable = not Input.Disabled
            Input:UpdateColors()
        end

        function Input:SetVisible(Visible: boolean)
            Input.Visible = Visible

            Holder.Visible = Input.Visible
            Groupbox:Resize()
        end

        function Input:SetText(Text: string)
            Input.Text = Text
            Label.Text = Text
        end

        if Input.Finished then
            Box.FocusLost:Connect(function(Enter)
                if not Enter then
                    if Input.ClearTextOnBlur then
                        Box.Text = Input.Value
                    end

                    return
                end

                Input:SetValue(Box.Text)
            end)
        else
            Box:GetPropertyChangedSignal("Text"):Connect(function()
                if Box.Text == Input.Value then return end

                Input:SetValue(Box.Text)
            end)
        end

        if typeof(Input.Tooltip) == "string" or typeof(Input.DisabledTooltip) == "string" then
            Input.TooltipTable = Library:AddTooltip(Input.Tooltip, Input.DisabledTooltip, Box)
            Input.TooltipTable.Disabled = Input.Disabled
        end

        Groupbox:Resize()

        Input.Holder = Holder
        table.insert(Groupbox.Elements, Input)

        Input.Default = Input.Value
        if typeof(Info.VerifyValue) == "function" and (Input.Default ~= Input.EmptyReset and Info.VerifyValue(Input.Default) ~= true) then
            Input:SetValue(Input.EmptyReset)
            Input.Default = Input.EmptyReset
        end

        Options[Idx] = Input

        return Input
    end

    function Funcs:AddSlider(Idx, Info)
        Info = Library:Validate(Info, Templates.Slider)

        local Groupbox = self
        local Container = Groupbox.Container

        local Slider = {
            Text = Info.Text,
            Value = Info.Default,

            Min = Info.Min,
            Max = Info.Max,

            Prefix = Info.Prefix,
            Suffix = Info.Suffix,
            Compact = Info.Compact,
            Rounding = Info.Rounding,
            HideMax = Info.HideMax,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Callback = Info.Callback,
            Changed = Info.Changed,

            Disabled = Info.Disabled,
            Visible = Info.Visible,

            Type = "Slider",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Info.Compact and 15 or 33),
            Visible = Slider.Visible,
            Parent = Container,
        })

        local SliderLabel
        if not Info.Compact then
            SliderLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 14),
                Text = Slider.Text,
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = Holder,
            })
        end

        local Bar = New("TextButton", {
            Active = not Slider.Disabled,
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 15),
            Text = "",
            Parent = Holder,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = Bar,
        })

        local DisplayLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = "",
            TextSize = 14,
            ZIndex = 2,
            Parent = Bar,
        })
        New("UIStroke", {
            ApplyStrokeMode = Enum.ApplyStrokeMode.Contextual,
            Color = "DarkColor",
            LineJoinMode = Enum.LineJoinMode.Miter,
            Parent = DisplayLabel,
        })

        local Fill = New("Frame", {
            BackgroundColor3 = "AccentColor",
            Size = UDim2.fromScale(0.5, 1),
            Parent = Bar,
        })

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Bar,
            })
        )

        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                Parent = Fill,
            })
        )

        function Slider:UpdateColors()
            if Library.Unloaded then
                return
            end

            if SliderLabel then
                SliderLabel.TextTransparency = Slider.Disabled and 0.8 or 0
            end
            DisplayLabel.TextTransparency = Slider.Disabled and 0.8 or 0

            Fill.BackgroundColor3 = Slider.Disabled and Library.Scheme.OutlineColor or Library.Scheme.AccentColor
            Library.Registry[Fill].BackgroundColor3 = Slider.Disabled and "OutlineColor" or "AccentColor"
        end

        function Slider:Display()
            if Library.Unloaded then
                return
            end

            local CustomDisplayText = nil
            if Info.FormatDisplayValue then
                CustomDisplayText = Info.FormatDisplayValue(Slider, Slider.Value)
            end

            if CustomDisplayText then
                DisplayLabel.Text = tostring(CustomDisplayText)
            else
                if Info.Compact then
                    DisplayLabel.Text =
                        string.format("%s: %s%s%s", Slider.Text, Slider.Prefix, Slider.Value, Slider.Suffix)
                elseif Info.HideMax then
                    DisplayLabel.Text = string.format("%s%s%s", Slider.Prefix, Slider.Value, Slider.Suffix)
                else
                    DisplayLabel.Text = string.format(
                        "%s%s%s/%s%s%s",
                        Slider.Prefix,
                        Slider.Value,
                        Slider.Suffix,
                        Slider.Prefix,
                        Slider.Max,
                        Slider.Suffix
                    )
                end
            end

            local X = (Slider.Value - Slider.Min) / (Slider.Max - Slider.Min)
            Fill.Size = UDim2.fromScale(X, 1)
        end

        function Slider:OnChanged(Func)
            Slider.Changed = Func
        end

        function Slider:SetMax(Value)
            assert(Value > Slider.Min, "Max value cannot be less than the current min value.")

            Slider:SetValue(math.clamp(Slider.Value, Slider.Min, Value))
            Slider.Max = Value
            Slider:Display()
        end

        function Slider:SetMin(Value)
            assert(Value < Slider.Max, "Min value cannot be greater than the current max value.")

            Slider:SetValue(math.clamp(Slider.Value, Value, Slider.Max))
            Slider.Min = Value
            Slider:Display()
        end

        function Slider:SetValue(Str)
            if Slider.Disabled then
                return
            end

            local Num = tonumber(Str)
            if not Num or Num == Slider.Value then
                return
            end

            Num = math.clamp(Num, Slider.Min, Slider.Max)

            Slider.Value = Num
            Slider:Display()

            Library:SafeCallback(Slider.Callback, Slider.Value)
            Library:SafeCallback(Slider.Changed, Slider.Value)
        end

        function Slider:SetDisabled(Disabled: boolean)
            Slider.Disabled = Disabled

            if Slider.TooltipTable then
                Slider.TooltipTable.Disabled = Slider.Disabled
            end

            Bar.Active = not Slider.Disabled
            Slider:UpdateColors()
        end

        function Slider:SetVisible(Visible: boolean)
            Slider.Visible = Visible

            Holder.Visible = Slider.Visible
            Groupbox:Resize()
        end

        function Slider:SetText(Text: string)
            Slider.Text = Text
            if SliderLabel then
                SliderLabel.Text = Text
                return
            end
            Slider:Display()
        end

        function Slider:SetPrefix(Prefix: string)
            Slider.Prefix = Prefix
            Slider:Display()
        end

        function Slider:SetSuffix(Suffix: string)
            Slider.Suffix = Suffix
            Slider:Display()
        end

        -- Controller: left / right moves the slider (about 2% per press)
        Library:SetGamepadAction(Bar, {
            Adjust = function(Direction)
                if Slider.Disabled then
                    return
                end
                local Step = math.max((Slider.Max - Slider.Min) / 50, 10 ^ -(Slider.Rounding or 0))
                Slider:SetValue(Round(math.clamp(Slider.Value + Step * Direction, Slider.Min, Slider.Max), Slider.Rounding))
            end,
            -- controller cursor: hold A on the bar and move
            SetFromX = function(X)
                if Slider.Disabled then
                    return
                end
                local Scale = math.clamp((X - Bar.AbsolutePosition.X) / Bar.AbsoluteSize.X, 0, 1)
                Slider:SetValue(Round(Slider.Min + (Slider.Max - Slider.Min) * Scale, Slider.Rounding))
            end,
        })

        Bar.InputBegan:Connect(function(Input: InputObject)
            if not IsClickInput(Input) or Slider.Disabled then
                return
            end

            if Library.ActiveTab then
                for _, Side in Library.ActiveTab.Sides do
                    Side.ScrollingEnabled = false
                end
            end

            if Library.ActiveLoading and Library.ActiveLoading.Sidebar then
                Library.ActiveLoading.Sidebar.Container.ScrollingEnabled = false
            end

            while IsDragInput(Input) do
                local Location = Mouse.X
                local Scale = math.clamp((Location - Bar.AbsolutePosition.X) / Bar.AbsoluteSize.X, 0, 1)

                local OldValue = Slider.Value
                Slider.Value = Round(Slider.Min + ((Slider.Max - Slider.Min) * Scale), Slider.Rounding)

                Slider:Display()
                if Slider.Value ~= OldValue then
                    Library:SafeCallback(Slider.Callback, Slider.Value)
                    Library:SafeCallback(Slider.Changed, Slider.Value)
                end

                RunService.RenderStepped:Wait()
            end

            if Library.ActiveTab then
                for _, Side in Library.ActiveTab.Sides do
                    Side.ScrollingEnabled = true
                end
            end

            if Library.ActiveLoading and Library.ActiveLoading.Sidebar then
                Library.ActiveLoading.Sidebar.Container.ScrollingEnabled = true
            end
        end)

        if typeof(Slider.Tooltip) == "string" or typeof(Slider.DisabledTooltip) == "string" then
            Slider.TooltipTable = Library:AddTooltip(Slider.Tooltip, Slider.DisabledTooltip, Bar)
            Slider.TooltipTable.Disabled = Slider.Disabled
        end

        Slider:UpdateColors()
        Slider:Display()
        Groupbox:Resize()

        Slider.Holder = Holder
        table.insert(Groupbox.Elements, Slider)

        Slider.Default = Slider.Value

        Options[Idx] = Slider

        return Slider
    end

    function Funcs:AddDropdown(Idx, Info)
        Info = Library:Validate(Info, Templates.Dropdown)

        local Groupbox = self
        local Container = Groupbox.Container

        if Info.SpecialType == "Player" then
            Info.Values = GetPlayers(Info.ExcludeLocalPlayer)
            Info.AllowNull = true
        elseif Info.SpecialType == "Team" then
            Info.Values = GetTeams()
            Info.AllowNull = true
        end

        local Dropdown = {
            Text = typeof(Info.Text) == "string" and Info.Text or nil,

            Value = Info.Multi and {} or nil,
            Values = Info.Values,
            DisabledValues = Info.DisabledValues,
            ValueImages = Info.ValueImages,

            Multi = Info.Multi,

            SpecialType = Info.SpecialType,
            ExcludeLocalPlayer = Info.ExcludeLocalPlayer,
            EnablePlayerImages = Info.EnablePlayerImages,

            Tooltip = Info.Tooltip,
            DisabledTooltip = Info.DisabledTooltip,
            TooltipTable = nil,

            Callback = Info.Callback,
            Changed = Info.Changed,

            Disabled = Info.Disabled,
            Visible = Info.Visible,

            Type = "Dropdown",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Dropdown.Text and 39 or 21),
            Visible = Dropdown.Visible,
            Parent = Container,
        })

        local Label = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 14),
            Text = Dropdown.Text,
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            Visible = not not Info.Text,
            ZIndex = 3,
            Parent = Holder,
        })

        local DisplayContainer = New("TextButton", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 21),
            Text = "",
            TextTransparency = 1,
            ZIndex = 2,
            Parent = Holder,
        })

        New("UIPadding", {
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 4),
            Parent = DisplayContainer,
        })

        New("UIStroke", {
            Color = "OutlineColor",
            Parent = DisplayContainer,
        })

        if Library.CornerRadiusDropdown == true then
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                    Parent = DisplayContainer,
                })
            )
        end

        local DisplayImage = New("ImageLabel", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(-4, 3),
            Size = UDim2.fromOffset(16, 16),
            Image = "",
            ImageTransparency = 1,
            ZIndex = 2,
            Parent = DisplayContainer,
        })

        local DisplayButton = New("TextButton", {
            Active = not Dropdown.Disabled,
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 21),
            Text = "---",
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = 2,
            Parent = DisplayContainer,
        })

        -- Dropdowns cant currently use corner radius since the button is supposed to be connected with the menu
        -- This can be done properly without some random frames and overlaying textlabel over the button after Roblox adds UICorner with specific corner radiuses

        local ArrowImage = New("ImageLabel", {
            AnchorPoint = Vector2.new(1, 0.5),
            Image = ArrowIcon and ArrowIcon.Url or "",
            ImageColor3 = "FontColor",
            ImageRectOffset = ArrowIcon and ArrowIcon.ImageRectOffset or Vector2.zero,
            ImageRectSize = ArrowIcon and ArrowIcon.ImageRectSize or Vector2.zero,
            ImageTransparency = 0.5,
            Position = UDim2.fromScale(1, 0.5),
            Size = UDim2.fromOffset(16, 16),
            Parent = DisplayContainer,
        })

        local SearchBox
        if Info.Searchable then
            SearchBox = New("TextBox", {
                BackgroundTransparency = 1,
                PlaceholderText = "Search...",
                Position = UDim2.fromOffset(-8, 0),
                Size = UDim2.new(1, -12, 1, 0),
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                Visible = false,
                Parent = DisplayButton,
            })
            New("UIPadding", {
                PaddingLeft = UDim.new(0, 8),
                Parent = SearchBox,
            })
        end

        local GetValueImage = function(Value)
            if not Value then
                return nil
            end

            local ValueImage = nil
            if Dropdown.SpecialType == "Player" and Dropdown.EnablePlayerImages == true then
                if typeof(Value) == "Instance" and Value:IsA("Player") then
                    ValueImage = { Url = string.format("rbxthumb://type=AvatarHeadShot&id=%s&w=48&h=48", tostring(Value.UserId)) }
                end
            else
                if Info.ValueImages and Info.ValueImages[Value] then
                    ValueImage = Library:GetCustomIcon(Info.ValueImages[Value])
                end
            end

            return ValueImage
        end

        local MenuTable = Library:AddContextMenu(
            DisplayContainer,
            function()
                return UDim2.fromOffset((DisplayContainer.AbsoluteSize.X / Library.DPIScale) + 1, 0)
            end,
            function()
                return { 0.5, DisplayContainer.AbsoluteSize.Y + 1.5 }
            end,
            2,
            function(Active: boolean)
                DisplayButton.TextTransparency = (Active and SearchBox) and 1 or 0
                ArrowImage.ImageTransparency = Active and 0 or 0.5
                ArrowImage.Rotation = Active and 180 or 0
                if SearchBox then
                    SearchBox.Text = ""
                    SearchBox.Visible = Active
                end
            end,
            true
        )
        Dropdown.Menu = MenuTable

        function Dropdown:RecalculateListSize(Count)
            local Y = math.clamp((Count or GetTableSize(Dropdown.Values)) * 21, 0, Info.MaxVisibleDropdownItems * 21)

            MenuTable:SetSize(function()
                return UDim2.fromOffset((DisplayContainer.AbsoluteSize.X / Library.DPIScale) + 1, Y)
            end)
        end

        function Dropdown:UpdateColors()
            if Library.Unloaded then
                return
            end

            Label.TextTransparency = Dropdown.Disabled and 0.8 or 0
            DisplayButton.TextTransparency = Dropdown.Disabled and 0.8 or 0
            DisplayImage.ImageTransparency = Dropdown.Disabled and 0.8 or 0
            ArrowImage.ImageTransparency = Dropdown.Disabled and 0.8 or MenuTable.Active and 0 or 0.5
        end

        function Dropdown:Display()
            if Library.Unloaded then
                return
            end

            local Str = ""
            local ValueImage = nil

            if Info.Multi then
                for _, Value in Dropdown.Values do
                    if Dropdown.Value[Value] then
                        if not ValueImage then
                            ValueImage = GetValueImage(Value)
                        end

                        Str = Str
                            .. (Info.FormatDisplayValue and tostring(Info.FormatDisplayValue(Value)) or tostring(Value))
                            .. ", "
                    end
                end

                Str = Str:sub(1, #Str - 2)
            else
                ValueImage = GetValueImage(Dropdown.Value)
                Str = Dropdown.Value and tostring(Dropdown.Value) or ""

                if Str ~= "" and Info.FormatDisplayValue then
                    Str = tostring(Info.FormatDisplayValue(Str))
                end
            end

            if #Str > 25 then
                Str = Str:sub(1, 22) .. "..."
            end

            DisplayButton.Text = (Str == "" and "---" or Str)

            if ValueImage then
                DisplayImage.Image = ValueImage.Url
                DisplayImage.ImageRectOffset = ValueImage.ImageRectOffset or Vector2.zero
                DisplayImage.ImageRectSize = ValueImage.ImageRectSize or Vector2.zero
                DisplayImage.ImageTransparency = 0
            else
                DisplayImage.Image = ""
                DisplayImage.ImageTransparency = 1
            end

            DisplayButton.Size = ValueImage and UDim2.new(1, -8, 0, 21) or UDim2.new(1, 0, 0, 21)
            DisplayButton.Position = ValueImage and UDim2.fromOffset(14, 0) or UDim2.fromOffset(0, 0)
        end

        function Dropdown:OnChanged(Func)
            Dropdown.Changed = Func
        end

        function Dropdown:GetActiveValues()
            if Info.Multi then
                local Table = {}

                for Value, _ in Dropdown.Value do
                    table.insert(Table, Value)
                end

                return Table
            end

            return Dropdown.Value and 1 or 0
        end

        local Buttons = {}
        function Dropdown:BuildDropdownList()
            local Values = Dropdown.Values
            local DisabledValues = Dropdown.DisabledValues

            for Button, _ in Buttons do
                Button.Parent:Destroy()
            end
            table.clear(Buttons)

            local Count = 0
            for _, Value in Values do
                local FormattedValue = tostring(Info.FormatListValue and Info.FormatListValue(Value) or Value)
                if SearchBox and not FormattedValue:lower():match(SearchBox.Text:lower()) then
                    continue
                end

                Count += 1

                local IsDisabled = table.find(DisabledValues, Value)
                local Table = {}
                local ValueImage = GetValueImage(Value)

                local Container = New("Frame", {
                    BackgroundColor3 = "MainColor",
                    BackgroundTransparency = 1,
                    LayoutOrder = IsDisabled and 1 or 0,
                    Size = UDim2.new(1, 0, 0, 21),
                    Parent = MenuTable.Menu,
                })

                local Image = ValueImage and New("ImageLabel", {
                    BackgroundTransparency = 1,
                    Image = ValueImage.Url,
                    ImageRectOffset = ValueImage.ImageRectOffset,
                    ImageRectSize = ValueImage.ImageRectSize,
                    ImageTransparency = 0.5,
                    Size = UDim2.fromOffset(16, 16),
                    Position = UDim2.fromOffset(4, 3),
                    Parent = Container,
                })

                local Button = New("TextButton", {
                    BackgroundTransparency = 1,
                    Size = ValueImage and UDim2.new(1, -18, 0, 21) or UDim2.new(1, 0, 0, 21),
                    Position = ValueImage and UDim2.fromOffset(18, 0) or UDim2.fromOffset(0, 0),
                    Text = FormattedValue,
                    TextSize = 14,
                    TextTransparency = 0.5,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    Parent = Container,
                })
                New("UIPadding", {
                    PaddingLeft = UDim.new(0, 7),
                    PaddingRight = UDim.new(0, 7),
                    Parent = Button,
                })

                local Selected
                if Info.Multi then
                    Selected = Dropdown.Value[Value]
                else
                    Selected = Dropdown.Value == Value
                end

                function Table:UpdateButton()
                    if Info.Multi then
                        Selected = Dropdown.Value[Value]
                    else
                        Selected = Dropdown.Value == Value
                    end

                    Container.BackgroundTransparency = Selected and 0 or 1
                    Button.TextTransparency = IsDisabled and 0.8 or Selected and 0 or 0.5

                    if Image then
                        Image.ImageTransparency = IsDisabled and 0.8 or Selected and 0 or 0.5
                    end
                end

                if not IsDisabled then
                    local function OnItemClick()
                        local Try = not Selected

                        if not (Dropdown:GetActiveValues() == 1 and not Try and not Info.AllowNull) then
                            Selected = Try
                            if Info.Multi then
                                Dropdown.Value[Value] = Selected and true or nil
                            else
                                Dropdown.Value = Selected and Value or nil
                            end

                            for _, OtherButton in Buttons do
                                OtherButton:UpdateButton()
                            end
                        end

                        Table:UpdateButton()
                        Dropdown:Display()

                        Library:UpdateDependencyBoxes()
                        Library:SafeCallback(Dropdown.Callback, Dropdown.Value)
                        Library:SafeCallback(Dropdown.Changed, Dropdown.Value)
                    end
                    Button.MouseButton1Click:Connect(OnItemClick)
                    Library:SetGamepadAction(Button, { Activate = OnItemClick })
                end

                Table:UpdateButton()
                Dropdown:Display()

                Buttons[Button] = Table
            end

            Dropdown:RecalculateListSize(Count)
        end

        function Dropdown:SetValue(Value)
            if Info.Multi then
                local Table = {}

                for Val, Active in Value or {} do
                    if typeof(Active) ~= "boolean" then
                        Table[Active] = true
                    elseif Active and table.find(Dropdown.Values, Val) then
                        Table[Val] = true
                    end
                end

                Dropdown.Value = Table
            else
                if table.find(Dropdown.Values, Value) then
                    Dropdown.Value = Value
                elseif not Value then
                    Dropdown.Value = nil
                end
            end

            Dropdown:Display()
            for _, Button in Buttons do
                Button:UpdateButton()
            end

            if not Dropdown.Disabled then
                Library:UpdateDependencyBoxes()
                Library:SafeCallback(Dropdown.Callback, Dropdown.Value)
                Library:SafeCallback(Dropdown.Changed, Dropdown.Value)
            end
        end

        function Dropdown:SetValues(Values)
            Dropdown.Values = Values
            Dropdown:BuildDropdownList()
        end

        function Dropdown:AddValues(Values)
            if typeof(Values) == "table" then
                for _, val in Values do
                    table.insert(Dropdown.Values, val)
                end
            elseif typeof(Values) == "string" then
                table.insert(Dropdown.Values, Values)
            else
                return
            end

            Dropdown:BuildDropdownList()
        end

        function Dropdown:SetDisabledValues(DisabledValues)
            Dropdown.DisabledValues = DisabledValues
            Dropdown:BuildDropdownList()
        end

        function Dropdown:AddDisabledValues(DisabledValues)
            if typeof(DisabledValues) == "table" then
                for _, val in DisabledValues do
                    table.insert(Dropdown.DisabledValues, val)
                end
            elseif typeof(DisabledValues) == "string" then
                table.insert(Dropdown.DisabledValues, DisabledValues)
            else
                return
            end

            Dropdown:BuildDropdownList()
        end

        function Dropdown:SetValueImages(ValueImages)
            if typeof(ValueImages) ~= "table" then
                return
            end

            Dropdown.ValueImages = ValueImages
            Dropdown:BuildDropdownList()
        end

        function Dropdown:AddValueImages(ValueImages)
            if typeof(ValueImages) ~= "table" then
                return
            end

            for key, val in ValueImages do
                Dropdown.ValueImages[key] = val
            end

            Dropdown:BuildDropdownList()
        end

        function Dropdown:SetDisabled(Disabled: boolean)
            Dropdown.Disabled = Disabled

            if Dropdown.TooltipTable then
                Dropdown.TooltipTable.Disabled = Dropdown.Disabled
            end

            MenuTable:Close()
            DisplayButton.Active = not Dropdown.Disabled
            Dropdown:UpdateColors()
        end

        function Dropdown:SetVisible(Visible: boolean)
            Dropdown.Visible = Visible

            Holder.Visible = Dropdown.Visible
            Groupbox:Resize()
        end

        function Dropdown:SetText(Text: string)
            Dropdown.Text = Text
            Holder.Size = UDim2.new(1, 0, 0, Text and 39 or 21)

            Label.Text = Text and Text or ""
            Label.Visible = not not Text
        end

        local ToggleDropdown = function()
            if Dropdown.Disabled then
                return
            end

            MenuTable:Toggle()
        end

        DisplayContainer.MouseButton1Click:Connect(ToggleDropdown)
        DisplayButton.MouseButton1Click:Connect(ToggleDropdown)
        Library:SetGamepadAction(DisplayButton, { Activate = ToggleDropdown })

        if SearchBox then
            SearchBox:GetPropertyChangedSignal("Text"):Connect(Dropdown.BuildDropdownList)
        end

        local Defaults = {}
        if typeof(Info.Default) == "string" then
            local Index = table.find(Dropdown.Values, Info.Default)
            if Index then
                table.insert(Defaults, Index)
            end
        elseif typeof(Info.Default) == "table" then
            for _, Value in next, Info.Default do
                local Index = table.find(Dropdown.Values, Value)
                if Index then
                    table.insert(Defaults, Index)
                end
            end
        elseif Dropdown.Values[Info.Default] ~= nil then
            table.insert(Defaults, Info.Default)
        end

        if next(Defaults) then
            for i = 1, #Defaults do
                local Index = Defaults[i]
                if Info.Multi then
                    Dropdown.Value[Dropdown.Values[Index]] = true
                else
                    Dropdown.Value = Dropdown.Values[Index]
                end

                if not Info.Multi then
                    break
                end
            end
        end

        if typeof(Dropdown.Tooltip) == "string" or typeof(Dropdown.DisabledTooltip) == "string" then
            Dropdown.TooltipTable = Library:AddTooltip(Dropdown.Tooltip, Dropdown.DisabledTooltip, DisplayContainer)
            Dropdown.TooltipTable.Disabled = Dropdown.Disabled
        end

        Dropdown:UpdateColors()
        Dropdown:Display()
        Dropdown:BuildDropdownList()
        Groupbox:Resize()

        Dropdown.Holder = Holder
        table.insert(Groupbox.Elements, Dropdown)

        Dropdown.Default = Defaults
        Dropdown.DefaultValues = Dropdown.Values

        Options[Idx] = Dropdown

        return Dropdown
    end

    function Funcs:AddViewport(Idx, Info)
        Info = Library:Validate(Info, Templates.Viewport)

        local Groupbox = self
        local Container = Groupbox.Container

        local Dragging, Pinching = false, false
        local LastMousePos, LastPinchDist = nil, 0

        local ViewportObject = Info.Object
        if Info.Clone and typeof(Info.Object) == "Instance" then
            if Info.Object.Archivable then
                ViewportObject = ViewportObject:Clone()
            else
                Info.Object.Archivable = true
                ViewportObject = ViewportObject:Clone()
                Info.Object.Archivable = false
            end
        end

        local Viewport = {
            Object = ViewportObject,
            Camera = if not Info.Camera then Instance.new("Camera") else Info.Camera,
            Interactive = Info.Interactive,
            AutoFocus = Info.AutoFocus,
            Visible = Info.Visible,
            Type = "Viewport",
        }

        assert(
            typeof(Viewport.Object) == "Instance" and (Viewport.Object:IsA("BasePart") or Viewport.Object:IsA("Model")),
            "Instance must be a BasePart or Model."
        )

        assert(
            typeof(Viewport.Camera) == "Instance" and Viewport.Camera:IsA("Camera"),
            "Camera must be a valid Camera instance."
        )

        local function GetModelSize(model)
            if model:IsA("BasePart") then
                return model.Size
            end

            return select(2, model:GetBoundingBox())
        end

        local function FocusCamera()
            local ModelSize = GetModelSize(Viewport.Object)
            local MaxExtent = math.max(ModelSize.X, ModelSize.Y, ModelSize.Z)
            local CameraDistance = MaxExtent * 2
            local ModelPosition = Viewport.Object:GetPivot().Position

            Viewport.Camera.CFrame =
                CFrame.new(ModelPosition + Vector3.new(0, MaxExtent / 2, CameraDistance), ModelPosition)
        end

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Info.Height),
            Visible = Viewport.Visible,
            Parent = Container,
        })

        local Box = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            BorderColor3 = "OutlineColor",
            BorderSizePixel = 1,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.fromScale(1, 1),
            Parent = Holder,
        })

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 3),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 4),
            Parent = Box,
        })

        local ViewportFrame = New("ViewportFrame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Parent = Box,
            CurrentCamera = Viewport.Camera,
            Active = Viewport.Interactive,
        })

        ViewportFrame.MouseEnter:Connect(function()
            if not Viewport.Interactive then
                return
            end

            for _, Side in Groupbox.Tab.Sides do
                Side.ScrollingEnabled = false
            end
        end)

        ViewportFrame.MouseLeave:Connect(function()
            if not Viewport.Interactive then
                return
            end

            for _, Side in Groupbox.Tab.Sides do
                Side.ScrollingEnabled = true
            end
        end)

        ViewportFrame.InputBegan:Connect(function(input)
            if not Viewport.Interactive then
                return
            end

            if input.UserInputType == Enum.UserInputType.MouseButton2 then
                Dragging = true
                LastMousePos = input.Position
            elseif input.UserInputType == Enum.UserInputType.Touch and not Pinching then
                Dragging = true
                LastMousePos = input.Position
            end
        end)

        Library:GiveSignal(UserInputService.InputEnded:Connect(function(input)
            if Library.Unloaded then
                return
            end

            if not Viewport.Interactive then
                return
            end

            if input.UserInputType == Enum.UserInputType.MouseButton2 then
                Dragging = false
            elseif input.UserInputType == Enum.UserInputType.Touch then
                Dragging = false
            end
        end))

        Library:GiveSignal(UserInputService.InputChanged:Connect(function(input)
            if Library.Unloaded then
                return
            end

            if not Viewport.Interactive or not Dragging or Pinching then
                return
            end

            if
                input.UserInputType == Enum.UserInputType.MouseMovement
                or input.UserInputType == Enum.UserInputType.Touch
            then
                local MouseDelta = input.Position - LastMousePos
                LastMousePos = input.Position

                local Position = Viewport.Object:GetPivot().Position
                local Camera = Viewport.Camera

                local RotationY = CFrame.fromAxisAngle(Vector3.new(0, 1, 0), -MouseDelta.X * 0.01)
                Camera.CFrame = CFrame.new(Position) * RotationY * CFrame.new(-Position) * Camera.CFrame

                local RotationX = CFrame.fromAxisAngle(Camera.CFrame.RightVector, -MouseDelta.Y * 0.01)
                local PitchedCFrame = CFrame.new(Position) * RotationX * CFrame.new(-Position) * Camera.CFrame

                if PitchedCFrame.UpVector.Y > 0.1 then
                    Camera.CFrame = PitchedCFrame
                end
            end
        end))

        ViewportFrame.InputChanged:Connect(function(input)
            if not Viewport.Interactive then
                return
            end

            if input.UserInputType == Enum.UserInputType.MouseWheel then
                local ZoomAmount = input.Position.Z * 2
                Viewport.Camera.CFrame += Viewport.Camera.CFrame.LookVector * ZoomAmount
            end
        end)

        Library:GiveSignal(UserInputService.TouchPinch:Connect(function(touchPositions, scale, velocity, state)
            if Library.Unloaded then
                return
            end

            if not Viewport.Interactive or not Library:MouseIsOverFrame(ViewportFrame, touchPositions[1]) then
                return
            end

            if state == Enum.UserInputState.Begin then
                Pinching = true
                Dragging = false
                LastPinchDist = (touchPositions[1] - touchPositions[2]).Magnitude
            elseif state == Enum.UserInputState.Change then
                local currentDist = (touchPositions[1] - touchPositions[2]).Magnitude
                local delta = (currentDist - LastPinchDist) * 0.1
                LastPinchDist = currentDist
                Viewport.Camera.CFrame += Viewport.Camera.CFrame.LookVector * delta
            elseif state == Enum.UserInputState.End or state == Enum.UserInputState.Cancel then
                Pinching = false
            end
        end))

        Viewport.Object.Parent = ViewportFrame
        if Viewport.AutoFocus then
            FocusCamera()
        end

        function Viewport:SetObject(Object: Instance, Clone: boolean?)
            assert(Object, "Object cannot be nil.")

            if Clone then
                Object = Object:Clone()
            end

            if Viewport.Object then
                Viewport.Object:Destroy()
            end

            Viewport.Object = Object
            Viewport.Object.Parent = ViewportFrame

            Groupbox:Resize()
        end

        function Viewport:SetHeight(Height: number)
            assert(Height > 0, "Height must be greater than 0.")

            Holder.Size = UDim2.new(1, 0, 0, Height)
            Groupbox:Resize()
        end

        function Viewport:Focus()
            if not Viewport.Object then
                return
            end

            FocusCamera()
        end

        function Viewport:SetCamera(Camera: Instance)
            assert(
                Camera and typeof(Camera) == "Instance" and Camera:IsA("Camera"),
                "Camera must be a valid Camera instance."
            )

            Viewport.Camera = Camera
            ViewportFrame.CurrentCamera = Camera
        end

        function Viewport:SetInteractive(Interactive: boolean)
            Viewport.Interactive = Interactive
            ViewportFrame.Active = Interactive
        end

        function Viewport:SetVisible(Visible: boolean)
            Viewport.Visible = Visible

            Holder.Visible = Viewport.Visible
            Groupbox:Resize()
        end

        Groupbox:Resize()

        Viewport.Holder = Holder
        table.insert(Groupbox.Elements, Viewport)

        Options[Idx] = Viewport

        return Viewport
    end

    function Funcs:AddImage(Idx, Info)
        Info = Library:Validate(Info, Templates.Image)

        local Groupbox = self
        local Container = Groupbox.Container

        local Image = {
            Image = Info.Image,
            Color = Info.Color,
            RectOffset = Info.RectOffset,
            RectSize = Info.RectSize,
            Height = Info.Height,
            ScaleType = Info.ScaleType,
            Transparency = Info.Transparency,
            BackgroundTransparency = Info.BackgroundTransparency,

            Visible = Info.Visible,
            Type = "Image",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Info.Height),
            Visible = Image.Visible,
            Parent = Container,
        })

        local Box = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            BorderColor3 = "OutlineColor",
            BorderSizePixel = 1,
            BackgroundTransparency = Image.BackgroundTransparency,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.fromScale(1, 1),
            Parent = Holder,
        })

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 3),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 4),
            Parent = Box,
        })

        local ImageProperties = {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Image = Image.Image,
            ImageTransparency = Image.Transparency,
            ImageColor3 = Image.Color,
            ImageRectOffset = Image.RectOffset,
            ImageRectSize = Image.RectSize,
            ScaleType = Image.ScaleType,
            Parent = Box,
        }

        local Icon = Library:GetCustomIcon(ImageProperties.Image)
        assert(Icon, "Image must be a valid Roblox asset or a valid URL or a valid lucide icon.")

        ImageProperties.Image = Icon.Url
        ImageProperties.ImageRectOffset = Icon.ImageRectOffset
        ImageProperties.ImageRectSize = Icon.ImageRectSize

        local ImageLabel = New("ImageLabel", ImageProperties)

        function Image:SetHeight(Height: number)
            assert(Height > 0, "Height must be greater than 0.")

            Image.Height = Height
            Holder.Size = UDim2.new(1, 0, 0, Height)
            Groupbox:Resize()
        end

        function Image:SetImage(NewImage: string)
            assert(typeof(NewImage) == "string", "Image must be a string.")

            local Icon = Library:GetCustomIcon(NewImage)
            assert(Icon, "Image must be a valid Roblox asset or a valid URL or a valid lucide icon.")

            NewImage = Icon.Url
            Image.RectOffset = Icon.ImageRectOffset
            Image.RectSize = Icon.ImageRectSize

            ImageLabel.Image = NewImage
            Image.Image = NewImage
        end

        function Image:SetColor(Color: Color3)
            assert(typeof(Color) == "Color3", "Color must be a Color3 value.")

            ImageLabel.ImageColor3 = Color
            Image.Color = Color
        end

        function Image:SetRectOffset(RectOffset: Vector2)
            assert(typeof(RectOffset) == "Vector2", "RectOffset must be a Vector2 value.")

            ImageLabel.ImageRectOffset = RectOffset
            Image.RectOffset = RectOffset
        end

        function Image:SetRectSize(RectSize: Vector2)
            assert(typeof(RectSize) == "Vector2", "RectSize must be a Vector2 value.")

            ImageLabel.ImageRectSize = RectSize
            Image.RectSize = RectSize
        end

        function Image:SetScaleType(ScaleType: Enum.ScaleType)
            assert(
                typeof(ScaleType) == "EnumItem" and ScaleType:IsA("ScaleType"),
                "ScaleType must be a valid Enum.ScaleType."
            )

            ImageLabel.ScaleType = ScaleType
            Image.ScaleType = ScaleType
        end

        function Image:SetTransparency(Transparency: number)
            assert(typeof(Transparency) == "number", "Transparency must be a number between 0 and 1.")
            assert(Transparency >= 0 and Transparency <= 1, "Transparency must be between 0 and 1.")

            ImageLabel.ImageTransparency = Transparency
            Image.Transparency = Transparency
        end

        function Image:SetVisible(Visible: boolean)
            Image.Visible = Visible

            Holder.Visible = Image.Visible
            Groupbox:Resize()
        end

        Groupbox:Resize()

        Image.Holder = Holder
        table.insert(Groupbox.Elements, Image)

        Options[Idx] = Image

        return Image
    end

    function Funcs:AddVideo(Idx, Info)
        Info = Library:Validate(Info, Templates.Video)

        local Groupbox = self
        local Container = Groupbox.Container

        local Video = {
            Video = Info.Video,
            Looped = Info.Looped,
            Playing = Info.Playing,
            Volume = Info.Volume,
            Height = Info.Height,
            Visible = Info.Visible,

            Type = "Video",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Info.Height),
            Visible = Video.Visible,
            Parent = Container,
        })

        local Box = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = "MainColor",
            BorderColor3 = "OutlineColor",
            BorderSizePixel = 1,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.fromScale(1, 1),
            Parent = Holder,
        })

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 3),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 4),
            Parent = Box,
        })

        local VideoFrameInstance = New("VideoFrame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Video = Video.Video,
            Looped = Video.Looped,
            Volume = Video.Volume,
            Parent = Box,
        })

        VideoFrameInstance.Playing = Video.Playing

        function Video:SetHeight(Height: number)
            assert(Height > 0, "Height must be greater than 0.")

            Video.Height = Height
            Holder.Size = UDim2.new(1, 0, 0, Height)
            Groupbox:Resize()
        end

        function Video:SetVideo(NewVideo: string)
            assert(typeof(NewVideo) == "string", "Video must be a string.")

            VideoFrameInstance.Video = NewVideo
            Video.Video = NewVideo
        end

        function Video:SetLooped(Looped: boolean)
            assert(typeof(Looped) == "boolean", "Looped must be a boolean.")

            VideoFrameInstance.Looped = Looped
            Video.Looped = Looped
        end

        function Video:SetVolume(Volume: number)
            assert(typeof(Volume) == "number", "Volume must be a number between 0 and 10.")

            VideoFrameInstance.Volume = Volume
            Video.Volume = Volume
        end

        function Video:SetPlaying(Playing: boolean)
            assert(typeof(Playing) == "boolean", "Playing must be a boolean.")

            VideoFrameInstance.Playing = Playing
            Video.Playing = Playing
        end

        function Video:Play()
            VideoFrameInstance.Playing = true
            Video.Playing = true
        end

        function Video:Pause()
            VideoFrameInstance.Playing = false
            Video.Playing = false
        end

        function Video:SetVisible(Visible: boolean)
            Video.Visible = Visible

            Holder.Visible = Video.Visible
            Groupbox:Resize()
        end

        Groupbox:Resize()

        Video.Holder = Holder
        Video.VideoFrame = VideoFrameInstance
        table.insert(Groupbox.Elements, Video)

        Options[Idx] = Video

        return Video
    end

    function Funcs:AddUIPassthrough(Idx, Info)
        Info = Library:Validate(Info, Templates.UIPassthrough)

        local Groupbox = self
        local Container = Groupbox.Container

        assert(Info.Instance, "Instance must be provided.")
        assert(
            typeof(Info.Instance) == "Instance" and Info.Instance:IsA("GuiBase2d"),
            "Instance must inherit from GuiBase2d."
        )
        assert(typeof(Info.Height) == "number" and Info.Height > 0, "Height must be a number greater than 0.")

        local Passthrough = {
            Instance = Info.Instance,
            Height = Info.Height,
            Visible = Info.Visible,

            Type = "UIPassthrough",
        }

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, Info.Height),
            Visible = Passthrough.Visible,
            Parent = Container,
        })

        Passthrough.Instance.Parent = Holder

        Groupbox:Resize()

        function Passthrough:SetHeight(Height: number)
            assert(typeof(Height) == "number" and Height > 0, "Height must be a number greater than 0.")

            Passthrough.Height = Height
            Holder.Size = UDim2.new(1, 0, 0, Height)
            Groupbox:Resize()
        end

        function Passthrough:SetInstance(Instance: Instance)
            assert(Instance, "Instance must be provided.")
            assert(
                typeof(Instance) == "Instance" and Instance:IsA("GuiBase2d"),
                "Instance must inherit from GuiBase2d."
            )

            if Passthrough.Instance then
                Passthrough.Instance.Parent = nil
            end

            Passthrough.Instance = Instance
            Passthrough.Instance.Parent = Holder
        end

        function Passthrough:SetVisible(Visible: boolean)
            Passthrough.Visible = Visible

            Holder.Visible = Passthrough.Visible
            Groupbox:Resize()
        end

        Passthrough.Holder = Holder
        table.insert(Groupbox.Elements, Passthrough)

        Options[Idx] = Passthrough

        return Passthrough
    end

    function Funcs:AddDependencyBox()
        local Groupbox = self
        local Container = Groupbox.Container

        local DepboxContainer
        local DepboxList

        do
            DepboxContainer = New("Frame", {
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 1),
                Visible = false,
                Parent = Container,
            })

            DepboxList = New("UIListLayout", {
                Padding = UDim.new(0, 8),
                Parent = DepboxContainer,
            })
        end

        local Depbox = {
            Visible = false,
            Dependencies = {},

            Holder = DepboxContainer,
            Container = DepboxContainer,

            Elements = {},
            DependencyBoxes = {},
        }

        function Depbox:Resize()
            DepboxContainer.Size = UDim2.new(1, 0, 0, DepboxList.AbsoluteContentSize.Y / Library.DPIScale)
            Groupbox:Resize()
        end

        function Depbox:Update(CancelSearch)
            for _, Dependency in Depbox.Dependencies do
                local Element = Dependency[1]
                local Value = Dependency[2]

                if Element.Type == "Toggle" and Element.Value ~= Value then
                    DepboxContainer.Visible = false
                    Depbox.Visible = false
                    return
                elseif Element.Type == "Dropdown" then
                    if typeof(Element.Value) == "table" then
                        if not Element.Value[Value] then
                            DepboxContainer.Visible = false
                            Depbox.Visible = false
                            return
                        end
                    else
                        if Element.Value ~= Value then
                            DepboxContainer.Visible = false
                            Depbox.Visible = false
                            return
                        end
                    end
                end
            end

            Depbox.Visible = true
            DepboxContainer.Visible = true
            if not Library.Searching then
                task.defer(function()
                    Depbox:Resize()
                end)
            elseif not CancelSearch then
                Library:UpdateSearch(Library.SearchText)
            end
        end

        DepboxList:GetPropertyChangedSignal("AbsoluteContentSize"):Connect(function()
            if not Depbox.Visible then
                return
            end

            Depbox:Resize()
        end)

        function Depbox:SetupDependencies(Dependencies)
            for _, Dependency in Dependencies do
                assert(typeof(Dependency) == "table", "Dependency should be a table.")
                assert(Dependency[1] ~= nil, "Dependency is missing element.")
                assert(Dependency[2] ~= nil, "Dependency is missing expected value.")
            end

            Depbox.Dependencies = Dependencies
            Depbox:Update()
        end

        DepboxContainer:GetPropertyChangedSignal("Visible"):Connect(function()
            Depbox:Resize()
        end)

        setmetatable(Depbox, BaseGroupbox)

        table.insert(Groupbox.DependencyBoxes, Depbox)
        table.insert(Library.DependencyBoxes, Depbox)

        return Depbox
    end

    function Funcs:AddDependencyGroupbox()
        local Groupbox = self
        local Tab = Groupbox.Tab
        local BoxHolder = Groupbox.BoxHolder

        local DepGroupboxContainer
        local DepGroupboxList

        do
            DepGroupboxContainer = New("Frame", {
                BackgroundColor3 = "BackgroundColor",
                Size = UDim2.fromScale(1, 0),
                Visible = false,
                Parent = BoxHolder,
            })
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius),
                    Parent = DepGroupboxContainer,
                })
            )
            Library:AddOutline(DepGroupboxContainer)

            DepGroupboxList = New("UIListLayout", {
                Padding = UDim.new(0, 8),
                Parent = DepGroupboxContainer,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 7),
                PaddingLeft = UDim.new(0, 7),
                PaddingRight = UDim.new(0, 7),
                PaddingTop = UDim.new(0, 7),
                Parent = DepGroupboxContainer,
            })
        end

        local DepGroupbox = {
            Visible = false,
            Dependencies = {},

            BoxHolder = BoxHolder,
            Holder = DepGroupboxContainer,
            Container = DepGroupboxContainer,

            Tab = Tab,
            Elements = {},
            DependencyBoxes = {},
        }

        function DepGroupbox:Resize()
            DepGroupboxContainer.Size = UDim2.new(1, 0, 0, (DepGroupboxList.AbsoluteContentSize.Y / Library.DPIScale) + 18)
        end

        function DepGroupbox:Update(CancelSearch)
            for _, Dependency in DepGroupbox.Dependencies do
                local Element = Dependency[1]
                local Value = Dependency[2]

                if Element.Type == "Toggle" and Element.Value ~= Value then
                    DepGroupboxContainer.Visible = false
                    DepGroupbox.Visible = false
                    return
                elseif Element.Type == "Dropdown" then
                    if typeof(Element.Value) == "table" then
                        if not Element.Value[Value] then
                            DepGroupboxContainer.Visible = false
                            DepGroupbox.Visible = false
                            return
                        end
                    else
                        if Element.Value ~= Value then
                            DepGroupboxContainer.Visible = false
                            DepGroupbox.Visible = false
                            return
                        end
                    end
                end
            end

            DepGroupbox.Visible = true
            if not Library.Searching then
                DepGroupboxContainer.Visible = true
                DepGroupbox:Resize()
            elseif not CancelSearch then
                Library:UpdateSearch(Library.SearchText)
            end
        end

        function DepGroupbox:SetupDependencies(Dependencies)
            for _, Dependency in Dependencies do
                assert(typeof(Dependency) == "table", "Dependency should be a table.")
                assert(Dependency[1] ~= nil, "Dependency is missing element.")
                assert(Dependency[2] ~= nil, "Dependency is missing expected value.")
            end

            DepGroupbox.Dependencies = Dependencies
            DepGroupbox:Update()
        end

        setmetatable(DepGroupbox, BaseGroupbox)

        table.insert(Tab.DependencyGroupboxes, DepGroupbox)
        table.insert(Library.DependencyBoxes, DepGroupbox)

        return DepGroupbox
    end

function Funcs:AddSection(Name, DefaultOpen)
    local Groupbox = self
    local Container = Groupbox.Container
    local IsOpen = DefaultOpen ~= false

    local SectionHolder = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 0),
        AutomaticSize = Enum.AutomaticSize.Y,
        Parent = Container,
    })

    local Header = New("TextButton", {
        BackgroundColor3 = "MainColor",
        Size = UDim2.new(1, 0, 0, 24),
        Text = "",
        Parent = SectionHolder,
    })
    New("UICorner", {
        CornerRadius = UDim.new(0, Library.CornerRadius / 2),
        Parent = Header,
    })
    New("UIStroke", {
        Color = "OutlineColor",
        Parent = Header,
    })

    New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(8, 0),
        Size = UDim2.new(1, -30, 1, 0),
        Text = Name,
        TextSize = 14,
        TextXAlignment = Enum.TextXAlignment.Left,
        Parent = Header,
    })

local SectionArrowDownIcon = Library:GetIcon("arrow-big-down")
local SectionArrowUpIcon = Library:GetIcon("arrow-big-up")
local Arrow = New("ImageLabel", {
    AnchorPoint = Vector2.new(1, 0.5),
    BackgroundTransparency = 1,
    Image = SectionArrowUpIcon and SectionArrowUpIcon.Url or "",
    ImageColor3 = "FontColor",
    ImageRectOffset = SectionArrowUpIcon and SectionArrowUpIcon.ImageRectOffset or Vector2.zero,
    ImageRectSize = SectionArrowUpIcon and SectionArrowUpIcon.ImageRectSize or Vector2.zero,
    Position = UDim2.new(1, -16, 0.5, 0),
    Size = UDim2.fromOffset(14, 14),
    Parent = Header,
})

    local ContentHolder = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 0),
        AutomaticSize = Enum.AutomaticSize.Y,
        Position = UDim2.fromOffset(0, 26),
        Visible = IsOpen,
        Parent = SectionHolder,
    })
    New("UIListLayout", {
        Padding = UDim.new(0, 8),
        Parent = ContentHolder,
    })
    New("UIPadding", {
        PaddingTop = UDim.new(0, 4),
        Parent = ContentHolder,
    })

    local function ToggleSection()
        IsOpen = not IsOpen
        ContentHolder.Visible = IsOpen
        Arrow.Image = IsOpen and (SectionArrowUpIcon and SectionArrowUpIcon.Url or "") or (SectionArrowDownIcon and SectionArrowDownIcon.Url or "")
Arrow.ImageRectOffset = IsOpen and (SectionArrowUpIcon and SectionArrowUpIcon.ImageRectOffset or Vector2.zero) or (SectionArrowDownIcon and SectionArrowDownIcon.ImageRectOffset or Vector2.zero)
Arrow.ImageRectSize = IsOpen and (SectionArrowUpIcon and SectionArrowUpIcon.ImageRectSize or Vector2.zero) or (SectionArrowDownIcon and SectionArrowDownIcon.ImageRectSize or Vector2.zero)
        Groupbox:Resize()
    end
    Header.MouseButton1Click:Connect(ToggleSection)
    Library:SetGamepadAction(Header, { Activate = ToggleSection }) -- controller: A opens / closes

    local Section = {
        Container = ContentHolder,
        DependencyBoxes = {},
        Elements = {},
        Tab = Groupbox.Tab,
    }

    function Section:Resize()
        Groupbox:Resize()
    end

    setmetatable(Section, BaseGroupbox)
    return Section
end

    BaseGroupbox.__index = Funcs
    BaseGroupbox.__namecall = function(_, Key, ...)
        return Funcs[Key](...)
    end
end

function Library:SetFont(FontFace)
    if typeof(FontFace) == "EnumItem" then
        FontFace = Font.fromEnum(FontFace)
    end

    Library.Scheme.Font = FontFace
    Library:UpdateColorsUsingRegistry()
end

function Library:SetNotifySide(Side: string)
    Library.NotifySide = Side

    if Side:lower() == "left" then
        NotificationArea.AnchorPoint = Vector2.new(0, 0)
        NotificationArea.Position = UDim2.fromOffset(6, 6)
        NotificationList.HorizontalAlignment = Enum.HorizontalAlignment.Left
    else
        NotificationArea.AnchorPoint = Vector2.new(1, 0)
        NotificationArea.Position = UDim2.new(1, -6, 0, 6)
        NotificationList.HorizontalAlignment = Enum.HorizontalAlignment.Right
    end
end

function Library:Notify(...)
    local Data = {}
    local Info = select(1, ...)

    if typeof(Info) == "table" then
        Data.Title = tostring(Info.Title)
        Data.Description = tostring(Info.Description)
        Data.Time = Info.Time or 5
        Data.SoundId = Info.SoundId
        Data.Steps = Info.Steps
        Data.Persist = Info.Persist
        Data.Icon = Info.Icon
        Data.BigIcon = Info.BigIcon
        Data.IconColor = Info.IconColor
    else
        Data.Description = tostring(Info)
        Data.Time = select(2, ...) or 5
        Data.SoundId = select(3, ...)
    end
    Data.Destroyed = false

    local DeletedInstance = false
    local DeleteConnection = nil
    if typeof(Data.Time) == "Instance" then
        DeleteConnection = Data.Time.Destroying:Connect(function()
            DeletedInstance = true

            DeleteConnection:Disconnect()
            DeleteConnection = nil
        end)
    end

    local FakeBackground = New("Frame", {
        AutomaticSize = Enum.AutomaticSize.Y,
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 0),
        Visible = false,
        Parent = NotificationArea,
    })

    local Holder = New("Frame", {
        AutomaticSize = Enum.AutomaticSize.Y,
        BackgroundColor3 = "MainColor",
        Position = Library.NotifySide:lower() == "left" and UDim2.new(-1, -8, 0, -2) or UDim2.new(1, 8, 0, -2),
        Size = UDim2.fromScale(1, 1),
        ZIndex = 5,
        Parent = FakeBackground,
    })
    table.insert(
        Library.Corners,
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = Holder,
        })
    )
    New("UIListLayout", {
        Padding = UDim.new(0, 4),
        Parent = Holder,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 8),
        PaddingLeft = UDim.new(0, 8),
        PaddingRight = UDim.new(0, 8),
        PaddingTop = UDim.new(0, 8),
        Parent = Holder,
    })
    Library:AddOutline(Holder)

    local ContentContainer = New("Frame", {
        BackgroundTransparency = 1,
        AutomaticSize = Enum.AutomaticSize.XY,
        Size = UDim2.fromScale(1, 0),
        Parent = Holder,
    })

    if Data.BigIcon then
        New("UIListLayout", {
            Padding = UDim.new(0, 8),
            FillDirection = Enum.FillDirection.Horizontal,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            Parent = ContentContainer,
        })
    end

    local BigIconLabel
    if Data.BigIcon then
        local ParsedIcon = Library:GetCustomIcon(Data.BigIcon)
        if ParsedIcon then
            BigIconLabel = New("ImageLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.fromOffset(24, 24),
                Image = ParsedIcon.Url,
                ImageColor3 = Data.IconColor or "AccentColor",
                ImageRectOffset = ParsedIcon.ImageRectOffset,
                ImageRectSize = ParsedIcon.ImageRectSize,
                Parent = ContentContainer,
            })
        end
    end

    local TextContainer = New("Frame", {
        BackgroundTransparency = 1,
        AutomaticSize = Enum.AutomaticSize.XY,
        Size = UDim2.fromScale(0, 0),
        Parent = ContentContainer,
    })
    New("UIListLayout", {
        Padding = UDim.new(0, 4),
        Parent = TextContainer,
    })

    local TitleContainer
    if Data.Title then
        TitleContainer = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(0, 0),
            Parent = TextContainer,
        })
    end

    local IconLabel
    if Data.Icon and TitleContainer then
        local ParsedIcon = Library:GetCustomIcon(Data.Icon)
        if ParsedIcon then
            IconLabel = New("ImageLabel", {
                BackgroundTransparency = 1,
                AnchorPoint = Vector2.new(0, 0.5),
                Position = UDim2.new(0, 0, 0.5, 1),
                Size = UDim2.fromOffset(15, 15),
                Image = ParsedIcon.Url,
                ImageColor3 = Data.IconColor or "FontColor",
                ImageRectOffset = ParsedIcon.ImageRectOffset,
                ImageRectSize = ParsedIcon.ImageRectSize,
                Parent = TitleContainer,
            })
        end
    end

    local Title
    local Desc
    local TitleX = 0
    local DescX = 0

    local TimerFill

    if Data.Title then
        Title = New("TextLabel", {
            AutomaticSize = Enum.AutomaticSize.None,
            BackgroundTransparency = 1,
            AnchorPoint = Vector2.new(0, 0.5),
            Position = UDim2.new(0, (Data.Icon and 21 or 0), 0.5, 0),
            Size = UDim2.fromScale(0, 0),
            Text = Data.Title,
            TextSize = 15,
            TextXAlignment = Enum.TextXAlignment.Left,
            TextYAlignment = Enum.TextYAlignment.Center,
            TextWrapped = true,
            Parent = TitleContainer,
        })
    end

    if Data.Description then
        Desc = New("TextLabel", {
            AutomaticSize = Enum.AutomaticSize.None,
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(0, 0),
            Text = Data.Description,
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            TextWrapped = true,
            Parent = TextContainer,
        })
    end

    function Data:Resize()
        local ExtraWidth = BigIconLabel and 32 or 0
        local IconWidth = IconLabel and 21 or 0

        if Title then
            local X, Y =
                Library:GetTextBounds(Title.Text, Title.FontFace, Title.TextSize, (NotificationArea.AbsoluteSize.X / Library.DPIScale) - 24 - ExtraWidth - IconWidth)
            Title.Size = UDim2.fromOffset(X, Y)
            TitleX = X + IconWidth
            TitleContainer.Size = UDim2.fromOffset(TitleX, math.max(Y, IconLabel and 16 or 0))
        end

        if Desc then
            local X, Y =
                Library:GetTextBounds(Desc.Text, Desc.FontFace, Desc.TextSize, (NotificationArea.AbsoluteSize.X / Library.DPIScale) - 24 - ExtraWidth)
            Desc.Size = UDim2.fromOffset(X, Y)
            DescX = X
        end

        FakeBackground.Size = UDim2.fromOffset(math.max(TitleX, DescX) + 24 + ExtraWidth, 0)
    end

    function Data:ChangeTitle(Text)
        if Title then
            Data.Title = tostring(Text)
            Title.Text = Data.Title
            Data:Resize()
        end
    end

    function Data:ChangeDescription(Text)
        if Desc then
            Data.Description = tostring(Text)
            Desc.Text = Data.Description
            Data:Resize()
        end
    end

    function Data:ChangeStep(NewStep)
        if TimerFill and Data.Steps then
            NewStep = math.clamp(NewStep or 0, 0, Data.Steps)
            TimerFill.Size = UDim2.fromScale(NewStep / Data.Steps, 1)
        end
    end

    function Data:Destroy()
        Data.Destroyed = true

        if typeof(Data.Time) == "Instance" then
            pcall(Data.Time.Destroy, Data.Time)
        end

        if DeleteConnection then
            DeleteConnection:Disconnect()
        end

        TweenService
            :Create(Holder, Library.NotifyTweenInfo, {
                Position = Library.NotifySide:lower() == "left" and UDim2.new(-1, -8, 0, -2) or UDim2.new(1, 8, 0, -2),
            })
            :Play()

        task.delay(Library.NotifyTweenInfo.Time, function()
            Library.Notifications[FakeBackground] = nil
            FakeBackground:Destroy()
        end)
    end

    Data:Resize()

    local TimerHolder = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 7),
        Visible = (Data.Persist ~= true and typeof(Data.Time) ~= "Instance") or typeof(Data.Steps) == "number",
        Parent = Holder,
    })
    local TimerBar = New("Frame", {
        BackgroundColor3 = "BackgroundColor",
        BorderColor3 = "OutlineColor",
        BorderSizePixel = 1,
        Position = UDim2.fromOffset(0, 3),
        Size = UDim2.new(1, 0, 0, 2),
        Parent = TimerHolder,
    })
    TimerFill = New("Frame", {
        BackgroundColor3 = "AccentColor",
        Size = UDim2.fromScale(1, 1),
        Parent = TimerBar,
    })

    if typeof(Data.Time) == "Instance" then
        TimerFill.Size = UDim2.fromScale(0, 1)
    end
    if Data.SoundId then
        local SoundId = Data.SoundId
        if typeof(SoundId) == "number" then
            SoundId = string.format("rbxassetid://%d", SoundId)
        end

        New("Sound", {
            SoundId = SoundId,
            Volume = 3,
            PlayOnRemove = true,
            Parent = SoundService,
        }):Destroy()
    end

    Library.Notifications[FakeBackground] = Data

    FakeBackground.Visible = true
    TweenService:Create(Holder, Library.NotifyTweenInfo, {
        Position = UDim2.fromOffset(0, 0),
    }):Play()

    task.delay(Library.NotifyTweenInfo.Time, function()
        if Data.Persist then
            return
        elseif typeof(Data.Time) == "Instance" then
            repeat
                task.wait()
            until DeletedInstance or Data.Destroyed
        else
            TweenService
                :Create(TimerFill, TweenInfo.new(Data.Time, Enum.EasingStyle.Linear, Enum.EasingDirection.InOut), {
                    Size = UDim2.fromScale(0, 1),
                })
                :Play()
            task.wait(Data.Time)
        end

        if not Data.Destroyed then
            Data:Destroy()
        end
    end)

    return Data
end

--// Notch (PC only) \\--
function Library:AddNotch(Info)
    if Library.IsMobile then
        return nil -- PC only
    end
    if Library.Notch then
        return Library.Notch -- only ever one notch
    end

    Info = Info or {}
    local CollapsedSize = Vector2.new(72, 22)
    local ExpandedHeight = 40
    local TopOffset = Info.TopOffset or 0 -- gap from the top of the screen (0 = flush)
    local NotchTween = TweenInfo.new(0.35, Enum.EasingStyle.Quint, Enum.EasingDirection.Out)

    local Notch = { Items = {}, Visible = true, Expanded = false, AlwaysOpen = Info.AlwaysOpen == true }

    -- Own ScreenGui with IgnoreGuiInset so it touches the real top of the screen
    local NotchGui = New("ScreenGui", {
        Name = "ObsidianNotch",
        DisplayOrder = 998,
        ResetOnSpawn = false,
        IgnoreGuiInset = true,
    })
    ParentUI(NotchGui)
    Library:OnUnload(function()
        NotchGui:Destroy()
    end)

    local Holder = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0),
        BackgroundColor3 = Color3.fromRGB(8, 8, 8),
        ClipsDescendants = true,
        Position = UDim2.new(0.5, 0, 0, TopOffset),
        Size = UDim2.fromOffset(CollapsedSize.X, CollapsedSize.Y),
        ZIndex = 50,
        Parent = NotchGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, 20), Parent = Holder })
    New("UIStroke", { Color = "OutlineColor", Thickness = 1, Parent = Holder })

    -- little dot shown while minimised
    local Dot = New("Frame", {
        AnchorPoint = Vector2.new(1, 0.5),
        BackgroundColor3 = "AccentColor",
        Position = UDim2.new(1, -8, 0.5, 0),
        Size = UDim2.fromOffset(8, 8),
        Parent = Holder,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = Dot })

    -- everything lives in here, fades in/out
    local Content = New("CanvasGroup", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        AutomaticSize = Enum.AutomaticSize.XY,
        BackgroundTransparency = 1,
        GroupTransparency = 1,
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromOffset(0, 0),
        Parent = Holder,
    })
    New("UIListLayout", {
        FillDirection = Enum.FillDirection.Horizontal,
        VerticalAlignment = Enum.VerticalAlignment.Center,
        SortOrder = Enum.SortOrder.LayoutOrder,
        Padding = UDim.new(0, 10),
        Parent = Content,
    })

    Notch.Gui = NotchGui
    Notch.Holder = Holder
    Notch.Content = Content

   --// Expand / collapse \\--
    local CachedWidth = 120
    local Token = 0
    Content.Visible = false -- hidden while minimised

    local function GetExpandedWidth()
        -- AbsoluteSize can read 0 while hidden, so remember the last real width
        if Content.AbsoluteSize.X > 0 then
            CachedWidth = math.max(Content.AbsoluteSize.X + 28, 120)
        end
        return CachedWidth
    end

local function Apply()
        Token += 1
        local MyToken = Token
        local State = Notch.Expanded

        if State then
            Content.Visible = true
        end

        local Size = State and UDim2.fromOffset(GetExpandedWidth(), ExpandedHeight)
            or UDim2.fromOffset(CollapsedSize.X, CollapsedSize.Y)

        TweenService:Create(Holder, NotchTween, { Size = Size }):Play()
        TweenService:Create(Content, NotchTween, { GroupTransparency = State and 0 or 1 }):Play()
        TweenService:Create(Dot, NotchTween, { BackgroundTransparency = State and 1 or 0 }):Play()

        -- Immediately hide content when collapsed to prevent text lingering
        if not State then
            Content.Visible = false
            task.delay(NotchTween.Time, function()
                if Token == MyToken and not Notch.Expanded then
                    Content.Visible = false
                end
            end)
        end
    end

    function Notch:SetExpanded(State)
        if Notch.Expanded == State then
            return
        end
        Notch.Expanded = State
        Apply()
    end

    -- resize smoothly if items get added while open
    Content:GetPropertyChangedSignal("AbsoluteSize"):Connect(function()
        if Notch.Expanded then
            Apply()
        end
    end)

    -- hover detection (polled so it can't get stuck)
    local LeftAt = 0
    Library:GiveSignal(RunService.RenderStepped:Connect(function()
        if Library.Unloaded or not Notch.Visible then
            return
        end

        if Notch.AlwaysOpen then
            Notch:SetExpanded(true)
            return
        end

        local MousePos = UserInputService:GetMouseLocation()
        local Width = Notch.Expanded and GetExpandedWidth() or CollapsedSize.X
        local Height = Notch.Expanded and ExpandedHeight or CollapsedSize.Y
        local CenterX = NotchGui.AbsoluteSize.X / 2

        local Hovering = math.abs(MousePos.X - CenterX) <= (Width / 2 + 8)
            and MousePos.Y >= 0
            and MousePos.Y <= (TopOffset + Height + 8)

        if Hovering then
            LeftAt = 0
            Notch:SetExpanded(true)
        elseif Notch.Expanded then
            if LeftAt == 0 then
                LeftAt = tick()
            elseif tick() - LeftAt > 0.25 then -- small delay so it doesn't flicker
                LeftAt = 0
                Notch:SetExpanded(false)
            end
        end
    end))

    --// Element helpers \\--
    local Order = 0
    local function NextOrder()
        Order += 1
        return Order
    end

    function Notch:SetVisible(Visible)
        Notch.Visible = Visible
        NotchGui.Enabled = Visible
    end

    function Notch:AddDivider()
        New("Frame", {
            BackgroundColor3 = "OutlineColor",
            LayoutOrder = NextOrder(),
            Size = UDim2.fromOffset(1, 20),
            Parent = Content,
        })
    end

    function Notch:AddLabel(Text)
        local Label = { Text = Text }
        local TextLabel = New("TextLabel", {
            AutomaticSize = Enum.AutomaticSize.X,
            BackgroundTransparency = 1,
            LayoutOrder = NextOrder(),
            Size = UDim2.fromOffset(0, 26),
            Text = Text,
            TextSize = 13,
            Parent = Content,
        })
        function Label:SetText(NewText)
            Label.Text = NewText
            TextLabel.Text = NewText
        end
        Label.Instance = TextLabel
        return Label
    end

    -- FPS | Ping | Time (safe to call more than once)
    function Notch:AddStats()
        if Notch.StatLabel then
            return Notch.StatLabel
        end

        local StatLabel = Notch:AddLabel("-- fps  |  -- ms  |  " .. os.date("%H:%M:%S"))
        Notch.StatLabel = StatLabel

        local Stats = cloneref(game:GetService("Stats"))
        local Frames, Last = 0, tick()

        Library:GiveSignal(RunService.RenderStepped:Connect(function()
            Frames += 1
            if tick() - Last >= 1 then
                local FPS = Frames
                Frames = 0
                Last = tick()

                local Ping = 0
                pcall(function()
                    Ping = math.floor(Stats.Network.ServerStatsItem["Data Ping"]:GetValue())
                end)
                StatLabel:SetText(string.format("%d fps  |  %d ms  |  %s", FPS, Ping, os.date("%H:%M:%S")))
            end
        end))

        return StatLabel
    end

    -- Standalone toggle with optional keybind (Key = Enum.KeyCode name, e.g. "X")
    function Notch:AddToggle(Text, Default, Callback, Key)
local Toggle = {
    Value = Default == true,
    Text = Text,
    Callback = Callback,
    Button = nil,
}

        local Button = New("TextButton", {
            AutomaticSize = Enum.AutomaticSize.X,
            BackgroundColor3 = "MainColor",
            LayoutOrder = NextOrder(),
            Size = UDim2.fromOffset(0, 26),
            Text = "",
            Parent = Content,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 13), Parent = Button })
        New("UIStroke", { Color = "OutlineColor", Parent = Button })
        New("UIPadding", {
            PaddingLeft = UDim.new(0, 10),
            PaddingRight = UDim.new(0, 10),
            Parent = Button,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            SortOrder = Enum.SortOrder.LayoutOrder,
            Padding = UDim.new(0, 6),
            Parent = Button,
        })

        local StateDot = New("Frame", {
            BackgroundColor3 = "OutlineColor",
            LayoutOrder = 1,
            Size = UDim2.fromOffset(8, 8),
            Parent = Button,
        })
        New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = StateDot })

        local Label = New("TextLabel", {
            AutomaticSize = Enum.AutomaticSize.X,
            BackgroundTransparency = 1,
            LayoutOrder = 2,
            Size = UDim2.fromOffset(0, 26),
            Text = Text,
            TextSize = 13,
            TextTransparency = 0.5,
            Parent = Button,
        })

        if Key then
            New("TextLabel", {
                AutomaticSize = Enum.AutomaticSize.X,
                BackgroundTransparency = 1,
                LayoutOrder = 3,
                Size = UDim2.fromOffset(0, 26),
                Text = "[" .. Key .. "]",
                TextSize = 11,
                TextTransparency = 0.6,
                Parent = Button,
            })
        end

        function Toggle:Display()
            TweenService:Create(StateDot, Library.TweenInfo, {
                BackgroundColor3 = Toggle.Value and Library.Scheme.AccentColor or Library.Scheme.OutlineColor,
            }):Play()
            TweenService:Create(Label, Library.TweenInfo, {
                TextTransparency = Toggle.Value and 0 or 0.5,
            }):Play()
        end

        function Toggle:SetValue(Value)
            Toggle.Value = Value
            Toggle:Display()
            Library:SafeCallback(Toggle.Callback, Value)
        end

        Button.MouseButton1Click:Connect(function()
            Toggle:SetValue(not Toggle.Value)
        end)

        if Key then
            Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input, Processed)
                if Processed or UserInputService:GetFocusedTextBox() then
                    return
                end
                if Input.KeyCode.Name == Key then
                    Toggle:SetValue(not Toggle.Value)
                end
            end))
        end

Toggle.Button = Button
Toggle:Display()
if Toggle.Value then
    Library:SafeCallback(Callback, true)
end

        table.insert(Notch.Items, Toggle)
        return Toggle
    end

    -- Mirrors an existing Toggles[Idx] from your menu (synced both ways)
    function Notch:AddLinkedToggle(Idx, Text, Key)
        local Linked = Toggles[Idx]
        assert(Linked, "Toggle '" .. tostring(Idx) .. "' doesn't exist yet - add it to the notch after creating it.")

        local NotchToggle
        NotchToggle = Notch:AddToggle(Text or Linked.Text, Linked.Value, function(Value)
            if Linked.Value ~= Value then
                Linked:SetValue(Value)
            end
        end, Key)

        local OldSetValue = Linked.SetValue
        Linked.SetValue = function(self, Value)
            OldSetValue(self, Value)
            if NotchToggle.Value ~= Linked.Value then
                NotchToggle.Value = Linked.Value
                NotchToggle:Display()
            end
        end

        return NotchToggle
    end

    Library.Notch = Notch
    return Notch
end
--// Virtual mouse: lets the controller click inside UIs made by other scripts \\--
local GuiService: GuiService = cloneref(game:GetService("GuiService"))
local VirtualInputManager
pcall(function()
    VirtualInputManager = cloneref(game:GetService("VirtualInputManager"))
end)
Library.EmbeddedStages = {} -- loaded UIs (UI Loader); the controller clicks inside them with a virtual mouse
Library.IgnoreMouseUntil = 0 -- our own virtual clicks shouldn't switch the controller off

-- Point is in the library's ScreenGui space (what AbsolutePosition gives)
function Library:VirtualMouseMove(Point: Vector2)
    if not VirtualInputManager then
        return false
    end
    Library.IgnoreMouseUntil = os.clock() + 0.5
    local Inset = GuiService:GetGuiInset()
    return pcall(function()
        VirtualInputManager:SendMouseMoveEvent(Point.X + Inset.X, Point.Y + Inset.Y, game)
    end)
end

function Library:VirtualMouseButton(Point: Vector2, Down: boolean)
    if not VirtualInputManager then
        return false
    end
    Library.IgnoreMouseUntil = os.clock() + 0.5
    local Inset = GuiService:GetGuiInset()
    local Ok = pcall(function()
        VirtualInputManager:SendMouseMoveEvent(Point.X + Inset.X, Point.Y + Inset.Y, game)
        VirtualInputManager:SendMouseButtonEvent(Point.X + Inset.X, Point.Y + Inset.Y, 0, Down, game, 0)
    end)
    return Ok
end

-- clicks at Point; if virtual input isn't available, fires the button's click signal instead
function Library:VirtualClick(Point: Vector2, Button: GuiButton?)
    if Library:VirtualMouseButton(Point, true) then
        task.wait(0.05)
        Library:VirtualMouseButton(Point, false)
        return
    end
    if Button and Button:IsA("GuiButton") and firesignal then
        local Fired = false
        if getconnections then
            local Ok, Connections = pcall(getconnections, Button.MouseButton1Click)
            if Ok and Connections and #Connections > 0 then
                pcall(firesignal, Button.MouseButton1Click)
                Fired = true
            end
        end
        if not Fired then
            pcall(firesignal, Button.Activated)
            pcall(firesignal, Button.MouseButton1Click)
        end
    end
end

function Library:IsEmbeddedPoint(Point: Vector2): boolean
    for State in Library.EmbeddedStages do
        local Rect = State.OnScreen and State.Rect
        if Rect then
            local Pos, Size = Rect[1], Rect[2]
            if Point.X >= Pos.X and Point.X <= Pos.X + Size.X and Point.Y >= Pos.Y and Point.Y <= Pos.Y + Size.Y then
                return true
            end
        end
    end
    return false
end

-- AbsolutePosition of Inst in our ScreenGui's coordinates (loaded UIs live in their own ScreenGui,
-- which may or may not leave room for the top bar)
function Library:ToOurSpace(Inst: GuiObject): Vector2
    local Position = Inst.AbsolutePosition
    local Layer = Inst:FindFirstAncestorWhichIsA("LayerCollector")
    if not Layer or Layer == ScreenGui or not Layer:IsA("ScreenGui") then
        return Position
    end
    local function Inset(Target)
        local Ignore = Target.IgnoreGuiInset
        pcall(function()
            if Target.ScreenInsets == Enum.ScreenInsets.None then
                Ignore = true
            end
        end)
        return Ignore and Vector2.zero or GuiService:GetGuiInset()
    end
    return Position + Inset(Layer) - Inset(ScreenGui)
end

--// UI Loader: runs a loadstring and shows the UI it makes inside a groupbox on a new "OffLoad" tab \\--
-- Handy on small screens: the other script's window is scaled down to fit inside this one.
Library.OffLoadCount = 0
Library.LoadedUIs = {} -- UIs embedded by the UI Loader (RhyoliteLoader mirrors these)

-- every ScreenGui under the places scripts put their UI
local function GetUIRoots()
    local Roots = {}
    local function Add(Root)
        if Root and not table.find(Roots, Root) then
            table.insert(Roots, Root)
        end
    end
    pcall(function()
        if gethui then
            Add(gethui())
        end
    end)
    pcall(function()
        Add(CoreGui)
    end)
    pcall(function()
        Add(Players.LocalPlayer:FindFirstChildOfClass("PlayerGui"))
    end)
    return Roots
end

local function ListScreenGuis()
    local Found = {}
    for _, Root in GetUIRoots() do
        pcall(function()
            for _, Child in Root:GetChildren() do
                if Child:IsA("ScreenGui") then
                    Found[Child] = true
                end
            end
        end)
    end
    return Found
end

-- the main window of a ScreenGui: the biggest visible frame, looking inside full-screen see-through holders
local function FindMainFrame(Gui)
    if not Gui.Parent or not Gui.Enabled then
        return nil
    end
    local Screen = Gui.AbsoluteSize
    local ScreenArea = math.max(Screen.X * Screen.Y, 1)
    local Level = Gui:GetChildren()

    for _ = 1, 4 do
        local Best, BestArea
        for _, Child in Level do
            if Child:IsA("GuiObject") and Child.Visible then
                local Size = Child.AbsoluteSize
                local Area = Size.X * Size.Y
                if Size.X >= 120 and Size.Y >= 80 and (not BestArea or Area > BestArea) then
                    Best, BestArea = Child, Area
                end
            end
        end
        if not Best then
            return nil
        end
        if BestArea < ScreenArea * 0.85 or Best.BackgroundTransparency < 0.95 then
            return Best
        end
        Level = Best:GetChildren()
    end
    return nil
end

-- Runs Source (a loadstring / script) and moves the window it creates into a new tab.
-- Returns the tab. Executor only: it needs loadstring.
function Library:LoadExternalUI(Source: string, Options: { [string]: any }?)
    Options = Options or {}
    local Window = Library.Window
    assert(Window, "Create a window before using the UI Loader")
    assert(typeof(Source) == "string" or typeof(Source) == "function", "Expected string or function for Source got: " .. typeof(Source))

    Library.OffLoadCount += 1
    local TabName = Library.OffLoadCount == 1 and "OffLoad" or ("OffLoad" .. Library.OffLoadCount)
    while Library.Tabs[TabName] do
        Library.OffLoadCount += 1
        TabName = "OffLoad" .. Library.OffLoadCount
    end

    local Tab = Window:AddTab(TabName, Options.Icon or "app-window")
    local Groupbox
    -- Rhyolite remembers dragged groupbox positions by name, and every OffLoad box has the same
    -- name, so a saved position could move this one into the hidden right column or another tab.
    -- Keep it in this tab's (only) column.
    local function KeepInPlace()
        local Holder = Groupbox and Groupbox.BoxHolder
        if Holder and Holder.Parent ~= Tab.Sides[1] then
            Holder.Parent = Tab.Sides[1]
            Holder.LayoutOrder = 0
        end
    end
    -- one full-width column, so the loaded UI gets as much room as possible
    function Tab:RefreshSides()
        Tab.Sides[1].Position = UDim2.fromScale(0, 0)
        Tab.Sides[1].Size = UDim2.fromScale(1, 1)
        Tab.Sides[2].Visible = false
        KeepInPlace()
    end
    Tab:RefreshSides()

    Groupbox = Tab:AddLeftGroupbox(Options.Title or "Loaded UI", "app-window")
    task.defer(KeepInPlace)
    task.delay(0.5, KeepInPlace)
    if Groupbox.BoxHolder then
        Groupbox.BoxHolder:GetPropertyChangedSignal("Parent"):Connect(function()
            task.defer(KeepInPlace)
        end)
    end

    local Host = New("Frame", {
        BackgroundTransparency = 1,
        ClipsDescendants = true,
        Size = UDim2.new(1, 0, 0, 52),
        Parent = Groupbox.Container,
    })

    --// loading bar \\--
    local LoadPanel = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 52),
        Parent = Host,
    })
    local StatusLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 20),
        Text = "Running script...",
        TextSize = 14,
        TextTransparency = 0.2,
        TextXAlignment = Enum.TextXAlignment.Left,
        TextTruncate = Enum.TextTruncate.AtEnd,
        Parent = LoadPanel,
    })
    local BarBack = New("Frame", {
        BackgroundColor3 = "MainColor",
        Position = UDim2.fromOffset(0, 28),
        Size = UDim2.new(1, 0, 0, 10),
        Parent = LoadPanel,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = BarBack })
    Library:AddOutline(BarBack)
    local BarFill = New("Frame", {
        BackgroundColor3 = "AccentColor",
        Size = UDim2.fromScale(0, 1),
        Parent = BarBack,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = BarFill })

    local Progress = 0
    local function SetProgress(Value, Text)
        Progress = math.clamp(Value, 0, 1)
        TweenService:Create(BarFill, TweenInfo.new(0.25, Enum.EasingStyle.Quad), {
            Size = UDim2.fromScale(Progress, 1),
        }):Play()
        if Text then
            StatusLabel.Text = Text
        end
    end
    local function Fail(Text)
        SetProgress(1, Text)
        BarFill.BackgroundColor3 = Color3.fromRGB(220, 60, 60)
        StatusLabel.TextColor3 = Color3.fromRGB(255, 120, 120)
    end

    local State = {
        Tab = Tab,
        Groupbox = Groupbox,
        Connections = {},
    }

    local function Disconnect()
        for _, Connection in State.Connections do
            Connection:Disconnect()
        end
        table.clear(State.Connections)
        local Index = table.find(Library.LoadedUIs, State)
        if Index then
            table.remove(Library.LoadedUIs, Index)
        end
    end

    local function LeaveTab()
        Tab:SetVisible(false)
        if Library.ActiveTab == nil or Library.ActiveTab == Tab then
            for _, Other in Library.Tabs do
                if Other ~= Tab and Other.Button and Other.Button.Visible and Other.Show then
                    Other:Show()
                    break
                end
            end
        end
    end

    -- Pop out / dock are set up once the UI is embedded (see below)
    State.Docked = true
    local PopOutButton
    PopOutButton = Groupbox:AddButton({
        Text = "Pop out",
        Func = function()
            if not State.Main or not State.Dock then
                return
            end
            if State.Docked then
                State.PopOut()
            else
                State.Dock()
            end
        end,
    })
    PopOutButton:AddButton({
        Text = "Close",
        Risky = true,
        Func = function()
            if State.ClearSplit then
                State.ClearSplit()
            end
            Disconnect()
            pcall(function()
                if State.Popout then
                    State.Popout:Destroy()
                end
                if State.Clip then
                    State.Clip:Destroy()
                end
                if State.Main then
                    State.Main:Destroy()
                end
                if State.Gui then
                    State.Gui:Destroy()
                end
            end)
            State.Main = nil
            State.Popout = nil
            LeaveTab()
        end,
    })
    PopOutButton:SetVisible(false)

    -- Shrink to fit: smaller, but some UIs size their sections from their content and get cut off
    local FitButton
    FitButton = Groupbox:AddButton({
        Text = "Shrink to fit: Off",
        Func = function()
            State.Fit = not State.Fit
            pcall(function()
                FitButton:SetText("Shrink to fit: " .. (State.Fit and "On" or "Off"))
            end)
            if State.Refit then
                State.Refit()
            end
        end,
    })
    FitButton:SetVisible(false)

    --// SplitToTabs: Rhyolite buttons for the loaded UI's own buttons, one groupbox per page \\--
    local SplitBoxes = {}
    local SplitTabs = {} -- tabs SplitToTabs added (one per tab of the loaded UI)
    local function ClearSplit()
        for _, SplitTab in SplitTabs do
            pcall(function()
                SplitTab:SetVisible(false)
                for Name, Other in Library.Tabs do
                    if Other == SplitTab then
                        Library.Tabs[Name] = nil
                    end
                end
                if SplitTab.Button then
                    SplitTab.Button:Destroy()
                end
                if SplitTab.Container then
                    SplitTab.Container:Destroy()
                end
            end)
        end
        if #SplitTabs > 0 and Library.ActiveTab == nil and Tab.Button and Tab.Button.Visible then
            Tab:Show()
        end
        table.clear(SplitTabs)
        for _, Box in SplitBoxes do
            pcall(function()
                for Name, Other in Tab.Groupboxes do
                    if Other == Box then
                        Tab.Groupboxes[Name] = nil
                    end
                end
                if Box.BoxHolder then
                    Box.BoxHolder:Destroy()
                elseif Box.Holder then
                    Box.Holder:Destroy()
                end
            end)
        end
        table.clear(SplitBoxes)
    end
    State.ClearSplit = function()
        ClearSplit()
        if State.StopSplitSync then
            State.StopSplitSync()
        end
    end

    local function PlainText(Text)
        local Clean = tostring(Text or ""):gsub("<[^>]->", ""):gsub("^%s+", ""):gsub("%s+$", ""):gsub("%s+", " ")
        return Clean
    end
    local function TextOf(Inst)
        if Inst:IsA("TextLabel") or Inst:IsA("TextButton") then
            return PlainText(Inst.ContentText ~= "" and Inst.ContentText or Inst.Text)
        end
        return ""
    end

    -- a control's name: its own text, text inside it, or the title of the row it sits in
    -- (e.g. a toggle is often a title label plus an invisible click area)
    local function LabelFor(Target, Main)
        local Own = TextOf(Target)
        if #Own > 1 then
            return Own
        end
        for _, Child in Target:GetDescendants() do
            local Text = TextOf(Child)
            if #Text > 1 and not Child:IsA("TextBox") then
                return Text
            end
        end
        local Row = Target.Parent
        for _ = 1, 2 do
            if not Row or Row == Main or Row:IsA("ScrollingFrame") then
                break
            end
            for _, Child in Row:GetDescendants() do
                if Child ~= Target and Child:IsA("TextLabel") then
                    local Text = TextOf(Child)
                    if #Text > 1 then
                        return Text, Row
                    end
                end
            end
            Row = Row.Parent
        end
        return nil
    end

    -- most UI libraries put each tab's contents in its own ScrollingFrame; the outermost one is the
    -- page (inner ones are things like a dropdown's option list)
    local function PageOf(Target, Main)
        local Page = false
        local Node = Target.Parent
        while Node and Node ~= Main do
            if Node:IsA("ScrollingFrame") then
                Page = Node
            end
            Node = Node.Parent
        end
        return Page
    end
    local GenericNames = {
        scrollingframe = true, page = true, container = true, holder = true, content = true, contents = true,
        elements = true, list = true, frame = true, tab = true, tabpage = true, section = true, main = true,
        items = true, scroll = true, scrollframe = true, body = true,
    }
    local function PageName(Page, Index)
        if not Page then
            return "Main"
        end
        local Name = PlainText(Page.Name)
        if #Name < 2 or GenericNames[Name:lower()] then
            return "Page " .. Index
        end
        return Name
    end

    local function HasConnections(Signal)
        if not getconnections then
            return nil -- can't tell
        end
        local Ok, Connections = pcall(getconnections, Signal)
        return Ok and Connections ~= nil and #Connections > 0
    end

    -- a pretend mouse press for libraries that listen to InputBegan / InputEnded
    local function FakeInput(Point)
        local Listeners = {}
        local Input = {
            UserInputType = Enum.UserInputType.MouseButton1,
            UserInputState = Enum.UserInputState.Begin,
            KeyCode = Enum.KeyCode.Unknown,
            Position = Vector3.new(Point.X, Point.Y, 0),
            Delta = Vector3.zero,
        }
        Input.Changed = {
            Connect = function(_, Callback)
                table.insert(Listeners, Callback)
                return { Connected = true, Disconnect = function() end }
            end,
        }
        function Input.Finish()
            Input.UserInputState = Enum.UserInputState.End
            for _, Callback in Listeners do
                pcall(Callback, "UserInputState")
            end
        end
        return Input
    end
    local function FireInput(Inst, Point)
        local Input = FakeInput(Point)
        pcall(firesignal, Inst.InputBegan, Input)
        Input.Finish()
        pcall(firesignal, Inst.InputEnded, Input)
    end

    -- every way to press a control: click signals on it and on buttons in its row first, then mouse
    -- input on them (hover-only InputBegan handlers come last, so they aren't mistaken for the click)
    local function ClickMethods(Target, Scope)
        local Methods = {}
        if not firesignal then
            return Methods
        end
        Scope = Scope or Target
        local List = Scope:GetDescendants()
        table.insert(List, 1, Scope)
        if Target ~= Scope then
            table.insert(List, 1, Target)
        end
        local Done = {}
        for _, Inst in List do
            if Inst:IsA("GuiButton") and not Done[Inst] then
                Done[Inst] = true
                local Added = false
                for _, Signal in { Inst.MouseButton1Click, Inst.Activated } do
                    if HasConnections(Signal) ~= false then
                        table.insert(Methods, function()
                            pcall(firesignal, Signal)
                        end)
                        Added = true
                        break
                    end
                end
                if not Added and HasConnections(Inst.MouseButton1Down) then
                    table.insert(Methods, function()
                        local Center = Inst.AbsolutePosition + Inst.AbsoluteSize / 2
                        pcall(firesignal, Inst.MouseButton1Down, Center.X, Center.Y)
                        pcall(firesignal, Inst.MouseButton1Up, Center.X, Center.Y)
                    end)
                end
            end
        end
        for _, Inst in List do
            if Inst:IsA("GuiObject") and (HasConnections(Inst.InputBegan) or HasConnections(Inst.InputEnded)) then
                table.insert(Methods, function()
                    FireInput(Inst, Inst.AbsolutePosition + Inst.AbsoluteSize / 2)
                end)
            end
        end
        return Methods
    end

    -- presses the original control; works even while its page / this tab is hidden
    local function PressForeign(Target, Scope)
        local Method = ClickMethods(Target, Scope)[1]
        if Method then
            Method()
            return true
        end
        if State.OnScreen and Target.AbsoluteSize.X > 0 then
            Library:VirtualClick(Library:ToOurSpace(Target) + Target.AbsoluteSize / 2, Target)
            return true
        end
        Library:Notify("Open this OffLoad tab so that button can be pressed", 3)
        return false
    end

    -- Presses until Check() is true (trying each method in turn); remembers what worked.
    -- Runs in the background; Busy is true while it works.
    local function PressUntil(Target, Scope, Check, Memory)
        Memory.Busy = os.clock()
        task.spawn(function()
            local Methods = ClickMethods(Target, Scope)
            if State.OnScreen and Target.AbsoluteSize.X > 0 then
                table.insert(Methods, function()
                    Library:VirtualClick(Library:ToOurSpace(Target) + Target.AbsoluteSize / 2, Target)
                end)
            end
            if Memory.Best and Methods[Memory.Best] then
                table.insert(Methods, 1, table.remove(Methods, Memory.Best))
            end
            for Index, Method in Methods do
                Method()
                Memory.Busy = os.clock()
                -- give its animation time before deciding it didn't work (so it isn't pressed twice)
                local Worked = false
                for _ = 1, 8 do
                    task.wait(0.1)
                    if Check() then
                        Worked = true
                        break
                    end
                end
                if Worked then
                    Memory.Best = Index
                    Memory.Busy = nil
                    return
                end
            end
            Memory.Busy = nil
            Library:Notify("Couldn't change that in the loaded UI. Open its OffLoad tab and try again.", 3)
        end)
    end

    -- a slider in a row: the bar, its fill, and the number it shows
    local function FindSlider(Scope)
        for _, Bar in Scope:GetDescendants() do
            if Bar:IsA("GuiObject") and not Bar:IsA("TextLabel") and not Bar:IsA("TextBox") then
                local Size = Bar.AbsoluteSize
                if Size.Y > 1 and Size.Y <= 24 and Size.X > Size.Y * 5 then
                    for _, Fill in Bar:GetChildren() do
                        if
                            (Fill:IsA("Frame") or Fill:IsA("ImageLabel") or Fill:IsA("CanvasGroup"))
                            and not (Bar:IsA("TextButton") and PlainText(Bar.Text) ~= "")
                            and math.abs(Fill.AbsoluteSize.Y - Size.Y) <= 2
                            and Fill.AbsoluteSize.X <= Size.X + 1
                            and Fill.AbsolutePosition.X - Bar.AbsolutePosition.X <= 2
                        then
                            local ValueText
                            for _, Inst in Scope:GetDescendants() do
                                if Inst:IsA("TextBox") and Inst.Text:match("%d") then
                                    ValueText = Inst
                                    break
                                end
                            end
                            if not ValueText then
                                for _, Inst in Scope:GetDescendants() do
                                    if Inst:IsA("TextLabel") and Inst.Text:match("^%s*%-?[%d%.,]+") then
                                        ValueText = Inst
                                        break
                                    end
                                end
                            end
                            -- without a number shown, only a part-filled bar is clearly a slider (not a button)
                            local Ratio = Fill.AbsoluteSize.X / Size.X
                            if ValueText or (Ratio > 0.02 and Ratio < 0.98) then
                                return { Bar = Bar, Fill = Fill, Text = ValueText }
                            end
                        end
                    end
                end
            end
        end
        return nil
    end
    local function NumberIn(Text)
        local Raw = tostring(Text or ""):gsub(",", ""):match("%-?%d+%.?%d*")
        return Raw and tonumber(Raw)
    end

    --// matching controls: the loaded library's own element objects (exact values, works hidden) \\--
    local SplitOwned = setmetatable({}, { __mode = "k" }) -- our split elements (never "found")
    local SplitIdx = {} -- registry entries to remove on rebuild
    local SplitSync = nil

    local function ValueField(Object)
        for _, Field in { "CurrentValue", "CurrentOption", "Value", "State", "Toggled", "Enabled" } do
            local Value = rawget(Object, Field)
            if Value ~= nil then
                return Field, Value
            end
        end
        return nil
    end

    -- tables in memory whose name matches a label and that can be Set
    local function FindObjects(Labels)
        local Found = {}
        if typeof(getgc) ~= "function" then
            return Found
        end
        local Own = {}
        for _, Registry in { Library.Toggles, Library.Options } do
            for _, Element in Registry do
                Own[Element] = true
            end
        end
        local Ok, Objects = pcall(getgc, true)
        if not Ok or typeof(Objects) ~= "table" then
            return Found
        end
        for _, Object in Objects do
            if typeof(Object) == "table" and not Own[Object] and not SplitOwned[Object] then
                -- rawget never runs a table's metamethods, so this is safe and quick on anything
                local Name = rawget(Object, "Name") or rawget(Object, "Title") or rawget(Object, "Text")
                if typeof(Name) == "string" and #Name < 80 then
                    local Key = Name:lower()
                    if not Labels[Key] and Name:find("<", 1, true) then
                        Key = PlainText(Name):lower()
                    end
                    if Labels[Key] and ValueField(Object) then
                        local Oks, Set = pcall(function()
                            return Object.Set or Object.SetValue
                        end)
                        if Oks and typeof(Set) == "function" then
                            Found[Key] = Found[Key] or {}
                            table.insert(Found[Key], Object)
                        end
                    end
                end
            end
        end
        return Found
    end

    local function StringList(List)
        local Out = {}
        if typeof(List) == "table" then
            for Key, Value in List do
                if typeof(Key) == "number" then
                    table.insert(Out, tostring(Value))
                elseif Value == true then
                    table.insert(Out, tostring(Key))
                end
            end
        end
        return Out
    end

    -- what kind of control an element object is, and how to read / set it
    local function Describe(Object)
        local Field, Value = ValueField(Object)
        local Set = Object.Set or Object.SetValue
        local function Read()
            return rawget(Object, Field)
        end
        local function Write(NewValue)
            return pcall(Set, Object, NewValue)
        end
        local Options = rawget(Object, "Options") or rawget(Object, "Values")
        if typeof(Options) == "table" and #StringList(Options) > 0 then
            local Multi = rawget(Object, "MultipleOptions") == true or rawget(Object, "Multi") == true
            return {
                Kind = "dropdown",
                Values = StringList(Options),
                Multi = Multi,
                Read = function()
                    local Current = Read()
                    if typeof(Current) == "table" then
                        local List = StringList(Current)
                        return Multi and List or List[1]
                    end
                    return Current ~= nil and tostring(Current) or nil
                end,
                Write = function(NewValue)
                    -- some libraries take a list ({ "Option" }), others the option itself
                    if typeof(Read()) == "table" then
                        return Write(Multi and NewValue or { NewValue })
                    end
                    return Write(NewValue)
                end,
            }
        elseif typeof(Value) == "boolean" then
            return { Kind = "toggle", Read = Read, Write = Write }
        elseif typeof(Value) == "number" then
            local Range = rawget(Object, "Range")
            local Min = typeof(Range) == "table" and tonumber(Range[1]) or tonumber(rawget(Object, "Min"))
            local Max = typeof(Range) == "table" and tonumber(Range[2]) or tonumber(rawget(Object, "Max"))
            if not Min or not Max or Max <= Min then
                return nil
            end
            local Step = tonumber(rawget(Object, "Increment")) or tonumber(rawget(Object, "Rounding"))
            local Rounding = 0
            if Step and Step > 0 and Step < 1 then
                Rounding = math.min(#tostring(Step):gsub("^%d*%.?", ""), 3)
            elseif rawget(Object, "Rounding") and tonumber(rawget(Object, "Rounding")) then
                Rounding = math.clamp(tonumber(rawget(Object, "Rounding")), 0, 3)
            end
            return { Kind = "slider", Min = Min, Max = Max, Rounding = Rounding, Suffix = tostring(rawget(Object, "Suffix") or ""), Read = Read, Write = Write }
        elseif typeof(Value) == "string" then
            return { Kind = "input", Read = Read, Write = Write }
        end
        return nil
    end

    --// fallbacks from the UI itself \\--
    -- switch-shaped things (a track with a round knob inside) in a scope
    local function FindSwitches(Scope)
        local Found = {}
        for _, Track in Scope:GetDescendants() do
            if Track:IsA("GuiObject") and not Track:IsA("TextLabel") and not Track:IsA("TextBox") then
                local Size = Track.AbsoluteSize
                if Size.Y > 6 and Size.Y <= 40 and Size.X / Size.Y >= 1.4 and Size.X / Size.Y <= 3.2 then
                    for _, Knob in Track:GetChildren() do
                        if Knob:IsA("GuiObject") then
                            local K = Knob.AbsoluteSize
                            if K.Y > 2 and K.Y <= Size.Y and K.X <= Size.X * 0.7 and math.abs(K.X - K.Y) <= math.max(3, K.Y * 0.35) then
                                table.insert(Found, { Track, Knob })
                                break
                            end
                        end
                    end
                end
            end
        end
        return Found
    end
    local function LooksLikeSlider(Row)
        for _, Bar in Row:GetDescendants() do
            if Bar:IsA("GuiObject") and not Bar:IsA("TextLabel") then
                local Size = Bar.AbsoluteSize
                if Size.Y > 1 and Size.Y <= 24 and Size.X > Size.Y * 5 then
                    for _, Fill in Bar:GetChildren() do
                        if Fill:IsA("GuiObject") and math.abs(Fill.AbsoluteSize.Y - Size.Y) <= 2 and Fill.AbsoluteSize.X < Size.X - 1 then
                            return true
                        end
                    end
                end
            end
        end
        return false
    end

    local MakeSliderInfo
    -- A slider read from the UI. Its range isn't shown, so it's measured once by moving it to each
    -- end and putting it back. Set by pressing the bar at the right spot, or typing in its number box.
    function MakeSliderInfo(Slider, Scope)
        local Bar, Fill, ValueText = Slider.Bar, Slider.Fill, Slider.Text
        local function Ratio()
            return math.clamp(Fill.AbsoluteSize.X / math.max(Bar.AbsoluteSize.X, 1), 0, 1)
        end
        local function ReadRaw()
            return ValueText and NumberIn(ValueText.Text) or nil
        end
        -- things on the bar that react to a press
        local Pressables = { Bar }
        for _, Inst in Scope:GetDescendants() do
            if Inst ~= Bar and Inst:IsA("GuiObject") and (Inst:IsDescendantOf(Bar) or Bar:IsDescendantOf(Inst)) then
                table.insert(Pressables, Inst)
            end
        end
        local function PressAt(Fraction)
            local Point = Vector2.new(Bar.AbsolutePosition.X + Bar.AbsoluteSize.X * Fraction, Bar.AbsolutePosition.Y + Bar.AbsoluteSize.Y / 2)
            for _, Inst in Pressables do
                if HasConnections(Inst.InputBegan) then
                    FireInput(Inst, Point)
                    return true
                end
                if Inst:IsA("GuiButton") and HasConnections(Inst.MouseButton1Down) then
                    pcall(firesignal, Inst.MouseButton1Down, Point.X, Point.Y)
                    pcall(firesignal, Inst.MouseButton1Up, Point.X, Point.Y)
                    return true
                end
            end
            return false
        end
        if not firesignal then
            return nil
        end

        local Start, StartRatio = ReadRaw(), Ratio()
        local Min, Max, Percent = nil, nil, ValueText == nil
        if PressAt(-0.2) then
            task.wait(0.3)
            local Low, LowRatio = ReadRaw(), Ratio()
            PressAt(1.2)
            task.wait(0.3)
            local High, HighRatio = ReadRaw(), Ratio()
            if Percent then
                if HighRatio - LowRatio > 0.5 then
                    Min, Max = 0, 100
                end
            elseif Low and High and High > Low then
                Min, Max = Low, High
            end
            -- put it back
            if Min then
                PressAt(Percent and StartRatio or ((Start or Min) - Min) / (Max - Min))
                task.wait(0.2)
            end
        end
        if not Min then
            return nil
        end
        local Decimals = 0
        for _, Value in { Start, Min, Max } do
            local Fraction = tostring(Value or ""):match("%.(%d+)")
            if Fraction then
                Decimals = math.max(Decimals, math.min(#Fraction, 3))
            end
        end
        local function Read()
            if Percent then
                return math.floor(Ratio() * 100 + 0.5)
            end
            return ReadRaw()
        end
        local Memory = {}
        return {
            Kind = "slider",
            Min = Min,
            Max = Max,
            Rounding = Decimals,
            Suffix = Percent and "%" or "",
            Read = function()
                if Memory.Busy and os.clock() - Memory.Busy < 1 then
                    return nil
                end
                return Read()
            end,
            Write = function(Value)
                Memory.Busy = os.clock()
                -- a number box sets it exactly; otherwise press the bar at that spot
                if ValueText and ValueText:IsA("TextBox") then
                    ValueText.Text = tostring(Value)
                    pcall(firesignal, ValueText.FocusLost, true)
                    task.delay(0.3, function()
                        local Now = Read()
                        if Now and math.abs(Now - Value) > (Max - Min) * 0.02 then
                            PressAt((Value - Min) / (Max - Min))
                        end
                    end)
                else
                    PressAt((Value - Min) / (Max - Min))
                end
            end,
        }
    end

    local function SplitToTabs()
        local Main = State.Main and (State.Canvas or State.Main) -- the window and its pieces
        if not Main then
            return
        end
        ClearSplit()
        for Idx, Registry in SplitIdx do
            Registry[Idx] = nil
        end
        table.clear(SplitIdx)

        -- 1. everything clickable / typeable, with its label, row and page
        local Items, Seen = {}, {}
        local function Add(Target)
            if #Items >= 200 then
                return
            end
            local Label, Row = LabelFor(Target, Main)
            if not Label then
                return
            end
            local Key = Row or Target
            if Seen[Key] then
                return
            end
            Seen[Key] = true
            -- HasRow: the label came from the row around it (a toggle / slider row), not the control itself
            table.insert(Items, { Target = Target, Row = Row or Target.Parent, HasRow = Row ~= nil, Label = Label:sub(1, 48), Page = PageOf(Target, Main) })
        end
        -- real buttons first, so a row's hover effect (InputBegan on the frame) isn't taken for its click
        local Everything = Main:GetDescendants()
        for _, Inst in Everything do
            if Inst:IsA("GuiButton") or Inst:IsA("TextBox") then
                Add(Inst)
            end
        end
        for _, Inst in Everything do
            if
                getconnections
                and (Inst:IsA("Frame") or Inst:IsA("ImageLabel") or Inst:IsA("TextLabel"))
                and Inst.AbsoluteSize.Y <= 90
                and not Inst:FindFirstAncestorWhichIsA("GuiButton")
                and not Inst:FindFirstChildWhichIsA("GuiButton", true)
                and HasConnections(Inst.InputBegan)
            then
                Add(Inst) -- libraries that make buttons from frames
            end
        end
        if #Items == 0 then
            Library:Notify("Couldn't find any controls in that UI", 3)
            return
        end

        -- 2. the library's own element objects for those labels
        local Labels = {}
        for _, Item in Items do
            Labels[Item.Label:lower()] = true
        end
        local Objects = FindObjects(Labels)
        for _, Item in Items do
            for _, Object in Objects[Item.Label:lower()] or {} do
                local Ok, Info = pcall(Describe, Object)
                if Ok and Info then
                    Item.Info = Info
                    break
                end
            end
        end
        -- a matched dropdown covers its own option buttons
        local DropRows = {}
        for _, Item in Items do
            if Item.Info and Item.Info.Kind == "dropdown" and Item.Row then
                table.insert(DropRows, Item.Row)
            end
        end
        if #DropRows > 0 then
            local Kept = {}
            for _, Item in Items do
                local Inside = false
                for _, Row in DropRows do
                    if Item.Row ~= Row and Item.Target:IsDescendantOf(Row) then
                        Inside = true
                        break
                    end
                end
                if not Inside then
                    table.insert(Kept, Item)
                end
            end
            Items = Kept
        end

        -- 2b. dropdowns the library didn't expose: a header followed by a list of simple option buttons
        local Index = {}
        for Position, Item in Items do
            Index[Item] = Position
        end
        local function Hidden(List, Stop)
            local Node = List
            while Node and Node ~= Stop and Node ~= Main do
                if Node:IsA("GuiObject") and (not Node.Visible or Node.AbsoluteSize.Y <= 2) then
                    return true
                end
                Node = Node.Parent
            end
            return false
        end
        local Groups, GroupOrder = {}, {}
        for _, Item in Items do
            if not Item.Info and not Item.Target:IsA("TextBox") then
                local List = (Item.HasRow and Item.Row or Item.Target).Parent
                if List and List ~= Main and List ~= Item.Page then
                    if not Groups[List] then
                        Groups[List] = {}
                        table.insert(GroupOrder, List)
                    end
                    table.insert(Groups[List], Item)
                end
            end
        end
        local IsOption = {}
        for _, List in GroupOrder do
            local Options = Groups[List]
            if #Options >= 2 and #FindSwitches(List) == 0 then
                -- the header: the nearest control just before the options, in the frame around the list
                local Frame = List.Parent
                local Header
                for _ = 1, 3 do
                    if not Frame or Frame == Main or Frame == Options[1].Page then
                        break
                    end
                    local Best
                    for _, Other in Items do
                        if not IsOption[Other] and not Other.Info and Other.Target:IsDescendantOf(Frame) and not Other.Target:IsDescendantOf(List) then
                            if Index[Other] < Index[Options[1]] and (not Best or Index[Other] > Index[Best]) then
                                Best = Other
                            end
                        end
                    end
                    if Best then
                        Header = Best
                        break
                    end
                    Frame = Frame.Parent
                end
                -- header and options in the same list: the first entry names one of the others
                if not Header and #Options >= 3 then
                    local FirstText = (TextOf(Options[1].Target) .. " " .. Options[1].Label):lower()
                    for Position = 2, #Options do
                        local Label = Options[Position].Label:lower()
                        if Label ~= FirstText and FirstText:find(Label, 1, true) then
                            Header = table.remove(Options, 1)
                            Frame = List
                            break
                        end
                    end
                end
                if Header then
                    local HeaderText = (TextOf(Header.Target) .. " " .. Header.Label):lower()
                    local Named = false
                    for _, Option in Options do
                        if HeaderText:find(Option.Label:lower(), 1, true) then
                            Named = true
                            break
                        end
                    end
                    -- a closed list, or a header that names one of the options = a dropdown
                    if Named or Hidden(List, Frame) then
                        for _, Option in Options do
                            IsOption[Option] = true
                        end
                        Header.Dropdown = { Options = Options, List = List, Frame = Frame, Header = Header.Target }
                    end
                end
            end
        end
        -- section headers (a "row" that holds other controls) aren't controls themselves
        local Headers = {}
        local Kept = {}
        for _, Item in Items do
            local Container = false
            if Item.HasRow and not Item.Dropdown and not Item.Info then
                for _, Other in Items do
                    if Other ~= Item and not IsOption[Other] and Other.Target:IsDescendantOf(Item.Row) then
                        Container = true
                        break
                    end
                end
            end
            if Container then
                table.insert(Headers, Item)
            elseif not IsOption[Item] then
                table.insert(Kept, Item)
            end
        end
        Items = Kept

        -- 3. the loaded UI's tabs: press each tab button once and see which page it shows
        local function PageShown(Page)
            local Node = Page
            while Node and Node ~= Main.Parent do
                if Node:IsA("GuiObject") and not Node.Visible then
                    return false
                end
                Node = Node.Parent
            end
            -- paged layouts keep every page visible and slide them, so it also has to be over the window
            local P, S = Page.AbsolutePosition, Page.AbsoluteSize
            local M, MS = Main.AbsolutePosition, Main.AbsoluteSize
            local Wide = math.min(P.X + S.X, M.X + MS.X) - math.max(P.X, M.X)
            local Tall = math.min(P.Y + S.Y, M.Y + MS.Y) - math.max(P.Y, M.Y)
            return S.X > 0 and Wide > S.X * 0.5 and Tall > 0
        end
        local function Plain(Item)
            if Item.Info or Item.Dropdown or Item.Target:IsA("TextBox") then
                return false
            end
            return #FindSwitches(Item.HasRow and Item.Row or Item.Target) == 0
        end

        -- Content pages: the frame holding the most page-containing children is the page container;
        -- each child is one tab's page (some UIs wrap each page's scroll area in another frame).
        local Children, PageSet = {}, {}
        for _, Item in Items do
            if Item.Page then
                PageSet[Item.Page] = true
            end
        end
        for Page in PageSet do
            local Node = Page
            while Node and Node ~= Main and Node.Parent do
                local Parent = Node.Parent
                Children[Parent] = Children[Parent] or {}
                Children[Parent][Node] = true
                if Parent == Main then
                    break
                end
                Node = Parent
            end
        end
        local Container, BestCount = nil, 1
        for Parent, Set in Children do
            local Count = 0
            for _ in Set do
                Count += 1
            end
            if Count > BestCount or (Count == BestCount and Container and Parent:IsDescendantOf(Container)) then
                Container, BestCount = Parent, Count
            end
        end
        local UnitCache = {}
        local function UnitOf(Item)
            if UnitCache[Item] == nil then
                local Unit = false
                if Container then
                    local Node = Item.Target
                    while Node and Node ~= Main do
                        if Node.Parent == Container then
                            Unit = Node
                            break
                        end
                        Node = Node.Parent
                    end
                end
                UnitCache[Item] = Unit
            end
            return UnitCache[Item]
        end
        local Biggest
        if Container then
            Biggest = {}
            for _, Item in Items do
                local Unit = UnitOf(Item)
                if Unit and not table.find(Biggest, Unit) then
                    table.insert(Biggest, Unit)
                end
            end
            if #Biggest < 2 then
                Biggest = nil
            end
        end
        local GroupsByPage, GroupKeys = {}, {}
        for _, Item in Items do
            local Key = UnitOf(Item) or Item.Page
            if GroupsByPage[Key] == nil then
                GroupsByPage[Key] = {}
                table.insert(GroupKeys, Key)
            end
            table.insert(GroupsByPage[Key], Item)
        end

        -- Only a group of plain buttons outside the pages, about as many as there are pages, is
        -- test-pressed; it stops if the first presses don't switch pages, so real actions aren't pressed.
        local TabBar, TabOf = nil, {}
        if Biggest then
            for _, Key in GroupKeys do
                local Group = {}
                for _, Item in GroupsByPage[Key] do
                    if Plain(Item) then
                        table.insert(Group, Item)
                    end
                end
                local Content = {}
                for _, Page in Biggest do
                    if Page ~= Key then
                        table.insert(Content, Page)
                    end
                end
                local AllPlain = #Group == #GroupsByPage[Key]
                if (Key == false or AllPlain) and #Group >= 2 and #Content >= 2 and math.abs(#Group - #Content) <= 2 then
                    Library:Notify("SplitToTabs: reading the UI's tabs...", 2)
                    local Start = {}
                    for _, Page in Content do
                        if PageShown(Page) then
                            table.insert(Start, Page)
                        end
                    end
                    local function ShownNow()
                        local Shown, Number = nil, 0
                        for _, Page in Content do
                            if PageShown(Page) then
                                Shown, Number = Page, Number + 1
                            end
                        end
                        return Number == 1 and Shown or nil
                    end
                    local Map, Count, Mapped = {}, 0, {}
                    local Previous = ShownNow()
                    for Position, TabItem in Group do
                        PressForeign(TabItem.Target)
                        task.wait(0.35)
                        local Shown = ShownNow()
                        -- only a press that switched the page tells us which page it's for
                        if Shown and Shown ~= Previous and not Map[Shown] then
                            Map[Shown] = TabItem
                            Mapped[TabItem] = true
                            Count += 1
                        end
                        Previous = Shown or Previous
                        if Position >= 3 and Count == 0 then
                            break -- not switching pages: these aren't tab buttons
                        end
                    end
                    -- the page that was showing at the start didn't change when its own button was
                    -- pressed; switch away, then find which button brings it back
                    if Count >= 1 then
                        for _, Page in Content do
                            if not Map[Page] then
                                local Away = next(Mapped)
                                for _, TabItem in Group do
                                    if not Mapped[TabItem] and Away then
                                        PressForeign(Away.Target)
                                        task.wait(0.3)
                                        PressForeign(TabItem.Target)
                                        task.wait(0.35)
                                        if ShownNow() == Page then
                                            Map[Page] = TabItem
                                            Mapped[TabItem] = true
                                            Count += 1
                                            break
                                        end
                                    end
                                end
                            end
                        end
                    end
                    if Count == 0 and #Group == #Content then
                        -- pressing didn't work here: tabs and pages are usually in the same order
                        for Position, Page in Content do
                            Map[Page] = Group[Position]
                        end
                        Count = #Content
                    end
                    if Count >= 2 then
                        TabBar, TabOf = Group, Map
                        -- back to the tab it was on
                        if #Start == 1 and Map[Start[1]] then
                            PressForeign(Map[Start[1]].Target)
                        end
                        break
                    end
                end
            end
        end

        -- 4. plan: a Rhyolite tab per loaded-UI tab, a groupbox per section
        local IconWords = {
            farm = "sprout", pet = "paw-print", egg = "egg", collect = "gem", quest = "scroll", minigame = "gamepad-2",
            craft = "hammer", event = "sparkles", teleport = "map-pin", misc = "sliders-horizontal", setting = "settings",
            main = "house", home = "house", shop = "shopping-cart", player = "user", combat = "swords", visual = "eye",
            esp = "eye", auto = "bot", world = "globe", info = "info", credit = "info", upgrade = "circle-arrow-up",
            rebirth = "refresh-cw", fish = "fish", mine = "pickaxe", boss = "skull", game = "gamepad-2",
        }
        local function IconFor(Name, TabItem)
            if TabItem then
                local Candidates = TabItem.Target:GetDescendants()
                table.insert(Candidates, 1, TabItem.Target)
                for _, Inst in Candidates do
                    if (Inst:IsA("ImageLabel") or Inst:IsA("ImageButton")) and Inst.Image ~= "" and Inst.ImageRectSize.X == 0 and IsValidCustomIcon(Inst.Image) then
                        return Inst.Image -- the loaded UI's own icon
                    end
                end
            end
            local Lower = Name:lower()
            for Word, Icon in IconWords do
                if Lower:find(Word, 1, true) then
                    return Icon
                end
            end
            return "app-window"
        end

        local Plan, PlanOf = {}, {}
        local function NewTab(Name, TabItem)
            local Entry = { Name = Name, Icon = IconFor(Name, TabItem), Items = {} }
            table.insert(Plan, Entry)
            return Entry
        end
        local InTabBar = {}
        if TabBar then
            for _, TabItem in TabBar do
                InTabBar[TabItem] = true
                for Page, Mapped in TabOf do
                    if Mapped == TabItem and not PlanOf[Page] then
                        PlanOf[Page] = NewTab(TabItem.Label, TabItem)
                    end
                end
            end
        end
        local Other
        for _, Item in Items do
            if not InTabBar[Item] then
                local Unit = UnitOf(Item)
                local Entry = Unit and PlanOf[Unit]
                -- with tabs found, things outside every page are window chrome (title etc.)
                if not Entry and not (TabBar and not Unit) then
                    Other = Other or NewTab(TabBar and "More" or (TabName .. " Split"), nil)
                    Entry = Other
                end
                if Entry then
                    table.insert(Entry.Items, Item)
                end
            end
        end

        -- sections: a header the loaded UI has, or a title label above the first control in a frame
        local ScopeSet, HeaderOfRow, SectionCache = {}, {}, {}
        for _, Item in Items do
            ScopeSet[Item.HasRow and Item.Row or Item.Target] = true
        end
        for _, Header in Headers do
            HeaderOfRow[Header.Row] = Header
        end
        local function SectionOf(Item)
            local Node = (Item.HasRow and Item.Row or Item.Target).Parent
            while Node and Node ~= Main and Node ~= Item.Page do
                if SectionCache[Node] == nil then
                    local Name = false
                    if HeaderOfRow[Node] then
                        Name = HeaderOfRow[Node].Label
                    else
                        for _, Inst in Node:GetDescendants() do
                            if ScopeSet[Inst] then
                                break -- reached the first control: no title above it at this level
                            end
                            if Inst:IsA("TextLabel") then
                                local Text = TextOf(Inst)
                                if #Text > 1 then
                                    Name = Text:sub(1, 40)
                                    break
                                end
                            end
                        end
                    end
                    SectionCache[Node] = Name
                end
                if SectionCache[Node] then
                    return SectionCache[Node]
                end
                Node = Node.Parent
            end
            return nil
        end

        local Boxes = {}
        for _, Entry in Plan do
            if #Entry.Items > 0 then
                local Name, Extra = Entry.Name, 2
                while Library.Tabs[Name] do
                    Name = Entry.Name .. " " .. Extra
                    Extra += 1
                end
                Entry.Tab = Window:AddTab(Name, Entry.Icon)
                table.insert(SplitTabs, Entry.Tab)

                local Sections, SectionOrder = {}, {}
                for _, Item in Entry.Items do
                    local Section = SectionOf(Item) or "General"
                    if not Sections[Section] then
                        Sections[Section] = {}
                        table.insert(SectionOrder, Section)
                    end
                    table.insert(Sections[Section], Item)
                end
                -- left / right: each box goes in the shorter column
                local Load, Used = { 0, 0 }, {}
                for _, Section in SectionOrder do
                    local Side = Load[1] <= Load[2] and 1 or 2
                    Load[Side] += #Sections[Section] + 2
                    local BoxName, Number = Section, 2
                    while Used[BoxName] do
                        BoxName = Section .. " " .. Number
                        Number += 1
                    end
                    Used[BoxName] = true
                    table.insert(Boxes, { Tab = Entry.Tab, Name = BoxName, Side = Side, Items = Sections[Section] })
                end
            end
        end

        Library.SplitCounter = (Library.SplitCounter or 0) + 1
        local Prefix = "Split_" .. Library.SplitCounter .. "_"
        local Synced = {} -- { Element, Read, Multi }
        local Counts = { toggle = 0, slider = 0, dropdown = 0, input = 0, button = 0, skipped = 0 }
        local Number = 0
        local UsedBars = {}

        local function Register(Element, Registry, Idx)
            SplitOwned[Element] = true
            SplitIdx[Idx] = Registry
        end

        for _, BoxPlan in Boxes do
            local SplitTab = BoxPlan.Tab
            local Box = BoxPlan.Side == 2 and SplitTab:AddRightGroupbox(BoxPlan.Name) or SplitTab:AddLeftGroupbox(BoxPlan.Name)
            table.insert(SplitBoxes, Box)
            -- keep it where it was put even if a saved groupbox position says otherwise
            local function Pin()
                local Side = SplitTab.Sides and SplitTab.Sides[BoxPlan.Side]
                if Side and Box.BoxHolder and Box.BoxHolder.Parent and Box.BoxHolder.Parent ~= Side then
                    Box.BoxHolder.Parent = Side
                end
            end
            Pin()
            task.defer(Pin)
            task.delay(0.5, Pin)

            for _, Item in BoxPlan.Items do
                Number += 1
                local Idx = Prefix .. Number
                local Alive = function()
                    return Item.Target.Parent ~= nil and State.Main ~= nil and Item.Target:IsDescendantOf(State.Canvas or State.Main)
                end
                local Info = Item.Info

                if not Info and Item.Dropdown then
                    local Drop = Item.Dropdown
                    local Values, ByName = {}, {}
                    for _, Option in Drop.Options do
                        if not ByName[Option.Label] then
                            ByName[Option.Label] = Option
                            table.insert(Values, Option.Label)
                        end
                    end
                    -- sorted longest first, so "Rare" doesn't match inside "Rarest"
                    local Longest = table.clone(Values)
                    table.sort(Longest, function(A, B)
                        return #A > #B
                    end)
                    Info = {
                        Kind = "dropdown",
                        Values = Values,
                        Multi = false,
                        Read = function()
                            local Text = ""
                            local Scan
                            if Drop.List == Drop.Frame then
                                Scan = Drop.Header:GetDescendants()
                                table.insert(Scan, Drop.Header)
                            else
                                Scan = Drop.Frame:GetDescendants()
                            end
                            for _, Inst in Scan do
                                if Drop.List == Drop.Frame or not Inst:IsDescendantOf(Drop.List) then
                                    local Part = TextOf(Inst)
                                    if Part ~= "" then
                                        Text ..= " " .. Part:lower()
                                    end
                                end
                            end
                            for _, Value in Longest do
                                if Text:find(Value:lower(), 1, true) then
                                    return Value
                                end
                            end
                            return Drop.Last
                        end,
                        Write = function(Value)
                            local Option = ByName[Value]
                            if Option and Option.Target.Parent then
                                Drop.Last = Value
                                PressForeign(Option.Target)
                            end
                        end,
                    }
                    -- "Rebirth button (Best affordable)" -> "Rebirth button"
                    local Clean = Item.Label:gsub("%s*%(([^()]*)%)%s*$", function(Inner)
                        return ByName[Inner] and "" or nil
                    end)
                    if #Clean > 1 then
                        Item.Label = Clean
                    end
                end

                if not Info then
                    -- no element object: work from the UI
                    local Scope = Item.HasRow and Item.Row or Item.Target
                    -- a slider first (the control found may be its number box), in the row or just around it
                    local Slider
                    for _, Around in { Scope, Scope.Parent } do
                        if Around and Around ~= Main and Around ~= Item.Page and Around:IsA("GuiObject") and Around.AbsoluteSize.Y <= 90 then
                            Slider = FindSlider(Around)
                            if Slider then
                                Scope = Around
                                break
                            end
                        end
                    end
                    if Slider then
                        if UsedBars[Slider.Bar] then
                            continue -- another control of the same slider
                        end
                        UsedBars[Slider.Bar] = true
                        Info = MakeSliderInfo(Slider, Scope)
                        if not Info then
                            Counts.skipped += 1
                            continue -- couldn't move it from here: use the live view for it
                        end
                    elseif Item.Target:IsA("TextBox") then
                        Info = {
                            Kind = "input",
                            Read = function()
                                return Item.Target.Text
                            end,
                            Write = function(Text)
                                Item.Target.Text = Text
                                if firesignal then
                                    pcall(firesignal, Item.Target.FocusLost, true)
                                end
                            end,
                        }
                    else
                        -- the switch inside the control (or its row); exactly one, so a section
                        -- full of toggles doesn't count as one
                        local Track, Knob
                        if Scope.AbsoluteSize.Y <= 90 then
                            local Switches = FindSwitches(Scope)
                            if #Switches == 1 then
                                Track, Knob = Switches[1][1], Switches[1][2]
                            end
                        end
                        if Track then
                            local Memory = {}
                            local function IsOn()
                                return Knob.AbsolutePosition.X + Knob.AbsoluteSize.X / 2 > Track.AbsolutePosition.X + Track.AbsoluteSize.X / 2
                            end
                            Info = {
                                Kind = "toggle",
                                Read = function()
                                    if Memory.Busy and os.clock() - Memory.Busy < 3 then
                                        return nil -- still switching
                                    end
                                    return IsOn()
                                end,
                                Write = function(NewValue)
                                    if IsOn() ~= NewValue and not Memory.Busy then
                                        PressUntil(Item.Target, Scope, function()
                                            return IsOn() == NewValue
                                        end, Memory)
                                    end
                                end,
                            }
                        end
                    end
                end

                if not Info and getconnections and #ClickMethods(Item.Target, Item.Target) == 0 then
                    Counts.skipped += 1
                    continue -- nothing happens when it's pressed (a title, a label)
                end
                local Kind = Info and Info.Kind or "button"
                Counts[Kind] += 1
                if Kind == "toggle" then
                    local Element
                    Element = Box:AddToggle(Idx, {
                        Text = Item.Label,
                        Default = Info.Read() == true,
                        Callback = function(Value)
                            if Alive() and Info.Read() ~= Value then
                                Info.Write(Value)
                            end
                        end,
                    })
                    Element = Library.Toggles[Idx] or Element
                    Register(Element, Library.Toggles, Idx)
                    table.insert(Synced, { Element = Element, Read = Info.Read })
                elseif Kind == "slider" then
                    local Current = tonumber(Info.Read()) or Info.Min
                    local Element = Box:AddSlider(Idx, {
                        Text = Item.Label,
                        Default = math.clamp(Current, Info.Min, Info.Max),
                        Min = Info.Min,
                        Max = Info.Max,
                        Rounding = Info.Rounding,
                        Suffix = Info.Suffix ~= "" and (" " .. Info.Suffix) or "",
                        Callback = function(Value)
                            if Alive() and tonumber(Info.Read()) ~= Value then
                                Info.Write(Value)
                            end
                        end,
                    })
                    Element = Library.Options[Idx] or Element
                    Register(Element, Library.Options, Idx)
                    table.insert(Synced, { Element = Element, Read = Info.Read })
                elseif Kind == "dropdown" then
                    local Element = Box:AddDropdown(Idx, {
                        Text = Item.Label,
                        Values = Info.Values,
                        Multi = Info.Multi,
                        AllowNull = true,
                        Callback = function(Value)
                            if not Alive() then
                                return
                            end
                            if Info.Multi then
                                local List = StringList(Value)
                                local Current = Info.Read() or {}
                                if table.concat(List, "\0") ~= table.concat(Current, "\0") then
                                    Info.Write(List)
                                end
                            elseif Value ~= nil and Info.Read() ~= Value then
                                Info.Write(Value)
                            end
                        end,
                    })
                    Element = Library.Options[Idx] or Element
                    Register(Element, Library.Options, Idx)
                    table.insert(Synced, { Element = Element, Read = Info.Read, Multi = Info.Multi })
                elseif Kind == "input" then
                    local Element = Box:AddInput(Idx, {
                        Text = Item.Label,
                        Default = tostring(Info.Read() or ""),
                        Finished = true,
                        ClearTextOnFocus = false,
                        Callback = function(Value)
                            if Alive() and Info.Read() ~= Value then
                                Info.Write(Value)
                            end
                        end,
                    })
                    Element = Library.Options[Idx] or Element
                    Register(Element, Library.Options, Idx)
                    table.insert(Synced, { Element = Element, Read = Info.Read })
                else
                    Box:AddButton({
                        Text = Item.Label,
                        Func = function()
                            if Alive() then
                                PressForeign(Item.Target)
                            else
                                Library:Notify("That control is gone (the UI rebuilt itself). Press SplitToTabs again.", 3)
                            end
                        end,
                    })
                end
            end
        end

        -- keep them in step with the loaded UI (changes made there, or by its own script)
        local Token = {}
        SplitSync = Token
        task.spawn(function()
            while SplitSync == Token and State.Main and not Library.Unloaded do
                task.wait(0.4)
                for _, Sync in Synced do
                    local Ok, Value = pcall(Sync.Read)
                    if Ok and Value ~= nil then
                        local Element = Sync.Element
                        local Current = Element.Value
                        local Same
                        if Sync.Multi then
                            local Want = {}
                            for _, Option in Value do
                                Want[Option] = true
                            end
                            Same = true
                            for Option, On in Current or {} do
                                if On and not Want[Option] then
                                    Same = false
                                end
                            end
                            for Option in Want do
                                if not (Current or {})[Option] then
                                    Same = false
                                end
                            end
                            Value = Want
                        else
                            Same = Current == Value or (tonumber(Current) and tonumber(Current) == tonumber(Value))
                        end
                        if not Same then
                            pcall(Element.SetValue, Element, Value)
                        end
                    end
                end
            end
        end)

        local Parts = {}
        for _, Kind in { "toggle", "slider", "dropdown", "input", "button" } do
            if Counts[Kind] > 0 then
                table.insert(Parts, Counts[Kind] .. " " .. Kind .. (Counts[Kind] > 1 and "s" or ""))
            end
        end
        local Text = ("Split into %d tab%s: "):format(#SplitTabs, #SplitTabs == 1 and "" or "s") .. table.concat(Parts, ", ")
        if Counts.skipped > 0 then
            Text ..= (" (%d left out: labels that do nothing, or sliders it couldn't move)"):format(Counts.skipped)
        end
        Library:Notify(Text, 4)
    end
    State.StopSplitSync = function()
        SplitSync = nil
        for Idx, Registry in SplitIdx do
            Registry[Idx] = nil
        end
        table.clear(SplitIdx)
    end

    local Splitting = false
    local SplitButton = Groupbox:AddButton({
        Text = "SplitToTabs",
        Func = function()
            if Splitting then
                return
            end
            Splitting = true
            local Ok, Error = pcall(SplitToTabs)
            Splitting = false
            if not Ok then
                Library:Notify("SplitToTabs failed: " .. tostring(Error), 6)
            end
        end,
    })
    SplitButton:SetVisible(false)

    Tab:Show()

    task.spawn(function()
        local Fn, CompileError
        if typeof(Source) == "function" then
            Fn = Source -- a function that builds a UI (also handy for testing in Studio)
        elseif typeof(loadstring) ~= "function" then
            return Fail("loadstring isn't available here (it needs an executor)")
        else
            Fn, CompileError = loadstring(Source)
        end
        if not Fn then
            return Fail("Script error: " .. tostring(CompileError))
        end

        local Before = ListScreenGuis()
        local RunError = nil
        local Finished = false
        task.spawn(function()
            local Ok, Err = pcall(Fn)
            if not Ok then
                RunError = tostring(Err)
            end
            Finished = true
        end)

        -- Some scripts build their window twice, or rebuild it while starting up. If the window we
        -- picked goes away soon after, look for the new one and show that instead.
        local Attempts = 0
        local Dead = {}
        local Attempt
        function Attempt()
        Attempts += 1

        --// wait for a new window to appear \\--
        local Timeout = Options.Timeout or 25
        local Started = os.clock()
        local Main, Gui
        while os.clock() - Started < Timeout and not Library.Unloaded do
            for Candidate in ListScreenGuis() do
                if not Before[Candidate] and Candidate ~= Library.ScreenGui then
                    local Found = FindMainFrame(Candidate)
                    if Found and not Dead[Found] then
                        Main, Gui = Found, Candidate
                        break
                    end
                end
            end
            if Main then
                break
            end
            if RunError and os.clock() - Started > 3 then
                break
            end
            -- creeps towards 60% while the script downloads / builds
            SetProgress(Progress + (0.6 - Progress) * 0.08, Finished and "Waiting for the UI..." or "Running script...")
            task.wait(0.2)
        end

        if not Main then
            if RunError then
                return Fail("Script error: " .. RunError)
            end
            return Fail("No UI showed up. The script may hide its UI where it can't be found.")
        end

        --// let open animations finish \\--
        SetProgress(0.8, "Found the UI, getting it ready...")
        local LastSize, StableFor = nil, 0
        local WaitStart = os.clock()
        while os.clock() - WaitStart < 6 do
            local Size = Main.AbsoluteSize
            if LastSize and (Size - LastSize).Magnitude < 1 and Main:IsDescendantOf(Gui) then
                StableFor += 0.1
                if StableFor >= 1 then
                    break
                end
            else
                StableFor = 0
            end
            LastSize = Size
            task.wait(0.1)
        end
        local Latest = FindMainFrame(Gui)
        if Latest and not Dead[Latest] then
            Main = Latest
        end
        if not Main.Parent or not Main:IsDescendantOf(Gui) then
            Dead[Main] = true
            if Attempts < 4 then
                return Attempt()
            end
            return Fail("The UI closed before it could be shown")
        end
        local EmbeddedAt = os.clock()
        local Reclaims = 0

        --// show it in the groupbox \\--
        -- The window stays in its own ScreenGui, so its layering (ZIndex) and its layout code keep
        -- working exactly as the script expects. That ScreenGui is drawn just above ours, and the
        -- window is clipped to the groupbox and follows it every frame.
        SetProgress(1, "Done")
        State.Main, State.Gui = Main, Gui
        State.Reloading = nil
        State.Name = TabName
        State.Title = Gui.Name
        State.Owner = Library
        State.Fit = State.Fit == true
        table.insert(Library.LoadedUIs, State)
        State.Original = {
            Parent = Main.Parent,
            AnchorPoint = Main.AnchorPoint,
            Size = Main.Size,
            Position = Main.Position,
            GuiParent = Gui.Parent,
            DisplayOrder = Gui.DisplayOrder,
        }

        local OwnScale = Main:FindFirstChildOfClass("UIScale")
        local function InnerScale()
            return OwnScale and OwnScale.Parent == Main and OwnScale.Scale > 0 and OwnScale.Scale or 1
        end
        local function GuiScale()
            local Scale = Gui:FindFirstChildOfClass("UIScale")
            return Scale and Scale.Scale > 0 and Scale.Scale or 1
        end

        -- Width / Height: the window's size in its own units. Taken from the screen once, then
        -- only from its Size property.
        local Width = Main.AbsoluteSize.X / InnerScale() / GuiScale()
        local Height = Main.AbsoluteSize.Y / InnerScale() / GuiScale()

        -- same place in the UI tree as ours (CoreGui and PlayerGui don't layer with each other)
        pcall(function()
            if ScreenGui.Parent and Gui.Parent ~= ScreenGui.Parent then
                Gui.Parent = ScreenGui.Parent
            end
        end)
        Gui.DisplayOrder = ScreenGui.DisplayOrder + 1

        local Clip = Instance.new("Frame")
        Clip.Name = "RhyoliteViewport"
        Clip.BackgroundTransparency = 1
        Clip.BorderSizePixel = 0
        Clip.ClipsDescendants = true
        Clip.Visible = false
        Clip.Parent = Gui
        local Canvas = Instance.new("Frame")
        Canvas.Name = "Content"
        Canvas.BackgroundTransparency = 1
        Canvas.BorderSizePixel = 0
        Canvas.Parent = Clip
        local CanvasScale = Instance.new("UIScale")
        CanvasScale.Parent = Canvas
        State.Clip = Clip

        State.Canvas = Canvas

        -- Some UIs build the window from separate pieces (title bar, side bar, pages) placed next to
        -- each other instead of inside one frame. Those pieces come into the box too, keeping their
        -- places around the window; otherwise they'd be drawn outside it.
        local Pieces = {} -- { Inst, Rel (to the window's top-left), Size, Original }
        local Pad = { Left = 0, Top = 0, Right = 0, Bottom = 0 } -- room around the window for them
        local function OwnScaleOf(Inst)
            local Scale = Inst:FindFirstChildOfClass("UIScale")
            return Scale and Scale.Scale > 0 and Scale.Scale or 1
        end
        local function UpdatePad()
            local G = GuiScale()
            local Left, Top, Right, Bottom = 0, 0, 0, 0
            local W, H = Width * InnerScale(), Height * InnerScale()
            for _, Piece in Pieces do
                Left = math.max(Left, -Piece.Rel.X)
                Top = math.max(Top, -Piece.Rel.Y)
                Right = math.max(Right, Piece.Rel.X + Piece.Size.X - W)
                Bottom = math.max(Bottom, Piece.Rel.Y + Piece.Size.Y - H)
            end
            Pad.Left, Pad.Top, Pad.Right, Pad.Bottom = Left, Top, Right, Bottom
            return G
        end
        local function TakePiece(Inst, Rel)
            for _, Piece in Pieces do
                if Piece.Inst == Inst then
                    return
                end
            end
            local G = GuiScale()
            local Own = OwnScaleOf(Inst)
            table.insert(Pieces, {
                Inst = Inst,
                Rel = Rel,
                Size = Inst.AbsoluteSize / G,
                Own = Own,
                Original = { Parent = Inst.Parent, Position = Inst.Position, Size = Inst.Size, AnchorPoint = Inst.AnchorPoint },
            })
        end
        do
            local G = GuiScale()
            local ScreenArea = math.max(Gui.AbsoluteSize.X * Gui.AbsoluteSize.Y, 1)
            local function Touches(A, B)
                local Gap = 6
                local AP, AS, BP, BS = A.AbsolutePosition, A.AbsoluteSize, B.AbsolutePosition, B.AbsoluteSize
                return AP.X - Gap < BP.X + BS.X and BP.X - Gap < AP.X + AS.X and AP.Y - Gap < BP.Y + BS.Y and BP.Y - Gap < AP.Y + AS.Y
            end
            local Candidates = {}
            for _, Child in (Main.Parent or Gui):GetChildren() do
                if
                    Child ~= Main
                    and Child ~= Clip
                    and Child:IsA("GuiObject")
                    and Child.Visible
                    and Child.AbsoluteSize.X >= 8
                    and Child.AbsoluteSize.Y >= 8
                    and Child.AbsoluteSize.X * Child.AbsoluteSize.Y < ScreenArea * 0.6
                then
                    table.insert(Candidates, Child)
                end
            end
            local Cluster = { Main }
            local Grew = true
            while Grew do
                Grew = false
                for Index = #Candidates, 1, -1 do
                    local Child = Candidates[Index]
                    for _, Member in Cluster do
                        if Touches(Child, Member) then
                            table.insert(Cluster, Child)
                            table.remove(Candidates, Index)
                            TakePiece(Child, (Child.AbsolutePosition - Main.AbsolutePosition) / G)
                            Grew = true
                            break
                        end
                    end
                end
            end
        end
        State.Pieces = Pieces

        local Pinned
        local function PinPiece(Piece)
            local Position = UDim2.fromOffset(Pad.Left + Piece.Rel.X, Pad.Top + Piece.Rel.Y)
            local Inst = Piece.Inst
            if Inst.AnchorPoint ~= Vector2.zero then
                Inst.AnchorPoint = Vector2.zero
            end
            if Inst.Position ~= Position then
                Inst.Position = Position
            end
            local Size = UDim2.fromOffset(Piece.Size.X / Piece.Own, Piece.Size.Y / Piece.Own)
            if Inst.Size ~= Size then
                Inst.Size = Size
            end
        end
        local function Pin()
            UpdatePad()
            Pinned = UDim2.fromOffset(Pad.Left + Main.AnchorPoint.X * Width * InnerScale(), Pad.Top + Main.AnchorPoint.Y * Height * InnerScale())
            if Main.Position ~= Pinned then
                Main.Position = Pinned
            end
            for _, Piece in Pieces do
                if Piece.Inst.Parent == Canvas then
                    PinPiece(Piece)
                end
            end
        end
        Main.Parent = Canvas
        Main.Size = UDim2.fromOffset(Width, Height)
        for _, Piece in Pieces do
            Piece.Inst.Parent = Canvas
        end
        Pin()

        -- the scroll area in the groupbox (our side); the window is drawn over it
        local Scroller = New("ScrollingFrame", {
            BackgroundTransparency = 1,
            BorderSizePixel = 0,
            CanvasSize = UDim2.fromOffset(Width, Height),
            ElasticBehavior = Enum.ElasticBehavior.Never,
            ScrollBarImageColor3 = "FontColor",
            ScrollBarImageTransparency = 0.5,
            ScrollBarThickness = 6,
            ScrollingDirection = Enum.ScrollingDirection.XY,
            Size = UDim2.fromScale(1, 1),
            Parent = Host,
        })
        local Origin = New("Frame", { -- where the window's top-left is, scrolled
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Parent = Scroller,
        })
        LoadPanel.Visible = false
        PopOutButton:SetVisible(true)

        -- scale from UIScales above a frame (UI Scale setting, DPI)
        local function AncestorScale(From)
            local Value = 1
            local Node = From
            while Node and Node ~= game do
                local Scale = Node:FindFirstChildOfClass("UIScale")
                if Scale and Scale.Scale > 0 then
                    Value *= Scale.Scale
                end
                Node = Node.Parent
            end
            return Value
        end

        local TitleHeight = 30
        local Fitting = false
        local function Refit()
            if Fitting or State.Main ~= Main then
                return
            end
            Fitting = true
            local Size = Main.Size
            if Size.X.Scale == 0 and Size.Y.Scale == 0 and Size.X.Offset > 1 and Size.Y.Offset > 1 then
                Width, Height = Size.X.Offset, Size.Y.Offset
            end
            local Inner, G = InnerScale(), GuiScale()
            UpdatePad()
            local CanvasW = Width * Inner + Pad.Left + Pad.Right
            local CanvasH = Height * Inner + Pad.Top + Pad.Bottom
            local W, H = CanvasW * G, CanvasH * G -- its size on screen at full size
            Canvas.Size = UDim2.fromOffset(CanvasW, CanvasH)

            local K = 1
            if State.Docked then
                local A = AncestorScale(Host)
                local Column = Tab.Sides[1].AbsoluteSize.Y
                local MaxHeight = math.max(Column - 110 * A, 160 * A)
                if State.Fit then
                    local HostWidth = Host.AbsoluteSize.X > 0 and Host.AbsoluteSize.X or W
                    K = math.min(HostWidth / W, MaxHeight / H, 1)
                end
                CanvasScale.Scale = K
                Scroller.CanvasSize = UDim2.fromOffset(W * K / A, H * K / A)
                Origin.Size = UDim2.fromOffset(W * K / A, H * K / A)
                local Wide = W * K > Host.AbsoluteSize.X + 1
                Host.Size = UDim2.new(1, 0, 0, (math.min(H * K, MaxHeight) + (Wide and 8 * A or 0)) / A)
            elseif State.Popout then
                local A = AncestorScale(State.Popout)
                local View = ScreenGui.AbsoluteSize
                K = math.min((View.X * 0.92) / W, (View.Y * 0.85 - TitleHeight * A) / H, 1)
                CanvasScale.Scale = K
                State.Popout.Size = UDim2.fromOffset(W * K / A, H * K / A + TitleHeight)
            end
            Pin()
            Fitting = false
        end

        -- top-bar inset of a ScreenGui (AbsolutePosition starts below it unless IgnoreGuiInset)
        local function Inset(Target)
            local Ignore = Target.IgnoreGuiInset
            pcall(function()
                if Target.ScreenInsets == Enum.ScreenInsets.None then
                    Ignore = true
                end
            end)
            return Ignore and Vector2.zero or GuiService:GetGuiInset()
        end

        local function ShownOnScreen(Inst)
            local Node = Inst
            while Node and Node ~= ScreenGui do
                if Node:IsA("GuiObject") and not Node.Visible then
                    return false
                end
                Node = Node.Parent
            end
            return Node == ScreenGui and ScreenGui.Enabled
        end

        local function Intersect(PosA, SizeA, PosB, SizeB)
            local Min = Vector2.new(math.max(PosA.X, PosB.X), math.max(PosA.Y, PosB.Y))
            local Max = Vector2.new(math.min(PosA.X + SizeA.X, PosB.X + SizeB.X), math.min(PosA.Y + SizeA.Y, PosB.Y + SizeB.Y))
            if Max.X <= Min.X or Max.Y <= Min.Y then
                return nil
            end
            return Min, Max - Min
        end

        -- every frame: put the clip box over the groupbox (or the popped-out window)
        local LastClipPos, LastClipSize, LastCanvasPos
        local function Follow()
            if State.Main ~= Main or not Clip.Parent then
                return
            end
            local Pos, Size, Top
            if State.Docked then
                if Library.Toggled and Library.ActiveTab == Tab and ShownOnScreen(Scroller) then
                    local Bar = Scroller.ScrollBarThickness * AncestorScale(Scroller)
                    local Visible = Scroller.AbsoluteSize
                    local Content = Scroller.AbsoluteCanvasSize
                    local ViewSize = Vector2.new(
                        Visible.X - (Content.Y > Visible.Y + 1 and Bar or 0),
                        Visible.Y - (Content.X > Visible.X + 1 and Bar or 0)
                    )
                    Pos, Size = Scroller.AbsolutePosition, ViewSize
                    local Side = Tab.Sides[1]
                    Pos, Size = Intersect(Pos, Size, Side.AbsolutePosition, Side.AbsoluteSize)
                    if Pos and Library.MainFrame then
                        Pos, Size = Intersect(Pos, Size, Library.MainFrame.AbsolutePosition, Library.MainFrame.AbsoluteSize)
                    end
                    Top = Origin.AbsolutePosition
                end
            elseif State.Popout and State.PopoutBody then
                local Body = State.PopoutBody
                Pos, Size = Body.AbsolutePosition, Body.AbsoluteSize
                Top = Body.AbsolutePosition
            end

            if not Pos then
                Clip.Visible = false
                State.OnScreen = false
                return
            end
            -- our coordinates -> the window's ScreenGui coordinates
            local Shift = Inset(ScreenGui) - Inset(Gui)
            local G = GuiScale()
            local ClipPos = (Pos + Shift) / G
            local ClipSize = Size / G
            local CanvasPos = (Top - Pos) / G
            if ClipPos ~= LastClipPos then
                LastClipPos = ClipPos
                Clip.Position = UDim2.fromOffset(ClipPos.X, ClipPos.Y)
            end
            if ClipSize ~= LastClipSize then
                LastClipSize = ClipSize
                Clip.Size = UDim2.fromOffset(ClipSize.X, ClipSize.Y)
            end
            if CanvasPos ~= LastCanvasPos then
                LastCanvasPos = CanvasPos
                Canvas.Position = UDim2.fromOffset(CanvasPos.X, CanvasPos.Y)
            end
            Clip.Visible = true
            State.OnScreen = true
            State.Rect = { Pos, Size } -- in our ScreenGui's coordinates (used by the controller)
        end

        table.insert(State.Connections, RunService.RenderStepped:Connect(Follow))
        table.insert(State.Connections, Main:GetPropertyChangedSignal("Position"):Connect(function()
            -- the script's own drag code would move it around inside the box
            if Pinned and Main.Position ~= Pinned then
                Main.Position = Pinned
            end
        end))
        table.insert(State.Connections, Main:GetPropertyChangedSignal("Size"):Connect(function()
            task.defer(Refit)
        end))
        local function WatchPiece(Piece)
            local Inst = Piece.Inst
            table.insert(State.Connections, Inst:GetPropertyChangedSignal("Position"):Connect(function()
                if Inst.Parent == Canvas then
                    PinPiece(Piece)
                end
            end))
            local Taken = 0
            table.insert(State.Connections, Inst.AncestryChanged:Connect(function()
                if State.Main == Main and Inst.Parent and Inst.Parent ~= Canvas and Inst:IsDescendantOf(game) and Taken < 6 then
                    Taken += 1
                    task.defer(function()
                        if State.Main == Main and Inst.Parent and Inst.Parent ~= Canvas then
                            Inst.Parent = Canvas
                            PinPiece(Piece)
                        end
                    end)
                end
            end))
        end
        for _, Piece in Pieces do
            WatchPiece(Piece)
        end
        -- A piece the UI shows later (or keeps lined up with the window itself) ends up drawn over
        -- the box from outside it: take it in too.
        local Roots = { Gui }
        if State.Original.Parent and State.Original.Parent ~= Gui then
            table.insert(Roots, State.Original.Parent)
        end
        task.spawn(function()
            while State.Main == Main and Clip.Parent do
                task.wait(1)
                if State.Main ~= Main or not Clip.Visible then
                    continue
                end
                local Area = Canvas.AbsoluteSize
                local From = Canvas.AbsolutePosition
                if Area.X < 2 or Area.Y < 2 then
                    continue
                end
                local Added = false
                for _, Root in Roots do
                    if Root.Parent then
                        for _, Child in Root:GetChildren() do
                            if Child ~= Clip and Child ~= Main and Child:IsA("GuiObject") and Child.Visible and not Child:IsAncestorOf(Clip) then
                                local P, S = Child.AbsolutePosition, Child.AbsoluteSize
                                local Min = Vector2.new(math.max(P.X, From.X), math.max(P.Y, From.Y))
                                local Max = Vector2.new(math.min(P.X + S.X, From.X + Area.X), math.min(P.Y + S.Y, From.Y + Area.Y))
                                local Inside = (Max.X > Min.X and Max.Y > Min.Y) and (Max.X - Min.X) * (Max.Y - Min.Y) or 0
                                -- mostly over the window, and lined up with it at full size: one of its pieces
                                if S.X >= 8 and S.Y >= 8 and Inside >= S.X * S.Y * 0.3 and CanvasScale.Scale > 0.98 then
                                    local G = GuiScale()
                                    TakePiece(Child, (P - Main.AbsolutePosition) / G)
                                    local Piece = Pieces[#Pieces]
                                    if Piece.Inst == Child then
                                        Child.Parent = Canvas
                                        WatchPiece(Piece)
                                        Added = true
                                    end
                                end
                            end
                        end
                    end
                end
                if Added then
                    Refit()
                    Pin()
                end
            end
        end)
        table.insert(State.Connections, Host:GetPropertyChangedSignal("AbsoluteSize"):Connect(function()
            task.defer(Refit)
        end))
        table.insert(State.Connections, Tab.Sides[1]:GetPropertyChangedSignal("AbsoluteSize"):Connect(function()
            task.defer(Refit)
        end))

        -- back to how the script made it (Pop out used to do this; now used on unload)
        local function Restore()
            pcall(function()
                if Main.Parent then
                    Main.Parent = State.Original.Parent
                    Main.AnchorPoint = State.Original.AnchorPoint
                    Main.Size = State.Original.Size
                    Main.Position = State.Original.Position
                end
                for _, Piece in Pieces do
                    local Inst, Original = Piece.Inst, Piece.Original
                    if Inst.Parent and Original.Parent and Original.Parent.Parent then
                        Inst.Parent = Original.Parent
                        Inst.AnchorPoint = Original.AnchorPoint
                        Inst.Size = Original.Size
                        Inst.Position = Original.Position
                    end
                end
                if Gui.Parent then
                    Gui.DisplayOrder = State.Original.DisplayOrder
                    if State.Original.GuiParent and State.Original.GuiParent.Parent then
                        Gui.Parent = State.Original.GuiParent
                    end
                end
            end)
            pcall(function()
                Clip:Destroy()
            end)
        end
        State.Restore = Restore
        Library:OnUnload(function()
            if State.Main == Main then
                Disconnect()
                Restore()
            end
        end)

        --// controller: buttons inside the loaded UI join the D-pad / cursor navigation \\--
        local PadInstances = {}
        local function RegisterPad(Inst)
            if Library.GamepadActions[Inst] or not (Inst:IsA("GuiButton") or Inst:IsA("TextBox")) then
                return
            end
            PadInstances[Inst] = true
            Library:SetGamepadAction(Inst, {
                Embedded = true,
                Activate = function()
                    if Inst:IsA("TextBox") then
                        Inst:CaptureFocus()
                    else
                        Library:VirtualClick(Library:ToOurSpace(Inst) + Inst.AbsoluteSize / 2, Inst)
                    end
                end,
            })
        end
        for _, Inst in Canvas:GetDescendants() do
            RegisterPad(Inst)
        end
        table.insert(State.Connections, Canvas.DescendantAdded:Connect(RegisterPad))
        Library.EmbeddedStages[State] = true
        table.insert(State.Connections, {
            Disconnect = function()
                for Inst in PadInstances do
                    Library.GamepadActions[Inst] = nil
                end
                table.clear(PadInstances)
                Library.EmbeddedStages[State] = nil
                State.OnScreen = false
            end,
        })

        table.insert(State.Connections, Main.AncestryChanged:Connect(function()
            if State.Main == Main and not Main:IsDescendantOf(Canvas) then
                -- moved somewhere else but still there: put it back
                if Main.Parent and Main:IsDescendantOf(game) and Reclaims < 6 then
                    Reclaims += 1
                    task.defer(function()
                        if State.Main == Main and Main.Parent and not Main:IsDescendantOf(Canvas) then
                            Main.Parent = Canvas
                            Pin()
                        end
                    end)
                    return
                end
                Disconnect()
                State.Main = nil
                -- gone soon after loading: the script probably rebuilt it; find the new one
                -- (a loading screen or key system first, then the real window: up to two minutes later)
                if os.clock() - EmbeddedAt < 120 and Attempts < 6 and not Library.Unloaded then
                    Dead[Main] = true
                    pcall(function()
                        Clip:Destroy()
                        if Gui.Parent then
                            Gui.DisplayOrder = State.Original.DisplayOrder
                        end
                    end)
                    if State.Popout then
                        State.Popout:Destroy()
                        State.Popout = nil
                    end
                    State.Docked = true
                    Scroller:Destroy()
                    PopOutButton:SetVisible(false)
                    FitButton:SetVisible(false)
                    SplitButton:SetVisible(false)
                    State.ClearSplit()
                    LoadPanel.Visible = true
                    BarBack.Visible = true
                    Host.Size = UDim2.new(1, 0, 0, 52)
                    SetProgress(0.7, "The UI reloaded itself, finding it again...")
                    State.Reloading = os.clock() -- (RhyoliteLoader keeps showing this OffLoad meanwhile)
                    task.spawn(Attempt)
                    return
                end
                pcall(function()
                    Clip:Destroy()
                    if Gui.Parent then
                        Gui.DisplayOrder = State.Original.DisplayOrder
                    end
                end)
                if State.Popout then
                    State.Popout:Destroy()
                    State.Popout = nil
                end
                Scroller:Destroy()
                PopOutButton:SetVisible(false)
                LoadPanel.Visible = true
                BarBack.Visible = true
                Host.Size = UDim2.new(1, 0, 0, 52)
                StatusLabel.Text = "The loaded UI was closed"
                SplitButton:SetVisible(false)
                State.ClearSplit()
                task.delay(2, function()
                    if State.Main == nil and Tab.Button.Visible then
                        LeaveTab()
                    end
                end)
            end
        end))

        -- A loading screen or key system often goes first: it's hidden (or its ScreenGui closed) once the
        -- real window opens. Then the real one is offloaded instead of keeping an empty, hidden one.
        task.spawn(function()
            while State.Main == Main and os.clock() - EmbeddedAt < 120 and not Library.Unloaded do
                task.wait(0.5)
                if State.Main ~= Main then
                    break
                end
                local Hidden = false
                pcall(function()
                    Hidden = not Main.Visible or not Gui.Parent or (Gui:IsA("ScreenGui") and not Gui.Enabled)
                        or (Main:IsA("CanvasGroup") and Main.GroupTransparency > 0.95)
                end)
                if Hidden then
                    local Newer
                    for Candidate in ListScreenGuis() do
                        if not Before[Candidate] and Candidate ~= Library.ScreenGui then
                            local Found = FindMainFrame(Candidate)
                            if Found and Found ~= Main and not Dead[Found] and not Found:IsDescendantOf(Canvas)
                                and Found.AbsoluteSize.X >= 200 and Found.AbsoluteSize.Y >= 150 then -- a window, not a notification
                                Newer = Found
                                break
                            end
                        end
                    end
                    if Newer then
                        -- the old one was only a step on the way: let it go, which finds the new one (above)
                        Dead[Main] = true
                        pcall(function()
                            Main:Destroy()
                        end)
                        break
                    end
                end
            end
        end)

        State.Refit = Refit
        FitButton:SetVisible(true)
        SplitButton:SetVisible(true)

        --// Pop out: the UI floats in its own window; drag it back onto the main window to dock it \\--
        local PopoutConnections = {}
        local function ClearPopout()
            for _, Connection in PopoutConnections do
                Connection:Disconnect()
            end
            table.clear(PopoutConnections)
            if State.Popout then
                State.Popout:Destroy()
                State.Popout = nil
                State.PopoutBody = nil
            end
        end

        local function OverMainWindow(Frame)
            local MainWindow = Library.MainFrame
            if not (MainWindow and MainWindow.Visible and Library.Toggled) then
                return false
            end
            local Point = Frame.AbsolutePosition + Vector2.new(Frame.AbsoluteSize.X / 2, TitleHeight / 2)
            local Pos, Size = MainWindow.AbsolutePosition, MainWindow.AbsoluteSize
            return Point.X >= Pos.X and Point.X <= Pos.X + Size.X and Point.Y >= Pos.Y and Point.Y <= Pos.Y + Size.Y
        end

        function State.Dock()
            if State.Docked or State.Main ~= Main then
                return
            end
            State.Docked = true
            ClearPopout()
            LoadPanel.Visible = false
            BarBack.Visible = true
            Scroller.Visible = true
            Tab:SetVisible(true)
            Tab:Show()
            pcall(PopOutButton.SetText, PopOutButton, "Pop out")
            Refit()
            task.defer(Refit)
        end

        function State.PopOut()
            if not State.Docked or State.Main ~= Main then
                return
            end
            State.Docked = false

            -- start beside the main window if there's room, so it isn't dropped straight back in
            local MainWindow = Library.MainFrame
            local View = ScreenGui.AbsoluteSize
            local StartX, StartY = 20, 20
            if MainWindow then
                local Right = MainWindow.AbsolutePosition.X + MainWindow.AbsoluteSize.X + 12
                StartX = Right + 200 < View.X and Right or math.max(MainWindow.AbsolutePosition.X - 220, 8)
                StartY = MainWindow.AbsolutePosition.Y
            end

            local Popout = New("Frame", {
                Name = "RhyolitePopout",
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(StartX, StartY),
                Size = UDim2.fromOffset(200, 150),
                ZIndex = 5000,
                Parent = ScreenGui,
            })
            local TitleBar = New("Frame", {
                BackgroundColor3 = "MainColor",
                Size = UDim2.new(1, 0, 0, TitleHeight - 4),
                ZIndex = 5001,
                Parent = Popout,
            })
            New("UICorner", { CornerRadius = UDim.new(0, 8), Parent = TitleBar })
            local Outline = Library:AddOutline(TitleBar)
            local TitleLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(10, 0),
                Size = UDim2.new(1, -96, 1, 0),
                Text = TabName,
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                TextTruncate = Enum.TextTruncate.AtEnd,
                ZIndex = 5002,
                Parent = TitleBar,
            })
            local DockButton = New("TextButton", {
                AnchorPoint = Vector2.new(1, 0.5),
                BackgroundColor3 = "BackgroundColor",
                Position = UDim2.new(1, -4, 0.5, 0),
                Size = UDim2.fromOffset(78, 20),
                Text = "Put back",
                TextSize = 12,
                ZIndex = 5002,
                Parent = TitleBar,
            })
            New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = DockButton })
            DockButton.MouseButton1Click:Connect(State.Dock)
            Library:SetGamepadAction(DockButton, { Activate = State.Dock })
            local Body = New("Frame", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(0, TitleHeight),
                Size = UDim2.new(1, 0, 1, -TitleHeight),
                ZIndex = 5001,
                Parent = Popout,
            })
            State.Popout = Popout
            State.PopoutBody = Body
            Scroller.Visible = false

            Library:MakeDraggable(Popout, TitleBar, true)

            local Hovering = false
            local function UpdateHover()
                local Over = OverMainWindow(Popout)
                if Over == Hovering then
                    return
                end
                Hovering = Over
                TitleLabel.Text = Over and "Let go to put it back" or TabName
                if Outline then
                    Outline.Color = Over and Library.Scheme.AccentColor or Library.Scheme.OutlineColor
                end
            end

            local PointerDragging = false
            local LastMove = 0
            table.insert(PopoutConnections, Popout:GetPropertyChangedSignal("Position"):Connect(function()
                UpdateHover()
                LastMove = os.clock()
                if PointerDragging then
                    return
                end
                -- controller drag has no "let go", so dock once it rests over the window
                local Moved = LastMove
                task.delay(0.7, function()
                    if LastMove == Moved and not PointerDragging and State.Popout == Popout and OverMainWindow(Popout) then
                        State.Dock()
                    end
                end)
            end))
            table.insert(PopoutConnections, TitleBar.InputBegan:Connect(function(Input)
                if not IsClickInput(Input) then
                    return
                end
                PointerDragging = true
                local Ended
                Ended = Input.Changed:Connect(function()
                    if Input.UserInputState ~= Enum.UserInputState.End then
                        return
                    end
                    Ended:Disconnect()
                    PointerDragging = false
                    if State.Popout == Popout and OverMainWindow(Popout) then
                        State.Dock()
                    end
                end)
            end))

            LoadPanel.Visible = true
            BarBack.Visible = false
            StatusLabel.TextColor3 = Library.Scheme.FontColor
            StatusLabel.Text = "Popped out. Drag it back onto this window, or press Put back."
            Host.Size = UDim2.new(1, 0, 0, 24)
            pcall(PopOutButton.SetText, PopOutButton, "Put back")
            Refit()
            task.defer(Refit)
        end

        task.wait()
        Refit()
        task.wait()
        Refit()
        end -- Attempt

        Attempt()
    end)

    return State
end

-- Adds the "Loadstring" box and "Load UI" button to a groupbox (the Theme Manager puts it in Settings)
function Library:CreateUILoader(Groupbox)
    Groupbox:AddInput("UILoaderSource", {
        Text = "Loadstring",
        Default = "",
        Placeholder = 'loadstring(game:HttpGet("..."))()',
        ClearTextOnFocus = false,
        Finished = false,
    })
    Groupbox:AddButton({
        Text = "Load UI",
        Func = function()
            local Option = Library.Options.UILoaderSource
            local Source = Option and Option.Value or ""
            if Source:gsub("%s", "") == "" then
                Library:Notify("Paste a loadstring first", 3)
                return
            end
            Library:LoadExternalUI(Source)
        end,
    })
    Groupbox:AddLabel({
        Text = "Runs the script and shows its UI inside a new OffLoad tab, scaled to fit. Pop out puts it back.",
        DoesWrap = true,
    })
end

function Library:CreateWindow(WindowInfo)
    WindowInfo = Library:Validate(WindowInfo, Templates.Window)

    --// Loading screen (runs before the main UI is built; WindowInfo.Loading = false skips it) \\--
    if WindowInfo.Loading ~= false then
        local Loading = Library:CreateLoading({
            Title = "Polluted",
            Icon = 125303123867736,
            TotalSteps = 4,
            LoadingIconColor = Color3.fromRGB(255, 83, 0),
        })

        Loading:SetMessage("Working On It...")

        -- Step 1 (2 seconds)
        Loading:SetDescription("Connecting to Server")
        task.wait(2)
        Loading:SetCurrentStep(1)

        -- Step 2 (1 second)
        Loading:SetDescription("Checking For Updates")
        task.wait(1)
        Loading:SetCurrentStep(2)

        -- Step 3 (1 second)
        Loading:SetDescription("Loading Chatbox")
        task.wait(1)
        Loading:SetCurrentStep(3)

        -- Step 4 (1 second)
        Loading:SetDescription("Loaded enjoy <3")
        task.wait(1)
        Loading:SetCurrentStep(4)

        Loading:Continue() -- closes the loader, main UI builds right after
    end

    local ViewportSize: Vector2 = workspace.CurrentCamera.ViewportSize
    if RunService:IsStudio() and ViewportSize.X <= 5 and ViewportSize.Y <= 5 then
        repeat
            ViewportSize = workspace.CurrentCamera.ViewportSize
            task.wait()
        until ViewportSize.X > 5 and ViewportSize.Y > 5
    end

    local MaxX = ViewportSize.X - 64
    local MaxY = ViewportSize.Y - 64

    Library.OriginalMinSize =
        Vector2.new(math.min(Library.OriginalMinSize.X, MaxX), math.min(Library.OriginalMinSize.Y, MaxY))
    Library.MinSize = Library.OriginalMinSize

    WindowInfo.Size = UDim2.fromOffset(
        math.clamp(WindowInfo.Size.X.Offset, Library.MinSize.X, MaxX),
        math.clamp(WindowInfo.Size.Y.Offset, Library.MinSize.Y, MaxY)
    )
    if typeof(WindowInfo.Font) == "EnumItem" then
        WindowInfo.Font = Font.fromEnum(WindowInfo.Font)
    end
    WindowInfo.CornerRadius = math.min(WindowInfo.CornerRadius, 20)
    --// Old Naming \\--
    if WindowInfo.Compact ~= nil then
        WindowInfo.SidebarCompacted = WindowInfo.Compact
    end
    if WindowInfo.SidebarMinWidth ~= nil then
        WindowInfo.MinSidebarWidth = WindowInfo.SidebarMinWidth
    end
    WindowInfo.MinSidebarWidth = math.max(64, WindowInfo.MinSidebarWidth)
    WindowInfo.SidebarCompactWidth = math.max(48, WindowInfo.SidebarCompactWidth)
    WindowInfo.SidebarCollapseThreshold = math.clamp(WindowInfo.SidebarCollapseThreshold, 0.1, 0.9)
    WindowInfo.CompactWidthActivation = math.max(48, WindowInfo.CompactWidthActivation)

    Library.CornerRadius = WindowInfo.CornerRadius
    Library:SetNotifySide(WindowInfo.NotifySide)
    Library.ShowCustomCursor = WindowInfo.ShowCustomCursor
    Library.Scheme.Font = WindowInfo.Font
    Library.ToggleKeybind = WindowInfo.ToggleKeybind
    Library.GlobalSearch = WindowInfo.GlobalSearch

    local IsDefaultSearchbarSize = WindowInfo.SearchbarSize == UDim2.fromScale(1, 1)
    local MainFrame
    local DividerLine
    local TitleHolder
    local WindowTitle
    local WindowIcon
    local RightWrapper
    local SearchBox
    local CurrentTabInfo
    local CurrentTabLabel
    local CurrentTabDescription
    local ResizeButton
    local Tabs
    local Container
    local BackgroundImage
    local BottomBackground
    local FooterLabel

    local InitialLeftWidth = math.ceil(WindowInfo.Size.X.Offset * 0.3)
    local IsCompact = WindowInfo.SidebarCompacted

    -- Player card at the bottom of the sidebar (WindowInfo.ShowProfile = false hides it)
    local ProfileHeight = WindowInfo.ShowProfile ~= false and 56 or 0
    local ProfileCard
    local ProfileText
    local ProfileAvatar
    local ProfileButton
    local SidebarGlass
    local LastExpandedWidth = InitialLeftWidth

local function IsTabItem(Obj)
    return Obj:IsA("TextButton") or Obj:GetAttribute("TabDivider") == true
end

local function SaveTabOrder()
        if not writefile then return end
        local Order = {}
        for _, Button in Tabs:GetChildren() do
            if IsTabItem(Button) and Button.Name ~= "" then
                Order[Button.Name] = Button.LayoutOrder
            end
        end
        local Success, Err = pcall(writefile, "ObsidianTabOrder.json", game:GetService("HttpService"):JSONEncode(Order))
        if not Success then
            warn("Failed to save tab order:", Err)
        end
    end

local function SaveGroupboxOrder()
    if not writefile then return end

    local AllOrder = {}

    for _, Entry in Library.GroupboxDragTargets do
        for sideIdx, Side in ipairs({Entry.TabLeft, Entry.TabRight}) do
            for _, Child in ipairs(Side:GetChildren()) do
                if Child:IsA("Frame") and Child.Name ~= "" then
                    if not AllOrder[Entry.TabName] then
                        AllOrder[Entry.TabName] = {}
                    end
                    AllOrder[Entry.TabName][Child.Name] = {
                        Side = sideIdx,
                        Order = Child.LayoutOrder,
                        Tab = Entry.TabName,
                    }
                end
            end
        end
    end

    local Success, Err = pcall(writefile, "ObsidianGroupboxOrder.json", game:GetService("HttpService"):JSONEncode(AllOrder))
    if not Success then
        warn("Failed to save groupbox order:", Err)
    end
end

    local function LoadGroupboxOrder()
        if not readfile or not isfile then return {} end

        local ok, data = pcall(readfile, "ObsidianGroupboxOrder.json")
        if not ok or not data then return {} end

        local ok2, decoded = pcall(function()
            return game:GetService("HttpService"):JSONDecode(data)
        end)

        return (ok2 and decoded) or {}
    end

local function ReindexSide(Side)
        local Children = {}
        for _, Child in ipairs(Side:GetChildren()) do
            if Child:IsA("Frame") and Child.Name ~= "" then
                table.insert(Children, Child)
            end
        end
        table.sort(Children, function(a, b) return a.LayoutOrder < b.LayoutOrder end)
        for i, Child in ipairs(Children) do
            Child.LayoutOrder = i
        end
    end

    local function GetGroupboxDropTarget(BoxHolder, TabLeft, TabRight)
        local TargetSide
        if Mouse.X < TabLeft.AbsolutePosition.X + TabLeft.AbsoluteSize.X then
            TargetSide = TabLeft
        else
            TargetSide = TabRight
        end

        local InsertOrder = 0
        for _, Child in ipairs(TargetSide:GetChildren()) do
            if Child:IsA("Frame") and Child.Name ~= "" and Child ~= BoxHolder then
                local AbsPos, AbsSize = Child.AbsolutePosition, Child.AbsoluteSize
                local MidY = AbsPos.Y + AbsSize.Y / 2
                if Mouse.Y < MidY then
                    InsertOrder = Child.LayoutOrder - 0.5
                    return TargetSide, InsertOrder
                else
                    InsertOrder = Child.LayoutOrder + 0.5
                end
            end
        end

        return TargetSide, InsertOrder
    end

    local function GetTabButtonDropTarget()
        for _, Entry in Library.GroupboxDragTargets do
            if Library:MouseIsOverFrame(Entry.Button, Mouse) then
                return Entry
            end
        end
        return nil
    end

local function SetupGroupboxDrag(BoxHolder, DragHandle, TabName, TabLeft, TabRight, GroupboxName)
    local DragStartPos = nil
    local IsDragging = false
    local DragThreshold = 6

    local GhostClone = nil
    local DropLine = nil

    local function CleanupGroupboxDrag()
        if GhostClone then
            GhostClone:Destroy()
            GhostClone = nil
        end
        if DropLine then
            DropLine:Destroy()
            DropLine = nil
        end
        BoxHolder.BackgroundTransparency = 1
    end

    local function CreateGroupboxGhost()
        GhostClone = New("Frame", {
            BackgroundColor3 = Library.Scheme.MainColor,
            Size = UDim2.fromOffset(BoxHolder.AbsoluteSize.X, BoxHolder.AbsoluteSize.Y),
            Position = UDim2.fromOffset(BoxHolder.AbsolutePosition.X, BoxHolder.AbsolutePosition.Y),
            ZIndex = 999,
            Parent = ScreenGui,
        })
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = GhostClone,
        })
        New("UIStroke", {
            Color = Library.Scheme.AccentColor,
            Thickness = 1,
            Parent = GhostClone,
        })
        -- Show the groupbox name label in the ghost
        local nameLabel = BoxHolder:FindFirstChild(GroupboxName, true)
        local labelText = GroupboxName or ""
        New("TextLabel", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(12, 0),
            Size = UDim2.new(1, -12, 0, 34),
            Text = labelText,
            TextColor3 = Library.Scheme.FontColor,
            TextSize = 15,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = 1000,
            Parent = GhostClone,
        })
        GhostClone.BackgroundTransparency = 0.3
    end

    local function CreateGroupboxDropLine(yPos, xPos, width)
        if DropLine then
            DropLine:Destroy()
        end
        DropLine = New("Frame", {
            BackgroundColor3 = Library.Scheme.AccentColor,
            Position = UDim2.fromOffset(xPos, yPos - 1),
            Size = UDim2.fromOffset(width, 2),
            ZIndex = 998,
            Parent = ScreenGui,
        })
        New("UICorner", {
            CornerRadius = UDim.new(1, 0),
            Parent = DropLine,
        })
    end

    local function GetSortedSideChildren(side)
        local children = {}
        for _, child in ipairs(side:GetChildren()) do
            if child:IsA("Frame") and child.Name ~= "" and child ~= BoxHolder then
                table.insert(children, child)
            end
        end
        table.sort(children, function(a, b)
            return a.LayoutOrder < b.LayoutOrder
        end)
        return children
    end

    local function GetCurrentTabContext()
        local ParentSide = BoxHolder.Parent
        for _, Entry in Library.GroupboxDragTargets do
            if Entry.TabLeft == ParentSide or Entry.TabRight == ParentSide then
                return Entry.TabName, Entry.TabLeft, Entry.TabRight
            end
        end
        return TabName, TabLeft, TabRight
    end

    DragHandle.InputBegan:Connect(function(Input)
        if Input.UserInputType ~= Enum.UserInputType.MouseButton1
            and Input.UserInputType ~= Enum.UserInputType.Touch then
            return
        end
        DragStartPos = Input.Position
        IsDragging = false
    end)

    UserInputService.InputChanged:Connect(function(Input)
        if (Input.UserInputType ~= Enum.UserInputType.MouseMovement
            and Input.UserInputType ~= Enum.UserInputType.Touch)
            or not DragStartPos then
            return
        end

        if not IsDragging then
            local Delta = (Input.Position - DragStartPos).Magnitude
            if Delta < DragThreshold then
                return
            end
            IsDragging = true
            BoxHolder.BackgroundTransparency = 0.7
            CreateGroupboxGhost()
        end

        local MouseX = Mouse.X
        local MouseY = Mouse.Y

        -- Move ghost with mouse, but keep it inside the main UI
        -- (or inside a torn-off window if the mouse is over one)
        if GhostClone then
            local MouseVec = Vector2.new(MouseX, MouseY)
            local BoundsFrame = MainFrame

            if not Library:MouseIsOverFrame(MainFrame, MouseVec) then
                for _, Entry in Library.GroupboxDragTargets do
                    local B = Entry.Button
                    if B and B.Parent
                        and B.Name:find("TearOffMain_", 1, true)
                        and Library:MouseIsOverFrame(B, MouseVec) then
                        BoundsFrame = B
                        break
                    end
                end
            end

            local GhostSize = GhostClone.AbsoluteSize
            local MinX = BoundsFrame.AbsolutePosition.X
            local MinY = BoundsFrame.AbsolutePosition.Y
            local MaxX = MinX + BoundsFrame.AbsoluteSize.X - GhostSize.X
            local MaxY = MinY + BoundsFrame.AbsoluteSize.Y - GhostSize.Y

            local GhostX = math.clamp(MouseX - GhostSize.X / 2, MinX, math.max(MinX, MaxX))
            local GhostY = math.clamp(MouseY - 17, MinY, math.max(MinY, MaxY))

            GhostClone.Position = UDim2.fromOffset(GhostX, GhostY)
        end

        -- Determine which side the mouse is over (based on the groupbox's CURRENT tab)
        local _, CurrentTabLeft, CurrentTabRight = GetCurrentTabContext()

        local ActiveSide = CurrentTabLeft
        if Library:MouseIsOverFrame(CurrentTabRight, Vector2.new(MouseX, MouseY)) then
            ActiveSide = CurrentTabRight
        elseif Library:MouseIsOverFrame(CurrentTabLeft, Vector2.new(MouseX, MouseY)) then
            ActiveSide = CurrentTabLeft
        end

        local OtherBoxes = GetSortedSideChildren(ActiveSide)
        local sideAbsPos = ActiveSide.AbsolutePosition
        local sideAbsSize = ActiveSide.AbsoluteSize

        if #OtherBoxes == 0 then
            -- Drop line at top of the side
            CreateGroupboxDropLine(
                sideAbsPos.Y + 4,
                sideAbsPos.X + 2,
                sideAbsSize.X - 4
            )
        elseif MouseY < OtherBoxes[1].AbsolutePosition.Y + OtherBoxes[1].AbsoluteSize.Y / 2 then
            -- Above all
            local b = OtherBoxes[1]
            CreateGroupboxDropLine(
                b.AbsolutePosition.Y,
                b.AbsolutePosition.X,
                b.AbsoluteSize.X
            )
        elseif MouseY >= OtherBoxes[#OtherBoxes].AbsolutePosition.Y + OtherBoxes[#OtherBoxes].AbsoluteSize.Y / 2 then
            -- Below all
            local b = OtherBoxes[#OtherBoxes]
            CreateGroupboxDropLine(
                b.AbsolutePosition.Y + b.AbsoluteSize.Y,
                b.AbsolutePosition.X,
                b.AbsoluteSize.X
            )
        else
            -- Between two boxes
            for i = 1, #OtherBoxes - 1 do
                local thisB = OtherBoxes[i]
                local nextB = OtherBoxes[i + 1]
                local thisMid = thisB.AbsolutePosition.Y + thisB.AbsoluteSize.Y / 2
                local nextMid = nextB.AbsolutePosition.Y + nextB.AbsoluteSize.Y / 2
                if MouseY >= thisMid and MouseY < nextMid then
                    CreateGroupboxDropLine(
                        nextB.AbsolutePosition.Y,
                        nextB.AbsolutePosition.X,
                        nextB.AbsoluteSize.X
                    )
                    break
                end
            end
        end
    end)

    DragHandle.InputEnded:Connect(function(Input)
        if Input.UserInputType ~= Enum.UserInputType.MouseButton1
            and Input.UserInputType ~= Enum.UserInputType.Touch then
            return
        end
        if not DragStartPos then return end

        if IsDragging then
            CleanupGroupboxDrag()

            local CurrentTabName, CurrentTabLeft, CurrentTabRight = GetCurrentTabContext()
            local TabTarget = GetTabButtonDropTarget()

            if TabTarget and TabTarget.TabName ~= CurrentTabName then
                -- Dropped onto a different tab button -> move groupbox there
                local TargetSide, InsertOrder = GetGroupboxDropTarget(BoxHolder, TabTarget.TabLeft, TabTarget.TabRight)
                local SourceSide = BoxHolder.Parent

                BoxHolder.LayoutOrder = InsertOrder
                BoxHolder.Parent = TargetSide

                ReindexSide(TargetSide)
                ReindexSide(SourceSide)

                local SourceTab = Library.Tabs[CurrentTabName]
                local DestTab = Library.Tabs[TabTarget.TabName]
                if SourceTab and DestTab and GroupboxName then
                    DestTab.Groupboxes[GroupboxName] = SourceTab.Groupboxes[GroupboxName]
                    SourceTab.Groupboxes[GroupboxName] = nil
                end

                SaveGroupboxOrder()
            else
                local TargetSide, InsertOrder = GetGroupboxDropTarget(BoxHolder, CurrentTabLeft, CurrentTabRight)
                local SourceSide = BoxHolder.Parent

                BoxHolder.LayoutOrder = InsertOrder
                if SourceSide ~= TargetSide then
                    BoxHolder.Parent = TargetSide
                end

                ReindexSide(TargetSide)
                if SourceSide ~= TargetSide then
                    ReindexSide(SourceSide)
                end

                SaveGroupboxOrder()
            end
        end
        IsDragging = false
        DragStartPos = nil
    end)

    return function() return IsDragging end
end

    -- Tear-off tab system
    local TornOffTabs = {}

    local function DockTab(TabName)
        local torn = TornOffTabs[TabName]
        if not torn then return end
for _, Entry in Library.GroupboxDragTargets do
    if Entry.TabName == TabName then
        Entry.Button = torn.Button
        break
    end
end
        -- Move the TabContainer back into the main Container
        torn.TabContainer.Parent = Container
        torn.TabContainer.Size = UDim2.fromScale(1, 1)
        torn.TabContainer.Position = UDim2.fromScale(0, 0)

        -- Restore the tab button in the sidebar
        torn.Button.Visible = true
        torn.Button.BackgroundTransparency = 1

-- Only show the docked tab if there is no active tab.
-- Otherwise keep the current tab visible and hide this one.
if Library.ActiveTab == nil then
    torn.Tab:Show()
else
    torn.TabContainer.Visible = false
end

        -- Destroy the floating window
        if torn.FloatGui and torn.FloatGui.Parent then
            torn.FloatGui:Destroy()
        end

        TornOffTabs[TabName] = nil
    end

    local function TearOffTab(Button, Tab, TabName, TabContainer)
        -- Don't tear off if already torn
        if TornOffTabs[TabName] then return end
        -- Don't tear off key tabs
        if Tab.IsKeyTab then return end

-- Only hide the tab if it was actually the active tab
if Library.ActiveTab == Tab then
    Library.ActiveTab = nil
    Tab:Hide()
end

        -- Remove button from sidebar entirely
        Button.Visible = false

        -- Create the floating ScreenGui
        local FloatGui = Instance.new("ScreenGui")
        FloatGui.Name = "ObsidianTearOff_" .. TabName
        FloatGui.DisplayOrder = 997
        FloatGui.ResetOnSpawn = false
        pcall(protectgui, FloatGui)
        pcall(function()
            FloatGui.Parent = gethui()
        end)
        if not FloatGui.Parent then
            FloatGui.Parent = LocalPlayer:WaitForChild("PlayerGui", math.huge)
        end

        -- Floating window frame — same styling as MainFrame
        local mousePos = UserInputService:GetMouseLocation()
local FloatFrame = New("TextButton", {
    BackgroundColor3 = function()
        return Library:GetBetterColor(Library.Scheme.BackgroundColor, -1)
    end,
    Name = "TearOffMain_" .. TabName,
    Text = "",
    AutoButtonColor = false,
    Position = UDim2.fromOffset(
        math.clamp(mousePos.X - 290, 6, workspace.CurrentCamera.ViewportSize.X - 586),
        math.clamp(mousePos.Y - 24, 6, workspace.CurrentCamera.ViewportSize.Y - 406)
    ),
    Size = UDim2.fromOffset(580, 400),
    ClipsDescendants = true,
    Parent = FloatGui,
})
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = FloatFrame,
        }))
        table.insert(Library.Scales, New("UIScale", {
            Parent = FloatFrame,
        }))
        Library:AddOutline(FloatFrame)

        -- Title bar
        local FloatTopBar = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 48),
            Parent = FloatFrame,
        })

local FloatTitleLine = Library:MakeLine(FloatFrame, {
    Position = UDim2.fromOffset(0, 48),
    Size = UDim2.new(1, 0, 0, 1),
    ZIndex = FloatFrame.ZIndex,
})

        -- Tab name label
        local FloatTitleLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(12, 0),
            Size = UDim2.new(1, -120, 1, 0),
            Text = TabName,
            TextSize = 18,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = FloatFrame.ZIndex,
            Parent = FloatTopBar,
        })

        -- "Dock" button in title bar
local DockBtn = New("TextButton", {
    AnchorPoint = Vector2.new(1, 0.5),
    BackgroundColor3 = "MainColor",
    Position = UDim2.new(1, -46, 0.5, 0),
    Size = UDim2.fromOffset(52, 24),
    Text = "Dock",
    TextSize = 13,
    ZIndex = FloatFrame.ZIndex + 1,
    Parent = FloatTopBar,
})
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius / 2),
            Parent = DockBtn,
        }))
        Library:AddOutline(DockBtn)

        -- Close button
        local FloatCloseBtn = New("TextButton", {
            AnchorPoint = Vector2.new(1, 0.5),
            BackgroundColor3 = "MainColor",
            Position = UDim2.new(1, -8, 0.5, 0),
            Size = UDim2.fromOffset(30, 24),
Text = "−",
TextColor3 = Library.Scheme.FontColor,
            TextSize = 14,
            ZIndex = FloatFrame.ZIndex + 1,
            Parent = FloatTopBar,
        })
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius / 2),
            Parent = FloatCloseBtn,
        }))
        Library:AddOutline(FloatCloseBtn)
local function SetupFloatButtonHover(Button)
    Button.MouseEnter:Connect(function()
        TweenService:Create(Button, Library.TweenInfo, {
            BackgroundColor3 = Library.Scheme.BackgroundColor,
        }):Play()
    end)

    Button.MouseLeave:Connect(function()
        TweenService:Create(Button, Library.TweenInfo, {
            BackgroundColor3 = Library.Scheme.MainColor,
        }):Play()
    end)
end

SetupFloatButtonHover(DockBtn)
SetupFloatButtonHover(FloatCloseBtn)
        -- Bottom bar (footer + resize)
        local FloatBottomBg = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, 4)
            end,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 20 + Library.CornerRadius),
            Parent = FloatFrame,
        })
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = FloatBottomBg,
        }))
        local FloatBottomLine = Library:MakeLine(FloatFrame, {
            AnchorPoint = Vector2.new(0, 1),
            Position = UDim2.new(0, 0, 1, -20),
            Size = UDim2.new(1, 0, 0, 1),
        })

        local FloatBottomBar = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundTransparency = 1,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 20),
            Parent = FloatFrame,
        })

        -- Floating window footer label
        New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = TabName .. " — Torn Off",
            TextSize = 13,
            TextTransparency = 0.5,
            Parent = FloatBottomBar,
        })

        -- Resize handle
        local FloatResizeBtn = New("TextButton", {
            AnchorPoint = Vector2.new(1, 0),
            BackgroundTransparency = 1,
            Position = UDim2.new(1, -Library.CornerRadius / 4, 0, 0),
            Size = UDim2.fromScale(1, 1),
            SizeConstraint = Enum.SizeConstraint.RelativeYY,
            Text = "",
            Parent = FloatBottomBar,
        })
        if ResizeIcon then
            New("ImageLabel", {
                Image = ResizeIcon.Url,
                ImageColor3 = "FontColor",
                ImageRectOffset = ResizeIcon.ImageRectOffset,
                ImageRectSize = ResizeIcon.ImageRectSize,
                ImageTransparency = 0.5,
                Position = UDim2.fromOffset(2, 2),
                Size = UDim2.new(1, -4, 1, -4),
                Parent = FloatResizeBtn,
            })
        end
        Library:MakeResizable(FloatFrame, FloatResizeBtn)

        -- Move the tab's container into this float window
        TabContainer.Parent = FloatFrame
        TabContainer.Visible = true
TabContainer.Position = UDim2.fromOffset(5, 49)
TabContainer.Size = UDim2.new(1, -10, 1, -70)

-- Make the torn-off window a valid groupbox drop target
-- This lets groupboxes from other tabs be dragged into this torn-off tab.
for _, Entry in Library.GroupboxDragTargets do
    if Entry.TabName == TabName then
        Entry.Button = FloatFrame
        break
    end
end

        -- Make it draggable (title bar drag)
        Library:MakeDraggable(FloatFrame, FloatTopBar, true)

        -- Track this torn-off tab
        TornOffTabs[TabName] = {
            Button = Button,
            Tab = Tab,
            TabContainer = TabContainer,
            FloatGui = FloatGui,
            FloatFrame = FloatFrame,
        }

        -- Dock button click
DockBtn.MouseButton1Click:Connect(function()
    DockTab(TabName)
end)

-- Minimize button
local IsMinimized = false
local NormalSize = FloatFrame.Size

FloatCloseBtn.MouseButton1Click:Connect(function()
    IsMinimized = not IsMinimized

    if IsMinimized then
        -- Capture the CURRENT size (which may have been resized by the user)
        -- right before shrinking, so restoring uses the latest size, not the
        -- size from when the tab was originally torn off.
        NormalSize = FloatFrame.Size

        FloatTitleLine.Visible = false
        FloatBottomLine.Visible = false
        TabContainer.Visible = false
        FloatBottomBg.Visible = false
        FloatBottomBar.Visible = false
        FloatFrame.Size = UDim2.new(NormalSize.X.Scale, NormalSize.X.Offset, 0, 47)
    else
        FloatTitleLine.Visible = true
        FloatBottomLine.Visible = true
        TabContainer.Visible = true
        FloatBottomBg.Visible = true
        FloatBottomBar.Visible = true
        FloatFrame.Size = NormalSize
    end
end)

        -- Re-dock on title bar drag: on InputEnded check if over MainFrame
        local IsTitleDragging = false
        FloatTopBar.InputBegan:Connect(function(Input)
            if IsMouseInput(Input) then
                IsTitleDragging = true
            end
        end)

        Library:GiveSignal(UserInputService.InputEnded:Connect(function(Input)
            if Library.Unloaded then return end
            if not IsTitleDragging then return end
            if not IsMouseInput(Input) then return end

            IsTitleDragging = false

            -- Check if mouse is over the main window
            local mPos = Vector2.new(Mouse.X, Mouse.Y)
            if TornOffTabs[TabName] and Library:MouseIsOverFrame(MainFrame, mPos) then
                DockTab(TabName)
            end
        end))

        -- Show drop hint on main window when dragging float title bar over it
        local DropHint = New("Frame", {
            AnchorPoint = Vector2.new(0.5, 0.5),
            BackgroundColor3 = Library.Scheme.AccentColor,
            BackgroundTransparency = 0.75,
            Position = UDim2.fromScale(0.5, 0.5),
            Size = UDim2.fromScale(1, 1),
            Visible = false,
            ZIndex = 900,
            Parent = MainFrame,
        })
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = DropHint,
        }))
        New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = "Drop to dock \"" .. TabName .. "\"",
            TextColor3 = Library.Scheme.FontColor,
            TextSize = 16,
            ZIndex = 901,
            Parent = DropHint,
        })

        Library:GiveSignal(UserInputService.InputChanged:Connect(function(Input)
            if Library.Unloaded then return end
            if not TornOffTabs[TabName] then
                DropHint.Visible = false
                return
            end
            if not IsTitleDragging then
                DropHint.Visible = false
                return
            end
            local mPos = Vector2.new(Mouse.X, Mouse.Y)
            DropHint.Visible = Library:MouseIsOverFrame(MainFrame, mPos)
        end))

        -- Ensure hint is cleaned up when docked
        local origDock = DockTab
        -- (DropHint is parented to MainFrame so it goes away when FloatGui is destroyed,
        --  but we also hide it explicitly on dock)
        Library:GiveSignal(FloatGui.DescendantRemoving:Connect(function()
            if DropHint and DropHint.Parent then
                DropHint:Destroy()
            end
        end))

        Library:AddToRegistry(FloatFrame, {
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, -1)
            end,
        })
        Library:AddToRegistry(FloatBottomBg, {
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, 4)
            end,
        })
        Library:SetGlassRole(FloatFrame, "Window")
        Library:SetGlassRole(FloatBottomBg, "Clear")
    end

local TabOrderCounter = 0

local TabDividerHolders = {}

local function GetTabMetrics(Size)
    Size = math.clamp(tonumber(Size) or WindowInfo.TabSize or 3, 1, 8)
    local Height = math.floor(16 + Size * 5)      -- tab height
    local TextSize = math.floor(9 + Size * 1.6)   -- label size
    local PadV = math.floor(Height * 0.27)        -- top/bottom padding
    local IconSize = Height - PadV * 2
    return Height, TextSize, PadV, IconSize
end

        local DraggingTab = nil
        local DraggingButton = nil

local function SetupTabDrag(Button)
    TabOrderCounter = TabOrderCounter + 1
    Button.LayoutOrder = TabOrderCounter
    Button.Name = "TabButton_" .. TabOrderCounter

    local DragStartY = nil
    local IsDragging = false
    local DragThreshold = 6
    local ScrollThreshold = 8
    local DragAllowed = false
    local TouchHoldThread = nil
    local TouchCancelled = false
    local GhostClone = nil
    local DropLine = nil
    local TearOffLabel = nil  -- small floating label near cursor when outside

    local function CleanupDrag()
        if GhostClone then
            GhostClone:Destroy()
            GhostClone = nil
        end
        if DropLine then
            DropLine:Destroy()
            DropLine = nil
        end
        if TearOffLabel then
            TearOffLabel:Destroy()
            TearOffLabel = nil
        end
        Button.BackgroundTransparency = 1
    end

    local function CreateGhost()
        GhostClone = New("Frame", {
            BackgroundColor3 = Library.Scheme.MainColor,
            Size = UDim2.fromOffset(Button.AbsoluteSize.X, Button.AbsoluteSize.Y),
            Position = UDim2.fromOffset(Button.AbsolutePosition.X, Button.AbsolutePosition.Y),
            ZIndex = 999,
            Parent = ScreenGui,
        })
        New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = GhostClone,
        })
        New("UIStroke", {
            Color = Library.Scheme.AccentColor,
            Thickness = 1,
            Parent = GhostClone,
        })
        New("TextLabel", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(30, 0),
            Size = UDim2.new(1, -30, 1, 0),
            Text = Button:FindFirstChildWhichIsA("TextLabel") and Button:FindFirstChildWhichIsA("TextLabel").Text or "",
            TextColor3 = Library.Scheme.FontColor,
            TextSize = 16,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = 1000,
            Parent = GhostClone,
        })
        GhostClone.BackgroundTransparency = 0.3
    end

    local function CreateDropLine(yPos)
        if DropLine then
            DropLine:Destroy()
        end
        DropLine = New("Frame", {
            BackgroundColor3 = Library.Scheme.AccentColor,
            Position = UDim2.fromOffset(Button.AbsolutePosition.X, yPos - 1),
            Size = UDim2.fromOffset(Button.AbsoluteSize.X, 2),
            ZIndex = 998,
            Parent = ScreenGui,
        })
    end

    -- Small pill label that follows cursor outside the window
    local function ShowTearOffLabel(show, mouseX, mouseY)
        if show then
            local TabLabel = Button:FindFirstChildWhichIsA("TextLabel")
            local TabName = TabLabel and TabLabel.Text or "Tab"
            if not TearOffLabel then
                TearOffLabel = New("Frame", {
                    BackgroundColor3 = Library.Scheme.MainColor,
                    Size = UDim2.fromOffset(180, 26),
                    ZIndex = 1001,
                    Parent = ScreenGui,
                })
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius),
                    Parent = TearOffLabel,
                })
                New("UIStroke", {
                    Color = Library.Scheme.AccentColor,
                    Thickness = 1,
                    Parent = TearOffLabel,
                })
                New("TextLabel", {
                    BackgroundTransparency = 1,
                    Size = UDim2.fromScale(1, 1),
                    Text = "🪟 Pop out \"" .. TabName .. "\"",
                    TextColor3 = Library.Scheme.FontColor,
                    TextSize = 13,
                    ZIndex = 1002,
                    Parent = TearOffLabel,
                })
            end
            -- Follow cursor, offset so it doesn't cover the ghost
            TearOffLabel.Position = UDim2.fromOffset(mouseX + 14, mouseY - 13)
        else
            if TearOffLabel then
                TearOffLabel:Destroy()
                TearOffLabel = nil
            end
        end
    end

    -- Walk Container's children to find which Frame contains this tab's sides
    local function FindTabContainer(tab)
        if not tab or not tab.Sides then return nil end
        for _, child in ipairs(Container:GetChildren()) do
            if child:IsA("Frame") or child:IsA("ScrollingFrame") then
                for _, side in ipairs(tab.Sides) do
                    if side.Parent == child then
                        return child
                    end
                end
            end
        end
        return nil
    end

    -- Match this button to its Library.Tabs entry by TextLabel text
    local function FindTabForButton()
        local lbl = Button:FindFirstChildWhichIsA("TextLabel")
        if not lbl then return nil, nil end
        local labelText = lbl.Text
        for tabName, tab in pairs(Library.Tabs) do
            if tabName == labelText then
                return tabName, tab
            end
        end
        return nil, nil
    end

    Button.InputBegan:Connect(function(Input)
        if Input.UserInputType ~= Enum.UserInputType.MouseButton1
            and Input.UserInputType ~= Enum.UserInputType.Touch then
            return
        end
        DragStartY = Input.Position.Y
        IsDragging = false

        local IsTouch = (Input.UserInputType == Enum.UserInputType.Touch)

        if Library.IsMobile or IsTouch then
            DragAllowed = false
            TouchCancelled = false

            if TouchHoldThread then
                task.cancel(TouchHoldThread)
                TouchHoldThread = nil
            end

            -- Require finger to stay stationary for 3 seconds before drag/tear-off is armed
            TouchHoldThread = task.delay(3, function()
                if not TouchCancelled then
                    DragAllowed = true
                end
            end)
        else
            DragAllowed = true
        end
    end)

    UserInputService.InputChanged:Connect(function(Input)
        if (Input.UserInputType ~= Enum.UserInputType.MouseMovement
            and Input.UserInputType ~= Enum.UserInputType.Touch)
            or DragStartY == nil then
            return
        end

        if not IsDragging then
            local Distance = math.abs(Input.Position.Y - DragStartY)
            local IsTouchLike = (Library.IsMobile or Input.UserInputType == Enum.UserInputType.Touch)

            if IsTouchLike and not DragAllowed then
                -- Still inside the hold window. If the finger is moving like a scroll,
                -- cancel the hold so the ScrollingFrame gets the gesture instead.
                if Distance > ScrollThreshold then
                    TouchCancelled = true
                    if TouchHoldThread then
                        task.cancel(TouchHoldThread)
                        TouchHoldThread = nil
                    end
                    DragStartY = nil
                end
                return
            end

            if Distance < DragThreshold then
                return
            end

            IsDragging = true
            DraggingButton = Button
            Button.BackgroundTransparency = 0.7
            CreateGhost()
        end

        if not IsDragging then return end

        local MouseX = Input.Position.X
        local MouseY = Input.Position.Y

        -- Move ghost with cursor, but keep it inside the sidebar
        if GhostClone then
            local MinY = Tabs.AbsolutePosition.Y
            local MaxY = Tabs.AbsolutePosition.Y + Tabs.AbsoluteSize.Y - Button.AbsoluteSize.Y
            local GhostY = math.clamp(MouseY - Button.AbsoluteSize.Y / 2, MinY, math.max(MinY, MaxY))

            GhostClone.Position = UDim2.fromOffset(
                Button.AbsolutePosition.X,
                GhostY
            )
        end

        local mouseVec = Vector2.new(MouseX, MouseY)
        local isOutside = not Library:MouseIsOverFrame(MainFrame, mouseVec)

        if isOutside then
            -- Hide drop line, show small tear-off label near cursor
            if DropLine then
                DropLine:Destroy()
                DropLine = nil
            end
            ShowTearOffLabel(true, MouseX, MouseY)
            return
        end

        -- Inside: hide tear-off label, show normal drop indicator
        ShowTearOffLabel(false)

        local OtherButtons = {}
        for _, OtherButton in Tabs:GetChildren() do
                if IsTabItem(OtherButton) and OtherButton ~= Button and OtherButton.Visible then
                table.insert(OtherButtons, OtherButton)
            end
        end
        table.sort(OtherButtons, function(a, b)
            return a.LayoutOrder < b.LayoutOrder
        end)

        if #OtherButtons == 0 then return end

        local TargetOrder = nil

        if MouseY < OtherButtons[1].AbsolutePosition.Y + OtherButtons[1].AbsoluteSize.Y / 2 then
            TargetOrder = OtherButtons[1].LayoutOrder - 1
            CreateDropLine(OtherButtons[1].AbsolutePosition.Y)

        elseif MouseY > OtherButtons[#OtherButtons].AbsolutePosition.Y + OtherButtons[#OtherButtons].AbsoluteSize.Y / 2 then
            TargetOrder = OtherButtons[#OtherButtons].LayoutOrder + 1
            CreateDropLine(OtherButtons[#OtherButtons].AbsolutePosition.Y + OtherButtons[#OtherButtons].AbsoluteSize.Y)

        else
            for i = 1, #OtherButtons - 1 do
                local thisBtn = OtherButtons[i]
                local nextBtn = OtherButtons[i + 1]
                local thisMid = thisBtn.AbsolutePosition.Y + thisBtn.AbsoluteSize.Y / 2
                local nextMid = nextBtn.AbsolutePosition.Y + nextBtn.AbsoluteSize.Y / 2

                if MouseY >= thisMid and MouseY < nextMid then
                    TargetOrder = thisBtn.LayoutOrder + 0.5
                    CreateDropLine(nextBtn.AbsolutePosition.Y)
                    break
                end
            end
        end

        if TargetOrder == nil then return end
        Button.LayoutOrder = TargetOrder
    end)
    Button.InputEnded:Connect(function(Input)
        if Input.UserInputType ~= Enum.UserInputType.MouseButton1
            and Input.UserInputType ~= Enum.UserInputType.Touch then
            return
        end

        -- Always clear the hold-timer state on release, whether or not a drag happened
        TouchCancelled = true
        if TouchHoldThread then
            task.cancel(TouchHoldThread)
            TouchHoldThread = nil
        end
        DragAllowed = false

        if IsDragging then
            IsDragging = false
            DraggingButton = nil

            local mouseVec = Vector2.new(Mouse.X, Mouse.Y)
            local isOutside = not Library:MouseIsOverFrame(MainFrame, mouseVec)

            -- Capture final drag position before we reset
            local finalDragY = DragStartY
            DragStartY = nil

            CleanupDrag()

            if isOutside then
                local tabName, tab = FindTabForButton()

                if tabName and tab and not tab.IsKeyTab and not TornOffTabs[tabName] then
                    local tabContainer = FindTabContainer(tab)
                    if tabContainer then
                        TearOffTab(Button, tab, tabName, tabContainer)
                    end
                end
            else
                -- Normal reorder inside window
                local AllButtons = {}
                for _, btn in Tabs:GetChildren() do
                        if IsTabItem(btn) then
                        table.insert(AllButtons, btn)
                    end
                end
                table.sort(AllButtons, function(a, b)
                    return a.LayoutOrder < b.LayoutOrder
                end)
                for i, btn in ipairs(AllButtons) do
                    btn.LayoutOrder = i
                end
                SaveTabOrder()
            end
            return
        end

        DragStartY = nil
        CleanupDrag()
    end)
end

    local function LoadTabOrder()
        if not readfile or not isfile then return end
        local Success, Data = pcall(readfile, "ObsidianTabOrder.json")
        if not Success or not Data then return end
        local Success2, Order = pcall(function()
            return game:GetService("HttpService"):JSONDecode(Data)
        end)
        if not Success2 or not Order then return end
        return Order
    end

    local SavedTabOrder = LoadTabOrder()
local SavedGroupboxOrder = LoadGroupboxOrder()
    do
        Library.KeybindFrame, Library.KeybindContainer = Library:AddDraggableMenu("Keybinds")
        Library.KeybindFrame.AnchorPoint = Vector2.new(0, 0.5)
        Library.KeybindFrame.Position = UDim2.new(0, 6, 0.5, 0)
        Library.KeybindFrame.Visible = false

        MainFrame = New("TextButton", {
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, -1)
            end,
            Name = "Main",
            Text = "",
            Position = WindowInfo.Position,
            Size = WindowInfo.Size,
            Visible = false,
            Parent = ScreenGui,
        })
        Library:SetGlassRole(MainFrame, "Window")
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = MainFrame,
            })
        )
        table.insert(
            Library.Scales,
            New("UIScale", {
                Parent = MainFrame,
            })
        )
        Library:AddOutline(MainFrame)
        Library:MakeLine(MainFrame, {
            Position = UDim2.fromOffset(0, 48),
            Size = UDim2.new(1, 0, 0, 1),
        })

        DividerLine = New("Frame", {
            BackgroundColor3 = "OutlineColor",
            Position = UDim2.fromOffset(InitialLeftWidth, 0),
            Size = UDim2.new(0, 1, 1, -21),
            Parent = MainFrame,
        })

        if WindowInfo.BackgroundImage then
            BackgroundImage = New("ImageLabel", {
                Image = WindowInfo.BackgroundImage,
                Position = UDim2.fromScale(0, 0),
                Size = UDim2.fromScale(1, 1),
                ScaleType = Enum.ScaleType.Stretch,
                ZIndex = 999,
                BackgroundTransparency = 1,
                ImageTransparency = 0.75,
                Parent = MainFrame,
            })

            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                    Parent = BackgroundImage,
                })
            )
        end

        if WindowInfo.Center then
            MainFrame.Position = UDim2.new(0.5, -MainFrame.Size.X.Offset / 2, 0.5, -MainFrame.Size.Y.Offset / 2)
        end

        --// Top Bar \\-
        local TopBar = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 48),
            Parent = MainFrame,
        })
        Library:MakeDraggable(MainFrame, TopBar, false, true)
        Library.MainFrame = MainFrame

        --// Title
        TitleHolder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(0, InitialLeftWidth, 1, 0),
            Parent = TopBar,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalAlignment = Enum.HorizontalAlignment.Center,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            Padding = UDim.new(0, 6),
            Parent = TitleHolder,
        })

        if WindowInfo.Icon then
            local Icon = Library:GetCustomIcon(WindowInfo.Icon)
            WindowIcon = New("ImageLabel", {
                Image = Icon.Url,
                ImageRectOffset = Icon.ImageRectOffset,
                ImageRectSize = Icon.ImageRectSize,
                Size = WindowInfo.IconSize,
                Parent = TitleHolder,
            })
        else
            WindowIcon = New("TextLabel", {
                BackgroundTransparency = 1,
                Size = WindowInfo.IconSize,
                Text = WindowInfo.Title:sub(1, 1),
                TextScaled = true,
                Visible = false,
                Parent = TitleHolder,
            })
        end

        local X = Library:GetTextBounds(
            WindowInfo.Title,
            Library.Scheme.Font,
            20,
            TitleHolder.AbsoluteSize.X - (WindowInfo.Icon and WindowInfo.IconSize.X.Offset + 6 or 0) - 12
        )
        WindowTitle = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(0, X, 1, 0),
            Text = WindowInfo.Title,
            TextSize = 20,
            Parent = TitleHolder,
        })

        --// Top Right Bar
        RightWrapper = New("Frame", {
            AnchorPoint = Vector2.new(1, 0.5),
            BackgroundTransparency = 1,
            Position = UDim2.new(1, -49, 0.5, 0),
            Size = UDim2.new(1, -InitialLeftWidth - 57 - 1, 1, -16),
            Parent = TopBar,
        })

        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalAlignment = Enum.HorizontalAlignment.Left,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            Padding = UDim.new(0, 8),
            Parent = RightWrapper,
        })

        CurrentTabInfo = New("Frame", {
            Size = UDim2.fromScale(WindowInfo.DisableSearch and 1 or 0.5, 1),
            Visible = false,
            BackgroundTransparency = 1,
            Parent = RightWrapper,
        })

        New("UIFlexItem", {
            FlexMode = Enum.UIFlexMode.Grow,
            Parent = CurrentTabInfo,
        })

        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Vertical,
            HorizontalAlignment = Enum.HorizontalAlignment.Left,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            Parent = CurrentTabInfo,
        })

        New("UIPadding", {
            PaddingBottom = UDim.new(0, 8),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 8),
            Parent = CurrentTabInfo,
        })

        CurrentTabLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            Text = "",
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = CurrentTabInfo,
        })

        CurrentTabDescription = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            Text = "",
            TextWrapped = true,
            TextSize = 14,
            TextXAlignment = Enum.TextXAlignment.Left,
            TextTransparency = 0.5,
            Parent = CurrentTabInfo,
        })

        SearchBox = New("TextBox", {
            BackgroundColor3 = "SearchColor",
            PlaceholderColor3 = function()
                local H, S, V = Library.Scheme.SearchTextColor:ToHSV()
                return Color3.fromHSV(H, S, V / 2)
            end,
            PlaceholderText = "Search",
            Size = WindowInfo.SearchbarSize,
            TextColor3 = "SearchTextColor",
            TextScaled = true,
            Visible = not (WindowInfo.DisableSearch or false),
            Parent = RightWrapper,
        })
        Library:SetGlassRole(SearchBox, "Card")
        New("UIFlexItem", {
            FlexMode = Enum.UIFlexMode.Shrink,
            Parent = SearchBox,
        })
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = SearchBox,
            })
        )
        New("UIPadding", {
            PaddingBottom = UDim.new(0, 8),
            PaddingLeft = UDim.new(0, 8),
            PaddingRight = UDim.new(0, 8),
            PaddingTop = UDim.new(0, 8),
            Parent = SearchBox,
        })
        New("UIStroke", {
            Color = "OutlineColor",
            Parent = SearchBox,
        })

        local SearchIcon = Library:GetIcon("search")
        if SearchIcon then
            New("ImageLabel", {
                Image = SearchIcon.Url,
                ImageColor3 = "SearchTextColor",
                ImageRectOffset = SearchIcon.ImageRectOffset,
                ImageRectSize = SearchIcon.ImageRectSize,
                ImageTransparency = 0.5,
                Size = UDim2.fromScale(1, 1),
                SizeConstraint = Enum.SizeConstraint.RelativeYY,
                Parent = SearchBox,
            })
        end

        if MoveIcon then
            New("ImageLabel", {
                AnchorPoint = Vector2.new(1, 0.5),
                Image = MoveIcon.Url,
                ImageColor3 = "OutlineColor",
                ImageRectOffset = MoveIcon.ImageRectOffset,
                ImageRectSize = MoveIcon.ImageRectSize,
                Position = UDim2.new(1, -10, 0.5, 0),
                Size = UDim2.fromOffset(28, 28),
                SizeConstraint = Enum.SizeConstraint.RelativeYY,
                Parent = TopBar,
            })
        end

        --// Bottom Bar \\--
        BottomBackground = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, 4)
            end,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 20 + WindowInfo.CornerRadius),
            Parent = MainFrame
        })
        Library:SetGlassRole(BottomBackground, "Clear")
        Library:MakeLine(MainFrame, {
            AnchorPoint = Vector2.new(0, 1),
            Position = UDim2.new(0, 0, 1, -20),
            Size = UDim2.new(1, 0, 0, 1),
        })

        local BottomBar = New("Frame", {
            AnchorPoint = Vector2.new(0, 1),
            BackgroundTransparency = 1,
            Position = UDim2.fromScale(0, 1),
            Size = UDim2.new(1, 0, 0, 20),
            Parent = MainFrame,
        })
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = BottomBackground,
            })
        )

        --// Footer
--// Footer
        FooterLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = WindowInfo.Footer,
            TextSize = 14,
            TextTransparency = 0.5,
            Parent = BottomBar,
        })

local LocalVersion = tostring(_G.ScriptVersion or "v0.0.0"):gsub("^v", "")

        -- Status Circle
local StatusCircle = New("Frame", {
            AnchorPoint = Vector2.new(0, 0.5),
            BackgroundColor3 = Color3.fromRGB(0, 255, 100),
            Position = UDim2.new(0, 8, 0.5, 0),
            Size = UDim2.fromOffset(10, 10),
            ZIndex = BottomBar.ZIndex + 1,
            Parent = BottomBar,
        })
        New("UICorner", {
            CornerRadius = UDim.new(1, 0),
            Parent = StatusCircle,
        })

        local StatusGlow = New("ImageLabel", {
            AnchorPoint = Vector2.new(0.5, 0.5),
            BackgroundTransparency = 1,
            Position = UDim2.fromScale(0.5, 0.5),
            Size = UDim2.fromOffset(28, 28),
            Image = "rbxasset://textures/ui/Animation/icon_radial_outline.png", -- soft round glow texture
            ImageColor3 = Color3.fromRGB(0, 255, 100),
            ImageTransparency = 0.5,
            ZIndex = StatusCircle.ZIndex - 1,
            Visible = false,
            Parent = StatusCircle,
        })

local DownloadIcon = Library:GetIcon("download")

local UpdateButton = New("ImageButton", {
    AnchorPoint = Vector2.new(0, 0.5),
    BackgroundTransparency = 1,
    Position = UDim2.new(0, 24, 0.5, 0),
    Size = UDim2.fromOffset(14, 14),
    Image = DownloadIcon and DownloadIcon.Url or "",
    ImageColor3 = Color3.fromRGB(100, 100, 100),
    ImageRectOffset = DownloadIcon and DownloadIcon.ImageRectOffset or Vector2.zero,
    ImageRectSize = DownloadIcon and DownloadIcon.ImageRectSize or Vector2.zero,
    ZIndex = BottomBar.ZIndex + 1,
    Parent = BottomBar,
})

local UpdateIcon = UpdateButton
local LastNotifiedVersion

UpdateButton.MouseButton1Click:Connect(function()
    if UpdateIcon.ImageColor3 ~= Color3.fromRGB(0, 255, 100) then
        return
    end

    local remoteVersion = game:HttpGet("https://raw.githubusercontent.com/mg8308379-design/Obsidiantesting/refs/heads/main/Version.txt"):gsub("%s+", "")

    local UpdateDialog = Window:AddDialog("UpdateDialog", {
        Title = "Update",
        Description = "Do you wish to update to UI version: " .. remoteVersion,
        AutoDismiss = true,
        OutsideClickDismiss = true,
        FooterButtons = {
            Cancel = {
                Title = "Cancel",
                Variant = "Ghost",
                Order = 1,
                Callback = function()
                    -- just closes
                end
            },
            Confirm = {
                Title = "Confirm",
                Variant = "Primary",
                Order = 2,
                Callback = function()
                    Library:Unload()
                    loadstring(game:HttpGet("https://api.luarmor.net/files/v4/loaders/7f4c9b056ecd55df7bd4721a04b217ff.lua"))()
                end
            }
        }
    })
end)

task.spawn(function()
    while not Library.Unloaded do
        local success, result = pcall(function()
            return game:HttpGet("https://raw.githubusercontent.com/mg8308379-design/Obsidiantesting/refs/heads/main/Version.txt")
        end)

        if success and result then
            local remoteVersion = result:gsub("%s+", "")

            if remoteVersion == LocalVersion then
                UpdateIcon.ImageColor3 = Color3.fromRGB(100, 100, 100)
            else
                UpdateIcon.ImageColor3 = Color3.fromRGB(0, 255, 100)

                if LastNotifiedVersion ~= remoteVersion then
                    LastNotifiedVersion = remoteVersion

                    Library:Notify(
                        "UI Update Found Version: " .. remoteVersion,
                        10
                    )
                end
            end
        else
            UpdateIcon.ImageColor3 = Color3.fromRGB(255, 50, 50)
        end

        task.wait(5)
    end
end)

local ExecutorName = (identifyexecutor and identifyexecutor())
            or (getexecutorname and getexecutorname())
            or ""
        ExecutorName = ExecutorName:lower()

        local GreenExecutors = WindowInfo.GreenExecutors
        local OrangeExecutors = WindowInfo.OrangeExecutors
        local RedExecutors = WindowInfo.RedExecutors

        local CircleColor = Color3.fromRGB(0, 255, 100)
        local IsGreen = true

        for _, Name in OrangeExecutors do
            if ExecutorName:match(Name) then
                CircleColor = Color3.fromRGB(255, 165, 0)
                IsGreen = false
                break
            end
        end
        for _, Name in RedExecutors do
            if ExecutorName:match(Name) then
                CircleColor = Color3.fromRGB(255, 50, 50)
                IsGreen = false
                break
            end
        end
        if IsGreen then
            for _, Name in GreenExecutors do
                if ExecutorName:match(Name) then
                    CircleColor = Color3.fromRGB(0, 255, 100)
                    IsGreen = true
                    break
                end
            end
        end

        StatusCircle.BackgroundColor3 = CircleColor

        if IsGreen then
            StatusGlow.Visible = true
            StatusGlow.ImageColor3 = CircleColor

            task.spawn(function()
                while StatusGlow and StatusGlow.Parent do
                    TweenService:Create(StatusCircle, TweenInfo.new(0.8, Enum.EasingStyle.Sine, Enum.EasingDirection.InOut), {
                        Size = UDim2.fromOffset(13, 13),
                        BackgroundTransparency = 0.2,
                    }):Play()
                    TweenService:Create(StatusGlow, TweenInfo.new(0.8, Enum.EasingStyle.Sine, Enum.EasingDirection.InOut), {
                        ImageTransparency = 0.1,
                        Size = UDim2.fromOffset(34, 34),
                    }):Play()
                    task.wait(0.8)

                    TweenService:Create(StatusCircle, TweenInfo.new(0.8, Enum.EasingStyle.Sine, Enum.EasingDirection.InOut), {
                        Size = UDim2.fromOffset(10, 10),
                        BackgroundTransparency = 0,
                    }):Play()
                    TweenService:Create(StatusGlow, TweenInfo.new(0.8, Enum.EasingStyle.Sine, Enum.EasingDirection.InOut), {
                        ImageTransparency = 0.5,
                        Size = UDim2.fromOffset(28, 28),
                    }):Play()
                    task.wait(0.8)
                end
            end)
        end
        --// Resize Button
        if WindowInfo.Resizable then
            ResizeButton = New("TextButton", {
                AnchorPoint = Vector2.new(1, 0),
                BackgroundTransparency = 1,
                Position = UDim2.new(1, -WindowInfo.CornerRadius / 4, 0, 0),
                Size = UDim2.fromScale(1, 1),
                SizeConstraint = Enum.SizeConstraint.RelativeYY,
                Text = "",
                Parent = BottomBar,
            })

            Library:MakeResizable(MainFrame, ResizeButton, function()
                for _, Tab in Library.Tabs do
                    Tab:Resize(true)
                end
            end)
        end

        New("ImageLabel", {
            Image = ResizeIcon and ResizeIcon.Url or "",
            ImageColor3 = "FontColor",
            ImageRectOffset = ResizeIcon and ResizeIcon.ImageRectOffset or Vector2.zero,
            ImageRectSize = ResizeIcon and ResizeIcon.ImageRectSize or Vector2.zero,
            ImageTransparency = 0.5,
            Position = UDim2.fromOffset(2, 2),
            Size = UDim2.new(1, -4, 1, -4),
            Parent = ResizeButton,
        })

        --// Tabs \\--
        -- Glass layer behind the whole left column (tabs + player card). Invisible unless
        -- Liquid Glass is on; then it uses the Sidebar opacity slider.
        -- It runs to the bottom of the window with a rounded bottom-left corner, so there is
        -- no separate box under the player card.
        SidebarGlass = Instance.new("Frame")
        SidebarGlass.BackgroundTransparency = 1
        SidebarGlass.Name = "SidebarGlass"
        SidebarGlass.Position = UDim2.fromOffset(0, 49)
        SidebarGlass.Size = UDim2.new(0, InitialLeftWidth, 1, -49)
        SidebarGlass.ZIndex = 0
        SidebarGlass.Parent = MainFrame
        Library:CreateRoundedPanel(SidebarGlass, {
            Color = "BackgroundColor",
            Role = "Sidebar",
            Transparency = 1,
            Corners = { BottomLeft = true },
            Radius = WindowInfo.CornerRadius,
            ZIndex = 0,
        })

        Tabs = New("ScrollingFrame", {
            AutomaticCanvasSize = Enum.AutomaticSize.Y,
            BackgroundColor3 = "BackgroundColor",
            CanvasSize = UDim2.fromScale(0, 0),
            Position = UDim2.fromOffset(0, 49),
            ScrollBarThickness = 0,
            Size = UDim2.new(0, InitialLeftWidth, 1, -70 - ProfileHeight),
            Parent = MainFrame,
        })
        Library:SetGlassRole(Tabs, "Clear")
        New("UIListLayout", {
            HorizontalAlignment = Enum.HorizontalAlignment.Center, -- tab buttons grow from the middle
            Padding = UDim.new(0, 2),
            Parent = Tabs,
        })
        New("UIPadding", {
            PaddingTop = UDim.new(0, 4),
            Parent = Tabs,
        })

        --// Container \\--
        Container = New("Frame", {
            AnchorPoint = Vector2.new(1, 0),
            BackgroundColor3 = function()
                return Library:GetBetterColor(Library.Scheme.BackgroundColor, 1)
            end,
            Name = "Container",
            Position = UDim2.new(1, 0, 0, 49),
            Size = UDim2.new(1, -InitialLeftWidth - 1, 1, -70),
            Parent = MainFrame,
        })
        Library:SetGlassRole(Container, "Clear")

        --// Player Card \\--
        -- Avatar, @username and a status: Online, Sleep (no movement or input for 60s)
        -- or Offline (the Roblox window is not focused).
        if ProfileHeight > 0 then
            ProfileCard = New("Frame", {
                AnchorPoint = Vector2.new(0, 1),
                BackgroundTransparency = 1,
                Position = UDim2.new(0, 0, 1, -21),
                Size = UDim2.fromOffset(InitialLeftWidth, ProfileHeight),
                Parent = MainFrame,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 6),
                PaddingLeft = UDim.new(0, 6),
                PaddingRight = UDim.new(0, 6),
                PaddingTop = UDim.new(0, 6),
                Parent = ProfileCard,
            })

            local ProfileBox = New("Frame", {
                BackgroundColor3 = "MainColor",
                Size = UDim2.fromScale(1, 1),
                Parent = ProfileCard,
            })
            table.insert(Library.Corners, New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = ProfileBox,
            }))
            New("UIStroke", {
                Color = "OutlineColor",
                Parent = ProfileBox,
            })

            local Avatar = New("ImageLabel", {
                AnchorPoint = Vector2.new(0.5, 0.5),
                BackgroundColor3 = "BackgroundColor",
                BackgroundTransparency = 0,
                Image = string.format("rbxthumb://type=AvatarHeadShot&id=%d&w=150&h=150", LocalPlayer.UserId),
                Position = IsCompact and UDim2.fromScale(0.5, 0.5) or UDim2.new(0, 21, 0.5, 0),
                Size = UDim2.fromOffset(30, 30),
                Parent = ProfileBox,
            })
            ProfileAvatar = Avatar
            New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = Avatar })

            local StatusDot = New("Frame", {
                AnchorPoint = Vector2.new(1, 1),
                BackgroundColor3 = Color3.fromRGB(52, 199, 89),
                Position = UDim2.new(1, 1, 1, 1),
                Size = UDim2.fromOffset(10, 10),
                ZIndex = Avatar.ZIndex + 1,
                Parent = Avatar,
            })
            New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = StatusDot })
            New("UIStroke", { Color = "BackgroundColor", Thickness = 1.5, Parent = StatusDot })

            -- click / tap anywhere on the card to open the profile page
            ProfileButton = New("TextButton", {
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 1),
                Text = "",
                ZIndex = ProfileBox.ZIndex + 5,
                Parent = ProfileBox,
            })

            ProfileText = New("Frame", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(44, 0),
                Size = UDim2.new(1, -48, 1, 0),
                Visible = not IsCompact,
                Parent = ProfileBox,
            })
            New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.new(0, 0, 0.5, -15),
                Size = UDim2.new(1, 0, 0, 16),
                Text = "@" .. LocalPlayer.Name,
                TextSize = 14,
                TextTruncate = Enum.TextTruncate.AtEnd,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = ProfileText,
            })
            local StatusLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.new(0, 0, 0.5, 1),
                Size = UDim2.new(1, 0, 0, 14),
                Text = "Online",
                TextSize = 12,
                TextTransparency = 0.4,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = ProfileText,
            })
            Library:FitText(StatusLabel, 12)

            local SleepAfter = 60
            local LastActive = tick()
            local LastRootPos
            local function MarkActive()
                LastActive = tick()
            end

            Library:GiveSignal(UserInputService.InputBegan:Connect(MarkActive))
            Library:GiveSignal(UserInputService.InputChanged:Connect(MarkActive))

            local StatusColors = {
                Online = Color3.fromRGB(52, 199, 89),
                Sleep = Color3.fromRGB(255, 204, 0),
                ["Tabbed out"] = Color3.fromRGB(142, 142, 147),
            }

            -- Uptime today: counts only while Online, resets at midnight (local time) and is
            -- kept across re-executions on the same day (when file functions exist).
            local UptimePath = "ObsidianLiquidUptime.json"
            local Today = os.date("%Y-%m-%d")
            Library.UptimeToday = 0
            pcall(function()
                if isfile and readfile and isfile(UptimePath) then
                    local Data = HttpService:JSONDecode(readfile(UptimePath))
                    if typeof(Data) == "table" and Data.Day == Today then
                        Library.UptimeToday = tonumber(Data.Seconds) or 0
                    end
                end
            end)
            local function SaveUptime()
                pcall(function()
                    if writefile then
                        writefile(UptimePath, HttpService:JSONEncode({ Day = Today, Seconds = math.floor(Library.UptimeToday) }))
                    end
                end)
            end
            Library:OnUnload(SaveUptime)

            task.spawn(function()
                local TabbedOutSince
                local LastTick = tick()
                local SaveTimer = 0
                while not Library.Unloaded and ProfileCard.Parent do
                    local Now = tick()
                    local Elapsed = Now - LastTick
                    LastTick = Now

                    local Day = os.date("%Y-%m-%d")
                    if Day ~= Today then
                        Today = Day
                        Library.UptimeToday = 0
                    end

                    local Character = LocalPlayer.Character
                    local Root = Character and Character:FindFirstChild("HumanoidRootPart")
                    if Root then
                        if LastRootPos and (Root.Position - LastRootPos).Magnitude > 0.1 then
                            MarkActive()
                        end
                        LastRootPos = Root.Position
                    end

                    local Status = "Online"
                    if not Library.IsRobloxFocused then
                        Status = "Tabbed out"
                        TabbedOutSince = TabbedOutSince or Now
                    else
                        TabbedOutSince = nil
                        if Now - LastActive >= SleepAfter then
                            Status = "Sleep"
                        end
                    end

                    if Status == "Online" then
                        Library.UptimeToday += Elapsed
                    end

                    local Text = Status
                    if Status == "Online" then
                        Text = "Online · " .. Library.FormatDuration(Library.UptimeToday)
                    elseif Status == "Tabbed out" then
                        Text = "Tabbed out · " .. Library.FormatDuration(Now - TabbedOutSince)
                    end
                    StatusLabel.Text = Text
                    StatusDot.BackgroundColor3 = StatusColors[Status]

                    SaveTimer += Elapsed
                    if SaveTimer >= 30 then
                        SaveTimer = 0
                        SaveUptime()
                    end
                    task.wait(1)
                end
            end)
        end
        New("UIPadding", {
            PaddingBottom = UDim.new(0, 0),
            PaddingLeft = UDim.new(0, 6),
            PaddingRight = UDim.new(0, 6),
            PaddingTop = UDim.new(0, 0),
            Parent = Container,
        })
    end

    --// Window Table \\--
    local Window = {}

    function Window:ChangeTitle(title)
        assert(typeof(title) == "string", "Expected string for title got: " .. typeof(title))

        WindowTitle.Text = title
        WindowInfo.Title = title
        Library.WindowTitle = title
    end

    local ScaleTypes = { Stretch = Enum.ScaleType.Stretch, Fit = Enum.ScaleType.Fit, Crop = Enum.ScaleType.Crop }

    -- ScaleType: "Stretch" (default), "Fit" or "Crop". Leave it out to keep the current one.
    function Window:SetBackgroundImage(Image: string, ScaleType: string?)
        assert(typeof(Image) == "string", "Expected string for Image got: " .. typeof(Image))

        if not BackgroundImage then
            BackgroundImage = New("ImageLabel", {
                Position = UDim2.fromScale(0, 0),
                Size = UDim2.fromScale(1, 1),
                ScaleType = Enum.ScaleType.Stretch,
                ZIndex = 999,
                BackgroundTransparency = 1,
                ImageTransparency = 0.75,
                Visible = false,
                Parent = MainFrame,
            })
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                    Parent = BackgroundImage,
                })
            )
        end

        if ScaleType ~= nil then
            WindowInfo.BackgroundScaleType = ScaleType
        end
        BackgroundImage.ScaleType = ScaleTypes[WindowInfo.BackgroundScaleType or "Stretch"] or Enum.ScaleType.Stretch

        WindowInfo.BackgroundImage = Image
        BackgroundImage.Image = Image
        BackgroundImage.Visible = Image ~= ""
        if Image ~= "" then
            Library:ResolveImage(Image, function(Final)
                if WindowInfo.BackgroundImage == Image then
                    BackgroundImage.Image = Final
                end
            end)
        end
    end

    if WindowInfo.BackgroundImage then
        Window:SetBackgroundImage(WindowInfo.BackgroundImage)
    end

    --// Floating images: small copies of an image that drift up the window (used by the SirMeme theme) \--
    local FloatLayer, FloatConn
    local FloatIcons = {}

    -- Options (all optional): Count, MinSize, MaxSize (px wide), MinTime, MaxTime (seconds to cross
    -- the window), Transparency (0-1), Aspect (image width / height). Pass "" to turn it off.
    function Window:SetFloatingImage(Image: string?, Options: { [string]: any }?)
        Image = typeof(Image) == "string" and Image or ""
        Options = Options or {}
        WindowInfo.FloatingImage = Image

        if FloatConn then
            FloatConn:Disconnect()
            FloatConn = nil
        end
        if FloatLayer then
            FloatLayer:Destroy()
            FloatLayer = nil
        end
        table.clear(FloatIcons)
        if Image == "" then
            return
        end

        local Count = Options.Count or 12
        local Aspect = Options.Aspect or 1.5
        local MinSize, MaxSize = Options.MinSize or 22, Options.MaxSize or 46
        local MinTime, MaxTime = Options.MinTime or 9, Options.MaxTime or 17
        local BaseTransparency = Options.Transparency or 0.5
        local Rand = Random.new()

        FloatLayer = New("Frame", {
            Name = "FloatingImages",
            BackgroundTransparency = 1,
            ClipsDescendants = true,
            Size = UDim2.fromScale(1, 1),
            ZIndex = 998,
            Parent = MainFrame,
        })

        local function Reset(Icon, AnyHeight)
            Icon.Width = Rand:NextNumber(MinSize, MaxSize)
            Icon.Height = Icon.Width / Aspect
            Icon.X = Rand:NextNumber(0.04, 0.96)
            Icon.Speed = 1 / Rand:NextNumber(MinTime, MaxTime)
            Icon.Progress = AnyHeight and Rand:NextNumber() or 0
            Icon.Sway = Rand:NextNumber(5, 16)
            Icon.Freq = Rand:NextNumber(0.35, 0.9)
            Icon.Phase = Rand:NextNumber(0, math.pi * 2)
            Icon.Tilt = Rand:NextNumber(-14, 14)
            Icon.Label.Size = UDim2.fromOffset(Icon.Width, Icon.Height)
        end

        for _ = 1, Count do
            local Icon = {
                Label = New("ImageLabel", {
                    AnchorPoint = Vector2.new(0.5, 0.5),
                    BackgroundTransparency = 1,
                    Image = Image,
                    ImageTransparency = 1,
                    ScaleType = Enum.ScaleType.Fit,
                    ZIndex = 998,
                    Parent = FloatLayer,
                }),
            }
            Reset(Icon, true)
            table.insert(FloatIcons, Icon)
        end

        Library:ResolveImage(Image, function(Final)
            if WindowInfo.FloatingImage ~= Image then
                return
            end
            for _, Icon in FloatIcons do
                Icon.Label.Image = Final
            end
        end)

        local Clock = 0
        FloatConn = RunService.Heartbeat:Connect(function(DeltaTime)
            if Library.Unloaded then
                FloatConn:Disconnect()
                return
            end
            if not Library.Toggled then
                return
            end
            Clock += DeltaTime
            for _, Icon in FloatIcons do
                Icon.Progress += Icon.Speed * DeltaTime
                if Icon.Progress >= 1 then
                    Reset(Icon, false)
                end
                local P = Icon.Progress
                local Half = Icon.Height / 2 + 2
                local Wave = math.sin(Clock * Icon.Freq + Icon.Phase)
                -- fade in at the bottom, out near the top
                local Fade = math.clamp(math.min(P / 0.15, (1 - P) / 0.25), 0, 1)

                Icon.Label.Position = UDim2.new(Icon.X, Wave * Icon.Sway, 1 - P, Half - P * Half * 2)
                Icon.Label.Rotation = Wave * Icon.Tilt
                Icon.Label.ImageTransparency = 1 - (1 - BaseTransparency) * Fade
            end
        end)
        Library:GiveSignal(FloatConn)
    end

    function Window:SetFooter(footer: string)
        assert(typeof(footer) == "string", "Expected string for footer got: " .. typeof(footer))

        FooterLabel.Text = footer
        WindowInfo.Footer = footer
    end

    function Window:SetCornerRadius(Radius: number)
        assert(typeof(Radius) == "number", "Expected number for Radius got: " .. typeof(Radius))
        Radius = math.min(Radius, 20)

        for _, UICorner in Library.Corners do
            if UICorner.CornerRadius.Offset == Library.CornerRadius / 2 then
                UICorner.CornerRadius = UDim.new(0, Radius / 2)
            else
                UICorner.CornerRadius = UDim.new(0, Radius)
            end
        end

        Library.CornerRadius = Radius
        WindowInfo.CornerRadius = Radius
        for _, UpdatePanel in Library.RoundedPanelUpdaters do
            UpdatePanel(Radius)
        end

        ResizeButton.Position = UDim2.new(1, -Radius / 4, 0, 0)
        BottomBackground.Size = UDim2.new(1, 0, 0, 20 + Radius)

        for _, Tab in Library.Tabs do
            if Tab.IsKeyTab then
                continue
            end

            for _, Tabbox in Tab.Tabboxes do
                Tabbox:UpdateCorners()
            end
        end
    end

    local function ApplyCompact()
        IsCompact = Window:GetSidebarWidth() == WindowInfo.SidebarCompactWidth
        if WindowInfo.DisableCompactingSnap then
            IsCompact = Window:GetSidebarWidth() <= WindowInfo.CompactWidthActivation
        end

        WindowTitle.Visible = not IsCompact
        if not WindowInfo.Icon then
            WindowIcon.Visible = IsCompact
        end

        for _, Divider in TabDividerHolders do
            Divider.Visible = not IsCompact
        end

        for _, Button in Library.TabButtons do
            if not Button.Icon then
                continue
            end

            local PadV = IsCompact and 6 or (Button.PadV or 11)
            Button.Label.Visible = not IsCompact
            Button.Padding.PaddingBottom = UDim.new(0, PadV)
            Button.Padding.PaddingLeft = UDim.new(0, IsCompact and 6 or 12)
            Button.Padding.PaddingRight = UDim.new(0, IsCompact and 6 or 12)
            Button.Padding.PaddingTop = UDim.new(0, PadV)
            Button.Icon.SizeConstraint = IsCompact and Enum.SizeConstraint.RelativeXY or Enum.SizeConstraint.RelativeYY
        end
    end

    function Window:IsSidebarCompacted()
        return IsCompact
    end

    function Window:SetCompact(State)
        Window:SetSidebarWidth(State and WindowInfo.SidebarCompactWidth or LastExpandedWidth)
    end

    function Window:GetSidebarWidth()
        return Tabs.Size.X.Offset
    end

    function Window:SetSidebarWidth(Width)
        Width = math.clamp(Width, 48, MainFrame.Size.X.Offset - WindowInfo.MinContainerWidth - 1)

        DividerLine.Position = UDim2.fromOffset(Width, 0)

        TitleHolder.Size = UDim2.new(0, Width, 1, 0)
        RightWrapper.Size = UDim2.new(1, -Width - 57 - 1, 1, -16)
        Tabs.Size = UDim2.new(0, Width, 1, -70 - ProfileHeight)
        SidebarGlass.Size = UDim2.new(0, Width, 1, -49)
        if ProfileCard then
            ProfileCard.Size = UDim2.fromOffset(Width, ProfileHeight)
        end
        Container.Size = UDim2.new(1, -Width - 1, 1, -70)

        if WindowInfo.EnableCompacting then
            ApplyCompact()
        end
        if ProfileText then
            ProfileText.Visible = not IsCompact
            ProfileAvatar.Position = IsCompact and UDim2.fromScale(0.5, 0.5) or UDim2.new(0, 21, 0.5, 0)
        end
        if not IsCompact then
            LastExpandedWidth = Width
        end
    end

    function Window:ShowTabInfo(Name, Description)
        CurrentTabLabel.Text = Name
        CurrentTabDescription.Text = Description

        if IsDefaultSearchbarSize then
            SearchBox.Size = UDim2.fromScale(0.5, 1)
        end
        CurrentTabInfo.Visible = true
    end
    function Window:HideTabInfo()
        CurrentTabInfo.Visible = false
        if IsDefaultSearchbarSize then
            SearchBox.Size = UDim2.fromScale(1, 1)
        end
    end

        function Window:AddTabTextDivider(Text, TextSize)
        TabOrderCounter = TabOrderCounter + 1
        TextSize = tonumber(TextSize) or 12

        local Holder = New("Frame", {
            BackgroundTransparency = 1,
            LayoutOrder = TabOrderCounter,
            Name = "TabDivider_" .. TabOrderCounter,
            Size = UDim2.new(1, 0, 0, TextSize + 14),
            Visible = not IsCompact,
            Parent = Tabs,
        })
        Holder:SetAttribute("TabDivider", true)

        if SavedTabOrder and SavedTabOrder[Holder.Name] then
            Holder.LayoutOrder = SavedTabOrder[Holder.Name]
        end

        New("UIPadding", {
            PaddingLeft = UDim.new(0, 12),
            PaddingTop = UDim.new(0, 6),
            Parent = Holder,
        })

        local Label = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = Text,
            TextSize = TextSize,
            TextTransparency = 0.5,
            TextXAlignment = Enum.TextXAlignment.Left,
            TextYAlignment = Enum.TextYAlignment.Center,
            Parent = Holder,
        })

        table.insert(TabDividerHolders, Holder)

        return {
            Holder = Holder,
            Label = Label,
            SetText = function(_, NewText)
                Label.Text = NewText
            end,
        }
    end

    Window.AddTabDivider = Window.AddTabTextDivider -- short alias

       function Window:AddTab(...)
        local Name = nil
        local Icon = nil
        local Description = nil
        local TabSize = nil

        if select("#", ...) == 1 and typeof(...) == "table" then
            local Info = select(1, ...)
            Name = Info.Name or "Tab"
            Icon = Info.Icon
            Description = Info.Description
            TabSize = Info.Size
        else
            Name = select(1, ...)
            Icon = select(2, ...)
            Description = select(3, ...)
            TabSize = select(4, ...)
        end

        -- allow Window:AddTab("AutoFarm", "tractor", 4)
        if typeof(Description) == "number" then
            TabSize = Description
            Description = nil
        end

        local TabHeight, TabTextSize, TabPadV, TabIconSize = GetTabMetrics(TabSize)

        local TabButton: TextButton
        local TabLabel
        local TabIcon

        local TabContainer
        local TabLeft
        local TabRight

               local IconName = typeof(Icon) == "string" and Icon or nil -- kept for RhyoliteLoader
               Icon = Library:GetCustomIcon(Icon)
        do
            TabButton = New("TextButton", {
                BackgroundColor3 = "MainColor",
                BackgroundTransparency = 1,
                Size = UDim2.new(1, -TabIdleInset, 0, TabHeight),
                Text = "",
                Parent = Tabs,
            })
            table.insert(Library.Corners, New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = TabButton,
            }))

            SetupTabDrag(TabButton)

            if SavedTabOrder and SavedTabOrder[TabButton.Name] then
                TabButton.LayoutOrder = SavedTabOrder[TabButton.Name]
            end

            local ButtonPadding = New("UIPadding", {
                PaddingBottom = UDim.new(0, IsCompact and 6 or TabPadV),
                PaddingLeft = UDim.new(0, IsCompact and 6 or 12),
                PaddingRight = UDim.new(0, IsCompact and 6 or 12),
                PaddingTop = UDim.new(0, IsCompact and 6 or TabPadV),
                Parent = TabButton,
            })

            TabLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(TabIconSize + 10, 0),
                Size = UDim2.new(1, -(TabIconSize + 10), 1, 0),
                Text = Name,
                TextSize = TabTextSize,
                TextTransparency = 0.5,
                TextXAlignment = Enum.TextXAlignment.Left,
                Visible = not IsCompact,
                Parent = TabButton,
            })

            if Icon then
                TabIcon = New("ImageLabel", {
                    Image = Icon.Url,
                    ImageColor3 = Icon.Custom and "WhiteColor" or "AccentColor",
                    ImageRectOffset = Icon.ImageRectOffset,
                    ImageRectSize = Icon.ImageRectSize,
                    ImageTransparency = 0.5,
                    ScaleType = Enum.ScaleType.Fit,
                    Size = UDim2.fromScale(1, 1),
                    SizeConstraint = IsCompact and Enum.SizeConstraint.RelativeXY or Enum.SizeConstraint.RelativeYY,
                    Parent = TabButton,
                })
            end

            table.insert(Library.TabButtons, {
                Label = TabLabel,
                Padding = ButtonPadding,
                Icon = TabIcon,
                PadV = TabPadV,
            })

            --// Tab Container \\--
            TabContainer = New("Frame", {
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 1),
                Visible = false,
                Parent = Container,
            })

            TabLeft = New("ScrollingFrame", {
                AutomaticCanvasSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                CanvasSize = UDim2.fromScale(0, 0),
                -- visible scrollbar (drag it; its size follows the content)
                ScrollBarImageColor3 = "FontColor",
                ScrollBarImageTransparency = 0.6,
                ScrollBarThickness = 5,
                VerticalScrollBarInset = Enum.ScrollBarInset.ScrollBar,
                Size = UDim2.new(0.5, -3, 1, 0),
                Parent = TabContainer,
            })
            New("UIListLayout", {
                Padding = UDim.new(0, 2),
                Parent = TabLeft,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 2),
                PaddingLeft = UDim.new(0, 2),
                PaddingRight = UDim.new(0, 2),
                PaddingTop = UDim.new(0, 2),
                Parent = TabLeft,
            })
            do
                New("Frame", {
                    BackgroundTransparency = 1,
                    LayoutOrder = -1,
                    Parent = TabLeft,
                })
                New("Frame", {
                    BackgroundTransparency = 1,
                    LayoutOrder = 1,
                    Parent = TabLeft,
                })
            end

            TabRight = New("ScrollingFrame", {
                AnchorPoint = Vector2.new(1, 0),
                AutomaticCanvasSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                CanvasSize = UDim2.fromScale(0, 0),
                Position = UDim2.fromScale(1, 0),
                ScrollBarImageColor3 = "FontColor",
                ScrollBarImageTransparency = 0.6,
                ScrollBarThickness = 5,
                VerticalScrollBarInset = Enum.ScrollBarInset.ScrollBar,
                Size = UDim2.new(0.5, -3, 1, 0),
                Parent = TabContainer,
            })
            New("UIListLayout", {
                Padding = UDim.new(0, 2),
                Parent = TabRight,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 2),
                PaddingLeft = UDim.new(0, 2),
                PaddingRight = UDim.new(0, 2),
                PaddingTop = UDim.new(0, 2),
                Parent = TabRight,
            })
            do
                New("Frame", {
                    BackgroundTransparency = 1,
                    LayoutOrder = -1,
                    Parent = TabRight,
                })
                New("Frame", {
                    BackgroundTransparency = 1,
                    LayoutOrder = 1,
                    Parent = TabRight,
                })
            end
        end

        --// Warning Box \\--
        local WarningBoxHolder = New("Frame", {
            AutomaticSize = Enum.AutomaticSize.Y,
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(0, 7),
            Size = UDim2.fromScale(1, 0),
            Visible = false,
            Parent = TabContainer,
        })

        local WarningBox
        local WarningBoxOutline
        local WarningBoxShadowOutline
        local WarningBoxScrollingFrame
        local WarningTitle
        local WarningStroke
        local WarningText
        do
            WarningBox = New("Frame", {
                BackgroundColor3 = "BackgroundColor",
                Position = UDim2.fromOffset(2, 0),
                Size = UDim2.new(1, -5, 0, 0),
                Parent = WarningBoxHolder,
            })
            Library:SetGlassRole(WarningBox, "Card") -- glass card; red warnings become red-tinted glass
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                    Parent = WarningBox,
                })
            )
            WarningBoxOutline, WarningBoxShadowOutline = Library:AddOutline(WarningBox)

            WarningBoxScrollingFrame = New("ScrollingFrame", {
                BackgroundTransparency = 1,
                BorderSizePixel = 0,
                Size = UDim2.fromScale(1, 1),
                CanvasSize = UDim2.new(0, 0, 0, 0),
                ScrollBarThickness = 3,
                ScrollingDirection = Enum.ScrollingDirection.Y,
                Parent = WarningBox,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 4),
                PaddingLeft = UDim.new(0, 6),
                PaddingRight = UDim.new(0, 6),
                PaddingTop = UDim.new(0, 4),
                Parent = WarningBoxScrollingFrame,
            })

            WarningTitle = New("TextLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.new(1, -4, 0, 14),
                Text = "",
                TextColor3 = Color3.fromRGB(255, 50, 50),
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = WarningBoxScrollingFrame,
            })

            WarningStroke = New("UIStroke", {
                ApplyStrokeMode = Enum.ApplyStrokeMode.Contextual,
                Color = Color3.fromRGB(169, 0, 0),
                LineJoinMode = Enum.LineJoinMode.Miter,
                Parent = WarningTitle,
            })

            WarningText = New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(0, 16),
                Size = UDim2.new(1, -4, 0, 0),
                Text = "",
                TextSize = 14,
                TextWrapped = true,
                Parent = WarningBoxScrollingFrame,
                TextXAlignment = Enum.TextXAlignment.Left,
                TextYAlignment = Enum.TextYAlignment.Top,
            })

            New("UIStroke", {
                ApplyStrokeMode = Enum.ApplyStrokeMode.Contextual,
                Color = "DarkColor",
                LineJoinMode = Enum.LineJoinMode.Miter,
                Parent = WarningText,
            })
        end

        --// Tab Table \\--
        local Tab = {
            IconName = IconName,
            Groupboxes = {},
            Tabboxes = {},
            DependencyGroupboxes = {},
            Description = Description,
            Sides = {
                TabLeft,
                TabRight,
            },
            WarningBox = {
                IsNormal = false,
                LockSize = false,
                Visible = false,
                Title = "WARNING",
                Text = "",
            },
        }

        table.insert(Library.GroupboxDragTargets, {
            Button = TabButton,
            TabLeft = TabLeft,
            TabRight = TabRight,
            TabName = Name,
        })

        function Tab:UpdateWarningBox(Info)
            if typeof(Info.IsNormal) == "boolean" then
                Tab.WarningBox.IsNormal = Info.IsNormal
            end
            if typeof(Info.LockSize) == "boolean" then
                Tab.WarningBox.LockSize = Info.LockSize
            end
            if typeof(Info.Visible) == "boolean" then
                Tab.WarningBox.Visible = Info.Visible
            end
            if typeof(Info.Title) == "string" then
                Tab.WarningBox.Title = Info.Title
            end
            if typeof(Info.Text) == "string" then
                Tab.WarningBox.Text = Info.Text
            end

            WarningBoxHolder.Visible = Tab.WarningBox.Visible
            WarningTitle.Text = Tab.WarningBox.Title
            WarningText.Text = Tab.WarningBox.Text
            Tab:Resize(true)

            WarningBox.BackgroundColor3 = Tab.WarningBox.IsNormal == true and Library.Scheme.BackgroundColor
                or Color3.fromRGB(127, 0, 0)

            WarningBoxShadowOutline.Color = Tab.WarningBox.IsNormal == true and Library.Scheme.DarkColor
                or Color3.fromRGB(85, 0, 0)
            WarningBoxOutline.Color = Tab.WarningBox.IsNormal == true and Library.Scheme.OutlineColor
                or Color3.fromRGB(255, 50, 50)

            WarningTitle.TextColor3 = Tab.WarningBox.IsNormal == true and Library.Scheme.FontColor
                or Color3.fromRGB(255, 50, 50)
            WarningStroke.Color = Tab.WarningBox.IsNormal == true and Library.Scheme.OutlineColor
                or Color3.fromRGB(169, 0, 0)

            if not Library.Registry[WarningBox] then
                Library:AddToRegistry(WarningBox, {})
            end
            if not Library.Registry[WarningBoxShadowOutline] then
                Library:AddToRegistry(WarningBoxShadowOutline, {})
            end
            if not Library.Registry[WarningBoxOutline] then
                Library:AddToRegistry(WarningBoxOutline, {})
            end
            if not Library.Registry[WarningTitle] then
                Library:AddToRegistry(WarningTitle, {})
            end
            if not Library.Registry[WarningStroke] then
                Library:AddToRegistry(WarningStroke, {})
            end

            Library.Registry[WarningBox].BackgroundColor3 = function()
                return Tab.WarningBox.IsNormal == true and Library.Scheme.BackgroundColor or Color3.fromRGB(127, 0, 0)
            end

            Library.Registry[WarningBoxShadowOutline].Color = function()
                return Tab.WarningBox.IsNormal == true and Library.Scheme.DarkColor or Color3.fromRGB(85, 0, 0)
            end

            Library.Registry[WarningBoxOutline].Color = function()
                return Tab.WarningBox.IsNormal == true and Library.Scheme.OutlineColor or Color3.fromRGB(255, 50, 50)
            end

            Library.Registry[WarningTitle].TextColor3 = function()
                return Tab.WarningBox.IsNormal == true and Library.Scheme.FontColor or Color3.fromRGB(255, 50, 50)
            end

            Library.Registry[WarningStroke].Color = function()
                return Tab.WarningBox.IsNormal == true and Library.Scheme.OutlineColor or Color3.fromRGB(169, 0, 0)
            end
        end

        function Tab:RefreshSides()
            local Offset = WarningBoxHolder.Visible and WarningBox.Size.Y.Offset + 8 or 0
            for _, Side in Tab.Sides do
                Side.Position = UDim2.new(Side.Position.X.Scale, 0, 0, Offset)
                Side.Size = UDim2.new(0.5, -3, 1, -Offset)
            end
        end

        function Tab:Resize(ResizeWarningBox: boolean?)
            if ResizeWarningBox then
                local MaximumSize = math.floor(TabContainer.AbsoluteSize.Y / 3.25)
                local _, YText = Library:GetTextBounds(
                    WarningText.Text,
                    Library.Scheme.Font,
                    WarningText.TextSize,
                    WarningText.AbsoluteSize.X
                )

                local YBox = 24 + YText
                if Tab.WarningBox.LockSize == true and YBox >= MaximumSize then
                    WarningBoxScrollingFrame.CanvasSize = UDim2.fromOffset(0, YBox)
                    YBox = MaximumSize
                else
                    WarningBoxScrollingFrame.CanvasSize = UDim2.fromOffset(0, 0)
                end

                WarningText.Size = UDim2.new(1, -4, 0, YText)
                WarningBox.Size = UDim2.new(1, -5, 0, YBox + 4)
            end

            Tab:RefreshSides()
        end

function Tab:AddGroupbox(Info)
            local BoxHolder = New("Frame", {
                AutomaticSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                Name = Info.Name,
                Size = UDim2.fromScale(1, 0),
                Parent = Info.Side == 1 and TabLeft or TabRight,
            })

local SavedEntry = nil
for _, TabData in SavedGroupboxOrder do
    if TabData[Info.Name] then
        SavedEntry = TabData[Info.Name]
        break
    end
end
if SavedEntry then
    task.defer(function()
        local destTabName = SavedEntry.Tab or Name
        local TargetLeft, TargetRight = TabLeft, TabRight

        for _, Entry in Library.GroupboxDragTargets do
            if Entry.TabName == destTabName then
                TargetLeft  = Entry.TabLeft
                TargetRight = Entry.TabRight
                break
            end
        end

        local TargetSide = SavedEntry.Side == 2 and TargetRight or TargetLeft
        BoxHolder.Parent = TargetSide
        BoxHolder.LayoutOrder = SavedEntry.Order
    end)
end
            New("UIListLayout", {
                Padding = UDim.new(0, 6),
                Parent = BoxHolder,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 4),
                PaddingTop = UDim.new(0, 4),
                Parent = BoxHolder,
            })

            local GroupboxHolder
            local GroupboxLabel

            local GroupboxContainer
            local GroupboxList
            local IsOpen = true -- per groupbox (was a shared global, so resizing re-opened collapsed boxes)

            do
GroupboxHolder = New("Frame", {
    BackgroundColor3 = "BackgroundColor",
    Size = UDim2.new(1, 0, 0, 34),
    Parent = BoxHolder,
})
Library:SetGlassRole(GroupboxHolder, "Card")
                table.insert(
                    Library.Corners,
                    New("UICorner", {
                        CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                        Parent = GroupboxHolder,
                    })
                )
                Library:AddOutline(GroupboxHolder)

                Library:MakeLine(GroupboxHolder, {
                    Position = UDim2.fromOffset(0, 34),
                    Size = UDim2.new(1, 0, 0, 1),
                })

                local BoxIcon = Library:GetCustomIcon(Info.IconName)
                if BoxIcon then
                    New("ImageLabel", {
                        Image = BoxIcon.Url,
                        ImageColor3 = BoxIcon.Custom and "WhiteColor" or "AccentColor",
                        ImageRectOffset = BoxIcon.ImageRectOffset,
                        ImageRectSize = BoxIcon.ImageRectSize,
                        Position = UDim2.fromOffset(6, 6),
                        Size = UDim2.fromOffset(22, 22),
                        Parent = GroupboxHolder,
                    })
                end

                GroupboxLabel = New("TextLabel", {
                    BackgroundTransparency = 1,
                    Position = UDim2.fromOffset(BoxIcon and 24 or 0, 0),
                    Size = UDim2.new(1, 0, 0, 34),
                    Text = Info.Name,
                    TextSize = 15,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    Parent = GroupboxHolder,
                })
                New("UIPadding", {
                    PaddingLeft = UDim.new(0, 12),
                    PaddingRight = UDim.new(0, 12),
                    Parent = GroupboxLabel,
                })

IsOpen = true

local ArrowDownIcon = Library:GetIcon("arrow-big-down")
local ArrowUpIcon = Library:GetIcon("arrow-big-up")
local Arrow = New("ImageLabel", {
    AnchorPoint = Vector2.new(1, 0.5),
    BackgroundTransparency = 1,
    Image = ArrowUpIcon and ArrowUpIcon.Url or "",
    ImageColor3 = "FontColor",
    ImageRectOffset = ArrowUpIcon and ArrowUpIcon.ImageRectOffset or Vector2.zero,
    ImageRectSize = ArrowUpIcon and ArrowUpIcon.ImageRectSize or Vector2.zero,
    Position = UDim2.new(1, -16, 0.5, 0),
    Size = UDim2.fromOffset(14, 14),
    ZIndex = GroupboxHolder.ZIndex + 1,
    Parent = GroupboxLabel,
})

local CollapseButton = New("TextButton", {
    BackgroundTransparency = 1,
    Size = UDim2.fromScale(1, 1),
    Text = "",
    ZIndex = GroupboxHolder.ZIndex + 1,
    Parent = GroupboxLabel,
})

local IsGroupboxDragging = SetupGroupboxDrag(BoxHolder, CollapseButton, Name, TabLeft, TabRight, Info.Name)

GroupboxContainer = New("Frame", {
    BackgroundTransparency = 1,
    Position = UDim2.fromOffset(0, 35),
    Size = UDim2.new(1, 0, 1, -35),
    Visible = false,
    Parent = GroupboxHolder,
})

                GroupboxList = New("UIListLayout", {
                    Padding = UDim.new(0, 8),
                    Parent = GroupboxContainer,
                })
New("UIPadding", {
                    PaddingBottom = UDim.new(0, 7),
                    PaddingLeft = UDim.new(0, 7),
                    PaddingRight = UDim.new(0, 7),
                    PaddingTop = UDim.new(0, 7),
                    Parent = GroupboxContainer,
                })

local function ToggleCollapse()
                    if IsGroupboxDragging() then return end

                    IsOpen = not IsOpen
                    GroupboxContainer.Visible = IsOpen
                    Arrow.Image = IsOpen and (ArrowUpIcon and ArrowUpIcon.Url or "") or (ArrowDownIcon and ArrowDownIcon.Url or "")
Arrow.ImageRectOffset = IsOpen and (ArrowUpIcon and ArrowUpIcon.ImageRectOffset or Vector2.zero) or (ArrowDownIcon and ArrowDownIcon.ImageRectOffset or Vector2.zero)
Arrow.ImageRectSize = IsOpen and (ArrowUpIcon and ArrowUpIcon.ImageRectSize or Vector2.zero) or (ArrowDownIcon and ArrowDownIcon.ImageRectSize or Vector2.zero)
                    task.defer(function()
                        if IsOpen then
                            GroupboxHolder.Size = UDim2.new(1, 0, 0, (GroupboxList.AbsoluteContentSize.Y / Library.DPIScale) + 49)
                        else
                            GroupboxHolder.Size = UDim2.new(1, 0, 0, 34)
                        end
                    end)
                end
                CollapseButton.MouseButton1Click:Connect(ToggleCollapse)
                Library:SetGamepadAction(CollapseButton, { Activate = ToggleCollapse }) -- controller: A opens / closes
            end

            local Groupbox = {
                BoxHolder = BoxHolder,
                Holder = GroupboxHolder,
                Container = GroupboxContainer,

                Tab = Tab,
                DependencyBoxes = {},
                Elements = {},
            }

function Groupbox:Resize()
    if IsOpen then
        GroupboxHolder.Size = UDim2.new(1, 0, 0, (GroupboxList.AbsoluteContentSize.Y / Library.DPIScale) + 49)
    else
        GroupboxHolder.Size = UDim2.new(1, 0, 0, 34)
    end
end

GroupboxList:GetPropertyChangedSignal("AbsoluteContentSize"):Connect(function()
    if IsOpen and GroupboxContainer.Visible then
        GroupboxHolder.Size = UDim2.new(1, 0, 0, (GroupboxList.AbsoluteContentSize.Y / Library.DPIScale) + 49)
    end
end)

                setmetatable(Groupbox, BaseGroupbox)

task.defer(function()
    pcall(function()
        IsOpen = true
        GroupboxContainer.Visible = true
        Arrow.Text = "▲"
        task.wait()
        Groupbox:Resize()
    end)
end)
                Tab.Groupboxes[Info.Name] = Groupbox

            return Groupbox
        end

        function Tab:AddLeftGroupbox(Name, IconName)
            return Tab:AddGroupbox({ Side = 1, Name = Name, IconName = IconName })
        end

        function Tab:AddRightGroupbox(Name, IconName)
            return Tab:AddGroupbox({ Side = 2, Name = Name, IconName = IconName })
        end

        function Tab:AddTabbox(Info)
            local BoxHolder = New("Frame", {
                AutomaticSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 0),
                Parent = Info.Side == 1 and TabLeft or TabRight,
            })
            New("UIListLayout", {
                Padding = UDim.new(0, 6),
                Parent = BoxHolder,
            })
            New("UIPadding", {
                PaddingBottom = UDim.new(0, 4),
                PaddingTop = UDim.new(0, 4),
                Parent = BoxHolder,
            })

            local TabboxHolder
            local TabboxButtons

            do
                TabboxHolder = New("Frame", {
                    BackgroundColor3 = "BackgroundColor",
                    Size = UDim2.fromScale(1, 0),
                    Parent = BoxHolder,
                })
                Library:SetGlassRole(TabboxHolder, "Card")
                table.insert(
                    Library.Corners,
                    New("UICorner", {
                        CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                        Parent = TabboxHolder,
                    })
                )
                Library:AddOutline(TabboxHolder)

                TabboxButtons = New("Frame", {
                    BackgroundTransparency = 1,
                    Size = UDim2.new(1, 0, 0, 34),
                    Parent = TabboxHolder,
                })
                New("UIListLayout", {
                    FillDirection = Enum.FillDirection.Horizontal,
                    HorizontalFlex = Enum.UIFlexAlignment.Fill,
                    Parent = TabboxButtons,
                })
            end

            local TotalButtons, TotalTabs = 0, 1
            local Tabbox = {
                ActiveTab = nil,

                BoxHolder = BoxHolder,
                Holder = TabboxHolder,
                Tabs = {}
            }

            function Tabbox:UpdateCorners()
                for _, Tab in Tabbox.Tabs do
                    Tab:UpdateCorners()
                end
            end

            function Tabbox:AddTab(Name, IconName)
                local TabIndex = TotalTabs

                TotalButtons = TotalButtons + 1
                TotalTabs = TotalTabs + 1

                local BoxIcon = Library:GetCustomIcon(IconName)

                local Button = New("TextButton", {
                    BackgroundColor3 = "MainColor",
                    BackgroundTransparency = 0,
                    Size = UDim2.fromOffset(0, 34),
                    Text = "",
                    Parent = TabboxButtons,
                })

                table.insert(
                    Library.Corners,
                    New("UICorner", {
                        CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                        Parent = Button,
                    })
                )

                local BottomCover = New("Frame", {
                    Name = "BottomCover",
                    BackgroundColor3 = "MainColor",
                    BorderSizePixel = 0,
                    Position = UDim2.new(0, 0, 1, -WindowInfo.CornerRadius),
                    Size = UDim2.new(1, 0, 0, WindowInfo.CornerRadius),
                    Parent = Button,
                })

                local LeftCover = New("Frame", {
                    Name = "LeftCover",
                    BackgroundColor3 = "MainColor",
                    BorderSizePixel = 0,
                    Position = UDim2.new(0, 0, 0, 0),
                    Size = UDim2.new(0, WindowInfo.CornerRadius, 1, 0),
                    Visible = false,
                    Parent = Button,
                })

                local RightCover = New("Frame", {
                    Name = "RightCover",
                    AnchorPoint = Vector2.new(1, 0),
                    BackgroundColor3 = "MainColor",
                    BorderSizePixel = 0,
                    Position = UDim2.new(1, 0, 0, 0),
                    Size = UDim2.new(0, WindowInfo.CornerRadius, 1, 0),
                    Visible = false,
                    Parent = Button,
                })

                local ButtonContent = New("Frame", {
                    AnchorPoint = Vector2.new(0.5, 0.5),
                    AutomaticSize = Enum.AutomaticSize.X,
                    BackgroundTransparency = 1,
                    Position = UDim2.fromScale(0.5, 0.5),
                    Size = UDim2.fromOffset(0, 16),
                    Parent = Button,
                })
                New("UIListLayout", {
                    FillDirection = Enum.FillDirection.Horizontal,
                    HorizontalAlignment = Enum.HorizontalAlignment.Center,
                    VerticalAlignment = Enum.VerticalAlignment.Center,
                    Padding = UDim.new(0, 8),
                    Parent = ButtonContent,
                })

                local ButtonIcon
                if BoxIcon then
                    ButtonIcon = New("ImageLabel", {
                        Image = BoxIcon.Url,
                        ImageColor3 = BoxIcon.Custom and "WhiteColor" or "AccentColor",
                        ImageRectOffset = BoxIcon.ImageRectOffset,
                        ImageRectSize = BoxIcon.ImageRectSize,
                        ImageTransparency = 0.5,
                        Size = UDim2.fromOffset(16, 16),
                        Parent = ButtonContent,
                    })
                end

                local ButtonLabel = New("TextLabel", {
                    AutomaticSize = Enum.AutomaticSize.X,
                    BackgroundTransparency = 1,
                    Size = UDim2.fromOffset(0, 16),
                    Text = Name,
                    TextSize = 15,
                    TextTransparency = 0.5,
                    Parent = ButtonContent,
                })

                local Line = Library:MakeLine(Button, {
                    AnchorPoint = Vector2.new(0, 1),
                    Position = UDim2.new(0, 0, 1, 1),
                    Size = UDim2.new(1, 0, 0, 1),
                })

                local Container = New("Frame", {
                    BackgroundTransparency = 1,
                    Position = UDim2.fromOffset(0, 35),
                    Size = UDim2.new(1, 0, 1, -35),
                    Visible = false,
                    Parent = TabboxHolder,
                })
                local List = New("UIListLayout", {
                    Padding = UDim.new(0, 8),
                    Parent = Container,
                })
                New("UIPadding", {
                    PaddingBottom = UDim.new(0, 7),
                    PaddingLeft = UDim.new(0, 7),
                    PaddingRight = UDim.new(0, 7),
                    PaddingTop = UDim.new(0, 7),
                    Parent = Container,
                })

                local Tab = {
                    ButtonHolder = Button,
                    Container = Container,

                    ButtonCovers = {
                        BottomCover = BottomCover,
                        LeftCover = LeftCover,
                        RightCover = RightCover
                    },

                    Tab = Tab,
                    Elements = {},
                    DependencyBoxes = {},
                }

                function Tab:Show()
                    if Tabbox.ActiveTab then
                        Tabbox.ActiveTab:Hide()
                    end

                    Button.BackgroundTransparency = 1
                    BottomCover.BackgroundTransparency = 1
                    LeftCover.BackgroundTransparency = 1
                    RightCover.BackgroundTransparency = 1

                    ButtonLabel.TextTransparency = 0
                    if ButtonIcon then
                        ButtonIcon.ImageTransparency = 0
                    end
                    Line.Visible = false

                    Container.Visible = true

                    Tabbox.ActiveTab = Tab
                    Tab:Resize()
                end

                function Tab:Hide()
                    Button.BackgroundTransparency = 0
                    BottomCover.BackgroundTransparency = 0
                    LeftCover.BackgroundTransparency = 0
                    RightCover.BackgroundTransparency = 0

                    ButtonLabel.TextTransparency = 0.5
                    if ButtonIcon then
                        ButtonIcon.ImageTransparency = 0.5
                    end
                    Line.Visible = true
                    Container.Visible = false

                    Tabbox.ActiveTab = nil
                end

                function Tab:Resize()
                    if Tabbox.ActiveTab ~= Tab then
                        return
                    end

                    TabboxHolder.Size = UDim2.new(1, 0, 0, (List.AbsoluteContentSize.Y / Library.DPIScale) + 49)
                end

                function Tab:UpdateCorners()
                    LeftCover.Visible = TabIndex ~= 1
                    RightCover.Visible = TabIndex ~= TotalButtons

                    BottomCover.Position = UDim2.new(0, 0, 1, -WindowInfo.CornerRadius)
                    BottomCover.Size = UDim2.new(1, 0, 0, WindowInfo.CornerRadius)

                    LeftCover.Size = UDim2.new(0, WindowInfo.CornerRadius, 1, 0)
                    RightCover.Size = UDim2.new(0, WindowInfo.CornerRadius, 1, 0)
                end

                --// Execution \\--
                if not Tabbox.ActiveTab then
                    Tab:Show()
                end

                Button.MouseButton1Click:Connect(Tab.Show)

                setmetatable(Tab, BaseGroupbox)

                Tabbox.Tabs[Name] = Tab
                Tabbox:UpdateCorners()

                return Tab
            end

            if Info.Name then
                Tab.Tabboxes[Info.Name] = Tabbox
            else
                table.insert(Tab.Tabboxes, Tabbox)
            end

            return Tabbox
        end

        function Tab:AddLeftTabbox(Name)
            return Tab:AddTabbox({ Side = 1, Name = Name })
        end

        function Tab:AddRightTabbox(Name)
            return Tab:AddTabbox({ Side = 2, Name = Name })
        end

        function Tab:Hover(Hovering)
            if Library.ActiveTab == Tab then
                return
            end
            Library:StyleTabButton(TabButton, Hovering and "Hover" or "Idle")

            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = Hovering and 0.25 or 0.5,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = Hovering and 0.25 or 0.5,
                }):Play()
            end
        end

        function Tab:Show()
            if Library.ActiveTab then
                Library.ActiveTab:Hide()
            end

            Library:StyleTabButton(TabButton, "Selected")
            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = 0,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = 0,
                }):Play()
            end

            if Description then
                Window:ShowTabInfo(Name, Description)
            end

            TabContainer.Visible = true
            Tab:RefreshSides()

            Library.ActiveTab = Tab

            if Library.Searching then
                Library:UpdateSearch(Library.SearchText)
            end
        end

        function Tab:Hide()
            Library:StyleTabButton(TabButton, "Idle")
            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = 0.5,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = 0.5,
                }):Play()
            end
            TabContainer.Visible = false

            Window:HideTabInfo()

            Library.ActiveTab = nil
        end

        function Tab:SetVisible(Visible: boolean)
            TabButton.Visible = Visible

            if not Visible and Library.ActiveTab == Tab then
                Tab:Hide()
            end
        end

        --// Execution \\--
        if not Library.ActiveTab then
            Tab:Show()
        end

        TabButton.MouseEnter:Connect(function()
            Tab:Hover(true)
        end)
        TabButton.MouseLeave:Connect(function()
            Tab:Hover(false)
        end)
        TabButton.MouseButton1Click:Connect(Tab.Show)
        Library:SetGamepadAction(TabButton, {
            Activate = function()
                Tab:Show()
            end,
        })

        Tab.Container = TabContainer
        Tab.Button = TabButton
        Library.Tabs[Name] = Tab

        return Tab
    end

    function Window:AddKeyTab(...)
        local Name = nil
        local Icon = nil
        local Description = nil

        if select("#", ...) == 1 and typeof(...) == "table" then
            local Info = select(1, ...)
            Name = Info.Name or "Tab"
            Icon = Info.Icon
            Description = Info.Description
        else
            Name = select(1, ...) or "Tab"
            Icon = select(2, ...)
            Description = select(3, ...)
        end

        Icon = Icon or "key"

        local TabButton: TextButton
        local TabLabel
        local TabIcon

        local TabContainer

        Icon = if Icon == "key" then KeyIcon else Library:GetCustomIcon(Icon)
        do
            TabButton = New("TextButton", {
                BackgroundColor3 = "MainColor",
                BackgroundTransparency = 1,
                Size = UDim2.new(1, -TabIdleInset, 0, 40),
                Text = "",
                Parent = Tabs,
            })
            table.insert(Library.Corners, New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = TabButton,
            }))

            SetupTabDrag(TabButton)

if SavedTabOrder and SavedTabOrder[TabButton.Name] then
                TabButton.LayoutOrder = SavedTabOrder[TabButton.Name]
            end

            local ButtonPadding = New("UIPadding", {
                PaddingBottom = UDim.new(0, IsCompact and 6 or 11),
                PaddingLeft = UDim.new(0, IsCompact and 6 or 12),
                PaddingRight = UDim.new(0, IsCompact and 6 or 12),
                PaddingTop = UDim.new(0, IsCompact and 6 or 11),
                Parent = TabButton,
            })

            TabLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.fromOffset(30, 0),
                Size = UDim2.new(1, -30, 1, 0),
                Text = Name,
                TextSize = 16,
                TextTransparency = 0.5,
                TextXAlignment = Enum.TextXAlignment.Left,
                Visible = not IsCompact,
                Parent = TabButton,
            })

            if Icon then
                TabIcon = New("ImageLabel", {
                    Image = Icon.Url,
                    ImageColor3 = Icon.Custom and "WhiteColor" or "AccentColor",
                    ImageRectOffset = Icon.ImageRectOffset,
                    ImageRectSize = Icon.ImageRectSize,
                    ImageTransparency = 0.5,
                    Size = UDim2.fromScale(1, 1),
                    SizeConstraint = IsCompact and Enum.SizeConstraint.RelativeXY or Enum.SizeConstraint.RelativeYY,
                    Parent = TabButton,
                })
            end

            table.insert(Library.TabButtons, {
                Label = TabLabel,
                Padding = ButtonPadding,
                Icon = TabIcon,
            })

            --// Tab Container \\--
            TabContainer = New("ScrollingFrame", {
                AutomaticCanvasSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                CanvasSize = UDim2.fromScale(0, 0),
                ScrollBarThickness = 0,
                Size = UDim2.fromScale(1, 1),
                Visible = false,
                Parent = Container,
            })
            New("UIListLayout", {
                HorizontalAlignment = Enum.HorizontalAlignment.Center,
                Padding = UDim.new(0, 8),
                VerticalAlignment = Enum.VerticalAlignment.Center,
                Parent = TabContainer,
            })
            New("UIPadding", {
                PaddingLeft = UDim.new(0, 1),
                PaddingRight = UDim.new(0, 1),
                Parent = TabContainer,
            })
        end

        --// Tab Table \\--
        local Tab = {
            Elements = {},
            Description = Description,
            IsKeyTab = true,
        }

        function Tab:AddKeyBox(Callback)
            assert(typeof(Callback) == "function", "Callback must be a function")

            local Holder = New("Frame", {
                BackgroundTransparency = 1,
                Size = UDim2.new(0.75, 0, 0, 21),
                Parent = TabContainer,
            })

            local Box = New("TextBox", {
                BackgroundColor3 = "MainColor",
                PlaceholderText = "Key",
                Size = UDim2.new(1, -71, 1, 0),
                TextSize = 14,
                TextXAlignment = Enum.TextXAlignment.Left,
                Parent = Holder,
            })
            New("UIPadding", {
                PaddingLeft = UDim.new(0, 8),
                PaddingRight = UDim.new(0, 8),
                Parent = Box,
            })
            New("UIStroke", {
                Color = "OutlineColor",
                Parent = Box,
            })
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                    Parent = Box,
                })
            )

            local Button = New("TextButton", {
                AnchorPoint = Vector2.new(1, 0),
                BackgroundColor3 = "MainColor",
                Position = UDim2.fromScale(1, 0),
                Size = UDim2.new(0, 63, 1, 0),
                Text = "Execute",
                TextSize = 14,
                Parent = Holder,
            })
            New("UIStroke", {
                Color = "OutlineColor",
                Parent = Button,
            })
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius / 2),
                    Parent = Button,
                })
            )

            Button.InputBegan:Connect(function(Input)
                if not IsClickInput(Input) then
                    return
                end

                if not Library:MouseIsOverFrame(Button, Input.Position) then
                    return
                end

                Callback(Box.Text)
            end)
        end

        function Tab:RefreshSides() end
        function Tab:Resize() end
        function Tab:UpdateCorners() end

        function Tab:Hover(Hovering)
            if Library.ActiveTab == Tab then
                return
            end
            Library:StyleTabButton(TabButton, Hovering and "Hover" or "Idle")

            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = Hovering and 0.25 or 0.5,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = Hovering and 0.25 or 0.5,
                }):Play()
            end
        end

        function Tab:Show()
            if Library.ActiveTab then
                Library.ActiveTab:Hide()
            end

            Library:StyleTabButton(TabButton, "Selected")
            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = 0,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = 0,
                }):Play()
            end
            TabContainer.Visible = true

            if Description then
                Window:ShowTabInfo(Name, Description)
            end

            Tab:RefreshSides()

            Library.ActiveTab = Tab

            if Library.Searching then
                Library:UpdateSearch(Library.SearchText)
            end
        end

        function Tab:Hide()
            Library:StyleTabButton(TabButton, "Idle")
            TweenService:Create(TabLabel, Library.TweenInfo, {
                TextTransparency = 0.5,
            }):Play()
            if TabIcon then
                TweenService:Create(TabIcon, Library.TweenInfo, {
                    ImageTransparency = 0.5,
                }):Play()
            end
            TabContainer.Visible = false

            Window:HideTabInfo()

            Library.ActiveTab = nil
        end

        function Tab:SetVisible(Visible: boolean)
            TabButton.Visible = Visible

            if not Visible and Library.ActiveTab == Tab then
                Tab:Hide()
            end
        end

        --// Execution \\--
        if not Library.ActiveTab then
            Tab:Show()
        end

        TabButton.MouseEnter:Connect(function()
            Tab:Hover(true)
        end)
        TabButton.MouseLeave:Connect(function()
            Tab:Hover(false)
        end)
        TabButton.MouseButton1Click:Connect(Tab.Show)
        Library:SetGamepadAction(TabButton, {
            Activate = function()
                Tab:Show()
            end,
        })

        Tab.Container = TabContainer
        setmetatable(Tab, BaseGroupbox)

        Library.Tabs[Name] = Tab

        return Tab
    end

    function Window:AddDialog(Idx, Info)
        Info = Library:Validate(Info, Templates.Dialog)

        local DialogFrame
        local DialogOverlay
        local DialogContainer
        local ButtonsHolder
        local FooterButtonsList = {}

        DialogOverlay = New("TextButton", {
            AutoButtonColor = false,
            BackgroundColor3 = "DarkColor",
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 1),
            Text = "",
            Active = false,
            ZIndex = 9000,
            Visible = true,
            Parent = MainFrame,
        })
        TweenService:Create(DialogOverlay, Library.TweenInfo, {
            BackgroundTransparency = 0.5,
        }):Play()

        DialogFrame = New("TextButton", {
            AnchorPoint = Vector2.new(0.5, 0.5),
            BackgroundColor3 = "BackgroundColor",
            Position = UDim2.fromScale(0.5, 0.5),
            Size = UDim2.fromOffset(300, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            Text = "",
            AutoButtonColor = false,
            ZIndex = 9001,
            Parent = DialogOverlay,
        })
        table.insert(
            Library.Corners,
            New("UICorner", {
                CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
                Parent = DialogFrame,
            })
        )
        Library:AddOutline(DialogFrame)

        local InnerContainer = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            ZIndex = 9002,
            Parent = DialogFrame,
        })
        local DialogScale = New("UIScale", {
            Scale = 0.95,
            Parent = DialogFrame,
        })
        TweenService:Create(DialogScale, Library.TweenInfo, {
            Scale = 1
        }):Play()
        local _InnerPadding = New("UIPadding", {
            PaddingBottom = UDim.new(0, 15),
            PaddingLeft = UDim.new(0, 15),
            PaddingRight = UDim.new(0, 15),
            PaddingTop = UDim.new(0, 15),
            Parent = InnerContainer,
        })
        local _InnerLayout = New("UIListLayout", {
            Padding = UDim.new(0, 10),
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = InnerContainer,
        })

        local HeaderContainer = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            LayoutOrder = 1,
            ZIndex = 9002,
            Parent = InnerContainer,
        })
        New("UIListLayout", {
            Padding = UDim.new(0, 6),
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = HeaderContainer,
        })
        New("UIPadding", {
            PaddingBottom = UDim.new(0, 5),
            Parent = HeaderContainer,
        })

        local TitleRow = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 20),
            AutomaticSize = Enum.AutomaticSize.Y,
            LayoutOrder = 1,
            ZIndex = 9002,
            Parent = HeaderContainer,
        })
        New("UIListLayout", {
            Padding = UDim.new(0, 6),
            FillDirection = Enum.FillDirection.Horizontal,
            VerticalAlignment = Enum.VerticalAlignment.Center,
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = TitleRow,
        })

        if Info.Icon then
            local ParsedIcon = Library:GetCustomIcon(Info.Icon)
            if ParsedIcon then
                local IconImg = New("ImageLabel", {
                    BackgroundTransparency = 1,
                    Size = UDim2.fromOffset(16, 16),
                    Image = ParsedIcon.Url,
                    ImageColor3 = "FontColor",
                    ImageRectOffset = ParsedIcon.ImageRectOffset,
                    ImageRectSize = ParsedIcon.ImageRectSize,
                    LayoutOrder = 1,
                    ZIndex = 9002,
                    Parent = TitleRow,
                })
                if Info.TitleColor then
                    IconImg.ImageColor3 = Info.TitleColor
                end
            end
        end

        local TitleLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 18),
            AutomaticSize = Enum.AutomaticSize.Y,
            Text = Info.Title,
            TextSize = 18,
            TextXAlignment = Enum.TextXAlignment.Left,
            LayoutOrder = 2,
            ZIndex = 9002,
            Parent = TitleRow,
        })
        if Info.TitleColor then
            TitleLabel.TextColor3 = Info.TitleColor
        end

        local DescriptionLabel = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 14),
            AutomaticSize = Enum.AutomaticSize.Y,
            Text = Info.Description,
            TextSize = 14,
            TextTransparency = Info.DescriptionColor and 0 or 0.2,
            TextXAlignment = Enum.TextXAlignment.Left,
            TextWrapped = true,
            LayoutOrder = 2,
            ZIndex = 9002,
            Parent = HeaderContainer,
        })
        if Info.DescriptionColor then
            DescriptionLabel.TextColor3 = Info.DescriptionColor
        end

        DialogContainer = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.fromScale(1, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            LayoutOrder = 4,
            ZIndex = 9002,
            Parent = InnerContainer,
        })
        local _DialogContainerLayout = New("UIListLayout", {
            Padding = UDim.new(0, 8),
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = DialogContainer,
        })
        New("UIPadding", {
            PaddingBottom = UDim.new(0, 5),
            Parent = DialogContainer,
        })

        local _Sep2 = New("Frame", {
            BackgroundColor3 = "OutlineColor",
            BackgroundTransparency = 0,
            BorderSizePixel = 0,
            Size = UDim2.new(1, 0, 0, 1),
            LayoutOrder = 5,
            ZIndex = 9002,
            Parent = InnerContainer,
        })

        ButtonsHolder = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            LayoutOrder = 6,
            ZIndex = 9002,
            Parent = InnerContainer,
        })
        New("UIListLayout", {
            Padding = UDim.new(0, 8),
            FillDirection = Enum.FillDirection.Horizontal,
            HorizontalAlignment = Enum.HorizontalAlignment.Right,
            Wraps = true,
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = ButtonsHolder,
        })
        New("UIPadding", {
            PaddingTop = UDim.new(0, 5),
            Parent = ButtonsHolder,
        })

        local Dialog = {
            Elements = {},
            Container = DialogContainer,
        }

        function Dialog:Resize()
            local MaxWidth = MainFrame.AbsoluteSize.X * 0.75
            local MinWidth = 400

            local TotalButtonWidth = 0
            local ButtonCount = 0
            local HasButtons = false

            for _, BtnWrap in FooterButtonsList do
                HasButtons = true
                ButtonCount = ButtonCount + 1
                TotalButtonWidth = TotalButtonWidth + BtnWrap.Container.Size.X.Offset
            end

            local TargetWidth = MinWidth
            if HasButtons then
                local RequiredWidth = TotalButtonWidth + ((ButtonCount - 1) * 8) + 30
                TargetWidth = math.max(MinWidth, math.min(RequiredWidth, MaxWidth))
            end

            DialogFrame.Size = UDim2.fromOffset(TargetWidth, 0)

            local _DescX, DescY = Library:GetTextBounds(DescriptionLabel.Text, Library.Scheme.Font, 14, TargetWidth - 30)
            DescriptionLabel.Size = UDim2.new(1, 0, 0, DescY)

            local HasElements = false
            for _, v in DialogContainer:GetChildren() do
                if not v:IsA("UIListLayout") and not v:IsA("UIPadding") then
                    HasElements = true
                    break
                end
            end
            DialogContainer.Visible = HasElements

            ButtonsHolder.Visible = HasButtons
            _Sep2.Visible = HasButtons
        end

        function Dialog:SetTitle(Title)
            TitleLabel.Text = Title
            Dialog:Resize()
        end

        function Dialog:SetDescription(Description)
            DescriptionLabel.Text = Description
            Dialog:Resize()
        end

        function Dialog:Dismiss()
            Library.ActiveDialog = nil
            local CloseTween = TweenService:Create(DialogScale, Library.TweenInfo, { Scale = 0.95 })
            TweenService:Create(DialogOverlay, Library.TweenInfo, { BackgroundTransparency = 1 }):Play()
            CloseTween:Play()

            task.delay(Library.TweenInfo.Time, function()
                DialogOverlay:Destroy()
            end)
            Library.Dialogues[Idx] = nil
        end

        DialogOverlay.MouseButton1Click:Connect(function()
            if Info.OutsideClickDismiss then
                Dialog:Dismiss()
            end
        end)

        function Dialog:RemoveFooterButton(ButtonIdx)
            if FooterButtonsList[ButtonIdx] then
                FooterButtonsList[ButtonIdx].Container:Destroy()
                FooterButtonsList[ButtonIdx] = nil
            end
        end

        function Dialog:SetButtonDisabled(ButtonIdx, Disabled)
            if FooterButtonsList[ButtonIdx] and type(FooterButtonsList[ButtonIdx].SetDisabled) == "function" then
                FooterButtonsList[ButtonIdx]:SetDisabled(Disabled)
            end
        end

        function Dialog:SetButtonOrder(ButtonIdx, Order)
            if FooterButtonsList[ButtonIdx] and FooterButtonsList[ButtonIdx].Container then
                FooterButtonsList[ButtonIdx].Container.LayoutOrder = Order
            end
        end

        function Dialog:AddFooterButton(ButtonIdx, ButtonInfo)
            Dialog:RemoveFooterButton(ButtonIdx)

            local WaitTime = ButtonInfo.WaitTime or 0

            local ButtonContainer = New("Frame", {
                BackgroundTransparency = 1,
                Size = UDim2.fromOffset(0, 26),
                LayoutOrder = ButtonInfo.Order or 0,
                ZIndex = 9002,
                Parent = ButtonsHolder,
            })

            local BtnColor = "MainColor"
            local BtnOutline = "OutlineColor"
            local Variant = ButtonInfo.Variant or "Primary"

            if Variant == "Primary" then
                BtnColor = "FontColor"
                BtnOutline = "FontColor"
            elseif Variant == "Secondary" then
                BtnColor = "MainColor"
                BtnOutline = "OutlineColor"
            elseif Variant == "Destructive" then
                BtnColor = "DestructiveColor"
                BtnOutline = "DestructiveColor"
            elseif Variant == "Ghost" then
                BtnColor = "BackgroundColor"
                BtnOutline = "BackgroundColor"
            end

            local TextBtn = New("TextButton", {
                BackgroundColor3 = BtnColor,
                BorderColor3 = BtnOutline,
                BackgroundTransparency = WaitTime > 0 and 0.5 or 0,
                Size = UDim2.fromOffset(0, 26),
                Text = "",
                AutoButtonColor = false,
                ZIndex = 9002,
                Parent = ButtonContainer,
            })
            Library:AddOutline(TextBtn)
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius),
                    Parent = TextBtn
                })
            )

            local _BtnPadding = New("UIPadding", {
                PaddingLeft = UDim.new(0, 15),
                PaddingRight = UDim.new(0, 15),
                Parent = TextBtn,
            })

            local TextColor = Library.Scheme.FontColor
            if Variant == "Primary" then
                TextColor = Library.Scheme.BackgroundColor
            elseif Variant == "Destructive" then
                TextColor = Color3.new(1, 1, 1)
            end

            local BtnLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 1),
                Text = ButtonInfo.Title or ButtonIdx,
                TextColor3 = TextColor,
                TextTransparency = WaitTime > 0 and 0.5 or 0,
                TextSize = 14,
                ZIndex = 9002,
                Parent = TextBtn,
            })

            local LabelX, _ = Library:GetTextBounds(BtnLabel.Text, Library.Scheme.Font, 14, 250)
            ButtonContainer.Size = UDim2.fromOffset(LabelX + 30, 26)
            TextBtn.Size = UDim2.fromOffset(LabelX + 30, 26)

            local ProgressBar
            if WaitTime > 0 then
                ProgressBar = New("Frame", {
                    BackgroundColor3 = "AccentColor",
                    BorderSizePixel = 0,
                    Position = UDim2.new(0, 0, 1, -2),
                    Size = UDim2.new(0, 0, 0, 2),
                    ZIndex = 2,
                    Parent = TextBtn,
                })
                table.insert(
                    Library.Corners,
                    New("UICorner", {
                        CornerRadius = UDim.new(0, Library.CornerRadius),
                        Parent = ProgressBar
                    })
                )
            end

            local IsActive = WaitTime <= 0

            local ButtonWrap = {
                Container = ButtonContainer,
                SetDisabled = function(self, Disabled)
                    IsActive = not Disabled
                    if Disabled then
                        TweenService:Create(TextBtn, Library.TweenInfo, { BackgroundTransparency = 0.5 }):Play()
                        TweenService:Create(BtnLabel, Library.TweenInfo, { TextTransparency = 0.5 }):Play()
                    else
                        TweenService:Create(TextBtn, Library.TweenInfo, { BackgroundTransparency = 0 }):Play()
                        TweenService:Create(BtnLabel, Library.TweenInfo, { TextTransparency = 0 }):Play()
                    end
                end
            }

            local ActiveColor = typeof(BtnColor) == "Color3" and BtnColor or Library.Scheme[BtnColor]
            local HoverColor = Variant == "Ghost" and Library.Scheme.MainColor or Library:GetBetterColor(ActiveColor, 10)

            TextBtn.MouseEnter:Connect(function()
                if not IsActive then return end
                TweenService:Create(TextBtn, Library.TweenInfo, {
                    BackgroundColor3 = HoverColor
                }):Play()
            end)
            TextBtn.MouseLeave:Connect(function()
                if not IsActive then return end
                TweenService:Create(TextBtn, Library.TweenInfo, {
                    BackgroundColor3 = ActiveColor
                }):Play()
            end)

            TextBtn.MouseButton1Click:Connect(function()
                if not IsActive then return end
                if ButtonInfo.Callback then
                    ButtonInfo.Callback(Dialog)
                end
                if Info.AutoDismiss then
                    Dialog:Dismiss()
                end
            end)

            if WaitTime > 0 then
                TweenService:Create(ProgressBar, TweenInfo.new(WaitTime, Enum.EasingStyle.Linear), {
                    Size = UDim2.new(1, 0, 0, 2)
                }):Play()

                task.delay(WaitTime, function()
                    ButtonWrap:SetDisabled(false)
                    if ProgressBar then
                        TweenService:Create(ProgressBar, Library.TweenInfo, {
                            BackgroundTransparency = 1
                        }):Play()
                    end
                end)
            end

            FooterButtonsList[ButtonIdx] = ButtonWrap
        end

        for BIdx, BInfo in Info.FooterButtons do
            if type(BIdx) == "number" and BInfo.Id then BIdx = BInfo.Id end
            Dialog:AddFooterButton(BIdx, BInfo)
        end

        setmetatable(Dialog, BaseGroupbox)
        Library.Dialogues[Idx] = Dialog

        Dialog:Resize()

        Library.ActiveDialog = Dialog
        return Dialog
    end

    function Window:Toggle(Value: boolean?)
        if Library.ActiveLoading then
            if Value == true then
                return
            end

            if not Library.Toggled then
                return
            end
        end

        if typeof(Value) == "boolean" then
            Library.Toggled = Value
        else
            Library.Toggled = not Library.Toggled
        end

        MainFrame.Visible = Library.Toggled
        Library:UpdateGlassBlur()

        if WindowInfo.UnlockMouseWhileOpen then
            ModalElement.Modal = Library.Toggled
        end

        if Library.Toggled and not Library.IsMobile then
            local OldMouseIconEnabled = UserInputService.MouseIconEnabled
            local ShowCursorBinding = Library.ShowCursorBinding
            pcall(function()
                RunService:UnbindFromRenderStep(ShowCursorBinding)
            end)
            RunService:BindToRenderStep(ShowCursorBinding, Enum.RenderPriority.Last.Value, function()
                UserInputService.MouseIconEnabled = not Library.ShowCustomCursor

                Cursor.Position = UDim2.fromOffset(Mouse.X, Mouse.Y)
                Cursor.Visible = Library.ShowCustomCursor

                if not (Library.Toggled and ScreenGui and ScreenGui.Parent) then
                    UserInputService.MouseIconEnabled = OldMouseIconEnabled
                    Cursor.Visible = false
                    RunService:UnbindFromRenderStep(ShowCursorBinding)
                end
            end)
        elseif not Library.Toggled then
            TooltipLabel.Visible = false

            for _, Option in Library.Options do
                if Option.Type == "ColorPicker" then
                    Option.ColorMenu:Close()
                    Option.ContextMenu:Close()
                elseif Option.Type == "Dropdown" or Option.Type == "KeyPicker" then
                    Option.Menu:Close()
                end
            end
        end
    end

    function Library:Toggle(Value: boolean?)
        return Window:Toggle(Value)
    end

    if WindowInfo.EnableSidebarResize then
        local Threshold = (WindowInfo.MinSidebarWidth + WindowInfo.SidebarCompactWidth) * WindowInfo.SidebarCollapseThreshold
        local StartPos, StartWidth
        local Dragging = false
        local Changed

        local SidebarGrabber = New("TextButton", {
            AnchorPoint = Vector2.new(0.5, 0),
            BackgroundTransparency = 1,
            Position = UDim2.fromScale(0.5, 0),
            Size = UDim2.new(0, 8, 1, 0),
            Text = "",
            Parent = DividerLine,
        })
        SidebarGrabber.MouseEnter:Connect(function()
            TweenService:Create(DividerLine, Library.TweenInfo, {
                BackgroundColor3 = Library:GetLighterColor(Library.Scheme.OutlineColor),
            }):Play()
        end)
        SidebarGrabber.MouseLeave:Connect(function()
            if Dragging then
                return
            end
            TweenService:Create(DividerLine, Library.TweenInfo, {
                BackgroundColor3 = Library.Scheme.OutlineColor,
            }):Play()
        end)

        SidebarGrabber.InputBegan:Connect(function(Input: InputObject)
            if not IsClickInput(Input) then
                return
            end

            Library.CantDragForced = true

            StartPos = Input.Position
            StartWidth = Window:GetSidebarWidth()
            Dragging = true

            Changed = Input.Changed:Connect(function()
                if Input.UserInputState ~= Enum.UserInputState.End then
                    return
                end

                Library.CantDragForced = false
                TweenService:Create(DividerLine, Library.TweenInfo, {
                    BackgroundColor3 = Library.Scheme.OutlineColor,
                }):Play()

                Dragging = false
                if Changed and Changed.Connected then
                    Changed:Disconnect()
                    Changed = nil
                end
            end)
        end)

        Library:GiveSignal(UserInputService.InputChanged:Connect(function(Input: InputObject)
            if not Library.Toggled or not (ScreenGui and ScreenGui.Parent) then
                Dragging = false
                if Changed and Changed.Connected then
                    Changed:Disconnect()
                    Changed = nil
                end

                return
            end

            if Dragging and IsHoverInput(Input) then
                local Delta = Input.Position - StartPos
                local Width = StartWidth + Delta.X

                if WindowInfo.DisableCompactingSnap then
                    Window:SetSidebarWidth(Width)
                    return
                end

                if Width > Threshold then
                    Window:SetSidebarWidth(math.max(Width, WindowInfo.MinSidebarWidth))
                else
                    Window:SetSidebarWidth(WindowInfo.SidebarCompactWidth)
                end
            end
        end))
    end
    if WindowInfo.EnableCompacting and WindowInfo.SidebarCompacted then
        Window:SetSidebarWidth(WindowInfo.SidebarCompactWidth)
    end
    if WindowInfo.AutoShow and not Library.ActiveLoading then
        task.spawn(Library.Toggle)
    end

   if Library.IsMobile then
    local ToggleButton = Library:AddDraggableButton("", function()
        Library:Toggle()
    end, true, true)

    ToggleButton.Button.Size = UDim2.fromOffset(40, 40)
	ToggleButton.Button.BackgroundTransparency = 1
    ToggleButton.Button.Text = ""

    local BgImage = Instance.new("ImageLabel")
    BgImage.BackgroundTransparency = 1
    BgImage.Size = UDim2.fromScale(1, 1)
    BgImage.Image = "rbxassetid://133979285618025"
    BgImage.ScaleType = Enum.ScaleType.Fit
    BgImage.ZIndex = ToggleButton.Button.ZIndex - 1
    BgImage.Parent = ToggleButton.Button

    if WindowInfo.MobileButtonsSide == "Right" then
        ToggleButton.Button.Position = UDim2.new(1, -6, 0, 6)
        ToggleButton.Button.AnchorPoint = Vector2.new(1, 0)
    end

    if WindowInfo.ShowMobileButtons == false then
        ToggleButton.Button.Visible = false
    end
end

    --// Execution \\--
    SearchBox:GetPropertyChangedSignal("Text"):Connect(function()
        Library:UpdateSearch(SearchBox.Text)
    end)

    Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input: InputObject)
        if Library.Unloaded then
            return
        end

        if UserInputService:GetFocusedTextBox() then
            return
        end

        if
            (
                typeof(Library.ToggleKeybind) == "table"
                and Library.ToggleKeybind.Type == "KeyPicker"
                and Input.KeyCode.Name == Library.ToggleKeybind.Value
            ) or Input.KeyCode == Library.ToggleKeybind
        then
            Library.Toggle()
        end
    end))

    Library:GiveSignal(UserInputService.WindowFocused:Connect(function()
        Library.IsRobloxFocused = true
    end))
    Library:GiveSignal(UserInputService.WindowFocusReleased:Connect(function()
        Library.IsRobloxFocused = false
    end))

    --// Profile Page \\--
    -- Opened by clicking the player card. It is a real tab without a sidebar button, so you
    -- can add groupboxes to it:  Window:GetProfileTab():AddLeftGroupbox("Credits")
    -- Change or add the info lines with Window:SetProfileField(Name, Value). Value can be a
    -- string or a function that returns one (refreshed every second while the page is open).
    local ProfileFields = {}
    local ProfileFieldOrder = {}
    local ProfileTab
    local ProfileFieldLabels = {}
    local ProfileInfoList

    local function GetExecutorName()
        if RunService:IsStudio() then
            return "Studio preview"
        end
        local Ok, Name = pcall(function()
            return (identifyexecutor and identifyexecutor()) or (getexecutorname and getexecutorname())
        end)
        return (Ok and typeof(Name) == "string" and Name ~= "") and Name or "Unknown"
    end

    -- Counts how many times the UI has been loaded on this device (needs file functions)
    local ExecutionCount = "--"
    pcall(function()
        if not (readfile and writefile and isfile) then
            return
        end
        local Path = "ObsidianLiquidExecutions.txt"
        local Count = (isfile(Path) and tonumber(readfile(Path))) or 0
        Count += 1
        writefile(Path, tostring(Count))
        ExecutionCount = tostring(Count)
    end)

    local function RenderProfileFields()
        if not ProfileInfoList then
            return
        end
        for Index, FieldName in ProfileFieldOrder do
            local Value = ProfileFields[FieldName]
            if typeof(Value) == "function" then
                local Ok, Result = pcall(Value)
                Value = Ok and Result or "--"
            end
            local Label = ProfileFieldLabels[FieldName]
            if not Label then
                Label = New("TextLabel", {
                    BackgroundTransparency = 1,
                    LayoutOrder = Index,
                    Size = UDim2.new(1, 0, 0, 16),
                    TextSize = 14,
                    TextTransparency = 0.15,
                    TextTruncate = Enum.TextTruncate.AtEnd,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    Parent = ProfileInfoList,
                })
                ProfileFieldLabels[FieldName] = Label
            end
            Label.Text = string.format("%s: %s", FieldName, tostring(Value))
        end
    end

    function Window:SetProfileField(FieldName: string, Value: any)
        if not ProfileFields[FieldName] and not table.find(ProfileFieldOrder, FieldName) then
            table.insert(ProfileFieldOrder, FieldName)
        end
        ProfileFields[FieldName] = Value
        RenderProfileFields()
    end

    Window:SetProfileField("Method", GetExecutorName())
    Window:SetProfileField("Executions", ExecutionCount)
    Window:SetProfileField("Uptime today", function()
        return Library.FormatDuration(Library.UptimeToday or 0)
    end)

    function Window:GetProfileTab()
        if ProfileTab then
            return ProfileTab
        end

        local HadActiveTab = Library.ActiveTab
        ProfileTab = Window:AddTab("My Profile", "user", "Your account")
        ProfileTab:SetVisible(false) -- no sidebar button
        if HadActiveTab and Library.ActiveTab ~= HadActiveTab then
            HadActiveTab:Show()
        end

        local HeaderHeight = 92
        local Header = New("Frame", {
            BackgroundColor3 = "BackgroundColor",
            Position = UDim2.fromOffset(2, 0),
            Size = UDim2.new(1, -5, 0, HeaderHeight),
            Parent = ProfileTab.Container,
        })
        Library:SetGlassRole(Header, "Card")
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
            Parent = Header,
        }))
        Library:AddOutline(Header)

        local BigAvatar = New("ImageLabel", {
            AnchorPoint = Vector2.new(0, 0.5),
            BackgroundColor3 = "MainColor",
            BackgroundTransparency = 0,
            Image = string.format("rbxthumb://type=AvatarHeadShot&id=%d&w=150&h=150", LocalPlayer.UserId),
            Position = UDim2.new(0, 12, 0.5, 0),
            Size = UDim2.fromOffset(64, 64),
            Parent = Header,
        })
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, WindowInfo.CornerRadius),
            Parent = BigAvatar,
        }))

        local TextColumn = New("Frame", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(88, 12),
            Size = UDim2.new(1, -100, 1, -24),
            Parent = Header,
        })
        New("UIListLayout", {
            Padding = UDim.new(0, 4),
            Parent = TextColumn,
        })
        New("TextLabel", {
            BackgroundTransparency = 1,
            LayoutOrder = 0,
            Size = UDim2.new(1, 0, 0, 18),
            Text = string.format("<b>Welcome to %s, @%s</b>", WindowInfo.Title, LocalPlayer.Name),
            TextSize = 16,
            TextTruncate = Enum.TextTruncate.AtEnd,
            TextXAlignment = Enum.TextXAlignment.Left,
            Parent = TextColumn,
        })
        ProfileInfoList = New("Frame", {
            AutomaticSize = Enum.AutomaticSize.Y,
            BackgroundTransparency = 1,
            LayoutOrder = 1,
            Size = UDim2.fromScale(1, 0),
            Parent = TextColumn,
        })
        New("UIListLayout", {
            Padding = UDim.new(0, 2),
            SortOrder = Enum.SortOrder.LayoutOrder,
            Parent = ProfileInfoList,
        })
        RenderProfileFields()

        -- groupboxes start under the header
        function ProfileTab:RefreshSides()
            local Offset = HeaderHeight + 8
            for _, Side in ProfileTab.Sides do
                Side.Position = UDim2.new(Side.Position.X.Scale, 0, 0, Offset)
                Side.Size = UDim2.new(0.5, -3, 1, -Offset)
            end
        end
        ProfileTab:RefreshSides()

        -- live values (e.g. a countdown) refresh while the page is open
        task.spawn(function()
            while not Library.Unloaded and Header.Parent do
                if Library.ActiveTab == ProfileTab then
                    RenderProfileFields()
                end
                task.wait(1)
            end
        end)

        return ProfileTab
    end

    function Window:ShowProfile()
        Window:GetProfileTab():Show()
    end

    if ProfileButton then
        ProfileButton.MouseButton1Click:Connect(function()
            Window:ShowProfile()
        end)
        Library:SetGamepadAction(ProfileButton, {
            Activate = function()
                Window:ShowProfile()
            end,
        })
    end

    --// Liquid Glass is on by default (WindowInfo.LiquidGlass = false to start without it) \\--
    if WindowInfo.LiquidGlass ~= false then
        Library:SetGlass(true)
    end

    --// Controller support (WindowInfo.GamepadSupport = false turns it off) \\--
    if WindowInfo.GamepadSupport ~= false then
        Library:SetupGamepad(WindowInfo.GamepadToggleKey) -- nil keeps the default, false = no menu button
    end

    --// Chatbox \\--
    -- The chatbox lives in addons/Chatbox.lua. Override the source with
    -- getgenv().ObsidianChatboxURL, or pass WindowInfo.Chatbox = false to skip it.
    if WindowInfo.Chatbox ~= false then
        local ChatboxURL = getgenv().ObsidianChatboxURL or "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/Chatbox.lua"
        local LoadOk, ChatboxModule = pcall(function()
            local StudioChatbox = Library.RequireSibling("Chatbox")
            if StudioChatbox then
                return StudioChatbox
            end
            return loadstring(game:HttpGet(ChatboxURL))()
        end)

        if LoadOk and type(ChatboxModule) == "function" then
            local RunOk, RunErr = pcall(ChatboxModule, {
                Library = Library,
                Window = Window,
                Tabs = Tabs,
                IsCompact = IsCompact,
                ScreenGui = ScreenGui,
                New = New,
                Toggles = Toggles,
                IsClickInput = IsClickInput,
                IsDragInput = IsDragInput,
                SetupTabDrag = SetupTabDrag,
                ResizeIcon = ResizeIcon,
            })
            if not RunOk then
                warn("[Obsidian] Chatbox failed to start: " .. tostring(RunErr))
            end
        else
            warn("[Obsidian] Could not load Chatbox from " .. ChatboxURL .. ": " .. tostring(ChatboxModule))
        end
    end

    Library.Window = Window
    Library.WindowTitle = WindowInfo.Title
    -- RhyoliteLoader (desktop app) finds every loaded UI through this list
    pcall(function()
        local Env = getgenv()
        Env.RhyoliteLibraries = Env.RhyoliteLibraries or {}
        table.insert(Env.RhyoliteLibraries, Library)
    end)
    if WindowInfo.Notch ~= false then
        Library:AddNotch() -- shows the minimised pill even if you never add toggles
    end
    return Window
end

function Library:CreateLoading(LoadingInfo)
    if Library.ActiveLoading then
        warn("Loading GUI already exists, you cannot create multiple Loading GUIs.")
        return Library.ActiveLoading
    end

    LoadingInfo = Library:Validate(LoadingInfo, Templates.Loading)

    local Loading = {
        CurrentStep = LoadingInfo.CurrentStep,
        TotalSteps = LoadingInfo.TotalSteps,

        ShowSidebar = LoadingInfo.ShowSidebar,
        AutoResizeHeight = LoadingInfo.AutoResizeHeight,
        IsError = false,
        Destroyed = false,

        WindowWidth = LoadingInfo.WindowWidth,
        WindowHeight = LoadingInfo.WindowHeight,
        BaseWindowHeight = LoadingInfo.WindowHeight,
        WindowErrorHeight = LoadingInfo.WindowHeight,

        ContentWidth = LoadingInfo.ContentWidth,
        SidebarWidth = LoadingInfo.SidebarWidth,
    }

    --// ScreenGui \\--
    local ScreenGui = New("ScreenGui", {
        Name = "ObsidianLoading",
        DisplayOrder = 999,
        ResetOnSpawn = false
    })
    ParentUI(ScreenGui)
    Loading.ScreenGui = ScreenGui

    ScreenGui.DescendantRemoving:Connect(function(Instance)
        Library:RemoveFromRegistry(Instance)
    end)

    --// Main Frame \\--
    local MainFrame = New("TextButton", {
        Name = "Main",
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = function()
            return Library:GetBetterColor(Library.Scheme.BackgroundColor, -1)
        end,
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromOffset(Loading.ShowSidebar and (Loading.ContentWidth + Loading.SidebarWidth) or Loading.WindowWidth, Loading.WindowHeight),
        ClipsDescendants = true,
        Text = "",
        AutoButtonColor = false,
        Parent = ScreenGui,
    })
    Library:AddOutline(MainFrame)
    table.insert(Library.Corners, New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = MainFrame }))

	local MainScale = New("UIScale", {
		Scale = Library.IsMobile and 0.8 or 1,
		Parent = MainFrame
	})
	table.insert(Library.Scales, MainScale)
	Library.ScalesOffset[MainScale] = Library.IsMobile and 0.2 or 0

    --// Layout Containers \\--
    local Container = New("Frame", {
        Name = "Content",
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(0, 0),
        Size = UDim2.new(0, Loading.ContentWidth, 1, 0),
        Parent = MainFrame,
    })

    local SideBar = New("Frame", {
        Name = "SideBar",
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(Loading.ContentWidth, 0),
        Size = UDim2.new(0, Loading.ShowSidebar and Loading.SidebarWidth or 0, 1, 0),
        ClipsDescendants = true,
        Visible = Loading.ShowSidebar,
        Parent = MainFrame,
    })
    local SidebarCorner = New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = SideBar })
    table.insert(Library.Corners, SidebarCorner)

    Library:AddOutline(SideBar)

    local SidebarDivider = New("Frame", {
        BackgroundColor3 = "OutlineColor",
        BorderSizePixel = 0,
        Position = UDim2.fromOffset(0, 0),
        Size = UDim2.new(0, 1, 1, 0),
        Visible = Loading.ShowSidebar,
        Parent = SideBar,
    })

    --// Top Bar \\--
    local TopBar = New("Frame", {
        Name = "TopBar",
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 48),
        ZIndex = 2,
        Parent = Container,
    })
    Library:MakeDraggable(MainFrame, TopBar, true, true)

    local TitleHolder = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 1, 0),
        Parent = TopBar,
    })
    New("UIListLayout", {
        FillDirection = Enum.FillDirection.Horizontal,
        HorizontalAlignment = Enum.HorizontalAlignment.Left,
        VerticalAlignment = Enum.VerticalAlignment.Center,
        Padding = UDim.new(0, 6),
        Parent = TitleHolder,
    })
    New("UIPadding", {
        PaddingLeft = UDim.new(0, 12),
        Parent = TitleHolder,
    })

    if LoadingInfo.Icon then
        local Icon = Library:GetCustomIcon(LoadingInfo.Icon)
        local _WindowIcon = New("ImageLabel", {
            Image = Icon.Url,
            ImageRectOffset = Icon.ImageRectOffset,
            ImageRectSize = Icon.ImageRectSize,
            Size = LoadingInfo.IconSize,
            Parent = TitleHolder,
        })
    else
        local _WindowIcon = New("TextLabel", {
            BackgroundTransparency = 1,
            Size = LoadingInfo.IconSize,
            Text = LoadingInfo.Title:sub(1, 1),
            TextScaled = true,
            Visible = false,
            Parent = TitleHolder,
        })
    end

    local TitleX = Library:GetTextBounds(
        LoadingInfo.Title,
        Library.Scheme.Font,
        20,
        TitleHolder.AbsoluteSize.X - (LoadingInfo.Icon and (LoadingInfo.IconSize.X.Offset + 6) or 0) - 12
    )
    local _WindowTitle = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(0, TitleX, 1, 0),
        Text = LoadingInfo.Title,
        TextSize = 20,
        Parent = TitleHolder,
    })

    Library:MakeLine(Container, {
        Position = UDim2.fromOffset(0, 48),
        Size = UDim2.new(1, 0, 0, 1),
    })

    --// Loading Content Elements \\--
    local InnerContent = New("Frame", {
        Name = "InnerContent",
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(0, 49),
        Size = UDim2.new(1, 0, 1, -49),
        Parent = Container,
    })

    New("UIListLayout", {
        FillDirection = Enum.FillDirection.Vertical,
        HorizontalAlignment = Enum.HorizontalAlignment.Center,
        VerticalAlignment = Enum.VerticalAlignment.Center,
        Padding = UDim.new(0, 12),
        Parent = InnerContent,
    })

    local IconHolder = New("Frame", {
        Name = "IconHolder",
        BackgroundTransparency = 1,
        Size = UDim2.fromOffset(64, 64),
        Parent = InnerContent,
    })

    local LoaderIcon = Library:GetCustomIcon(LoadingInfo.LoadingIcon)
    local LoadingIcon = New("ImageLabel", {
        Name = "LoaderIcon",
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundTransparency = 1,
        Position = UDim2.fromScale(0.5, 0.5),
        Size = UDim2.fromScale(1, 1),
        Image = LoaderIcon.Url,
        ImageRectOffset = LoaderIcon.ImageRectOffset,
        ImageRectSize = LoaderIcon.ImageRectSize,
        ImageColor3 = LoadingInfo.LoadingIconColor or ((LoadingInfo.LoadingIcon == Templates.Loading.LoadingIcon) and "AccentColor" or "WhiteColor"),
        Parent = IconHolder,
    })

    local RotationTween
    if LoadingInfo.LoadingIconTweenTime > 0 then
        RotationTween = TweenService:Create(
            LoadingIcon,
            TweenInfo.new(LoadingInfo.LoadingIconTweenTime, Enum.EasingStyle.Linear, Enum.EasingDirection.Out, -1),
            { Rotation = 360 }
        )
        RotationTween:Play()
    end

    local MessageLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        AutomaticSize = Loading.AutoResizeHeight and Enum.AutomaticSize.Y or Enum.AutomaticSize.XY,
        Size = Loading.AutoResizeHeight and UDim2.new(1, -60, 0, 0) or UDim2.fromOffset(0, 0),
        Text = "",
        TextSize = 18,
        TextWrapped = Loading.AutoResizeHeight,
        Parent = InnerContent,
    })

    local DescriptionLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        AutomaticSize = Loading.AutoResizeHeight and Enum.AutomaticSize.Y or Enum.AutomaticSize.XY,
        Size = Loading.AutoResizeHeight and UDim2.new(1, -60, 0, 0) or UDim2.fromOffset(0, 0),
        Text = "",
        TextSize = 14,
        TextTransparency = 0.5,
        TextWrapped = Loading.AutoResizeHeight,
        Parent = InnerContent,
    })

    --// Progress Bar \\--
    local SliderBar = New("Frame", {
        BackgroundColor3 = "MainColor",
        Size = UDim2.new(0.7, 0, 0, 15),
        Parent = InnerContent,
    })
    Library:AddOutline(SliderBar)
    table.insert(Library.Corners, New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = SliderBar }))

    local SliderFill = New("Frame", {
        BackgroundColor3 = Color3.fromRGB(255, 83, 0),
        BorderSizePixel = 0,
        Size = UDim2.fromScale(0, 1),
        Parent = SliderBar,
    })
    table.insert(Library.Corners, New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = SliderFill }))

    local ProgressLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "",
        TextSize = 14,
        ZIndex = 2,
        Parent = SliderBar,
    })
    New("UIStroke", {
        ApplyStrokeMode = Enum.ApplyStrokeMode.Contextual,
        Color = "DarkColor",
        LineJoinMode = Enum.LineJoinMode.Miter,
        Parent = ProgressLabel,
    })

    --// Sidebar Object \\--
    local SidebarScrolling = New("ScrollingFrame", {
        BackgroundTransparency = 1,
        BorderSizePixel = 0,
        CanvasSize = UDim2.new(0, 0, 0, 0),
        Size = UDim2.fromScale(1, 1),
        ScrollBarThickness = 2,
        ScrollBarImageColor3 = "OutlineColor",
        Parent = SideBar,
    })
    local SidebarList = New("UIListLayout", {
        Padding = UDim.new(0, 8),
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = SidebarScrolling,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 12),
        PaddingLeft = UDim.new(0, 12),
        PaddingRight = UDim.new(0, 12),
        PaddingTop = UDim.new(0, 12),
        Parent = SidebarScrolling,
    })

    local SidebarObject = {
        Elements = {},
        DependencyBoxes = {},
        Tabboxes = {},

        BoxHolder = SidebarScrolling,
        Container = SidebarScrolling,

        Resize = function(self)
            SidebarScrolling.CanvasSize = UDim2.fromOffset(0, SidebarList.AbsoluteContentSize.Y + 24)
        end,
        Tab = {
            Elements = {},
            DependencyBoxes = {},
            DependencyGroupboxes = {},
            Tabboxes = {},
        },
    }

    SidebarList:GetPropertyChangedSignal("AbsoluteContentSize"):Connect(function()
        SidebarObject:Resize()
    end)

    setmetatable(SidebarObject, BaseGroupbox)
    Loading.Sidebar = SidebarObject

    --// Error Frame \\--
    local ErrorFrame = New("Frame", {
        Name = "Error",
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(0, 49),
        Size = UDim2.new(1, 0, 1, -49),
        ClipsDescendants = true,
        Visible = false,
        Parent = Container,
    })

    local _ErrorTitle = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(15, 15),
        Size = UDim2.new(1, -30, 0, 18),
        Text = "Error",
        TextColor3 = "RedColor",
        TextSize = 18,
        TextXAlignment = Enum.TextXAlignment.Left,
        Parent = ErrorFrame,
    })

    local ErrorLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(15, 39),
        Size = UDim2.new(1, -30, 1, -90),
        Text = "Error Message",
        TextSize = 14,
        TextTransparency = 0.2,
        TextWrapped = true,
        TextXAlignment = Enum.TextXAlignment.Left,
        TextYAlignment = Enum.TextYAlignment.Top,
        Parent = ErrorFrame,
    })

    local ErrorButtonsDivider = New("Frame", {
        BackgroundColor3 = "OutlineColor",
        BackgroundTransparency = 0,
        BorderSizePixel = 0,
        AnchorPoint = Vector2.new(0.5, 0),
        Position = UDim2.new(0.5, 0, 1, -48),
        Size = UDim2.new(1, -30, 0, 1),
        Visible = false,
        Parent = ErrorFrame,
    })

    local ErrorButtonsHolder = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 1),
        BackgroundTransparency = 1,
        Position = UDim2.new(0.5, 0, 1, 0),
        Size = UDim2.new(1, 0, 0, 42),
        Visible = false,
        Parent = ErrorFrame,
    })
    New("UIListLayout", {
        Padding = UDim.new(0, 8),
        FillDirection = Enum.FillDirection.Horizontal,
        HorizontalAlignment = Enum.HorizontalAlignment.Right,
        VerticalAlignment = Enum.VerticalAlignment.Center,
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = ErrorButtonsHolder,
    })
    New("UIPadding", {
        PaddingTop = UDim.new(0, 5),
        PaddingBottom = UDim.new(0, 15),
        PaddingRight = UDim.new(0, 15),
        Parent = ErrorButtonsHolder,
    })

    function Loading:UpdateLayout()
        if Loading.IsError then
            Loading:RecalculateErrorHeight()
        end

        local ShowSidebar = Loading.ShowSidebar
        local FinalWidth = ShowSidebar and (Loading.ContentWidth + Loading.SidebarWidth) or Loading.WindowWidth
        local FinalHeight = Loading.IsError and Loading.WindowErrorHeight or Loading.WindowHeight

        if ShowSidebar then
            SideBar.Visible = true
            SidebarDivider.Visible = true
        end

        TweenService:Create(MainFrame, Library.TweenInfo, { Size = UDim2.fromOffset(FinalWidth, FinalHeight) }):Play()
        TweenService:Create(SideBar, Library.TweenInfo, { Position = UDim2.fromOffset(Loading.ContentWidth, 0), Size = UDim2.new(0, ShowSidebar and Loading.SidebarWidth or 0, 1, 0) }):Play()
        TweenService:Create(Container, Library.TweenInfo, { Size = UDim2.new(0, ShowSidebar and Loading.ContentWidth or Loading.WindowWidth, 1, 0) }):Play()

        if not ShowSidebar then
            task.delay(Library.TweenInfo.Time, function()
                if not Loading.ShowSidebar then
                    SideBar.Visible = false
                    SidebarDivider.Visible = false
                end
            end)
        end
    end

    --// Content Page \\--
    function Loading:RecalculateLoadingHeight()
        if not Loading.AutoResizeHeight then
            return
        end

        local RequiredHeight =
              49 -- TopBar
            + 48 -- Padding
            + InnerContent.UIListLayout.AbsoluteContentSize.Y

        Loading.WindowHeight = math.max(Loading.BaseWindowHeight, RequiredHeight)
    end

    function Loading:SetMessage(Text)
        MessageLabel.Text = Text

        if Loading.AutoResizeHeight then
            Loading:RecalculateLoadingHeight()
            Loading:UpdateLayout()
        end
    end

    function Loading:SetDescription(Text)
        DescriptionLabel.Text = Text

        if Loading.AutoResizeHeight then
            Loading:RecalculateLoadingHeight()
            Loading:UpdateLayout()
        end
    end

    function Loading:SetLoadingIcon(Icon)
        local IconData = Library:GetCustomIcon(Icon)
        LoadingIcon.Image = IconData.Url
        LoadingIcon.ImageRectOffset = IconData.ImageRectOffset
        LoadingIcon.ImageRectSize = IconData.ImageRectSize
    end

    function Loading:SetLoadingIconTweenTime(TweenTime)
        if RotationTween then
            RotationTween:Cancel()
            RotationTween:Destroy()
        end

        if TweenTime > 0 then
            RotationTween = TweenService:Create(
                LoadingIcon,
                TweenInfo.new(TweenTime, Enum.EasingStyle.Linear, Enum.EasingDirection.Out, -1),
                { Rotation = 360 }
            )
            RotationTween:Play()
        else
            LoadingIcon.Rotation = 0
        end
    end

    function Loading:SetLoadingIconColor(Color)
        LoadingIcon.ImageColor3 = Color
    end

    function Loading:SetCurrentStep(Step)
        Loading.CurrentStep = math.clamp(Step, 0, Loading.TotalSteps)

        local Progress = Loading.CurrentStep / Loading.TotalSteps
        TweenService:Create(SliderFill, Library.TweenInfo, { Size = UDim2.fromScale(Progress, 1) }):Play()

        ProgressLabel.Text = string.format("%d/%d", Loading.CurrentStep, Loading.TotalSteps)
    end

    function Loading:SetTotalSteps(Steps)
        Loading.TotalSteps = Steps
        Loading:SetCurrentStep(Loading.CurrentStep)
    end

    --// Size \\--
    function Loading:SetWindowHeight(Height)
        Loading.WindowHeight = Height
        Loading:UpdateLayout()
    end

    function Loading:SetWindowWidth(Width)
        Loading.WindowWidth = Width
        Loading:UpdateLayout()
    end

    function Loading:SetContentWidth(Width)
        Loading.ContentWidth = Width
        Loading:UpdateLayout()
    end

    function Loading:SetSidebarWidth(Width)
        Loading.SidebarWidth = Width
        Loading:UpdateLayout()
    end

    --// Sidebar \\--
    function Loading:ShowSidebarPage(Bool)
        Loading.ShowSidebar = Bool
        Loading:UpdateLayout()
    end

    --// Error Page \\--
    function Loading:ShowErrorPage(Enabled)
        Loading.IsError = Enabled
        InnerContent.Visible = not Enabled
        ErrorFrame.Visible = Enabled

        if Loading.ShowSidebar then
            Loading:ShowSidebarPage(not Enabled)
        else
            Loading:UpdateLayout()
        end
    end

    function Loading:RecalculateErrorHeight()
        local TargetWidth = (Loading.ShowSidebar and Loading.ContentWidth or Loading.WindowWidth) - 30
        local _, ErrorY = Library:GetTextBounds(ErrorLabel.Text, Library.Scheme.Font, 14, TargetWidth)

        ErrorLabel.Size = UDim2.new(1, -30, 0, ErrorY)

        local HasButtons = ErrorButtonsHolder.Visible
        local RequiredHeight =
              49                        -- TopBar
            + 15                        -- Padding Top
            + 18                        -- Title Height
            + 6                         -- Padding between Title and Label
            + ErrorY                    -- Label Height
            + 15                        -- Padding between Label and Buttons
            + (HasButtons and 48 or 0)  -- Buttons Area

        Loading.WindowErrorHeight = RequiredHeight -- math.max(Loading.WindowHeight, RequiredHeight)
    end

    function Loading:SetErrorMessage(Text)
        ErrorLabel.Text = Text
        Loading:UpdateLayout()
    end

    function Loading:SetErrorButtons(Buttons)
        assert(typeof(Buttons) == "table", "Buttons must be a table")

        for _, button in ErrorButtonsHolder:GetChildren() do
            if button:IsA("Frame") then
                button:Destroy()
            end
        end

        local HasButtons = GetTableSize(Buttons) > 0
        ErrorButtonsHolder.Visible = HasButtons
        ErrorButtonsDivider.Visible = HasButtons

        for Idx, ButtonInfo in Buttons do
            local ButtonContainer = New("Frame", {
                BackgroundTransparency = 1,
                Size = UDim2.fromOffset(0, 26),
                Parent = ErrorButtonsHolder,
            })

            local BtnColor = "MainColor"
            local BtnOutline = "OutlineColor"
            local Variant = ButtonInfo.Variant or "Primary"

            if Variant == "Primary" then
                BtnColor = "FontColor"
                BtnOutline = "FontColor"
            elseif Variant == "Secondary" then
                BtnColor = "MainColor"
                BtnOutline = "OutlineColor"
            elseif Variant == "Destructive" then
                BtnColor = "DestructiveColor"
                BtnOutline = "DestructiveColor"
            elseif Variant == "Ghost" then
                BtnColor = "BackgroundColor"
                BtnOutline = "BackgroundColor"
            end

            local TextBtn = New("TextButton", {
                BackgroundColor3 = BtnColor,
                BorderColor3 = BtnOutline,
                Size = UDim2.fromOffset(0, 26),
                Text = "",
                AutoButtonColor = false,
                Parent = ButtonContainer,
            })
            Library:AddOutline(TextBtn)
            table.insert(
                Library.Corners,
                New("UICorner", {
                    CornerRadius = UDim.new(0, Library.CornerRadius),
                    Parent = TextBtn
                })
            )

            New("UIPadding", {
                PaddingLeft = UDim.new(0, 15),
                PaddingRight = UDim.new(0, 15),
                Parent = TextBtn,
            })

            local TextColor = Library.Scheme.FontColor
            if Variant == "Primary" then
                TextColor = Library.Scheme.BackgroundColor
            elseif Variant == "Destructive" then
                TextColor = Color3.new(1, 1, 1)
            end

            local BtnLabel = New("TextLabel", {
                BackgroundTransparency = 1,
                Size = UDim2.fromScale(1, 1),
                Text = ButtonInfo.Title or Idx,
                TextColor3 = TextColor,
                TextSize = 14,
                Parent = TextBtn,
            })

            local LabelX, _ = Library:GetTextBounds(BtnLabel.Text, Library.Scheme.Font, 14, 250)
            ButtonContainer.Size = UDim2.fromOffset(LabelX + 30, 26)
            TextBtn.Size = UDim2.fromOffset(LabelX + 30, 26)

            local ActiveColor = typeof(BtnColor) == "Color3" and BtnColor or Library.Scheme[BtnColor]
            local HoverColor = Variant == "Ghost" and Library.Scheme.MainColor or Library:GetBetterColor(ActiveColor, 10)

            TextBtn.MouseEnter:Connect(function()
                TweenService:Create(TextBtn, Library.TweenInfo, {
                    BackgroundColor3 = HoverColor
                }):Play()
            end)
            TextBtn.MouseLeave:Connect(function()
                TweenService:Create(TextBtn, Library.TweenInfo, {
                    BackgroundColor3 = ActiveColor
                }):Play()
            end)

            TextBtn.MouseButton1Click:Connect(function()
                if ButtonInfo.Callback then
                    ButtonInfo.Callback(Loading)
                end
            end)
        end

        Loading:UpdateLayout()
    end

    --// Destroy/Continue \\--
    function Loading:Destroy()
        if RotationTween then
            RotationTween:Cancel()
        end

        ScreenGui:Destroy()
        Loading.Destroyed = true
        Library.ActiveLoading = nil

        if Library.Toggle and Library.Toggled == false and Library.Unloaded ~= true then
            Library:Toggle(true)
        end
    end

    Loading.Continue = Loading.Destroy;

    if Library.Toggle and Library.Toggled and Library.Unloaded ~= true then
        Library:Toggle(false)
    end

    Loading:SetCurrentStep(Loading.CurrentStep)

    Library.ActiveLoading = Loading
    return Loading
end

local function OnPlayerChange()
    if Library.Unloaded then
        return
    end

    local PlayerList, ExcludedPlayerList = GetPlayers(), GetPlayers(true)
    for _, Dropdown in Options do
        if Dropdown.Type == "Dropdown" and Dropdown.SpecialType == "Player" then
            Dropdown:SetValues(Dropdown.ExcludeLocalPlayer and ExcludedPlayerList or PlayerList)
        end
    end
end

local function OnTeamChange()
    if Library.Unloaded then
        return
    end

    local TeamList = GetTeams()
    for _, Dropdown in Options do
        if Dropdown.Type == "Dropdown" and Dropdown.SpecialType == "Team" then
            Dropdown:SetValues(TeamList)
        end
    end
end

Library:GiveSignal(Players.PlayerAdded:Connect(OnPlayerChange))
Library:GiveSignal(Players.PlayerRemoving:Connect(OnPlayerChange))

Library:GiveSignal(Teams.ChildAdded:Connect(OnTeamChange))
Library:GiveSignal(Teams.ChildRemoved:Connect(OnTeamChange))

getgenv().Library = Library
return Library
