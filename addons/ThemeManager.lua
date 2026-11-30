local cloneref = (cloneref or clonereference or function(instance: any)
    return instance
end)
local clonefunction = (clonefunction or copyfunction or function(func) 
    return func 
end)

local HttpService: HttpService = cloneref(game:GetService("HttpService"))

--// Roblox Studio / no file system: make file calls harmless instead of erroring
local getgenv = getgenv or function()
    return shared
end
local writefile = writefile or function() end
local readfile = readfile or function()
    return ""
end
local makefolder = makefolder or function() end
local delfile = delfile or function() end

--// Fix is_____ functions for shitsploits, those functions should never error, only return a boolean. (why is this still a problem in the big 2026)
local isfolder, isfile, listfiles = isfolder, isfile, listfiles
local isfolder_copy, isfile_copy, listfiles_copy = clonefunction(isfolder), clonefunction(isfile), clonefunction(listfiles)
local isfolder_success, isfolder_error = pcall(function() return isfolder_copy("test" .. tostring(math.random(1000000, 9999999))) end)

if isfolder_success == false or typeof(isfolder_error) ~= "boolean" then
    isfolder = function(folder)
        local success, data = pcall(isfolder_copy, folder)
        return (if success then data else false)
    end

    isfile = function(file)
        local success, data = pcall(isfile_copy, file)
        return (if success then data else false)
    end

    listfiles = function(folder)
        local success, data = pcall(listfiles_copy, folder)
        return (if success then data else {})
    end
end

--// WCAG21 constants (https://www.w3.org/TR/WCAG21/#dfn-relative-luminance)
local ContrastWarnThreshold = 4.5 --// Accessibility: minimum WCAG AA contrast ratio for normal text
local SrgbLinearThreshold = 0.03928 --// sRGB channel value below which the linear conversion is a simple divide
local SrgbLinearDivisor = 12.92 --// Divisor used for channel values below SrgbLinearThreshold
local SrgbGammaOffset = 0.055 --// Offset applied before the gamma expansion power curve
local SrgbGammaScale = 1.055 --// Scale applied before the gamma expansion power curve
local SrgbGammaExponent = 2.4 --// Exponent for the gamma expansion power curve
local LuminanceRedWeight,
      LuminanceGreenWeight,
      LuminanceBlueWeight = 0.2126, 0.7152, 0.0722 --// R, G, B channel weights in the relative luminance formula
local ContrastRatioOffset = 0.05 --// Offset added to both luminances when computing a contrast ratio

--// Theme Manager
local SchemeIndexes = { "FontColor", "MainColor", "AccentColor", "BackgroundColor", "OutlineColor" }

--// Optional colours. Themes that don't set them take them from their own base colours.
local ExtraSchemeIndexes = { "SearchColor", "SearchTextColor", "ChatTopBarColor", "ChatBottomBarColor", "ChatTextColor" }
local ExtraSchemeFallback = {
    SearchColor = "MainColor",
    SearchTextColor = "FontColor",
    ChatTopBarColor = "MainColor",
    ChatBottomBarColor = "MainColor",
    ChatTextColor = "FontColor",
}

local ThemeManager = {
    Library = nil,

    Folder = "ObsidianLibSettings",

    AppliedToTab = false,
    DefaultThemeName = nil,

    --// Accessibility: contrast warning state
    ContrastLabel = nil,
    ContrastWasPoor = false,

    BuiltInThemes = {
        ["Default"] = {
            1,
            { FontColor = "ffffff", MainColor = "191919", AccentColor = "7d55ff", BackgroundColor = "0f0f0f", OutlineColor = "282828", BackgroundImage = "" },
        },
        ["BBot"] = {
            2,
            { FontColor = "ffffff", MainColor = "1e1e1e", AccentColor = "7e48a3", BackgroundColor = "232323", OutlineColor = "141414", BackgroundImage = "" },
        },
        ["Fatality"] = {
            3,
            { FontColor = "ffffff", MainColor = "1e1842", AccentColor = "c50754", BackgroundColor = "191335", OutlineColor = "3c355d", BackgroundImage = "" },
        },
        ["Jester"] = {
            4,
            { FontColor = "ffffff", MainColor = "242424", AccentColor = "db4467", BackgroundColor = "1c1c1c", OutlineColor = "373737", BackgroundImage = "" },
        },
        ["Mint"] = {
            5,
            { FontColor = "ffffff", MainColor = "242424", AccentColor = "3db488", BackgroundColor = "1c1c1c", OutlineColor = "373737", BackgroundImage = "" },
        },
        ["Tokyo Night"] = {
            6,
            { FontColor = "ffffff", MainColor = "191925", AccentColor = "6759b3", BackgroundColor = "16161f", OutlineColor = "323232", BackgroundImage = "" },
        },
        ["Ubuntu"] = {
            7,
            { FontColor = "ffffff", MainColor = "3e3e3e", AccentColor = "e2581e", BackgroundColor = "323232", OutlineColor = "191919", BackgroundImage = "" },
        },
        ["Quartz"] = {
            8,
            { FontColor = "ffffff", MainColor = "232330", AccentColor = "426e87", BackgroundColor = "1d1b26", OutlineColor = "27232f", BackgroundImage = "" },
        },
        ["Nord"] = {
            9,
            { FontColor = "eceff4", MainColor = "3b4252", AccentColor = "88c0d0", BackgroundColor = "2e3440", OutlineColor = "4c566a", BackgroundImage = "" },
        },
        ["Dracula"] = {
            10,
            { FontColor = "f8f8f2", MainColor = "44475a", AccentColor = "ff79c6", BackgroundColor = "282a36", OutlineColor = "6272a4", BackgroundImage = "" },
        },
        ["Monokai"] = {
            11,
            { FontColor = "f8f8f2", MainColor = "272822", AccentColor = "f92672", BackgroundColor = "1e1f1c", OutlineColor = "49483e", BackgroundImage = "" },
        },
        ["Gruvbox"] = {
            12,
            { FontColor = "ebdbb2", MainColor = "3c3836", AccentColor = "fb4934", BackgroundColor = "282828", OutlineColor = "504945", BackgroundImage = "" },
        },
        ["Solarized"] = {
            13,
            { FontColor = "839496", MainColor = "073642", AccentColor = "cb4b16", BackgroundColor = "002b36", OutlineColor = "586e75", BackgroundImage = "" },
        },
        ["Catppuccin"] = {
            14,
            { FontColor = "d9e0ee", MainColor = "302d41", AccentColor = "f5c2e7", BackgroundColor = "1e1e2e", OutlineColor = "575268", BackgroundImage = "" },
        },
        ["One Dark"] = {
            15,
            { FontColor = "abb2bf", MainColor = "282c34", AccentColor = "c678dd", BackgroundColor = "21252b", OutlineColor = "5c6370", BackgroundImage = "" },
        },
        ["Cyberpunk"] = {
            16,
            { FontColor = "f9f9f9", MainColor = "262335", AccentColor = "00ff9f", BackgroundColor = "1a1a2e", OutlineColor = "413c5e", BackgroundImage = "" },
        },
        ["Oceanic Next"] = {
            17,
            { FontColor = "d8dee9", MainColor = "1b2b34", AccentColor = "6699cc", BackgroundColor = "16232a", OutlineColor = "343d46", BackgroundImage = "" },
        },
        ["Material"] = {
            18,
            { FontColor = "eeffff", MainColor = "212121", AccentColor = "82aaff", BackgroundColor = "151515", OutlineColor = "424242", BackgroundImage = "" },
        },
        ["Liquid Glass"] = {
            19,
            --// iOS dark Liquid Glass. Surfaces are made translucent + blurred by Library:SetGlass,
            --// Outline strokes are turned into a white specular rim while glass is on.
            { FontColor = "ffffff", MainColor = "3a3a3c", AccentColor = "0a84ff", BackgroundColor = "1c1c1e", OutlineColor = "545458", BackgroundImage = "" },
        },
        ["SirMeme"] = {
            20,
            --// Animated: the Sir Meme logo as the background, with small logos floating up the window.
            {
                FontColor = "ffffff", MainColor = "1c0b1f", AccentColor = "ff2ad9", BackgroundColor = "0b050c", OutlineColor = "3d1744",
                BackgroundImage = "rbxassetid://83318025332446", BackgroundScaleType = "Fit",
                FloatingImage = "rbxassetid://127578501845652",
            },
        },
    }
}

function ThemeManager:SetLibrary(Library)
    ThemeManager.Library = Library
end

--// Helpers \\--
local function Trim(Text: string)
    return Text:match("^%s*(.-)%s*$")
end

local function IsStringEmpty(String: string): boolean
    return if typeof(String) == "string" then Trim(String) == "" else true
end

local function IsValidFolderPath(Name: string): boolean
    return typeof(Name) == "string" and (
        Trim(Name) ~= "" and 
        not Name:match("^%s*$") and 
        not Name:find('[<>:"|%?%*%z]')
    )
end

--// Contrast helpers \\--
local function LinearizeChannel(Channel: number): number
    if Channel <= SrgbLinearThreshold then
        return Channel / SrgbLinearDivisor
    end

    return ((Channel + SrgbGammaOffset) / SrgbGammaScale) ^ SrgbGammaExponent
end

local function GetRelativeLuminance(Color: Color3): number
    local R = LinearizeChannel(Color.R)
    local G = LinearizeChannel(Color.G)
    local B = LinearizeChannel(Color.B)

    return LuminanceRedWeight * R + LuminanceGreenWeight * G + LuminanceBlueWeight * B
end

local function GetContrastRatio(ColorA: Color3, ColorB: Color3): number
    local LuminanceA = GetRelativeLuminance(ColorA)
    local LuminanceB = GetRelativeLuminance(ColorB)

    local Lighter = math.max(LuminanceA, LuminanceB)
    local Darker = math.min(LuminanceA, LuminanceB)

    return (Lighter + ContrastRatioOffset) / (Darker + ContrastRatioOffset)
end

local function IsValidThemeData(Data: any): boolean
    if typeof(Data) ~= "table" then
        return false
    end

    --// Require the color scheme to be present; font/background image are optional and fall back to current values
    for _, SchemeIndex in SchemeIndexes do
        if typeof(Data[SchemeIndex]) ~= "string" then
            return false
        end
    end

    return true
end

--// Folder helper \\--
local function SplitPath(Path: string): {string}
	local Result = {}
	local Current = ""

	for Part in string.gmatch(Path, "[^/]+") do
		Current = if Current == "" then Part else (Current .. "/" .. Part)
		table.insert(Result, Current)
	end

	return Result
end

local function GetFolderPath(): false | string
    if IsStringEmpty(ThemeManager.Folder) then
        return false
    end

    return string.format("%s/themes", ThemeManager.Folder)
end

local GetCurrentThemesPath = GetFolderPath

--// Files helper \\--
local function GetThemePath(ThemeName: string): false | string
    local CurrentThemesPath = GetCurrentThemesPath()
    return if CurrentThemesPath == false then false else string.format("%s/%s.json", CurrentThemesPath, ThemeName)
end

local function DoesThemeExist(ThemeName: string, IncludeBuiltIn: boolean): boolean
    if ThemeManager.BuiltInThemes[ThemeName] then
        return true
    end

    local ThemePath = GetThemePath(ThemeName)
    return if ThemePath == false then false else isfile(ThemePath)
end

local function GetDefaultThemePath(): false | string
    local CurrentThemesPath = GetCurrentThemesPath()
    return if CurrentThemesPath == false then false else string.format("%s/default.txt", CurrentThemesPath)
end

--// Folders \\--
function ThemeManager:GetPaths(): {string}
    local FolderPath = GetFolderPath()
    return if FolderPath == false then {} else SplitPath(FolderPath)
end

function ThemeManager:BuildFolderTree(SkipWhenCreated: boolean?)
    local Paths = ThemeManager:GetPaths()
    if #Paths == 0 then
        return false
    end

    if SkipWhenCreated == true then
        if isfolder(Paths[1]) then
            return true
        end
    end

    for _, Path in Paths do
        if isfolder(Path) then continue end
        
        makefolder(Path)
    end

    return true
end

function ThemeManager:CheckFolderTree()
    return ThemeManager:BuildFolderTree(true)
end

function ThemeManager:SetFolder(Folder: string)
    assert(IsValidFolderPath(Folder), "Invalid path provided")

    ThemeManager.Folder = Folder
    ThemeManager:BuildFolderTree()
end

--// Theme Management \\--
function ThemeManager:ReloadCustomThemes()
    local SettingsPath = GetCurrentThemesPath()
    if SettingsPath == false then
        return {}
    end

    local SuccessList, Files = pcall(listfiles, SettingsPath)
    if not (SuccessList and typeof(Files) == "table") then
        ThemeManager.Library:Notify(string.format("Failed to load theme list: %s", tostring(Files)))
        return {}
    end

    local FileNames = {}
    for _, FilePath in Files do
        local RawFileName = FilePath:match("(.+)%..+$")
        if not RawFileName then continue end

        local Position = RawFileName:gsub("\\", "/"):find("/[^/]*$")
        local FileName = Position and RawFileName:sub(Position + 1) or RawFileName
        if not FileName or FileName == "default" then continue end

        table.insert(FileNames, FileName)
    end

    return FileNames
end

function ThemeManager:GetCustomTheme(ThemeName: string): any
    if IsStringEmpty(ThemeName) then
        return nil
    end

    local ThemePath = GetThemePath(ThemeName)
    if ThemePath == false or not isfile(ThemePath) then
        return nil
    end

    local SuccessRead, Content = pcall(readfile, ThemePath)
    if not SuccessRead then
        return nil
    end

    local SuccessDecode, Decoded = pcall(HttpService.JSONDecode, HttpService, Content)
    if not SuccessDecode or typeof(Decoded) ~= "table" then
        return nil
    end

    return Decoded
end

local function BuildCurrentThemeData(): {[string]: any}
    local Library = ThemeManager.Library
    local ThemeData = {
        FontFace = Library.Options.FontFace.Value,
        BackgroundImage = Library.Options.BackgroundImage.Value,
        BackgroundScaleType = Library.BackgroundScaleType,
        FloatingImage = Library.FloatingImage ~= "" and Library.FloatingImage or nil,
    }

    for _, SchemeIndex in SchemeIndexes do
        ThemeData[SchemeIndex] = Library.Options[SchemeIndex].Value:ToHex()
    end
    for _, SchemeIndex in ExtraSchemeIndexes do
        local Option = Library.Options[SchemeIndex]
        local Color = Option and Option.Value or Library.Scheme[SchemeIndex]
        if typeof(Color) == "Color3" then
            ThemeData[SchemeIndex] = Color:ToHex()
        end
    end

    return ThemeData
end

function ThemeManager:SaveCustomTheme(ThemeName: string): any
    if IsStringEmpty(ThemeName) then
        return false, "Invalid theme name provided"
    end

    if string.lower(ThemeName) == "default" then
        return false, "Invalid theme name provided"
    end

    local ThemePath = GetThemePath(ThemeName)
    if ThemePath == false then
        return false, "Invalid theme name provided"
    end

    ThemeManager:CheckFolderTree()

    --// Custom theme files use the same flat shape as an exported theme JSON, so reuse the encoder
    local EncodedData, SuccessEncode, EncodeErrorMessage = ThemeManager:SaveJSON()
    if not SuccessEncode then
        return false, EncodeErrorMessage
    end

    local SuccessWrite, ErrorMessage = pcall(writefile, ThemePath, EncodedData)
    if not SuccessWrite then
        return false, "Failed to write theme file: " .. tostring(ErrorMessage)
    end

    return true
end

function ThemeManager:Delete(ThemeName: string): (boolean | string?)
    if IsStringEmpty(ThemeName) then
        return false, "No theme is selected"
    end

    local ThemePath = GetThemePath(ThemeName)
    if ThemePath == false or not isfile(ThemePath) then
        return false, "Theme file does not exist"
    end

    local SuccessDelete, ErrorMessage = pcall(delfile, ThemePath)
    if not SuccessDelete then
        return false, "Failed to delete theme file: " .. tostring(ErrorMessage)
    end

    if ThemeName == ThemeManager.DefaultThemeName then
        ThemeManager:DeleteDefaultTheme()
    end

    return true
end

--// Default Theme \\--
function ThemeManager:GetDefaultTheme(): (string, boolean, string?)
    ThemeManager:CheckFolderTree()

    local DefaultThemePath = GetDefaultThemePath()
    if DefaultThemePath == false then
        return "none", false, "Invalid path provided"
    end

    if not isfile(DefaultThemePath) then
        return "none", false, "Default theme is not set"
    end

    local SuccessRead, DefaultThemeName = pcall(readfile, DefaultThemePath)
    if not (SuccessRead and typeof(DefaultThemeName) == "string") then
        return "none", false, DefaultThemeName
    end

    local ConfigExists = DoesThemeExist(DefaultThemeName, true)
    if not ConfigExists then
        return "none", false, "Theme file not found"
    end

    ThemeManager.DefaultThemeName = DefaultThemeName
    return DefaultThemeName, true
end

function ThemeManager:SetDefaultTheme(Theme: any)
    assert(ThemeManager.Library, "Library is not set, call ThemeManager:SetLibrary(Library) first.")
    assert(not ThemeManager.AppliedToTab, "Cannot set default theme after applying ThemeManager to a tab!")

    local Library = ThemeManager.Library
    local DefaultThemeData = ThemeManager.BuiltInThemes["Default"][2]

    local LibraryScheme = {}
    local FinalTheme = {}

    for _, SchemeIndex in SchemeIndexes do
        local IndexData = Theme[SchemeIndex]
        local IndexType = typeof(IndexData)
        
        if IndexType == "Color3" then
            LibraryScheme[SchemeIndex] = IndexData
            FinalTheme[SchemeIndex] = string.format("#%s", IndexData:ToHex())

        elseif IndexType == "string" then
            LibraryScheme[SchemeIndex] = Color3.fromHex(IndexData)
            FinalTheme[SchemeIndex] = if IndexData:sub(1, 1) == "#" then IndexData else string.format("#%s", IndexData)
        
        else
            local Value = DefaultThemeData[SchemeIndex]
            LibraryScheme[SchemeIndex] = Color3.fromHex(Value)
            FinalTheme[SchemeIndex] = Value
        end
    end

    --// Font
    local FontFace = Theme["FontFace"]
    local FontFaceType = typeof(FontFace)
    
    if FontFaceType == "EnumItem" then
        LibraryScheme.Font = Font.fromEnum(FontFace)
        FinalTheme.FontFace = FontFace.Name

    elseif FontFaceType == "string" then
        LibraryScheme.Font = Font.fromEnum(Enum.Font[FontFace] :: Enum.Font)
        FinalTheme.FontFace = FontFace
    
    else
        LibraryScheme.Font = Font.fromEnum(Enum.Font.Code)
        FinalTheme.FontFace = "Code"
    end

    --// Optional colours (fall back to the theme's own base colours)
    for _, SchemeIndex in ExtraSchemeIndexes do
        local IndexData = Theme[SchemeIndex]
        local IndexType = typeof(IndexData)
        if IndexType == "Color3" then
            LibraryScheme[SchemeIndex] = IndexData
            FinalTheme[SchemeIndex] = string.format("#%s", IndexData:ToHex())
        elseif IndexType == "string" and pcall(Color3.fromHex, IndexData) then
            LibraryScheme[SchemeIndex] = Color3.fromHex(IndexData)
            FinalTheme[SchemeIndex] = IndexData
        else
            LibraryScheme[SchemeIndex] = LibraryScheme[ExtraSchemeFallback[SchemeIndex]]
        end
    end

    --// Default Scheme Colors
    for _, DefaultSchemeColor in { "RedColor", "DestructiveColor", "DarkColor", "WhiteColor" } do
        LibraryScheme[DefaultSchemeColor] = Library.Scheme[DefaultSchemeColor]
    end

    --// Apply
    Library.Scheme = LibraryScheme
    ThemeManager.BuiltInThemes["Default"] = { 1, FinalTheme }

    Library:UpdateColorsUsingRegistry()
end

function ThemeManager:SaveDefault(ThemeName: string): (boolean, string?)
    if IsStringEmpty(ThemeName) then
        return false, "No theme is selected"
    end

    ThemeManager:CheckFolderTree()

    local DefaultThemePath = GetDefaultThemePath()
    if DefaultThemePath == false then
        return false, "Invalid path provided"
    end

    if not DoesThemeExist(ThemeName, true) then
        return false, "Theme does not exist"
    end

    local SuccessWrite, ErrorMessage = pcall(writefile, DefaultThemePath, ThemeName)
    if not SuccessWrite then
        return false, ErrorMessage
    end

    ThemeManager.DefaultThemeName = ThemeName
    return true
end

function ThemeManager:LoadDefault()
    local ThemeName, Success, FetchErrorMessage = ThemeManager:GetDefaultTheme()
    if FetchErrorMessage == "Default theme is not set" or FetchErrorMessage == "Invalid path provided" then
        -- no saved default: Liquid Glass
        ThemeManager.Library.Options.ThemeManager_ThemeList:SetValue("Liquid Glass")
        return
    end
    if not Success or FetchErrorMessage then
        if FetchErrorMessage ~= "Default theme is not set" then
            ThemeManager.Library:Notify(string.format("Failed to apply default theme: %s", FetchErrorMessage))
        end

        return
    end

    if not ThemeManager:GetCustomTheme(ThemeName) then
        ThemeManager.Library.Options.ThemeManager_ThemeList:SetValue(ThemeName)
        return
    end

    local SuccessLoad, LoadErrorMessage = ThemeManager:ApplyTheme(ThemeName)
    if not SuccessLoad then
        ThemeManager.Library:Notify(string.format("Failed to apply default theme: %s", LoadErrorMessage))
        return
    end

    ThemeManager.Library:Notify(string.format("Successfully applied default theme %q", ThemeName))
end

function ThemeManager:DeleteDefaultTheme(): (boolean, string?)
    ThemeManager:CheckFolderTree()

    local DefaultThemePath = GetDefaultThemePath()
    if DefaultThemePath == false then
        return false, "Invalid path provided"
    end

    if not isfile(DefaultThemePath) then
        return false, "Default theme is not set"
    end

    local SuccessDelete, ErrorMessage = pcall(delfile, DefaultThemePath)
    if not SuccessDelete then
        return false, ErrorMessage
    end

    ThemeManager.DefaultThemeName = nil
    return true
end

--// Accessibility: contrast checking \\--
function ThemeManager:GetContrastReport(): { Ratio: number, PairName: string, Passes: boolean }
    local Library = ThemeManager.Library
    local FontColorOption = Library.Options.FontColor
    local BackgroundColorOption = Library.Options.BackgroundColor
    local MainColorOption = Library.Options.MainColor

    if not (FontColorOption and BackgroundColorOption and MainColorOption) then
        return { Ratio = math.huge, PairName = "", Passes = true }
    end

    local FontColor = FontColorOption.Value
    local Surfaces = {
        { Name = "font color vs. background color", Color = BackgroundColorOption.Value },
        { Name = "font color vs. main color", Color = MainColorOption.Value },
    }

    local WorstRatio, WorstName = math.huge, ""
    for _, Surface in Surfaces do
        local Ratio = GetContrastRatio(FontColor, Surface.Color)
        if Ratio < WorstRatio then
            WorstRatio = Ratio
            WorstName = Surface.Name
        end
    end

    return {
        Ratio = WorstRatio,
        PairName = WorstName,
        Passes = WorstRatio >= ContrastWarnThreshold,
    }
end

function ThemeManager:UpdateContrastWarning()
    local ContrastLabel = ThemeManager.ContrastLabel
    if not ContrastLabel or ContrastLabel.Destroyed then
        return
    end

    local Library = ThemeManager.Library
    local Report = ThemeManager:GetContrastReport()
    local TextLabel = ContrastLabel.TextLabel

    if not Library.Registry[TextLabel] then
        Library:AddToRegistry(TextLabel, {})
    end

    if Report.Passes then
        ContrastLabel:SetText(string.format("Contrast check: good (%.1f:1)", Report.Ratio))

        TextLabel.TextColor3 = Library.Scheme.FontColor
        Library.Registry[TextLabel].TextColor3 = "FontColor"
    else
        ContrastLabel:SetText(string.format(
            "Low contrast (%.1f:1) between %s. Aim for at least %.1f:1 so text stays readable.",
            Report.Ratio, Report.PairName, ContrastWarnThreshold
        ))

        TextLabel.TextColor3 = Library.Scheme.RedColor
        Library.Registry[TextLabel].TextColor3 = "RedColor"

        if not ThemeManager.ContrastWasPoor then
            Library:Notify({
                Title = "Low contrast theme",
                Description = string.format(
                    "Your %s has a contrast ratio of %.1f:1, below the recommended %.1f:1. Text may be hard to read.",
                    Report.PairName, Report.Ratio, ContrastWarnThreshold
                ),
                Time = 10,
            })
        end
    end

    ThemeManager.ContrastWasPoor = not Report.Passes
end

--// Apply Theme \\--
function ThemeManager:ThemeUpdate()
    local Library = ThemeManager.Library

    for _, SchemeIndex in SchemeIndexes do
        local Element = Library.Options[SchemeIndex]
        if not Element then continue end

        Library.Scheme[SchemeIndex] = Element.Value
    end
    for _, SchemeIndex in ExtraSchemeIndexes do
        local Element = Library.Options[SchemeIndex]
        if not Element then continue end

        Library.Scheme[SchemeIndex] = Element.Value
    end

    Library:UpdateColorsUsingRegistry()
    ThemeManager:UpdateContrastWarning()

    -- remember colour changes made while Liquid Glass is on
    if Library.GlassEnabled and ThemeManager.AppliedToTab and ThemeManager.SaveGlassSettings then
        ThemeManager:SaveGlassSettings()
    end
end

--// Applies a flat theme data table (either a parsed theme file or an imported JSON blob) to the library.
--// Split out of ApplyTheme so imported JSON can go through the same path as themes loaded from disk.
function ThemeManager:ApplyThemeData(ThemeData: any): (boolean, string?)
    if typeof(ThemeData) ~= "table" then
        return false, "Invalid theme data"
    end

    local Library = ThemeManager.Library

    --// Fill optional colours the theme doesn't set from its own base colours
    local Filled = table.clone(ThemeData)
    for _, SchemeIndex in ExtraSchemeIndexes do
        if Filled[SchemeIndex] == nil then
            Filled[SchemeIndex] = Filled[ExtraSchemeFallback[SchemeIndex]]
        end
    end
    ThemeData = Filled

    for Index, Value in ThemeData do
        if Index == "VideoLink" then
            continue
        end

        local Element = Library.Options[Index]
        local FinalValue = Value

        if Index == "FontFace" then
            if typeof(Value) ~= "string" or not Enum.Font[Value] then continue end
            ThemeManager.Library:SetFont(Enum.Font[Value])

        elseif Index == "BackgroundImage" then
            if typeof(Value) ~= "string" then continue end
            if ThemeManager.Library.SetBackgroundImage then
                local ScaleType = ThemeData.BackgroundScaleType
                ThemeManager.Library:SetBackgroundImage(Value, typeof(ScaleType) == "string" and ScaleType or "Stretch")
            end

        elseif Index == "BackgroundScaleType" or Index == "FloatingImage" then
            continue --// handled with BackgroundImage / after the loop

        elseif table.find(SchemeIndexes, Index) or table.find(ExtraSchemeIndexes, Index) then
            local SuccessColor, Color = pcall(Color3.fromHex, Value)
            if not SuccessColor then continue end

            FinalValue = Color
            Library.Scheme[Index] = FinalValue

        else
            continue --// Unrecognized field, ignore it
        end

        if Element then
            Element:SetValue(FinalValue)
        end
    end

    --// Floating images belong to the theme: a theme without them turns them off
    if Library.SetFloatingImage then
        local Floating = ThemeData.FloatingImage
        Library:SetFloatingImage(typeof(Floating) == "string" and Floating or "")
    end

    ThemeManager:ThemeUpdate()
    return true
end

function ThemeManager:ApplyTheme(ThemeName: string)
    if IsStringEmpty(ThemeName) then
        return false, "No theme is selected"
    end

    local CustomThemeData = ThemeManager:GetCustomTheme(ThemeName)
    local Data = CustomThemeData or ThemeManager.BuiltInThemes[ThemeName]
    
    if not Data then
        return false, "Theme not found"
    end
    
    --// Liquid Glass: only the built-in theme of that name enables it. It is an effect on
    --// top of your current colours, so it never changes them. (On startup it restores the
    --// colours you had while Liquid Glass was on, saved in liquidglass.json.)
    local Library = ThemeManager.Library
    local WantGlass = (ThemeName == "Liquid Glass") and CustomThemeData == nil

    if WantGlass then
        if not ThemeManager.AppliedToTab and ThemeManager.SavedGlassColors then
            ThemeManager:ApplyThemeData(ThemeManager.SavedGlassColors)
        end
        --// coming from an animated theme (SirMeme): drop its floating logos and background too
        if Library.SetFloatingImage and Library.FloatingImage and Library.FloatingImage ~= "" then
            Library:SetFloatingImage("")
            local BackgroundOption = Library.Options.BackgroundImage
            if BackgroundOption then
                BackgroundOption:SetValue("")
            elseif Library.SetBackgroundImage then
                Library:SetBackgroundImage("", "Stretch")
            end
        end
    else
        local ThemeData = CustomThemeData or Data[2]
        local Success, ErrorMessage = ThemeManager:ApplyThemeData(ThemeData)
        if not Success then
            return false, ErrorMessage
        end
    end

    if Library.SetGlass and WantGlass ~= Library.GlassEnabled then
        Library:SetGlass(WantGlass)
    end
    ThemeManager:UpdateGlassControls()
    if WantGlass and ThemeManager.AppliedToTab then
        ThemeManager:SaveGlassSettings()
    end

    return true
end
--// JSON Import & Export \\--
function ThemeManager:SaveJSON(): (string, boolean, string?)
    local ThemeData = BuildCurrentThemeData()

    local SuccessEncode, EncodedData = pcall(HttpService.JSONEncode, HttpService, ThemeData)
    if not SuccessEncode then
        return "", false, "Failed to encode data"
    end

    return EncodedData, true
end

function ThemeManager:LoadJSON(Content: string): (boolean, string?)
    if IsStringEmpty(Content) then
        return false, "No JSON provided"
    end

    local SuccessDecode, Decoded = pcall(HttpService.JSONDecode, HttpService, Content)
    if not SuccessDecode or not IsValidThemeData(Decoded) then
        return false, "Failed to decode theme data"
    end

    return ThemeManager:ApplyThemeData(Decoded)
end

--// GUI \\--
local function ShowDialog(
    Condition: () -> boolean,

    Index: string, 
    Title: string, 
    Description: string,

    DestructiveText: string,
    DestructiveAction: () -> nil
)
    if Condition() == false then
        return DestructiveAction()
    end

    return ThemeManager.Library.Window:AddDialog(Index, {
        Title = Title,
        Description = Description,
        AutoDismiss = false,

        FooterButtons = {
            Cancel = {
                Title = "Cancel",
                Variant = "Ghost",
                Order = 1,
                Callback = function(Dialog)
                    Dialog:Dismiss()
                end
            },

            DestructiveAction = {
                Title = DestructiveText,
                Variant = "Destructive",
                Order = 2,
                Callback = function(Dialog)
                    Dialog:Dismiss()
                    DestructiveAction()
                end
            }
        }
    })
end

--// Liquid Glass opacity (saved to <Folder>/liquidglass.json, outside the themes list) \\--
local function GetGlassSettingsPath(): false | string
    if IsStringEmpty(ThemeManager.Folder) then
        return false
    end
    return string.format("%s/liquidglass.json", ThemeManager.Folder)
end

function ThemeManager:LoadGlassSettings()
    local Path = GetGlassSettingsPath()
    if Path == false or not isfile(Path) then
        return
    end
    local SuccessRead, Content = pcall(readfile, Path)
    if not SuccessRead then
        return
    end
    local SuccessDecode, Data = pcall(HttpService.JSONDecode, HttpService, Content)
    if SuccessDecode and typeof(Data) == "table" and typeof(Data.Colors) == "table" then
        ThemeManager.SavedGlassColors = Data.Colors
    end
    if SuccessDecode and typeof(Data) == "table" then
        ThemeManager.Library:SetGlassOpacity(Data.WindowOpacity, Data.GroupboxOpacity, Data.SidebarOpacity, Data.TabOpacity, Data.WatermarkOpacity)
    end
end

function ThemeManager:SaveGlassSettings()
    local Path = GetGlassSettingsPath()
    if Path == false then
        return
    end
    ThemeManager:CheckFolderTree()
    local Library = ThemeManager.Library
    pcall(writefile, Path, HttpService:JSONEncode({
        WindowOpacity = Library.GlassWindowOpacity,
        GroupboxOpacity = Library.GlassGroupboxOpacity,
        SidebarOpacity = Library.GlassSidebarOpacity,
        TabOpacity = Library.GlassTabOpacity,
        WatermarkOpacity = Library.GlassWatermarkOpacity,
        -- the colours in use with Liquid Glass, restored next time it loads as the default
        Colors = Library.GlassEnabled and Library.Options.FontColor and BuildCurrentThemeData() or ThemeManager.SavedGlassColors,
    }))
end

--// Shows the opacity sliders only while Liquid Glass is the active theme
function ThemeManager:UpdateGlassControls()
    local Enabled = ThemeManager.Library and ThemeManager.Library.GlassEnabled == true
    for _, Control in ThemeManager.GlassControls or {} do
        Control:SetVisible(Enabled)
    end
end

function ThemeManager:CreateThemeManager(Themesbox: any)
    assert(ThemeManager.Library, "Library is not set, call ThemeManager:SetLibrary(Library) first.")

    local BuiltInThemesNames = {}
    for Name, _ThemeData in ThemeManager.BuiltInThemes do
        table.insert(BuiltInThemesNames, Name)
    end

    local CustomThemeList, CustomThemeName, ThemeList, FontFace, BackgroundImage, DefaultThemeLabel, ThemeJSONInput
    local function RefreshList()
        CustomThemeList:SetValues(ThemeManager:ReloadCustomThemes())
        CustomThemeList:SetValue(nil)

        ThemeList:SetValues(BuiltInThemesNames)
    end

    local function RefreshDefaultThemeLabel()
        local DefaultThemeName, _Success, _ErrorMessage = ThemeManager:GetDefaultTheme()

        DefaultThemeLabel:SetText(string.format("Current default theme: %s", DefaultThemeName))
        if CustomThemeList then RefreshList() end
    end

    table.sort(BuiltInThemesNames, function(IndexA, IndexB)
        return ThemeManager.BuiltInThemes[IndexA][1] < ThemeManager.BuiltInThemes[IndexB][1]
    end)

    local function CreateColorOption(Text, SchemeIndex)
        Themesbox:AddLabel(Text):AddColorPicker(SchemeIndex, {
            Default = ThemeManager.Library.Scheme[SchemeIndex]
        })

        return ThemeManager.Library.Options[SchemeIndex]
    end

    local BackgroundColor = CreateColorOption("Background color", "BackgroundColor")
    local MainColor = CreateColorOption("Main color", "MainColor")
    local AccentColor = CreateColorOption("Accent color", "AccentColor")
    local OutlineColor = CreateColorOption("Outline color", "OutlineColor")
    local FontColor = CreateColorOption("Font color", "FontColor")
    local ExtraColorOptions = {
        CreateColorOption("Search bar color", "SearchColor"),
        CreateColorOption("Search text/icon color", "SearchTextColor"),
        CreateColorOption("Chat top bar color", "ChatTopBarColor"),
        CreateColorOption("Chat bottom bar color", "ChatBottomBarColor"),
        CreateColorOption("Chat text/icon color", "ChatTextColor"),
    }

    --// Accessibility: live contrast readout for the colors above
    ThemeManager.ContrastLabel = Themesbox:AddLabel({
        Text = "Contrast check: n/a",
        DoesWrap = true,
    })

    Themesbox:AddDropdown("FontFace", {
        Text = "Font Face",
        Default = "Code",
        
        Values = { "BuilderSans", "Code", "Fantasy", "Gotham", "Jura", "Roboto", "RobotoMono", "SourceSans" },
        AllowNull = false,
        Multi = false
    })
    
    Themesbox:AddInput("BackgroundImage", { 
        Text = "Background Image",

        Default = "",
        Finished = true,
        ClearTextOnFocus = false,
        ClearTextOnBlur = false
    })

    Themesbox:AddDivider()

    Themesbox:AddDropdown("ThemeManager_ThemeList", { 
        Text = "Theme list", 

        Values = BuiltInThemesNames,
        AllowNull = true,
        Multi = false,

        FormatDisplayValue = function(Value: any)
            if Value ~= "Default" and Value == ThemeManager.DefaultThemeName then
                return string.format("%s (default)", Value)
            end

            return Value
        end,
        FormatListValue = function(Value: any)
            if Value ~= "Default" and Value == ThemeManager.DefaultThemeName then
                return string.format("%s (default)", Value)
            end

            return Value
        end
    })

    --// Liquid Glass opacity (only visible while Liquid Glass is selected)
    local Library = ThemeManager.Library
    if Library.SetGlassOpacity then
        ThemeManager:LoadGlassSettings()

        ThemeManager.GlassControls = {
            Themesbox:AddSlider("ThemeManager_GlassWindowOpacity", {
                Text = "Window opacity",
                Default = Library.GlassWindowOpacity,
                Min = 0,
                Max = 100,
                Rounding = 0,
                Suffix = "%",
                Visible = false,
                Callback = function(Value)
                    Library:SetGlassOpacity(Value, nil)
                    ThemeManager:SaveGlassSettings()
                end,
            }),
            Themesbox:AddSlider("ThemeManager_GlassGroupboxOpacity", {
                Text = "Groupbox opacity",
                Default = Library.GlassGroupboxOpacity,
                Min = 0,
                Max = 100,
                Rounding = 0,
                Suffix = "%",
                Visible = false,
                Callback = function(Value)
                    Library:SetGlassOpacity(nil, Value)
                    ThemeManager:SaveGlassSettings()
                end,
            }),
            Themesbox:AddSlider("ThemeManager_GlassSidebarOpacity", {
                Text = "Sidebar opacity",
                Default = Library.GlassSidebarOpacity,
                Min = 0,
                Max = 100,
                Rounding = 0,
                Suffix = "%",
                Visible = false,
                Callback = function(Value)
                    Library:SetGlassOpacity(nil, nil, Value)
                    ThemeManager:SaveGlassSettings()
                end,
            }),
            Themesbox:AddSlider("ThemeManager_GlassTabOpacity", {
                Text = "Selected tab opacity",
                Default = Library.GlassTabOpacity,
                Min = 0,
                Max = 100,
                Rounding = 0,
                Suffix = "%",
                Visible = false,
                Callback = function(Value)
                    Library:SetGlassOpacity(nil, nil, nil, Value)
                    ThemeManager:SaveGlassSettings()
                end,
            }),
            Themesbox:AddSlider("ThemeManager_GlassWatermarkOpacity", {
                Text = "Watermark opacity",
                Default = Library.GlassWatermarkOpacity,
                Min = 0,
                Max = 100,
                Rounding = 0,
                Suffix = "%",
                Visible = false,
                Callback = function(Value)
                    Library:SetGlassOpacity(nil, nil, nil, nil, Value)
                    ThemeManager:SaveGlassSettings()
                end,
            }),
            Themesbox:AddLabel({
                Text = "Background blur needs Roblox Graphics Quality 8 or higher (not Automatic).",
                DoesWrap = true,
                Visible = false,
            }),
        }
    end

    Themesbox:AddButton("Set as default", function()
        local ThemeName = ThemeList.Value
        ThemeManager:SaveDefault(ThemeName)

        ThemeManager.Library:Notify(string.format("Successfully set default theme to %q", ThemeName))
        RefreshDefaultThemeLabel()
    end)

    Themesbox:AddDivider()

    CustomThemeName = Themesbox:AddInput("ThemeManager_CustomThemeName", { 
        Text = "Custom theme name" 
    })

    local function SaveThemeWithContrastCheck(Name: string, SuccessMessage: string, OnSaved: (() -> nil)?)
        local function DoSave()
            local Success, ErrorMessage = ThemeManager:SaveCustomTheme(Name)
            if not Success then
                ThemeManager.Library:Notify(string.format("Failed to save theme %q: %s", Name, ErrorMessage))
                return
            end

            ThemeManager.Library:Notify(string.format(SuccessMessage, Name))
            if OnSaved then OnSaved() end
        end

        local Report = ThemeManager:GetContrastReport()
        if Report.Passes then
            DoSave()
            return
        end

        ShowDialog(
            function(): boolean
                return true
            end,

            "ThemeManager_LowContrastSave",
            "Low contrast theme",
            string.format(
                "This theme has a contrast ratio of %.1f:1 between %s, below the recommended %.1f:1. Text may be hard to read. Save anyway?",
                Report.Ratio, Report.PairName, ContrastWarnThreshold
            ),

            "Save Anyway",
            DoSave
        )
    end

    Themesbox:AddButton("Create theme", function()
        local Name = CustomThemeName.Value
        if IsStringEmpty(Name) then
            ThemeManager.Library:Notify("Theme name cannot be empty.")
            return
        end

        if string.lower(Name) == "default" then
            ThemeManager.Library:Notify("Invalid theme name provided.")
            return
        end

        ShowDialog(
            function(): boolean
                return ThemeManager:GetCustomTheme(Name) ~= nil
            end,

            "ThemeManager_CreateTheme",
            "Theme already exists",
            string.format("A custom theme named %q already exists. Overwriting it will replace it with your current colors.", Name),

            "Overwrite",
            function()
                SaveThemeWithContrastCheck(Name, "Successfully created theme %q", RefreshList)
            end
        )
    end)

    Themesbox:AddDivider()

    CustomThemeList = Themesbox:AddDropdown("ThemeManager_CustomThemeList", { 
        Text = "Custom themes",

        Values = ThemeManager:ReloadCustomThemes(), 
        AllowNull = true,
        Multi = false,

        FormatDisplayValue = function(Value: any)
            if Value == ThemeManager.DefaultThemeName then
                return string.format("%s (default)", Value)
            end

            return Value
        end,
        FormatListValue = function(Value: any)
            if Value == ThemeManager.DefaultThemeName then
                return string.format("%s (default)", Value)
            end

            return Value
        end
    })

    Themesbox:AddButton("Load theme", function()
        local Name = CustomThemeList.Value
        if IsStringEmpty(Name) then
            ThemeManager.Library:Notify("Please select a theme first.")
            return
        end

        ThemeManager:ApplyTheme(Name)
        ThemeManager.Library:Notify(string.format("Successfully loaded theme %q", Name))
    end)

    Themesbox:AddButton("Overwrite theme", function()
        local Name = CustomThemeList.Value
        if IsStringEmpty(Name) then
            ThemeManager.Library:Notify("Please select a theme first.")
            return
        end

        ShowDialog(
            function(): boolean
                return true
            end,

            "ThemeManager_OverwriteTheme",
            "Overwrite theme",
            string.format("Are you sure you want to overwrite %q with your current colors? This cannot be undone.", Name),

            "Overwrite",
            function()
                SaveThemeWithContrastCheck(Name, "Successfully overwrote theme %q")
            end
        )
    end)

    Themesbox:AddButton("Delete theme", function()
        local Name = CustomThemeList.Value
        if IsStringEmpty(Name) then
            ThemeManager.Library:Notify("Please select a theme first.")
            return
        end

        ShowDialog(
            function(): boolean
                return true
            end,

            "ThemeManager_DeleteTheme",
            "Delete theme",
            string.format("Are you sure you want to delete %q? This cannot be undone.", Name),
            
            "Delete",
            function()
                local Success, ErrorMessage = ThemeManager:Delete(Name)
                if not Success then
                    ThemeManager.Library:Notify(string.format("Failed to delete theme: %s", ErrorMessage))
                    return
                end

                ThemeManager.Library:Notify(string.format("Successfully deleted theme %q", Name))
                RefreshDefaultThemeLabel()
            end
        )
    end)

    Themesbox:AddButton("Refresh list", RefreshList)

    Themesbox:AddButton("Set as default", function()
        local Name = CustomThemeList.Value
        if IsStringEmpty(Name) then
            ThemeManager.Library:Notify("Please select a theme first.")
            return
        end

        ThemeManager:SaveDefault(Name)
        ThemeManager.Library:Notify(string.format("Successfully set default theme to %q", Name))
        RefreshDefaultThemeLabel()
    end)

    Themesbox:AddButton("Reset default", function()
        ShowDialog(
            function(): boolean
                return true
            end,

            "ThemeManager_ResetDefault",
            "Reset default theme",
            "Are you sure you want to clear the default theme? The library will revert to its built-in default on next load.",
            
            "Reset",
            function()
                local Success, ErrorMessage = ThemeManager:DeleteDefaultTheme()
                if not Success then
                    ThemeManager.Library:Notify(string.format("Failed to reset default theme: %s", ErrorMessage))
                    return
                end

                ThemeManager.Library:Notify("Successfully reset default theme.")
                RefreshDefaultThemeLabel()
            end
        )
    end)

    DefaultThemeLabel = Themesbox:AddLabel("Current default theme: ...", true);

    Themesbox:AddDivider()

    --// Import & Export
    Themesbox:AddInput("ThemeManager_ThemeJSON", {
        Text = "Theme JSON"
    })

    Themesbox:AddButton("Import theme", function()
        local ThemeJSON = ThemeJSONInput.Value
        if IsStringEmpty(ThemeJSON) then
            ThemeManager.Library:Notify("Theme JSON cannot be empty")
            return
        end

        ShowDialog(
            function(): boolean
                return true
            end,

            "ThemeManager_ImportTheme",
            "Import theme",
            "Are you sure you want to import this theme? Your current colors will be overwritten.",

            "Import",
            function()
                local Success, ErrorMessage = ThemeManager:LoadJSON(ThemeJSON)
                if not Success then
                    ThemeManager.Library:Notify(string.format("Failed to import theme: %s", ErrorMessage))
                    return
                end

                ThemeManager.Library:Notify("Successfully imported theme")
            end
        )
    end)

    Themesbox:AddButton("Export current theme", function()
        local EncodedData, Success, ErrorMessage = ThemeManager:SaveJSON()
        if not Success then
            ThemeManager.Library:Notify(ErrorMessage)
            return
        end

        ThemeJSONInput:SetValue(EncodedData)
        if setclipboard then
            setclipboard(EncodedData)
            ThemeManager.Library:Notify("Copied theme to your clipboard")
        end
    end)

    --// Set Variables
    CustomThemeList, CustomThemeName, ThemeList, FontFace, BackgroundImage, ThemeJSONInput =
        ThemeManager.Library.Options.ThemeManager_CustomThemeList,
        ThemeManager.Library.Options.ThemeManager_CustomThemeName,
        ThemeManager.Library.Options.ThemeManager_ThemeList,
        ThemeManager.Library.Options.FontFace,
        ThemeManager.Library.Options.BackgroundImage,
        ThemeManager.Library.Options.ThemeManager_ThemeJSON;

    --// Handlers
    ThemeList:OnChanged(function()
        ThemeManager:ApplyTheme(ThemeList.Value)
    end)

    local function UpdateTheme()
        ThemeManager:ThemeUpdate()
    end

    BackgroundColor:OnChanged(UpdateTheme)
    MainColor:OnChanged(UpdateTheme)
    AccentColor:OnChanged(UpdateTheme)
    OutlineColor:OnChanged(UpdateTheme)
    FontColor:OnChanged(UpdateTheme)
    for _, Option in ExtraColorOptions do
        Option:OnChanged(UpdateTheme)
    end
    FontFace:OnChanged(function(Value) ThemeManager.Library:SetFont(Enum.Font[Value]) end)
    BackgroundImage:OnChanged(function(Value)
        if ThemeManager.Library.SetBackgroundImage then
            ThemeManager.Library:SetBackgroundImage(Value)
        end
    end)

    --// Load default
    ThemeManager:LoadDefault()
    ThemeManager:UpdateGlassControls()
    ThemeManager:UpdateContrastWarning()
    ThemeManager.AppliedToTab = true
    RefreshDefaultThemeLabel()

    return Themesbox
end

function ThemeManager:CreateGroupBox(Tab: any, IconName: string)
    return Tab:AddGroupbox({
        Side = "Left",
        Name = "Themes",
        IconName = IconName or "paintbrush",
    })
end

--// Controller bindings (saved to <Folder>/controller.json) \\--
local GamepadButtonNames = {
    { "A / Cross", "ButtonA" },
    { "B / Circle", "ButtonB" },
    { "X / Square", "ButtonX" },
    { "Y / Triangle", "ButtonY" },
    { "LB / L1", "ButtonL1" },
    { "RB / R1", "ButtonR1" },
    { "LT / L2", "ButtonL2" },
    { "RT / R2", "ButtonR2" },
    { "Left stick press / L3", "ButtonL3" },
    { "Right stick press / R3", "ButtonR3" },
    { "View / Share", "ButtonSelect" },
    { "None", "" },
}
local GamepadActionNames = {
    { "Open / close menu", "ToggleMenu" },
    { "Click", "Click" },
    { "Back", "Back" },
    { "Previous tab", "PreviousTab" },
    { "Next tab", "NextTab" },
}

local function GamepadLabelFor(KeyCode)
    for _, Pair in GamepadButtonNames do
        if KeyCode and Pair[2] == KeyCode.Name then
            return Pair[1]
        end
    end
    return "None"
end

local function GamepadKeyFor(Label)
    for _, Pair in GamepadButtonNames do
        if Pair[1] == Label and Pair[2] ~= "" then
            return Enum.KeyCode[Pair[2]]
        end
    end
    return nil
end

function ThemeManager:LoadControllerSettings()
    local Library = ThemeManager.Library
    if IsStringEmpty(ThemeManager.Folder) or not Library.SetGamepadBind then
        return
    end
    local Path = ThemeManager.Folder .. "/controller.json"
    if not isfile(Path) then
        return
    end
    local Ok, Data = pcall(function()
        return HttpService:JSONDecode(readfile(Path))
    end)
    if Ok and typeof(Data) == "table" then
        if Data.Mode == "Square" or Data.Mode == "Cursor" then
            Library:SetGamepadMode(Data.Mode)
        end
        for _, Pair in GamepadActionNames do
            local Saved = Data[Pair[2]]
            if typeof(Saved) == "string" then
                Library:SetGamepadBind(Pair[2], Saved ~= "" and Enum.KeyCode[Saved] or nil)
            end
        end
    end
end

function ThemeManager:SaveControllerSettings()
    local Library = ThemeManager.Library
    if IsStringEmpty(ThemeManager.Folder) then
        return
    end
    ThemeManager:CheckFolderTree()
    local Data = { Mode = Library.GamepadMode }
    for _, Pair in GamepadActionNames do
        local KeyCode = Library.GamepadBinds[Pair[2]]
        Data[Pair[2]] = KeyCode and KeyCode.Name or ""
    end
    pcall(writefile, ThemeManager.Folder .. "/controller.json", HttpService:JSONEncode(Data))
end

-- A "Controller" groupbox with a dropdown per action. Pressing Previous tab + Next tab
-- together turns the controller cursor on / off.
function ThemeManager:CreateControllerSettings(Groupbox: any)
    local Library = ThemeManager.Library
    if not (Library.GamepadBinds and Library.SetGamepadBind) then
        return
    end
    ThemeManager:LoadControllerSettings()

    local Labels = {}
    for _, Pair in GamepadButtonNames do
        table.insert(Labels, Pair[1])
    end

    local ModeLabels = { Cursor = "Cursor (L1 + R1)", Square = "Square (D-pad)" }
    Groupbox:AddDropdown("ThemeManager_GamepadMode", {
        Text = "Controller mode",
        Values = { ModeLabels.Cursor, ModeLabels.Square },
        Default = ModeLabels[Library.GamepadMode] or ModeLabels.Cursor,
        Callback = function(Value)
            Library:SetGamepadMode(Value == ModeLabels.Square and "Square" or "Cursor")
            ThemeManager:SaveControllerSettings()
        end,
    })

    for _, Pair in GamepadActionNames do
        local ActionName = Pair[2]
        Groupbox:AddDropdown("ThemeManager_Gamepad_" .. ActionName, {
            Text = Pair[1],
            Values = Labels,
            Default = GamepadLabelFor(Library.GamepadBinds[ActionName]),
            Callback = function(Value)
                Library:SetGamepadBind(ActionName, GamepadKeyFor(Value))
                ThemeManager:SaveControllerSettings()
            end,
        })
    end
    Groupbox:AddLabel({
        Text = "Cursor: Previous tab + Next tab together shows the cursor (left stick moves, right stick scrolls). Square: the D-pad moves the highlight, left / right changes sliders.",
        DoesWrap = true,
    })
end

function ThemeManager:ApplyToTab(Tab: any, IconName: string)
    local Groupbox = ThemeManager:CreateGroupBox(Tab, IconName)
    local Result = ThemeManager:CreateThemeManager(Groupbox)

    -- controller bindings live on the same settings tab (ThemeManager.NoControllerSettings = true to skip)
    if not ThemeManager.NoControllerSettings and ThemeManager.Library.GamepadBinds and Tab.AddLeftGroupbox then
        ThemeManager:CreateControllerSettings(Tab:AddLeftGroupbox("Controller", "gamepad-2"))
    end

    -- UI Loader: paste a loadstring, its UI opens inside an OffLoad tab (ThemeManager.NoUILoader = true to skip)
    if not ThemeManager.NoUILoader and ThemeManager.Library.CreateUILoader and Tab.AddRightGroupbox then
        ThemeManager.Library:CreateUILoader(Tab:AddRightGroupbox("UI Loader", "app-window"))
    end

    return Result
end

function ThemeManager:ApplyToGroupbox(Groupbox: any)
    return ThemeManager:CreateThemeManager(Groupbox)
end

getgenv().ObsidianThemeManager = ThemeManager
return ThemeManager
