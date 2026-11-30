--[[
    Obsidian Chatbox
    ----------------
    Global chat window, mail/invites panel and chat settings.

    This file used to live inside Library.lua (inside Library:CreateWindow).
    Library:CreateWindow now loads it and calls the returned function:

        return function(Env) ... end

    Env fields (all provided by Library.lua):
        Library       - the Obsidian library table
        Window        - the window returned by CreateWindow (Window.ChatAddMessage is set here)
        Tabs          - the sidebar tab list the Chatbox button is added to
        IsCompact     - true when the sidebar is collapsed to icons
        ScreenGui     - Library.ScreenGui
        New           - Library's instance creator
        Toggles       - Library.Toggles
        IsClickInput / IsDragInput / SetupTabDrag / ResizeIcon - Library helpers
]]

local cloneref = (cloneref or clonereference or function(instance)
    return instance
end)
local Players = cloneref(game:GetService("Players"))
local RunService = cloneref(game:GetService("RunService"))
local UserInputService = cloneref(game:GetService("UserInputService"))
local TweenService = cloneref(game:GetService("TweenService"))
local HttpService = cloneref(game:GetService("HttpService"))
local LocalPlayer = Players.LocalPlayer or Players.PlayerAdded:Wait()

return function(Env)
    local Library = Env.Library
    local Window = Env.Window
    local Tabs = Env.Tabs
    local IsCompact = Env.IsCompact
    local ScreenGui = Env.ScreenGui
    local New = Env.New
    local Toggles = Env.Toggles
    local IsClickInput = Env.IsClickInput
    local IsDragInput = Env.IsDragInput
    local SetupTabDrag = Env.SetupTabDrag
    local ResizeIcon = Env.ResizeIcon

    -- Declared up front because RenderInvites / the mail button handlers read these
    -- before the panels that own them are created further down.
    local ChatSettings, MailOpen, SettingsOpen, SettingsPanel

    -- Connect a click and let the controller press the same button (A / Cross)
    local function ConnectClick(Button, Callback)
        local Connection = Button.MouseButton1Click:Connect(Callback)
        if Library.SetGamepadAction then
            Library:SetGamepadAction(Button, { Activate = Callback })
        end
        return Connection
    end
    local function ConnectActivated(Button, Callback)
        local Connection = Button.Activated:Connect(Callback)
        if Library.SetGamepadAction then
            Library:SetGamepadAction(Button, { Activate = Callback })
        end
        return Connection
    end

    local ChatOpen = false
    local ChatMessages = {}
    local ReplyTarget = nil
    local NicknameTarget = nil
    local MuteDurationTarget = nil
    local BanTarget = nil
    local ActiveMessageRows = {}
    local DeniedInviteIds = {}
    local MutedUsernamesMap = {}
    local LocalMuteExpiration = 0

    -- Move HttpRequest declaration to the top so all functions can access it
    local HttpRequest = request or http_request or (syn and syn.request) or nil

    local NICKNAME_FILE = "chatbox_nicknames.json"
    local CustomNicknames = {}

    local function LoadNicknames()
        if isfile and readfile and isfile(NICKNAME_FILE) then
            pcall(function()
                CustomNicknames = game:GetService("HttpService"):JSONDecode(readfile(NICKNAME_FILE)) or {}
            end)
        end
    end

    local function SaveNicknames()
        if writefile then
            pcall(function()
                writefile(NICKNAME_FILE, game:GetService("HttpService"):JSONEncode(CustomNicknames))
            end)
        end
    end

    LoadNicknames()

    local function GetDisplayName(username)
        return CustomNicknames[username] or username
    end

    local function FormatDuration(seconds)
        if not seconds or seconds <= 0 then return "0s" end
        local days = math.floor(seconds / 86400)
        local hours = math.floor((seconds % 86400) / 3600)
        local mins = math.floor((seconds % 3600) / 60)
        local secs = math.floor(seconds % 60)

        local parts = {}
        if days > 0 then table.insert(parts, days .. "d") end
        if hours > 0 then table.insert(parts, hours .. "h") end
        if mins > 0 then table.insert(parts, mins .. "m") end
        if secs > 0 or #parts == 0 then table.insert(parts, secs .. "s") end
        return table.concat(parts, " ")
    end

    local AdminUserIds = {
        [11117216138] = true,
        [6136594189] = true,
        [2327711124] = true,
        [11797175904] = true,
    }

    local function IsAdmin(userId, username)
        if userId then
            local numId = tonumber(userId)
            if numId and AdminUserIds[numId] then return true end
        end
        if username then
            local success, fetchedId = pcall(function()
                return game:GetService("Players"):GetUserIdFromNameAsync(username)
            end)
            if success and fetchedId and AdminUserIds[fetchedId] then return true end
        end
        return false
    end

    -- Cache of users for @mentions (populated strictly via VPS KnownUsers)
    local SeenUsers = {}
    local function RegisterSeenUser(username)
        if username and type(username) == "string" and username ~= "" then
            SeenUsers[username] = true
        end
    end

    -- Function to register user to the VPS for cross-server visibility
    local function RegisterUserToVPS(username)
        if not HttpRequest then return end
        task.spawn(function()
            pcall(function()
                HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox/register",
                    Method = "POST",
                    Headers = {
                        ["Content-Type"] = "application/json",
                        ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                    },
                    Body = game:GetService("HttpService"):JSONEncode({ Username = username })
                })
            end)
        end)
    end

    -- Send ONLY the local player's username to the VPS on load and add to local mentions
    if game:GetService("Players").LocalPlayer then
        RegisterSeenUser(game:GetService("Players").LocalPlayer.Name)
        RegisterUserToVPS(game:GetService("Players").LocalPlayer.Name)
    end

    -- Phones/tablets (touch with no keyboard). Touchscreen laptops keep the desktop layout.
    local isMobile = Library.IsMobile or (UserInputService.TouchEnabled and not UserInputService.KeyboardEnabled)

    -- On small screens the chat must fit inside the viewport (UIScale is applied on top).
    local function GetChatSize()
        if not isMobile then
            return UDim2.fromOffset(380, 480)
        end
        local Camera = workspace.CurrentCamera
        local View = Camera and Camera.ViewportSize or Vector2.new(800, 600)
        local Scale = math.max(Library.DPIScale or 1, 0.5)
        local Width = math.min(280, math.floor((View.X - 24) / Scale))
        local Height = math.min(360, math.floor((View.Y - 72) / Scale))
        return UDim2.fromOffset(math.max(Width, 220), math.max(Height, 220))
    end

    local ChatGui = New("Frame", {
        AnchorPoint = Vector2.new(0.5, 0.5),
        BackgroundColor3 = "BackgroundColor",
        Position = UDim2.fromScale(0.5, 0.5),
        Size = GetChatSize(),
        Visible = false,
        ZIndex = 500,
        Parent = ScreenGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = ChatGui })
    New("UIStroke", { Color = "OutlineColor", Thickness = 1, Parent = ChatGui })
    table.insert(Library.Scales, New("UIScale", { Parent = ChatGui }))
    if Library.GlassBlurTargets then
        table.insert(Library.GlassBlurTargets, ChatGui) -- Liquid Glass blurs the world behind the chat too
    end
    if Library.SetGlassRole then
        Library:SetGlassRole(ChatGui, "Window")
    end

    -- Theme colours: ChatTopBarColor / ChatBottomBarColor / ChatTextColor (Theme Manager pickers).
    -- With Liquid Glass the bars are glass cards; the square corner patches are cleared,
    -- otherwise the overlap shows as a darker band.
    local function GlassRole(Inst, Role)
        if Library.SetGlassRole then
            Library:SetGlassRole(Inst, Role)
        end
    end

    local ChatTitleBar = New("Frame", {
        BackgroundColor3 = "ChatTopBarColor",
        Size = UDim2.new(1, 0, 0, 36),
        ZIndex = 501,
        Parent = ChatGui,
    })
    GlassRole(ChatTitleBar, "Card")
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = ChatTitleBar })
    local ChatTitlePatch = New("Frame", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundColor3 = "ChatTopBarColor",
        BorderSizePixel = 0,
        Position = UDim2.fromScale(0, 1),
        Size = UDim2.new(1, 0, 0, Library.CornerRadius),
        ZIndex = 501,
        Parent = ChatTitleBar,
    })
    GlassRole(ChatTitlePatch, "Clear")
    if Library.CreateRoundedPanel then
        -- glass: the bar's own background is cleared and drawn by a seam-free panel instead
        GlassRole(ChatTitleBar, "Clear")
        Library:CreateRoundedPanel(ChatTitleBar, {
            Color = "ChatTopBarColor",
            Role = "Card",
            Corners = { TopLeft = true, TopRight = true },
            Radius = Library.CornerRadius,
            Static = true,
            ZIndex = 1,
        })
    end

    New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "Global Chat",
        TextColor3 = "ChatTextColor",
        TextSize = 15,
        ZIndex = 502,
        Parent = ChatTitleBar,
    })

    local MailBtn = New("TextButton", {
        AnchorPoint = Vector2.new(0, 0.5),
        BackgroundColor3 = "MainColor",
        Position = UDim2.new(0, 36, 0.5, 0),
        Size = UDim2.fromOffset(24, 24),
        Text = "",
        ZIndex = 510,
        Parent = ChatTitleBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = MailBtn })
    New("UIStroke", { Color = "OutlineColor", Parent = MailBtn })

    -- Discord-style notification badge elements
    local MailBadge = New("Frame", {
        AnchorPoint = Vector2.new(1, 0),
        BackgroundColor3 = Color3.fromRGB(237, 66, 69),
        Position = UDim2.new(1, 4, 0, -4),
        Size = UDim2.fromOffset(18, 18),
        Visible = false,
        ZIndex = 515,
        Parent = MailBtn,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = MailBadge })
    New("UIStroke", { Color = Color3.fromRGB(54, 57, 63), Thickness = 1.5, Parent = MailBadge })

    local MailBadgeText = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "0",
        TextColor3 = Color3.fromRGB(255, 255, 255),
        TextSize = 11,
        Font = Enum.Font.GothamBold,
        ZIndex = 516,
        Parent = MailBadge,
    })

    local MailIcon = Library:GetIcon("mail")
    if MailIcon then
        New("ImageLabel", {
            BackgroundTransparency = 1,
            Image = MailIcon.Url,
            ImageColor3 = "ChatTextColor",
            ImageRectOffset = MailIcon.ImageRectOffset,
            ImageRectSize = MailIcon.ImageRectSize,
            Size = UDim2.new(1, -6, 1, -6),
            Position = UDim2.fromOffset(3, 3),
            ZIndex = 511,
            Parent = MailBtn,
        })
    else
        MailBtn.Text = "✉"
        MailBtn.TextSize = 13
    end

    -- Smooth Hover Highlight Effect (Matches Settings button color seamlessly)
    local TweenService = game:GetService("TweenService")
    local hoverTweenInfo = TweenInfo.new(0.15, Enum.EasingStyle.Quad, Enum.EasingDirection.Out)

    MailBtn.MouseEnter:Connect(function()
        TweenService:Create(MailBtn, hoverTweenInfo, { BackgroundColor3 = Color3.fromRGB(88, 101, 242) }):Play()
    end)

    MailBtn.MouseLeave:Connect(function()
        -- Revert back to using the resolved Color3 table property instead of a raw string
        TweenService:Create(MailBtn, hoverTweenInfo, { BackgroundColor3 = Library.Scheme.MainColor or Color3.fromRGB(30, 31, 34) }):Play()
    end)
    -- Larger MailPanel positioned on the left side of the chat window (increased to 380x480)
    local MailPanel = New("Frame", {
        -- Desktop: opens beside the chat window. Mobile: covers the chat body so it stays on screen.
        AnchorPoint = isMobile and Vector2.new(0, 0) or Vector2.new(1, 0),
        BackgroundColor3 = "BackgroundColor",
        Position = isMobile and UDim2.fromOffset(0, 36) or UDim2.fromOffset(-10, 0),
        Size = isMobile and UDim2.new(1, 0, 1, -36) or UDim2.fromOffset(380, 480),
        Visible = false,
        ZIndex = 600,
        Parent = ChatGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = MailPanel })
    New("UIStroke", { Color = "OutlineColor", Thickness = 1, Parent = MailPanel })

    New("UIPadding", {
        PaddingBottom = UDim.new(0, 10),
        PaddingLeft = UDim.new(0, 10),
        PaddingRight = UDim.new(0, 10),
        PaddingTop = UDim.new(0, 0),
        Parent = MailPanel,
    })

    local MailScroll = New("ScrollingFrame", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        CanvasSize = UDim2.fromScale(0, 0),
        AutomaticCanvasSize = Enum.AutomaticSize.Y,
        ScrollBarImageColor3 = "OutlineColor",
        ScrollBarThickness = 4,
        ZIndex = 601,
        Parent = MailPanel,
    })

    -- Balanced padding to safely prevent stroke clipping on all sides
    New("UIPadding", {
        PaddingTop = UDim.new(0, 10),
        PaddingLeft = UDim.new(0, 6),
        PaddingRight = UDim.new(0, 6),
        Parent = MailScroll,
    })

    New("UIListLayout", {
        Padding = UDim.new(0, 10),
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = MailScroll,
    })

    -- Discord-style smart auto-scroll tracker
    local UserIsScrolledUp = false
    MailScroll:GetPropertyChangedSignal("CanvasPosition"):Connect(function()
        local scrollPos = MailScroll.CanvasPosition.Y
        local maxScroll = MailScroll.AbsoluteCanvasSize.Y - MailScroll.AbsoluteWindowSize.Y
        if maxScroll > 0 then
            UserIsScrolledUp = (scrollPos < (maxScroll - 30))
        end
    end)

    local MarketplaceService = game:GetService("MarketplaceService")
    local LastRenderedInviteSignature = ""
    local LastSeenSignature = "" -- Tracks IDs of invites that have been viewed/acknowledged
    local LatestInvitesList = nil -- Keeps a live reference to the latest invites array

    local function RenderInvites(invitesList)
        LatestInvitesList = invitesList -- Store reference globally for the click event
        local currentSignature = ""
        local unreadCount = 0
        local activeSignature = ""

        -- Helper function to send delete request to VPS
        local function deleteInviteOnVPS(inviteId)
            LastRenderedInviteSignature = ""
            if HttpRequest then
                task.spawn(function()
                    pcall(function()
                        HttpRequest({
                            Url = "http://167.99.144.89:8081/chatbox/invites/delete",
                            Method = "POST",
                            Headers = {
                                ["Content-Type"] = "application/json",
                                ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                            },
                            Body = game:GetService("HttpService"):JSONEncode({
                                Id = inviteId,
                                Username = LocalPlayer.Name
                            })
                        })
                    end)
                end)
            end
        end

        -- Check if invites setting is turned OFF
        local invitesEnabled = true
        if ChatSettings and ChatSettings.EnableInvites ~= nil then
            invitesEnabled = ChatSettings.EnableInvites
        elseif _G.Settings and _G.Settings.InvitesEnabled ~= nil then
            invitesEnabled = _G.Settings.InvitesEnabled
        elseif Toggles and Toggles.InvitesEnabled then
            invitesEnabled = Toggles.InvitesEnabled.Value
        end

        if not invitesEnabled then
            for _, child in ipairs(MailScroll:GetChildren()) do
                if child:IsA("GuiObject") and child.Name == "InviteRowTag" then
                    child:Destroy()
                end
            end

            if invitesList then
                for _, inv in ipairs(invitesList) do
                    if inv.InvitedUsername and inv.InvitedUsername:lower() == LocalPlayer.Name:lower() then
                        local invIdStr = tostring(inv.Id)
                        if not DeniedInviteIds[invIdStr] then
                            DeniedInviteIds[invIdStr] = true
                            if HttpRequest then
                                task.spawn(function()
                                    pcall(function()
                                        HttpRequest({
                                            Url = "http://167.99.144.89:8081/chatbox/invites/delete",
                                            Method = "POST",
                                            Headers = {
                                                ["Content-Type"] = "application/json",
                                                ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                                            },
                                            Body = game:GetService("HttpService"):JSONEncode({
                                                Id = inv.Id,
                                                Username = LocalPlayer.Name
                                            })
                                        })
                                    end)
                                end)
                            end
                        end
                    end
                end
            end

            MailBadge.Visible = false
            MailBadgeText.Text = "0"
            return
        end
        if invitesList then
            for _, inv in ipairs(invitesList) do
                if inv.InvitedUsername and inv.InvitedUsername:lower() == LocalPlayer.Name:lower() then
                    local invIdStr = tostring(inv.Id)
                    activeSignature = activeSignature .. invIdStr
                    currentSignature = currentSignature .. invIdStr

                    -- Count as unread only if the mail panel is closed AND it hasn't been seen yet
                    if not MailOpen and not string.find(LastSeenSignature, invIdStr) then
                        unreadCount = unreadCount + 1
                    end
                end
            end
        end

        -- If mail panel is open, automatically mark everything currently present as seen
        if MailOpen then
            LastSeenSignature = activeSignature
            unreadCount = 0
        end

        -- Update badge state dynamically
        if unreadCount > 0 then
            MailBadgeText.Text = tostring(unreadCount)
            MailBadge.Visible = true
        else
            MailBadge.Visible = false
        end

        if currentSignature == LastRenderedInviteSignature then
            return
        end

        -- Check if user was at the bottom before refreshing content
        local wasAtBottom = not UserIsScrolledUp
        LastRenderedInviteSignature = currentSignature

        for _, child in ipairs(MailScroll:GetChildren()) do
            if child:IsA("GuiObject") and child.Name == "InviteRowTag" then
                child:Destroy()
            end
        end

        if not invitesList or currentSignature == "" then
            New("TextLabel", {
                Name = "InviteRowTag",
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 40),
                Text = "No messages yet.",
                TextColor3 = "FontColor",
                TextSize = 14,
                TextTransparency = 0.5,
                TextXAlignment = Enum.TextXAlignment.Center,
                ZIndex = 602,
                Parent = MailScroll,
            })
            return
        end

        for _, inv in ipairs(invitesList) do
            if inv.InvitedUsername and inv.InvitedUsername:lower() == LocalPlayer.Name:lower() then
                local InviteRow = New("Frame", {
                    Name = "InviteRowTag",
                    BackgroundColor3 = Color3.fromRGB(30, 32, 38),
                    Size = UDim2.new(1, -6, 0, 115),
                    ZIndex = 602,
                    Parent = MailScroll,
                })
                New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = InviteRow })
                New("UIStroke", { Color = Color3.fromRGB(88, 101, 242), Thickness = 1, Parent = InviteRow })
                New("UIPadding", { PaddingBottom = UDim.new(0, 8), PaddingLeft = UDim.new(0, 8), PaddingRight = UDim.new(0, 8), PaddingTop = UDim.new(0, 8), Parent = InviteRow })

                New("TextLabel", {
                    BackgroundTransparency = 1,
                    Size = UDim2.new(1, 0, 0, 20),
                    Text = tostring(inv.SenderUsername) .. " invited you to game",
                    TextColor3 = Color3.fromRGB(220, 221, 222),
                    TextSize = 13,
                    Font = Enum.Font.GothamBold,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    ZIndex = 603,
                    Parent = InviteRow,
                })

                local InfoContainer = New("Frame", {
                    BackgroundTransparency = 1,
                    Position = UDim2.new(0, 0, 0, 24),
                    Size = UDim2.new(1, 0, 0, 50),
                    ZIndex = 603,
                    Parent = InviteRow,
                })

                local IconLabel = New("ImageLabel", {
                    BackgroundColor3 = Color3.fromRGB(20, 20, 20),
                    Size = UDim2.fromOffset(50, 50),
                    Position = UDim2.new(0, 0, 0, 0),
                    Image = "",
                    ZIndex = 604,
                    Parent = InfoContainer,
                })
                New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = IconLabel })

                local DetailsContainer = New("Frame", {
                    BackgroundTransparency = 1,
                    Position = UDim2.new(0, 58, 0, 0),
                    Size = UDim2.new(1, -58, 1, 0),
                    ZIndex = 604,
                    Parent = InfoContainer,
                })

                local NameLabel = New("TextLabel", {
                    BackgroundTransparency = 1,
                    Size = UDim2.new(1, 0, 0, 26),
                    Text = "Loading Game...",
                    TextColor3 = Color3.fromRGB(255, 255, 255),
                    TextSize = 13,
                    Font = Enum.Font.GothamSemibold,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    TextTruncate = Enum.TextTruncate.AtEnd,
                    ZIndex = 605,
                    Parent = DetailsContainer,
                })

                local playerCountText = inv.Players and tostring(inv.Players) or "Unknown"
                local PlayersLabel = New("TextLabel", {
                    BackgroundTransparency = 1,
                    Position = UDim2.new(0, 0, 0, 26),
                    Size = UDim2.new(1, 0, 0, 20),
                    Text = "Players Here: " .. playerCountText,
                    TextColor3 = Color3.fromRGB(150, 151, 156),
                    TextSize = 12,
                    Font = Enum.Font.Gotham,
                    TextXAlignment = Enum.TextXAlignment.Left,
                    ZIndex = 605,
                    Parent = DetailsContainer,
                })

                task.spawn(function()
                    local placeId = tonumber(inv.PlaceId)
                    if placeId then
                        local success, productInfo = pcall(function()
                            return MarketplaceService:GetProductInfo(placeId)
                        end)
                        if success and productInfo then
                            NameLabel.Text = productInfo.Name or "Unknown Game"
                            if productInfo.IconImageAssetId and productInfo.IconImageAssetId > 0 then
                                IconLabel.Image = "rbxassetid://" .. tostring(productInfo.IconImageAssetId)
                            else
                                IconLabel.Image = string.format("rbxthumb://type=GameIcon&id=%d&w=150&h=150", placeId)
                            end
                        else
                            NameLabel.Text = "Game ID: " .. tostring(placeId)
                            IconLabel.Image = string.format("rbxthumb://type=GameIcon&id=%d&w=150&h=150", placeId)
                        end
                    end
                end)

                local ButtonHolder = New("Frame", {
                    BackgroundTransparency = 1,
                    Position = UDim2.new(0, 0, 0, 78),
                    Size = UDim2.new(1, 0, 0, 24),
                    ZIndex = 603,
                    Parent = InviteRow,
                })
                New("UIListLayout", {
                    FillDirection = Enum.FillDirection.Horizontal,
                    SortOrder = Enum.SortOrder.LayoutOrder,
                    Padding = UDim.new(0, 8),
                    Parent = ButtonHolder,
                })

                -- Accept Button (Green)
                local AcceptBtn = New("TextButton", {
                    BackgroundColor3 = Color3.fromRGB(46, 204, 113),
                    Size = UDim2.new(0.5, -4, 1, 0),
                    Text = "Accept",
                    TextColor3 = Color3.fromRGB(255, 255, 255),
                    TextSize = 12,
                    Font = Enum.Font.GothamBold,
                    ZIndex = 604,
                    Parent = ButtonHolder,
                })
                New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = AcceptBtn })

                ConnectClick(AcceptBtn, function()
                    deleteInviteOnVPS(inv.Id) -- Deletes from VPS when accepted
                    InviteRow:Destroy()
                    pcall(function()
                        local TeleportService = game:GetService("TeleportService")
                        local placeId = tonumber(inv.PlaceId)
                        local jobId = inv.JobId

                        if placeId and jobId then
                            TeleportService:TeleportToPlaceInstance(placeId, jobId, LocalPlayer)
                        end
                    end)
                end)

                -- Deny Button (Red)
                local DenyBtn = New("TextButton", {
                    BackgroundColor3 = Color3.fromRGB(231, 76, 60),
                    Size = UDim2.new(0.5, -4, 1, 0),
                    Text = "Deny",
                    TextColor3 = Color3.fromRGB(255, 255, 255),
                    TextSize = 12,
                    Font = Enum.Font.GothamBold,
                    ZIndex = 604,
                    Parent = ButtonHolder,
                })
                New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = DenyBtn })

                ConnectClick(DenyBtn, function()
                    deleteInviteOnVPS(inv.Id)
                    InviteRow:Destroy()
                end)
            end
        end

        -- Auto-scroll down only if user was already at the bottom
        if wasAtBottom then
            task.defer(function()
                MailScroll.CanvasPosition = Vector2.new(0, MailScroll.AbsoluteCanvasSize.Y)
            end)
        end
    end

    MailOpen = false
    ConnectClick(MailBtn, function()
        MailOpen = not MailOpen
        MailPanel.Visible = MailOpen

        if MailOpen then
            -- Immediately clear badge and update LastSeenSignature when opened
            MailBadge.Visible = false
            MailBadgeText.Text = "0"

            -- Instantly lock in current invites as seen so they don't pop back up as unread
            if LatestInvitesList then
                local snapshotSig = ""
                for _, inv in ipairs(LatestInvitesList) do
                    if inv.InvitedUsername and inv.InvitedUsername:lower() == LocalPlayer.Name:lower() then
                        snapshotSig = snapshotSig .. tostring(inv.Id)
                    end
                end
                LastSeenSignature = snapshotSig
            end
        end

        if MailOpen and SettingsOpen then
            SettingsOpen = false
            SettingsPanel.Visible = false
        end
    end)

    Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input)
        if not IsClickInput(Input) or not MailOpen then return end
        local mousePos = Input.Position
        if not Library:MouseIsOverFrame(MailPanel, mousePos) and not Library:MouseIsOverFrame(MailBtn, mousePos) then
            MailOpen = false
            MailPanel.Visible = false
        end
    end))

    local GearBtn = New("TextButton", {
        AnchorPoint = Vector2.new(0, 0.5),
        BackgroundColor3 = "MainColor",
        Position = UDim2.new(0, 8, 0.5, 0),
        Size = UDim2.fromOffset(24, 24),
        Text = "",
        ZIndex = 510,
        Parent = ChatTitleBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = GearBtn })
    New("UIStroke", { Color = "OutlineColor", Parent = GearBtn })
    local GearIcon = Library:GetIcon("settings")
    if GearIcon then
        New("ImageLabel", {
            BackgroundTransparency = 1,
            Image = GearIcon.Url,
            ImageColor3 = "ChatTextColor",
            ImageRectOffset = GearIcon.ImageRectOffset,
            ImageRectSize = GearIcon.ImageRectSize,
            Size = UDim2.new(1, -6, 1, -6),
            Position = UDim2.fromOffset(3, 3),
            ZIndex = 511,
            Parent = GearBtn,
        })
    else
        GearBtn.Text = "⚙"
        GearBtn.TextSize = 13
    end

    -- Smooth Hover Effect for Gear Button (Matches the Mail button)
    GearBtn.MouseEnter:Connect(function()
        TweenService:Create(GearBtn, hoverTweenInfo, { BackgroundColor3 = Color3.fromRGB(88, 101, 242) }):Play()
    end)

    GearBtn.MouseLeave:Connect(function()
        TweenService:Create(GearBtn, hoverTweenInfo, { BackgroundColor3 = Library.Scheme.MainColor or Color3.fromRGB(30, 31, 34) }):Play()
    end)

    -- Settings panel
    local CHATSETTINGS_FILE = "chatbox_settings.json"
    ChatSettings = {
        EnablePings = false,
        EnableInvites = false, -- <--- ADD THIS
        ChatTextSize = 14,
    }
    local function SaveChatSettings()
        if writefile then
            pcall(function()
                writefile(CHATSETTINGS_FILE, game:GetService("HttpService"):JSONEncode(ChatSettings))
            end)
        end
    end
    local function LoadChatSettings()
        if isfile and readfile and isfile(CHATSETTINGS_FILE) then
            pcall(function()
                local loaded = game:GetService("HttpService"):JSONDecode(readfile(CHATSETTINGS_FILE))
                if type(loaded) == "table" then
                    if typeof(loaded.EnablePings) == "boolean" then
                        ChatSettings.EnablePings = loaded.EnablePings
                    end
                    if typeof(loaded.EnableInvites) == "boolean" then -- <--- ADD THIS
                        ChatSettings.EnableInvites = loaded.EnableInvites
                    end
                    if typeof(loaded.ChatTextSize) == "number" then
                        ChatSettings.ChatTextSize = math.clamp(loaded.ChatTextSize, 10, 22)
                    end
                end
            end)
        end
    end
    LoadChatSettings()

    -- NEW: Nuke any pending invites on load if invites are disabled
    if not ChatSettings.EnableInvites and HttpRequest then
        task.spawn(function()
            pcall(function()
                HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox/invites/deleteall",
                    Method = "POST",
                    Headers = {
                        ["Content-Type"] = "application/json",
                        ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                    },
                    Body = game:GetService("HttpService"):JSONEncode({
                        Username = game:GetService("Players").LocalPlayer.Name
                    })
                })
            end)
        end)
    end

    SettingsPanel = New("Frame", {
        AnchorPoint = Vector2.new(0, 0),
        BackgroundColor3 = "BackgroundColor",
        Position = UDim2.fromOffset(0, 36),
        Size = UDim2.fromOffset(220, 140),
        Visible = false,
        ZIndex = 600,
        Parent = ChatGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = SettingsPanel })
    New("UIStroke", { Color = "OutlineColor", Thickness = 1, Parent = SettingsPanel })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 10),
        PaddingLeft = UDim.new(0, 10),
        PaddingRight = UDim.new(0, 10),
        PaddingTop = UDim.new(0, 10),
        Parent = SettingsPanel,
    })
    New("UIListLayout", {
        Padding = UDim.new(0, 10),
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = SettingsPanel,
    })

    -- Enable Pings toggle row
    local PingToggleRow = New("Frame", {
        BackgroundTransparency = 1,
        LayoutOrder = 1,
        Size = UDim2.new(1, 0, 0, 18),
        ZIndex = 601,
        Parent = SettingsPanel,
    })

    New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, -42, 1, 0),
        Text = "Enable Pings",
        TextColor3 = "FontColor",
        TextSize = 14,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 602,
        Parent = PingToggleRow,
    })

    local PingSwitch = New("Frame", {
        AnchorPoint = Vector2.new(1, 0.5),
        BackgroundColor3 = "MainColor",
        Position = UDim2.new(1, 0, 0.5, 0),
        Size = UDim2.fromOffset(32, 18),
        ZIndex = 602,
        Parent = PingToggleRow,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = PingSwitch })
    New("UIStroke", { Color = "OutlineColor", Parent = PingSwitch })
    Library:AddToRegistry(PingSwitch, {
        BackgroundColor3 = function()
            return ChatSettings.EnablePings and Library.Scheme.AccentColor or Library.Scheme.MainColor
        end,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 2),
        PaddingLeft = UDim.new(0, 2),
        PaddingRight = UDim.new(0, 2),
        PaddingTop = UDim.new(0, 2),
        Parent = PingSwitch,
    })

    local PingBall = New("Frame", {
        AnchorPoint = Vector2.new(0, 0),
        BackgroundColor3 = "FontColor",
        Position = UDim2.fromScale(0, 0),
        Size = UDim2.fromScale(1, 1),
        SizeConstraint = Enum.SizeConstraint.RelativeYY,
        ZIndex = 603,
        Parent = PingSwitch,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = PingBall })

    local PingSwitchBtn = New("TextButton", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "",
        ZIndex = 604,
        Parent = PingSwitch,
    })

    local function UpdatePingSwitch()
        local on = ChatSettings.EnablePings
        TweenService:Create(PingSwitch, Library.TweenInfo, {
            BackgroundColor3 = on and Library.Scheme.AccentColor or Library.Scheme.MainColor,
        }):Play()
        TweenService:Create(PingBall, Library.TweenInfo, {
            AnchorPoint = Vector2.new(on and 1 or 0, 0),
            Position = UDim2.fromScale(on and 1 or 0, 0),
        }):Play()
    end

    ConnectClick(PingSwitchBtn, function()
        ChatSettings.EnablePings = not ChatSettings.EnablePings
        UpdatePingSwitch()
        SaveChatSettings()
    end)
    task.spawn(function()
        task.wait()
        local on = ChatSettings.EnablePings
        PingSwitch.BackgroundColor3 = on and Library.Scheme.AccentColor or Library.Scheme.MainColor
        PingBall.AnchorPoint = Vector2.new(on and 1 or 0, 0)
        PingBall.Position = UDim2.fromScale(on and 1 or 0, 0)
    end)

    -- Enable Invites toggle row
    local InviteToggleRow = New("Frame", {
        BackgroundTransparency = 1,
        LayoutOrder = 2, -- <--- Shifted order
        Size = UDim2.new(1, 0, 0, 18),
        ZIndex = 601,
        Parent = SettingsPanel,
    })

    New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, -42, 1, 0),
        Text = "Enable Invites",
        TextColor3 = "FontColor",
        TextSize = 14,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 602,
        Parent = InviteToggleRow,
    })

    local InviteSwitch = New("Frame", {
        AnchorPoint = Vector2.new(1, 0.5),
        BackgroundColor3 = "MainColor",
        Position = UDim2.new(1, 0, 0.5, 0),
        Size = UDim2.fromOffset(32, 18),
        ZIndex = 602,
        Parent = InviteToggleRow,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = InviteSwitch })
    New("UIStroke", { Color = "OutlineColor", Parent = InviteSwitch })
    Library:AddToRegistry(InviteSwitch, {
        BackgroundColor3 = function()
            return ChatSettings.EnableInvites and Library.Scheme.AccentColor or Library.Scheme.MainColor
        end,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 2),
        PaddingLeft = UDim.new(0, 2),
        PaddingRight = UDim.new(0, 2),
        PaddingTop = UDim.new(0, 2),
        Parent = InviteSwitch,
    })

    local InviteBall = New("Frame", {
        AnchorPoint = Vector2.new(0, 0),
        BackgroundColor3 = "FontColor",
        Position = UDim2.fromScale(0, 0),
        Size = UDim2.fromScale(1, 1),
        SizeConstraint = Enum.SizeConstraint.RelativeYY,
        ZIndex = 603,
        Parent = InviteSwitch,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = InviteBall })

    local InviteSwitchBtn = New("TextButton", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "",
        ZIndex = 604,
        Parent = InviteSwitch,
    })

    local function UpdateInviteSwitch()
        local on = ChatSettings.EnableInvites
        TweenService:Create(InviteSwitch, Library.TweenInfo, {
            BackgroundColor3 = on and Library.Scheme.AccentColor or Library.Scheme.MainColor,
        }):Play()
        TweenService:Create(InviteBall, Library.TweenInfo, {
            AnchorPoint = Vector2.new(on and 1 or 0, 0),
            Position = UDim2.fromScale(on and 1 or 0, 0),
        }):Play()
    end

    ConnectClick(InviteSwitchBtn, function()
        ChatSettings.EnableInvites = not ChatSettings.EnableInvites
        UpdateInviteSwitch()
        SaveChatSettings()

        -- NEW: When turned off, nuke all pending invites server-side immediately
        if not ChatSettings.EnableInvites and HttpRequest then
            task.spawn(function()
                pcall(function()
                    HttpRequest({
                        Url = "http://167.99.144.89:8081/chatbox/invites/deleteall",
                        Method = "POST",
                        Headers = {
                            ["Content-Type"] = "application/json",
                            ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                        },
                        Body = game:GetService("HttpService"):JSONEncode({
                            Username = game:GetService("Players").LocalPlayer.Name
                        })
                    })
                end)
            end)
        end
    end)
    task.spawn(function()
        task.wait()
        local on = ChatSettings.EnableInvites
        InviteSwitch.BackgroundColor3 = on and Library.Scheme.AccentColor or Library.Scheme.MainColor
        InviteBall.AnchorPoint = Vector2.new(on and 1 or 0, 0)
        InviteBall.Position = UDim2.fromScale(on and 1 or 0, 0)
    end)

    -- Chat Text Size slider row
    local SliderRow = New("Frame", {
        BackgroundTransparency = 1,
        LayoutOrder = 3,
        Size = UDim2.new(1, 0, 0, 40),
        ZIndex = 601,
        Parent = SettingsPanel,
    })

    New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 14),
        Text = "Chat Text Size",
        TextColor3 = "FontColor",
        TextSize = 14,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 602,
        Parent = SliderRow,
    })

    local TextSizeBar = New("TextButton", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundColor3 = "MainColor",
        Position = UDim2.fromScale(0, 1),
        Size = UDim2.new(1, 0, 0, 15),
        Text = "",
        ZIndex = 602,
        Parent = SliderRow,
    })
    New("UIStroke", { Color = "OutlineColor", Parent = TextSizeBar })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = TextSizeBar })

    local TextSizeFill = New("Frame", {
        BackgroundColor3 = "AccentColor",
        Size = UDim2.fromScale(0.5, 1),
        ZIndex = 603,
        Parent = TextSizeBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = TextSizeFill })

    local TextSizeDisplay = New("TextLabel", {
        BackgroundTransparency = 1,
        Size = UDim2.fromScale(1, 1),
        Text = "14",
        TextSize = 12,
        ZIndex = 604,
        Parent = TextSizeBar,
    })
    New("UIStroke", {
        ApplyStrokeMode = Enum.ApplyStrokeMode.Contextual,
        Color = "DarkColor",
        LineJoinMode = Enum.LineJoinMode.Miter,
        Parent = TextSizeDisplay,
    })

    local SliderMin, SliderMax = 10, 22

    local MessageBodyLabels = {}

    local function UpdateTextSizeSlider()
        local scale = (ChatSettings.ChatTextSize - SliderMin) / (SliderMax - SliderMin)
        TextSizeFill.Size = UDim2.fromScale(scale, 1)
        TextSizeDisplay.Text = tostring(ChatSettings.ChatTextSize)
        for i = #MessageBodyLabels, 1, -1 do
            local lbl = MessageBodyLabels[i]
            if not lbl or not lbl.Parent then
                table.remove(MessageBodyLabels, i)
            else
                lbl.TextSize = ChatSettings.ChatTextSize
            end
        end
    end

    local SliderMouse = LocalPlayer:GetMouse()
    TextSizeBar.InputBegan:Connect(function(Input)
        if not IsClickInput(Input) then return end
        while IsDragInput(Input) do
            local loc = math.clamp(SliderMouse.X, TextSizeBar.AbsolutePosition.X, TextSizeBar.AbsolutePosition.X + TextSizeBar.AbsoluteSize.X)
            local scale = (loc - TextSizeBar.AbsolutePosition.X) / TextSizeBar.AbsoluteSize.X
            local newSize = math.floor(SliderMin + (SliderMax - SliderMin) * scale + 0.5)
            if newSize ~= ChatSettings.ChatTextSize then
                ChatSettings.ChatTextSize = newSize
                UpdateTextSizeSlider()
                SaveChatSettings()
            end
            RunService.RenderStepped:Wait()
        end
    end)

    UpdateTextSizeSlider()

    -- Gear toggle
    SettingsOpen = false
    ConnectClick(GearBtn, function()
        SettingsOpen = not SettingsOpen
        SettingsPanel.Visible = SettingsOpen
    end)

    -- Close settings if clicking outside
    Library:GiveSignal(UserInputService.InputBegan:Connect(function(Input)
        if not IsClickInput(Input) or not SettingsOpen then return end
        local mousePos = Input.Position
        if not Library:MouseIsOverFrame(SettingsPanel, mousePos) and not Library:MouseIsOverFrame(GearBtn, mousePos) then
            SettingsOpen = false
            SettingsPanel.Visible = false
        end
    end))

    local ChatCloseBtn = New("TextButton", {
        AnchorPoint = Vector2.new(1, 0.5),
        BackgroundColor3 = "MainColor",
        Position = UDim2.new(1, -8, 0.5, 0),
        Size = UDim2.fromOffset(24, 24),
        Text = "X",
        TextColor3 = "ChatTextColor",
        TextSize = 13,
        ZIndex = 510,
        Parent = ChatTitleBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = ChatCloseBtn })
    New("UIStroke", { Color = "OutlineColor", Parent = ChatCloseBtn })

    New("Frame", {
        BackgroundColor3 = "OutlineColor",
        BorderSizePixel = 0,
        Position = UDim2.fromOffset(0, 36),
        Size = UDim2.new(1, 0, 0, 1),
        ZIndex = 501,
        Parent = ChatGui,
    })

    local ChatScroll = New("ScrollingFrame", {
        AnchorPoint = Vector2.new(0, 0),
        AutomaticCanvasSize = Enum.AutomaticSize.Y,
        BackgroundTransparency = 1,
        CanvasSize = UDim2.fromScale(0, 0),
        Position = UDim2.fromOffset(0, 37),
        ScrollBarImageColor3 = "OutlineColor",
        ScrollBarThickness = 3,
        Size = UDim2.new(1, 0, 1, -103),
        ZIndex = 501,
        Parent = ChatGui,
    })
    local ChatList = New("UIListLayout", {
        Padding = UDim.new(0, 4),
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = ChatScroll,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 6),
        PaddingLeft = UDim.new(0, 6),
        PaddingRight = UDim.new(0, 6),
        PaddingTop = UDim.new(0, 6),
        Parent = ChatScroll,
    })

    local TypingIndicatorFrame = New("Frame", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundTransparency = 1,
        Position = UDim2.new(0, 8, 1, -47),
        Size = UDim2.new(1, -16, 0, 18),
        Visible = false,
        ZIndex = 505,
        Parent = ChatGui,
    })

    local TypingDotsHolder = New("Frame", {
        BackgroundTransparency = 1,
        Size = UDim2.fromOffset(22, 18),
        ZIndex = 506,
        Parent = TypingIndicatorFrame,
    })
    local TypingDot1 = New("Frame", {
        AnchorPoint = Vector2.new(0, 0.5),
        BackgroundColor3 = Color3.fromRGB(180, 182, 188),
        Position = UDim2.new(0, 2, 0.5, 0),
        Size = UDim2.fromOffset(4, 4),
        ZIndex = 506,
        Parent = TypingDotsHolder,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = TypingDot1 })

    local TypingDot2 = New("Frame", {
        AnchorPoint = Vector2.new(0, 0.5),
        BackgroundColor3 = Color3.fromRGB(180, 182, 188),
        Position = UDim2.new(0, 9, 0.5, 0),
        Size = UDim2.fromOffset(4, 4),
        ZIndex = 506,
        Parent = TypingDotsHolder,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = TypingDot2 })

    local TypingDot3 = New("Frame", {
        AnchorPoint = Vector2.new(0, 0.5),
        BackgroundColor3 = Color3.fromRGB(180, 182, 188),
        Position = UDim2.new(0, 16, 0.5, 0),
        Size = UDim2.fromOffset(4, 4),
        ZIndex = 506,
        Parent = TypingDotsHolder,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = TypingDot3 })

    local TypingLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.new(0, 26, 0, 0),
        Size = UDim2.new(1, -26, 1, 0),
        Text = "",
        TextColor3 = Color3.fromRGB(180, 182, 188),
        TextSize = 12,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 506,
        Parent = TypingIndicatorFrame,
    })

    task.spawn(function()
        local t = 0
        while true do
            t = t + 0.15
            if TypingIndicatorFrame.Visible then
                TypingDot1.Position = UDim2.new(0, 2, 0.5, math.sin(t * 5) * 2)
                TypingDot2.Position = UDim2.new(0, 9, 0.5, math.sin(t * 5 - 0.7) * 2)
                TypingDot3.Position = UDim2.new(0, 16, 0.5, math.sin(t * 5 - 1.4) * 2)
            end
            task.wait(0.03)
        end
    end)

    New("Frame", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundColor3 = "OutlineColor",
        BorderSizePixel = 0,
        Position = UDim2.new(0, 0, 1, -46),
        Size = UDim2.new(1, 0, 0, 1),
        ZIndex = 501,
        Parent = ChatGui,
    })

    local InputBar = New("Frame", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundColor3 = "ChatBottomBarColor",
        Position = UDim2.fromScale(0, 1),
        Size = UDim2.new(1, 0, 0, 46),
        ZIndex = 501,
        Parent = ChatGui,
    })
    GlassRole(InputBar, "Card")
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius), Parent = InputBar })
    local InputBarPatch = New("Frame", {
        BackgroundColor3 = "ChatBottomBarColor",
        BorderSizePixel = 0,
        Size = UDim2.new(1, 0, 0, Library.CornerRadius),
        ZIndex = 501,
        Parent = InputBar,
    })
    GlassRole(InputBarPatch, "Clear")
    if Library.CreateRoundedPanel then
        GlassRole(InputBar, "Clear")
        Library:CreateRoundedPanel(InputBar, {
            Color = "ChatBottomBarColor",
            Role = "Card",
            Corners = { BottomLeft = true, BottomRight = true },
            Radius = Library.CornerRadius,
            Static = true,
            ZIndex = 1,
        })
    end

    local ReplyBanner = New("Frame", {
        BackgroundColor3 = Color3.fromRGB(35, 37, 42),
        Position = UDim2.new(0, 8, 0, 4),
        Size = UDim2.new(1, -38, 0, 22),
        Visible = false,
        ZIndex = 502,
        Parent = InputBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = ReplyBanner })
    New("UIStroke", { Color = Color3.fromRGB(88, 101, 242), Parent = ReplyBanner })

    local ReplyBannerText = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.new(0, 8, 0, 0),
        Size = UDim2.new(1, -32, 1, 0),
        Text = "Replying to user",
        TextColor3 = Color3.fromRGB(220, 220, 220),
        TextSize = 12,
        TextTruncate = Enum.TextTruncate.AtEnd,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 503,
        Parent = ReplyBanner,
    })
    local ReplyCancelBtn = New("TextButton", {
        AnchorPoint = Vector2.new(1, 0.5),
        BackgroundColor3 = Color3.fromRGB(50, 52, 58),
        Position = UDim2.new(1, -4, 0.5, 0),
        Size = UDim2.fromOffset(16, 16),
        Text = "X",
        TextColor3 = Color3.fromRGB(255, 255, 255),
        TextSize = 11,
        ZIndex = 504,
        Parent = ReplyBanner,
    })
    New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = ReplyCancelBtn })

    local ChatInput = New("TextBox", {
        AnchorPoint = Vector2.new(0, 0),
        BackgroundColor3 = "BackgroundColor",
        ClearTextOnFocus = false,
        PlaceholderText = "Send a message...",
        PlaceholderColor3 = "ChatTextColor",
        Position = UDim2.new(0, 8, 0, 8),
        Size = UDim2.new(1, -74, 0, 28),
        Text = "",
        TextColor3 = "ChatTextColor",
        TextSize = 14,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 502,
        Parent = InputBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = ChatInput })
    New("UIStroke", { Color = "OutlineColor", Parent = ChatInput })
    New("UIPadding", { PaddingLeft = UDim.new(0, 8), PaddingRight = UDim.new(0, 8), Parent = ChatInput })

    local SendBtn = New("TextButton", {
        AnchorPoint = Vector2.new(1, 0),
        BackgroundColor3 = "AccentColor",
        Position = UDim2.new(1, -30, 0, 8),
        Size = UDim2.fromOffset(40, 28),
        Text = "Send",
        TextColor3 = "FontColor",
        TextSize = 13,
        ZIndex = 502,
        Parent = InputBar,
    })
    New("UICorner", { CornerRadius = UDim.new(0, Library.CornerRadius / 2), Parent = SendBtn })

    -- Discord-style Mention Auto-complete Menu
    local MentionMenu = New("Frame", {
        AnchorPoint = Vector2.new(0, 1),
        BackgroundColor3 = Color3.fromRGB(43, 45, 49),
        Position = UDim2.new(0, 8, 1, -50),
        Size = UDim2.new(1, -16, 0, 150),
        Visible = false,
        ZIndex = 550,
        Parent = ChatGui,
    })
    New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = MentionMenu })
    New("UIStroke", { Color = Color3.fromRGB(30, 31, 34), Thickness = 1, Parent = MentionMenu })

    local MentionMenuHeader = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.new(0, 10, 0, 0),
        Size = UDim2.new(1, -10, 0, 24),
        Text = "MEMBERS",
        TextColor3 = Color3.fromRGB(150, 150, 150),
        TextSize = 11,
        Font = Enum.Font.GothamBold,
        TextXAlignment = Enum.TextXAlignment.Left,
        ZIndex = 551,
        Parent = MentionMenu
    })

    local MentionScroll = New("ScrollingFrame", {
        BackgroundTransparency = 1,
        Position = UDim2.new(0, 0, 0, 24),
        Size = UDim2.new(1, 0, 1, -24),
        CanvasSize = UDim2.fromScale(0, 0),
        AutomaticCanvasSize = Enum.AutomaticSize.Y,
        ScrollBarImageColor3 = "OutlineColor",
        ScrollBarThickness = 3,
        ZIndex = 551,
        Parent = MentionMenu,
    })
    local MentionListLayout = New("UIListLayout", {
        Padding = UDim.new(0, 2),
        SortOrder = Enum.SortOrder.LayoutOrder,
        Parent = MentionScroll,
    })
    New("UIPadding", {
        PaddingBottom = UDim.new(0, 4),
        PaddingLeft = UDim.new(0, 4),
        PaddingRight = UDim.new(0, 4),
        Parent = MentionScroll,
    })

    local function PopulateMentionMenu(filterText)
        for _, child in ipairs(MentionScroll:GetChildren()) do
            if child:IsA("GuiObject") then child:Destroy() end
        end

        local matches = {}
        local filterLower = filterText:lower()

        -- Loop through users, but cap the search to prevent freezing if the table is massive
        local maxResultsToFind = 30
        for user in pairs(SeenUsers) do
            local dName = GetDisplayName(user)
            if user:lower():sub(1, #filterText) == filterLower or dName:lower():sub(1, #filterText) == filterLower then
                table.insert(matches, user)
                if #matches >= maxResultsToFind then
                    break -- Stop searching once we have enough matches to display
                end
            end
        end

        if #matches == 0 then
            MentionMenu.Visible = false
            return
        end

        table.sort(matches)

        local maxItems = math.min(#matches, 6)
        MentionMenu.Size = UDim2.new(1, -16, 0, 24 + (maxItems * 30) + 4)

        for _, user in ipairs(matches) do
            local btn = New("TextButton", {
                BackgroundColor3 = Color3.fromRGB(43, 45, 49),
                BorderSizePixel = 0,
                Size = UDim2.new(1, 0, 0, 28),
                Text = "",
                AutoButtonColor = false,
                ZIndex = 552,
                Parent = MentionScroll
            })
            New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = btn })

            local displayNameText = GetDisplayName(user)

            New("TextLabel", {
                BackgroundTransparency = 1,
                Position = UDim2.new(0, 8, 0, 0),
                Size = UDim2.new(0.5, 0, 1, 0),
                Text = displayNameText,
                TextColor3 = Color3.fromRGB(220, 220, 220),
                TextSize = 13,
                Font = Enum.Font.GothamMedium,
                TextXAlignment = Enum.TextXAlignment.Left,
                ZIndex = 553,
                Parent = btn
            })

            if displayNameText ~= user then
                New("TextLabel", {
                    BackgroundTransparency = 1,
                    Position = UDim2.new(0.5, 0, 0, 0),
                    Size = UDim2.new(0.5, -8, 1, 0),
                    Text = user,
                    TextColor3 = Color3.fromRGB(130, 130, 130),
                    TextSize = 12,
                    TextXAlignment = Enum.TextXAlignment.Right,
                    ZIndex = 553,
                    Parent = btn
                })
            end

            btn.MouseEnter:Connect(function()
                btn.BackgroundColor3 = Color3.fromRGB(53, 55, 60)
            end)
            btn.MouseLeave:Connect(function()
                btn.BackgroundColor3 = Color3.fromRGB(43, 45, 49)
            end)

            ConnectClick(btn, function()
                local text = ChatInput.Text
                local replaced = false

                if text:match(".*%s@([%w_]*)$") then
                    local reversed = text:reverse()
                    local atIndex = reversed:find("@")
                    if atIndex then
                        local actualIndex = #text - atIndex + 1
                        text = text:sub(1, actualIndex - 1) + "@" .. user .. " "
                        replaced = true
                    end
                elseif text:match("^@([%w_]*)$") then
                    text = "@" .. user .. " "
                    replaced = true
                end

                if replaced then
                    ChatInput.Text = text
                else
                    ChatInput.Text = ChatInput.Text .. user .. " "
                end

                MentionMenu.Visible = false
                ChatInput:CaptureFocus()
                ChatInput.CursorPosition = #ChatInput.Text + 1
            end)
        end

        MentionMenu.Visible = true
    end
    local function UpdateMentionState()
        if not ChatInput.TextEditable then
            MentionMenu.Visible = false
            return
        end

        local text = ChatInput.Text
        local mentionMatch = text:match(".*%s@([%w_]*)$") or text:match("^@([%w_]*)$")

        if mentionMatch then
            PopulateMentionMenu(mentionMatch)
        else
            MentionMenu.Visible = false
        end
    end

    local function IsLocallyMuted()
        return tick() < LocalMuteExpiration
    end

    local function UpdateInputLayout()
        local extraOffset = 0
        if ReplyTarget then extraOffset = extraOffset + 26 end

        if extraOffset > 0 then
            InputBar.Size = UDim2.new(1, 0, 0, 46 + extraOffset)
            ChatScroll.Size = UDim2.new(1, 0, 1, -(103 + extraOffset))
            TypingIndicatorFrame.Position = UDim2.new(0, 8, 1, -(47 + extraOffset))
            ChatInput.Position = UDim2.new(0, 8, 0, 8 + extraOffset)
            SendBtn.Position = UDim2.new(1, -30, 0, 8 + extraOffset)
            MentionMenu.Position = UDim2.new(0, 8, 1, -(50 + extraOffset))
        else
            ReplyBanner.Visible = false
            InputBar.Size = UDim2.new(1, 0, 0, 46)
            ChatScroll.Size = UDim2.new(1, 0, 1, -103)
            TypingIndicatorFrame.Position = UDim2.new(0, 8, 1, -47)
            ChatInput.Position = UDim2.new(0, 8, 0, 8)
            SendBtn.Position = UDim2.new(1, -30, 0, 8)
            MentionMenu.Position = UDim2.new(0, 8, 1, -50)
        end

        if ReplyTarget then
            ReplyBanner.Visible = true
            ReplyBanner.Position = UDim2.new(0, 8, 0, 4)
            ReplyBannerText.Text = "Replying to: " .. GetDisplayName(ReplyTarget.Username)
            ChatInput.PlaceholderText = "Message @" .. GetDisplayName(ReplyTarget.Username)
        else
            ReplyBanner.Visible = false
        end

        if IsLocallyMuted() then
            ChatInput.BackgroundColor3 = Color3.fromRGB(40, 42, 46)
            ChatInput.TextColor3 = Color3.fromRGB(120, 122, 128)
            ChatInput.TextEditable = false
            SendBtn.Active = false
            SendBtn.BackgroundColor3 = Color3.fromRGB(60, 62, 68)
            local remTime = math.max(0, LocalMuteExpiration - tick())
            ChatInput.PlaceholderText = "U are muted. Timer: " .. FormatDuration(remTime)
            SendBtn.Text = "Muted"
            MentionMenu.Visible = false
        else
            ChatInput.BackgroundColor3 = Library.Scheme.BackgroundColor or Color3.fromRGB(30, 31, 34)
            ChatInput.TextColor3 = Library.Scheme.ChatTextColor or Library.Scheme.FontColor
            ChatInput.TextEditable = true
            SendBtn.Active = true
            SendBtn.BackgroundColor3 = Library.Scheme.AccentColor

            if NicknameTarget then
                ChatInput.PlaceholderText = "Type nickname for " .. GetDisplayName(NicknameTarget) .. " here"
                SendBtn.Text = "Set"
            elseif MuteDurationTarget then
                ChatInput.PlaceholderText = "Type time. Example : 1d 1h 1m 1s"
                SendBtn.Text = "Mute"
            elseif BanTarget then
                ChatInput.PlaceholderText = "Type duration + reason. Example: 1d Spamming"
                SendBtn.Text = "Ban"
            else
                SendBtn.Text = "Send"
                if not ReplyTarget then
                    ChatInput.PlaceholderText = "Send a message..."
                end
            end
        end
    end

    task.spawn(function()
        while true do
            if IsLocallyMuted() then
                UpdateInputLayout()
            end
            task.wait(1)
        end
    end)

    ConnectClick(ReplyCancelBtn, function()
        ReplyTarget = nil
        UpdateInputLayout()
        for _, rData in pairs(ActiveMessageRows) do
            if rData.SetHighlight then rData.SetHighlight(false) end
        end
    end)

    local ActiveContextMenu = nil
    local function CloseContextMenu()
        if ActiveContextMenu then
            ActiveContextMenu:Destroy()
            ActiveContextMenu = nil
        end
    end

    -- Send Game Invite Request to VPS (Auto-waits for JobId)
    local function SendGameInviteToVPS(invitedUser)
        if not HttpRequest or not invitedUser then return end

        task.spawn(function()
            -- Wait up to 3 seconds for the JobId to load if it's currently empty
            local startTime = tick()
            while (not game.JobId or game.JobId == "") and (tick() - startTime < 3) do
                task.wait(0.5)
            end

            local currentJobId = game.JobId
            if not currentJobId or currentJobId == "" then
                Library:Notify({ Title = "Invite Failed", Description = "Server still loading. Try again.", Time = 2 })
                return
            end

            local success, response = pcall(function()
                return HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox",
                    Method = "POST",
                    Headers = {
                        ["Content-Type"] = "application/json",
                        ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                    },
                    Body = game:GetService("HttpService"):JSONEncode({
                        invitedUsername = invitedUser,
                        username = game:GetService("Players").LocalPlayer.Name,
                        placeid = tostring(game.PlaceId),
                        jobid = tostring(currentJobId),
                        players = #game:GetService("Players"):GetPlayers()
                    })
                })
            end)

            if success then
            else
            end
        end)
    end

    local function OpenUserContextMenu(targetUser, targetUserId)
        CloseContextMenu()

        local mousePos = game:GetService("UserInputService"):GetMouseLocation()
        local isTargetMuted = MutedUsernamesMap[targetUser:lower()] or (targetUserId and MutedUsernamesMap[tostring(targetUserId):lower()])
        local isAdminUser = IsAdmin(LocalPlayer.UserId, LocalPlayer.Name)

        -- Convert targetUserId to number if passed as a string from VPS
        local numericUserId = tonumber(targetUserId)

        -- Primary Menu Frame
        ActiveContextMenu = New("Frame", {
            BackgroundColor3 = Color3.fromRGB(18, 19, 22),
            Position = UDim2.fromOffset(mousePos.X, mousePos.Y - 36),
            Size = UDim2.fromOffset(160, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            ZIndex = 800,
            Parent = ScreenGui,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = ActiveContextMenu })
        New("UIStroke", { Color = Color3.fromRGB(45, 47, 52), Thickness = 1, Parent = ActiveContextMenu })

        New("UIListLayout", {
            SortOrder = Enum.SortOrder.LayoutOrder,
            Padding = UDim.new(0, 2),
            Parent = ActiveContextMenu,
        })
        New("UIPadding", {
            PaddingTop = UDim.new(0, 6),
            PaddingBottom = UDim.new(0, 6),
            PaddingLeft = UDim.new(0, 6),
            PaddingRight = UDim.new(0, 6),
            Parent = ActiveContextMenu,
        })

        ------------------------------------------------------------------
        -- Viewport Frame Side Menu
        ------------------------------------------------------------------
        local SidePreviewMenu = New("Frame", {
            BackgroundColor3 = Color3.fromRGB(18, 19, 22),
            Position = UDim2.new(1, 6, 0, 0),
            Size = UDim2.fromOffset(140, 210),
            ZIndex = 800,
            Parent = ActiveContextMenu,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 6), Parent = SidePreviewMenu })
        New("UIStroke", { Color = Color3.fromRGB(45, 47, 52), Thickness = 1, Parent = SidePreviewMenu })

        local ViewportContainer = New("Frame", {
            BackgroundTransparency = 1,
            Position = UDim2.fromOffset(4, 4),
            Size = UDim2.new(1, -8, 1, -32),
            ZIndex = 801,
            Parent = SidePreviewMenu,
        })

        local Viewport = New("ViewportFrame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 1, 0),
            LightColor = Color3.fromRGB(255, 255, 255),
            Ambient = Color3.fromRGB(180, 180, 180),
            ZIndex = 801,
            Parent = ViewportContainer,
        })

        -- Hide / Show Avatar Toggle Button (Minimizes Side Panel)
        local isAvatarVisible = true
        local ToggleAvatarBtn = New("TextButton", {
            BackgroundColor3 = Color3.fromRGB(28, 29, 34),
            Position = UDim2.new(0, 4, 1, -26),
            Size = UDim2.new(1, -8, 0, 22),
            AutoButtonColor = false,
            Text = "Hide Avatar",
            TextColor3 = Color3.fromRGB(185, 187, 190),
            TextSize = 11,
            ZIndex = 802,
            Parent = SidePreviewMenu,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = ToggleAvatarBtn })
        New("UIStroke", { Color = Color3.fromRGB(45, 47, 52), Thickness = 1, Parent = ToggleAvatarBtn })

        ToggleAvatarBtn.MouseEnter:Connect(function()
            ToggleAvatarBtn.BackgroundColor3 = Color3.fromRGB(88, 101, 242)
            ToggleAvatarBtn.TextColor3 = Color3.fromRGB(255, 255, 255)
        end)
        ToggleAvatarBtn.MouseLeave:Connect(function()
            ToggleAvatarBtn.BackgroundColor3 = Color3.fromRGB(28, 29, 34)
            ToggleAvatarBtn.TextColor3 = Color3.fromRGB(185, 187, 190)
        end)

        -- Using Activated avoids triggering the global "click outside menu to close" listener
        ConnectActivated(ToggleAvatarBtn, function()
            isAvatarVisible = not isAvatarVisible
            ViewportContainer.Visible = isAvatarVisible

            if isAvatarVisible then
                SidePreviewMenu.Size = UDim2.fromOffset(140, 210)
                ToggleAvatarBtn.Text = "Hide Avatar"
            else
                SidePreviewMenu.Size = UDim2.fromOffset(140, 30)
                ToggleAvatarBtn.Text = "Show Avatar"
            end
        end)

        -- WorldModel wrapper for rendering
        local WorldModel = Instance.new("WorldModel")
        WorldModel.Parent = Viewport

        -- Interactive Camera Setup
        local cameraAngle = math.pi -- Face front
        local cameraPitch = 0.3
        local cameraZoom = 5.5
        local isDragging = false
        local lastMousePos = Vector2.zero

        local vpCam = Instance.new("Camera")
        Viewport.CurrentCamera = vpCam
        vpCam.Parent = Viewport

        local function UpdateCameraPosition(targetRoot)
            if not targetRoot then return end

            local rootCFrame = targetRoot.CFrame
            local focusPosition = targetRoot.Position + Vector3.new(0, 0.5, 0)

            local horizontalOffset = Vector3.new(
                math.sin(cameraAngle) * math.cos(cameraPitch) * cameraZoom,
                math.sin(cameraPitch) * cameraZoom,
                math.cos(cameraAngle) * math.cos(cameraPitch) * cameraZoom
            )

            local cameraPos = focusPosition + rootCFrame:VectorToWorldSpace(horizontalOffset)
            vpCam.CFrame = CFrame.new(cameraPos, focusPosition)
        end

        -- Async Avatar Loading
        task.spawn(function()
            local Players = game:GetService("Players")
            local charModel = nil
            local resolvedId = numericUserId

            -- Method 1: Workspace lookup
            local inGamePlayer = Players:FindFirstChild(targetUser)
            if inGamePlayer and inGamePlayer.Character then
                inGamePlayer.Character.Archivable = true
                charModel = inGamePlayer.Character:Clone()
            end

            -- Method 2: Fetch UserID if missing
            if not resolvedId or resolvedId <= 0 then
                pcall(function()
                    resolvedId = Players:GetUserIdFromNameAsync(targetUser)
                end)
            end

            -- Method 3: Load avatar from UserID
            if not charModel and resolvedId and resolvedId > 0 then
                pcall(function()
                    charModel = Players:CreateHumanoidModelFromUserId(tonumber(resolvedId))
                end)
            end

            if charModel and SidePreviewMenu.Parent then
                charModel.Parent = WorldModel

                local root = charModel:FindFirstChild("HumanoidRootPart")
                    or charModel:FindFirstChild("Torso")
                    or charModel:FindFirstChild("UpperTorso")
                    or charModel.PrimaryPart

                if not root then
                    root = charModel:FindFirstChildWhichIsA("BasePart")
                end

                if root then
                    UpdateCameraPosition(root)

                    -- Drag & Zoom Handling
                    Viewport.InputBegan:Connect(function(input)
                        if input.UserInputType == Enum.UserInputType.MouseButton1 or input.UserInputType == Enum.UserInputType.Touch then
                            isDragging = true
                            lastMousePos = Vector2.new(input.Position.X, input.Position.Y)
                        end
                    end)

                    game:GetService("UserInputService").InputEnded:Connect(function(input)
                        if input.UserInputType == Enum.UserInputType.MouseButton1 or input.UserInputType == Enum.UserInputType.Touch then
                            isDragging = false
                        end
                    end)

                    game:GetService("UserInputService").InputChanged:Connect(function(input)
                        if isDragging and (input.UserInputType == Enum.UserInputType.MouseMovement or input.UserInputType == Enum.UserInputType.Touch) then
                            local deltaX = input.Position.X - lastMousePos.X
                            local deltaY = input.Position.Y - lastMousePos.Y
                            lastMousePos = Vector2.new(input.Position.X, input.Position.Y)

                            cameraAngle = cameraAngle - (deltaX * 0.02)
                            cameraPitch = math.clamp(cameraPitch + (deltaY * 0.01), -1.2, 1.2)
                            UpdateCameraPosition(root)
                        elseif input.UserInputType == Enum.UserInputType.MouseWheel then
                            cameraZoom = math.clamp(cameraZoom - (input.Position.Z * 0.5), 3.0, 10.0)
                            UpdateCameraPosition(root)
                        end
                    end)
                end
            end
        end)

        ------------------------------------------------------------------
        -- Context Options List
        ------------------------------------------------------------------
        local function CreateMenuOption(text, textColor, callback)
            local btn = New("TextButton", {
                BackgroundColor3 = Color3.fromRGB(18, 19, 22),
                BackgroundTransparency = 0,
                Size = UDim2.new(1, 0, 0, 28),
                AutoButtonColor = false,
                Text = text,
                TextColor3 = textColor or Color3.fromRGB(185, 187, 190),
                TextSize = 12,
                TextXAlignment = Enum.TextXAlignment.Left,
                ZIndex = 801,
                Parent = ActiveContextMenu,
            })
            New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = btn })
            New("UIPadding", { PaddingLeft = UDim.new(0, 8), PaddingRight = UDim.new(0, 8), Parent = btn })

            btn.MouseEnter:Connect(function()
                btn.BackgroundColor3 = Color3.fromRGB(88, 101, 242)
                btn.TextColor3 = Color3.fromRGB(255, 255, 255)
            end)
            btn.MouseLeave:Connect(function()
                btn.BackgroundColor3 = Color3.fromRGB(18, 19, 22)
                btn.TextColor3 = textColor or Color3.fromRGB(185, 187, 190)
            end)

            ConnectActivated(btn, function()
                CloseContextMenu()
                task.spawn(callback)
            end)
        end

        CreateMenuOption("Copy Username", nil, function()
            if setclipboard then
                setclipboard(targetUser)
                Library:Notify({ Title = "Clipboard", Description = "Copied Username: " .. targetUser, Time = 2 })
            end
        end)

        CreateMenuOption("Copy UserID", nil, function()
            if setclipboard then
                local idToCopy = tostring(numericUserId or 0)
                setclipboard(idToCopy)
                Library:Notify({ Title = "Clipboard", Description = "Copied UserID: " .. idToCopy, Time = 2 })
            end
        end)

        CreateMenuOption("Set Nickname", nil, function()
            NicknameTarget = targetUser
            MuteDurationTarget = nil
            ReplyTarget = nil
            ChatInput.Text = ""
            UpdateInputLayout()
            ChatInput:CaptureFocus()
        end)

        -- Invite User (uses MouseButton1Down to avoid race with menu-close handler)
        local inviteBtn = New("TextButton", {
            BackgroundColor3 = Color3.fromRGB(18, 19, 22),
            BackgroundTransparency = 0,
            Size = UDim2.new(1, 0, 0, 28),
            AutoButtonColor = false,
            Text = "Invite User",
            TextColor3 = Color3.fromRGB(185, 187, 190),
            TextSize = 12,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = 801,
            Parent = ActiveContextMenu,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = inviteBtn })
        New("UIPadding", { PaddingLeft = UDim.new(0, 8), PaddingRight = UDim.new(0, 8), Parent = inviteBtn })

        inviteBtn.MouseEnter:Connect(function()
            inviteBtn.BackgroundColor3 = Color3.fromRGB(88, 101, 242)
            inviteBtn.TextColor3 = Color3.fromRGB(255, 255, 255)
        end)
        inviteBtn.MouseLeave:Connect(function()
            inviteBtn.BackgroundColor3 = Color3.fromRGB(18, 19, 22)
            inviteBtn.TextColor3 = Color3.fromRGB(185, 187, 190)
        end)

        inviteBtn.MouseButton1Down:Connect(function()
            CloseContextMenu()
            task.spawn(function()
                local Players = game:GetService("Players")
                if #Players:GetPlayers() >= Players.MaxPlayers then
                    pcall(function()
                        Library:Notify({
                            Title = "Invite Failed",
                            Description = "Reason: Server Full try again.",
                            Time = 3
                        })
                    end)
                    return
                end
                SendGameInviteToVPS(targetUser)
            end)
        end)

        if isAdminUser then
            if isTargetMuted then
                CreateMenuOption("Unmute User", Color3.fromRGB(255, 60, 60), function()
                    local commandText = ",unmute " .. targetUser
                    local timestamp = os.date("!%Y-%m-%dT%H:%M:%SZ")
                    local resolvedUserId = numericUserId

                    if not resolvedUserId then
                        pcall(function()
                            resolvedUserId = game:GetService("Players"):GetUserIdFromNameAsync(targetUser)
                        end)
                    end

                    MutedUsernamesMap[targetUser:lower()] = nil
                    if resolvedUserId then MutedUsernamesMap[tostring(resolvedUserId):lower()] = nil end
                    for _, rowData in pairs(ActiveMessageRows) do
                        if rowData.RefreshName then rowData.RefreshName() end
                    end

                    local payload = {
                        Username = LocalPlayer.Name,
                        UserId = tostring(LocalPlayer.UserId),
                        Roles = {"user"},
                        Message = commandText,
                        MessageId = "cmd_" .. math.random(100000, 999999),
                        Time = timestamp,
                        MuteUser = targetUser,
                        MuteDuration = "unmute",
                        MuteUserId = tostring(resolvedUserId or 0)
                    }

                    if HttpRequest then
                        pcall(function()
                            HttpRequest({
                                Url = "http://167.99.144.89:8081/chatbox",
                                Method = "POST",
                                Headers = {
                                    ["Content-Type"] = "application/json",
                                    ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                                },
                                Body = game:GetService("HttpService"):JSONEncode(payload),
                            })
                        end)
                    end
                    Window.ChatAddMessage("System", "Successfully executed: " .. commandText, true)
                end)
            else
                CreateMenuOption("Mute User", Color3.fromRGB(255, 60, 60), function()
                    MuteDurationTarget = targetUser
                    BanTarget = nil
                    NicknameTarget = nil
                    ReplyTarget = nil
                    ChatInput.Text = ""
                    UpdateInputLayout()
                    ChatInput:CaptureFocus()
                end)

                CreateMenuOption("Ban User", Color3.fromRGB(255, 60, 60), function()
                    BanTarget = targetUser
                    MuteDurationTarget = nil
                    NicknameTarget = nil
                    ReplyTarget = nil
                    ChatInput.Text = ""
                    UpdateInputLayout()
                    ChatInput:CaptureFocus()
                end)
            end
        end
    end
    game:GetService("UserInputService").InputBegan:Connect(function(input)
        if input.UserInputType == Enum.UserInputType.MouseButton1
            or input.UserInputType == Enum.UserInputType.MouseButton2
            or input.UserInputType == Enum.UserInputType.Touch then
            if ActiveContextMenu then
                local p = Vector2.new(input.Position.X, input.Position.Y)
                local absPos = ActiveContextMenu.AbsolutePosition
                local absSize = ActiveContextMenu.AbsoluteSize
                if not (p.X >= absPos.X and p.X <= absPos.X + absSize.X and p.Y >= absPos.Y and p.Y <= absPos.Y + absSize.Y) then
                    CloseContextMenu()
                end
            end
        end
    end)

    local ChatResizeBtn = New("TextButton", {
        AnchorPoint = Vector2.new(1, 1),
        BackgroundTransparency = 1,
        Position = UDim2.fromScale(1, 1),
        Size = isMobile and UDim2.fromOffset(36, 36) or UDim2.fromOffset(24, 24), -- bigger touch target on phones
        Text = "",
        ZIndex = ChatGui.ZIndex + 1,
        Parent = ChatGui,
    })
    if ResizeIcon then
        New("ImageLabel", {
            BackgroundTransparency = 1,
            Image = ResizeIcon.Url,
            ImageColor3 = "OutlineColor",
            ImageRectOffset = ResizeIcon.ImageRectOffset,
            ImageRectSize = ResizeIcon.ImageRectSize,
            Size = UDim2.fromScale(1, 1),
            ZIndex = ChatGui.ZIndex + 2,
            Parent = ChatResizeBtn,
        })
    end
    Library:MakeResizable(ChatGui, ChatResizeBtn, function()
        UpdateInputLayout()
    end)

    Library:MakeDraggable(ChatGui, ChatTitleBar, true)

    local ProcessedSignatures = {}
    local ProcessedPings = {}

    local function GetUniqueMessageId()
        return tostring(math.random(100000, 999999))
    end

    local function SendToEndpoint(username, message, messageId, replyData, reactions, targetPingUser, deleteMessageId, isTypingState)
        if not HttpRequest then return end
        local timestamp = os.date("!%Y-%m-%dT%H:%M:%SZ")
        local data = {
            Username = username,
            UserId = tostring(LocalPlayer.UserId),
            Roles = {"user"},
            Message = message,
            MessageId = messageId,
            Time = timestamp,
            Reactions = reactions or {},
            PingUser = targetPingUser,
            DeleteId = deleteMessageId,
            IsTyping = isTypingState
        }
        if replyData then
            data.ReplyToId = replyData.Id
            data.ReplyToUser = replyData.Username
            data.ReplyToText = replyData.Text
        end

        local body = game:GetService("HttpService"):JSONEncode(data)
        task.spawn(function()
            pcall(function()
                HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox",
                    Method = "POST",
                    Headers = {
                        ["Content-Type"] = "application/json",
                        ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                    },
                    Body = body,
                })
            end)
        end)
    end

    local LastTypingSent = 0
    local WasTyping = false
    ChatInput:GetPropertyChangedSignal("Text"):Connect(function()
        if IsLocallyMuted() then return end

        local hasText = #ChatInput.Text > 0
        if hasText ~= WasTyping then
            WasTyping = hasText
            LastTypingSent = tick()
            SendToEndpoint(LocalPlayer.Name, "", nil, nil, nil, nil, nil, hasText)
        elseif hasText and tick() - LastTypingSent > 3 then
            LastTypingSent = tick()
            SendToEndpoint(LocalPlayer.Name, "", nil, nil, nil, nil, nil, true)
        end

        UpdateMentionState()
    end)

    local LastMessageTime = 0
    local SpamCooldown = 2
    local BannedWords = {
        "sex",
        "dick",
        "pussy",
        "nigger",
        "nigga",
        "fanny",
        "nig3a",
        "nig3r",
        "loadstring",
        "https",
        "pastefy",
        "porn",
        "fuck",
        "fucking",
        "niger",
        "nga",
        "niga",
        "cock",
        "shit",
        "retard",
        "retarded",
        "/e speed",
        "/speed",
        "/",
        "/spawn"
    }
    local function ContainsBannedWord(Msg)
        if type(Msg) ~= "string" then return false end

        local Lower = Msg:lower()

        for _, Word in ipairs(BannedWords) do
            if Lower:find(Word:lower(), 1, true) then
                return true
            end
        end

        return false
    end

    local ActiveReactorMenus = {}

    game:GetService("UserInputService").InputBegan:Connect(function(input)
        if input.UserInputType == Enum.UserInputType.MouseButton1 or input.UserInputType == Enum.UserInputType.Touch then
            for menu, isOutsideFunc in pairs(ActiveReactorMenus) do
                if isOutsideFunc() then
                    menu:Destroy()
                    ActiveReactorMenus[menu] = nil
                end
            end
        end
    end)

    local function FormatDiscordTime(isoTimeStr)
        local dt

        -- Parse ISO string if it exists
        if type(isoTimeStr) == "string" and isoTimeStr ~= "" then
            dt = DateTime.fromIsoDate(isoTimeStr)
        end

        -- If missing (local message), default to right now
        if not dt then
            dt = DateTime.now()
        end

        local msgDate = os.date("*t", dt.UnixTimestamp)
        local nowDate = os.date("*t", os.time())

        local msgStart = os.time({year = msgDate.year, month = msgDate.month, day = msgDate.day})
        local nowStart = os.time({year = nowDate.year, month = nowDate.month, day = nowDate.day})
        local diffDays = math.floor(os.difftime(nowStart, msgStart) / 86400)

        local timeStr = string.format("%02d:%02d", msgDate.hour, msgDate.min)

        if diffDays == 0 then
            return "Today at " .. timeStr
        elseif diffDays == 1 then
            return "Yesterday at " .. timeStr
        else
            return string.format("%02d/%02d/%04d at %s", msgDate.day, msgDate.month, msgDate.year, timeStr)
        end
    end

    local TranslateService = game:GetService("HttpService")

    local function translateToEnglish(text)
        if not text or text == "" then return "" end

        local encodedText = TranslateService:UrlEncode(text)

        local function fetch(url)
            for attempt = 1, 2 do
                local ok, res = pcall(function()
                    if HttpRequest then
                        local r = HttpRequest({ Url = url, Method = "GET" })
                        if r and (r.StatusCode == nil or r.StatusCode == 200) then
                            return r.Body
                        end
                        return nil
                    end
                    return game:HttpGet(url)
                end)
                if ok and res then return res end
                task.wait(0.4)
            end
            return nil
        end

        -- Guess the source language from the script (only used for the MyMemory fallback)
        local function guessLang(str)
            for _, cp in utf8.codes(str, true) do
                if cp >= 0x0400 and cp <= 0x04FF then return "ru" end
                if cp >= 0x3040 and cp <= 0x30FF then return "ja" end
                if cp >= 0xAC00 and cp <= 0xD7AF then return "ko" end
                if cp >= 0x4E00 and cp <= 0x9FFF then return "zh-CN" end
                if cp >= 0x0600 and cp <= 0x06FF then return "ar" end
                if cp >= 0x0E00 and cp <= 0x0E7F then return "th" end
                if cp >= 0x0590 and cp <= 0x05FF then return "he" end
            end
            return nil
        end

        -- API 1: Google Translate (auto-detect, any language)
        local googleUrl = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=en&dt=t&q=" .. encodedText
        local body = fetch(googleUrl)
        if body then
            local ok, data = pcall(function() return TranslateService:JSONDecode(body) end)
            if ok and type(data) == "table" and type(data[1]) == "table" then
                local out = {}
                for _, seg in ipairs(data[1]) do
                    if type(seg) == "table" and type(seg[1]) == "string" then
                        table.insert(out, seg[1])
                    end
                end
                if #out > 0 then return table.concat(out) end
            end
        end

        -- API 2: second Google endpoint (different rate limit)
        local googleUrl2 = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=auto&tl=en&q=" .. encodedText
        local bodyB = fetch(googleUrl2)
        if bodyB then
            local ok, data = pcall(function() return TranslateService:JSONDecode(bodyB) end)
            if ok and type(data) == "table" then
                local first = data[1]
                if type(first) == "table" and type(first[1]) == "string" then
                    return first[1]
                elseif type(first) == "string" then
                    return first
                end
            end
        end

        -- API 3: MyMemory (needs a real source language, so only if we can guess one)
        local lang = guessLang(text)
        if lang then
            local myMemoryUrl = "https://api.mymemory.translated.net/get?q=" .. encodedText .. "&langpair=" .. lang .. "|en"
            local body2 = fetch(myMemoryUrl)
            if body2 then
                local ok, data = pcall(function() return TranslateService:JSONDecode(body2) end)
                if ok and data and data.responseData and type(data.responseData.translatedText) == "string" then
                    local t = data.responseData.translatedText
                    if not t:upper():find("PLEASE SELECT") and not t:upper():find("INVALID") then
                        return t
                    end
                end
            end
        end

        return text -- final fallback: show the original
    end

    local MsgIndex = 0
    local function AddMessage(sender, text, isSystem, senderUserId, messageId, replyData, reactions, customSignature, msgTime)

        -- Never render messages containing a banned word.
        -- This also catches messages that existed before the word was added.
        if not isSystem and ContainsBannedWord(text) then
            return nil
        end

        local msgIdStr = messageId or tostring(math.random(1000,9999))

        if ActiveMessageRows[msgIdStr] then
            if ActiveMessageRows[msgIdStr].UpdateReactions then
                ActiveMessageRows[msgIdStr].UpdateReactions(reactions)
            end
            if ActiveMessageRows[msgIdStr].RefreshName then
                ActiveMessageRows[msgIdStr].RefreshName()
            end
            return
        end

        local signature = customSignature or (tostring(sender) .. "|" .. tostring(text) .. "|" .. msgIdStr)
        if ProcessedSignatures[signature] then return end
        ProcessedSignatures[signature] = true

        MsgIndex = MsgIndex + 1

        local Row = New("Frame", {
            BackgroundColor3 = Color3.fromRGB(47, 49, 54),
            BackgroundTransparency = 1,
            BorderSizePixel = 0,
            LayoutOrder = MsgIndex,
            Size = UDim2.new(1, 0, 0, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            ZIndex = 502,
            Parent = ChatScroll,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = Row })
        New("UIPadding", { PaddingBottom = UDim.new(0, 4), PaddingLeft = UDim.new(0, 6), PaddingRight = UDim.new(0, 6), PaddingTop = UDim.new(0, 4), Parent = Row })

        local btnWidth = isMobile and 44 or 28
        local barHeight = isMobile and 36 or 24
        local barWidth = btnWidth * 4

        local ActionBar = New("Frame", {
            AnchorPoint = Vector2.new(1, 0),
            BackgroundColor3 = Color3.fromRGB(45, 47, 52),
            Position = UDim2.new(1, -4, 0, -6),
            Size = UDim2.fromOffset(barWidth, barHeight),
            Visible = false,
            ZIndex = 510,
            Parent = Row,
        })
        New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = ActionBar })
        New("UIStroke", { Color = "OutlineColor", Parent = ActionBar })

        local ReplyBtn = New("TextButton", {
            BackgroundTransparency = 1,
            Size = UDim2.new(0, btnWidth, 1, 0),
            Text = "↩",
            TextColor3 = Color3.fromRGB(200, 200, 200),
            TextSize = isMobile and 16 or 13,
            ZIndex = 511,
            Parent = ActionBar,
        })

        local HeartBtn = New("TextButton", {
            BackgroundTransparency = 1,
            Position = UDim2.new(0, btnWidth, 0, 0),
            Size = UDim2.new(0, btnWidth, 1, 0),
            Text = "❤️",
            TextColor3 = Color3.fromRGB(200, 200, 200),
            TextSize = isMobile and 14 or 11,
            ZIndex = 511,
            Parent = ActionBar,
        })

        local BinBtn = New("TextButton", {
            BackgroundTransparency = 1,
            Position = UDim2.new(0, btnWidth * 2, 0, 0),
            Size = UDim2.new(0, btnWidth, 1, 0),
            Text = "🗑️",
            TextColor3 = Color3.fromRGB(200, 200, 200),
            TextSize = isMobile and 14 or 11,
            ZIndex = 511,
            Parent = ActionBar,
        })

        local TranslateBtn = New("TextButton", {
            BackgroundTransparency = 1,
            Position = UDim2.new(0, btnWidth * 3, 0, 0),
            Size = UDim2.new(0, btnWidth, 1, 0),
            Text = "📻",
            TextColor3 = Color3.fromRGB(200, 200, 200),
            TextSize = isMobile and 14 or 11,
            ZIndex = 511,
            Parent = ActionBar,
        })

        local BinProgressGui = New("Frame", {
            BackgroundTransparency = 1,
            Position = UDim2.new(0, btnWidth * 2, 0, 0),
            Size = UDim2.fromOffset(btnWidth, barHeight),
            Visible = false,
            ZIndex = 515,
            Parent = ActionBar,
        })
        New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = BinProgressGui })

        local BinProgressStroke = New("UIStroke", { Color = Color3.fromRGB(255, 60, 60), Thickness = 2.5, Parent = BinProgressGui })
        local BinProgressGradient = New("UIGradient", {
            Transparency = NumberSequence.new({
                NumberSequenceKeypoint.new(0, 0),
                NumberSequenceKeypoint.new(0.25, 0),
                NumberSequenceKeypoint.new(0.251, 1),
                NumberSequenceKeypoint.new(1, 1)
            }),
            Rotation = 0,
            Parent = BinProgressStroke,
        })

        local currentRowReactions = reactions or {}

        local MessageContentWrapper = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            ZIndex = 503,
            Parent = Row,
        })

        local ReplyHighlightBar = New("Frame", {
            BackgroundColor3 = Color3.fromRGB(88, 101, 242),
            BorderSizePixel = 0,
            Position = UDim2.new(0, -6, 0, 0),
            Size = UDim2.new(0, 3, 1, 0),
            Visible = false,
            ZIndex = 506,
            Parent = MessageContentWrapper,
        })
        New("UICorner", { CornerRadius = UDim.new(1, 0), Parent = ReplyHighlightBar })

        local function SetRowHighlight(state)
            ReplyHighlightBar.Visible = state
            if state then
                Row.BackgroundColor3 = Color3.fromRGB(53, 56, 63)
                Row.BackgroundTransparency = 0.5
            else
                Row.BackgroundColor3 = Color3.fromRGB(47, 49, 54)
                Row.BackgroundTransparency = 1
            end
        end

        ConnectClick(ReplyBtn, function()
            for _, rData in pairs(ActiveMessageRows) do
                if rData.SetHighlight then rData.SetHighlight(false) end
            end
            SetRowHighlight(true)

            ReplyTarget = { Id = msgIdStr, Username = sender, Text = text }
            UpdateInputLayout()
            ChatInput:CaptureFocus()
        end)

        local activePickerMenu = nil
        local function OnHeartActivated()
            if activePickerMenu then
                ActiveReactorMenus[activePickerMenu] = nil
                activePickerMenu:Destroy()
                activePickerMenu = nil
                return
            end

            local menuOpenedTick = tick()
            activePickerMenu = New("ScrollingFrame", {
                BackgroundColor3 = Color3.fromRGB(35, 37, 42),
                Position = UDim2.fromOffset(
                    ChatGui.AbsolutePosition.X + ChatGui.AbsoluteSize.X + 8,
                    ChatGui.AbsolutePosition.Y
                ),
                Size = UDim2.fromOffset(240, 300),

                CanvasSize = UDim2.fromOffset(0, 0),
                AutomaticCanvasSize = Enum.AutomaticSize.Y,
                ScrollBarThickness = 6,
                ScrollingDirection = Enum.ScrollingDirection.Y,

                ZIndex = 600,
                Parent = ScreenGui,
            })

            New("UICorner", {
                CornerRadius = UDim.new(0, 6),
                Parent = activePickerMenu
            })

            New("UIStroke", {
                Color = Color3.fromRGB(88, 101, 242),
                Parent = activePickerMenu
            })

            New("UIGridLayout", {
                CellSize = UDim2.fromOffset(38, 38),
                CellPadding = UDim2.fromOffset(4, 4),
                HorizontalAlignment = Enum.HorizontalAlignment.Center,
                SortOrder = Enum.SortOrder.LayoutOrder,
                Parent = activePickerMenu
            })

            New("UIPadding", {
                PaddingTop = UDim.new(0, 5),
                PaddingBottom = UDim.new(0, 5),
                PaddingLeft = UDim.new(0, 5),
                PaddingRight = UDim.new(0, 5),
                Parent = activePickerMenu
            })

            local availableEmojis = {
                "👍", "👎", "❤️", "🧡", "💛", "💚", "💙", "💜", "🖤", "🤍", "🤎", "💔",
                "😀", "😃", "😄", "😁", "😆", "😅", "😂", "🤣", "😊", "😇", "🙂", "🙃",
                "😉", "😌", "😍", "🥰", "😘", "😗", "😙", "😚", "😋", "😛", "😝", "😜",
                "🤪", "🤨", "🧐", "🤓", "😎", "🤩", "🥳", "😏", "😒", "😞", "😔", "😟",
                "😕", "🙁", "☹️", "😣", "😖", "😫", "😩", "🥺", "😢", "😭", "😤", "😠",
                "😡", "🤬", "🤯", "😳", "🥵", "🥶", "😱", "😨", "😰", "😥", "😓", "🤗",
                "🤔", "🫡", "🤭", "🤫", "🤥", "😶", "😐", "😑", "😬", "🙄", "😯", "😦",
                "😧", "😮", "😲", "🥱", "😴", "🤤", "😪", "😵", "🤐", "🥴", "🤢", "🤮",
                "🤧", "😷", "🤒", "🤕",
                "👋", "🤚", "🖐️", "✋", "🖖", "👌", "🤌", "🤏", "✌️", "🤞", "🫰", "🤟",
                "🤘", "🤙", "👈", "👉", "👆", "👇", "☝️", "✊", "👊", "🤛", "🤜", "👏",
                "🙌", "👐", "🤲", "🙏", "💪",
                "🔥", "💯", "⭐", "🌟", "✨", "💥", "🎉", "🎊", "💎", "👑", "🏆", "🎯",
                "🚀", "💫", "⚡", "☀️", "🌙", "🌈",
                "🍕", "🍔", "🍟", "🌭", "🍿", "🍩", "🍪", "🍰", "🎂", "🍺", "☕", "❤️‍🔥"
            }
            for _, emoji in ipairs(availableEmojis) do
                local emojiBtn = New("TextButton", {
                    BackgroundTransparency = 1,
                    Size = UDim2.fromOffset(isMobile and 26 or 20, isMobile and 26 or 20),
                    Text = emoji,
                    TextSize = isMobile and 16 or 13,
                    ZIndex = 601,
                    Parent = activePickerMenu,
                })

                local function OnEmojiActivated()
                    local currentRx = {}
                    for e, list in pairs(currentRowReactions) do
                        currentRx[e] = {}
                        for _, u in ipairs(list) do table.insert(currentRx[e], u) end
                    end

                    if not currentRx[emoji] then currentRx[emoji] = {} end
                    local foundIndex = nil
                    for i, user in ipairs(currentRx[emoji]) do
                        if user == LocalPlayer.Name then foundIndex = i; break end
                    end

                    if foundIndex then
                        table.remove(currentRx[emoji], foundIndex)
                        if #currentRx[emoji] == 0 then currentRx[emoji] = nil end
                    else
                        table.insert(currentRx[emoji], LocalPlayer.Name)
                    end

                    currentRowReactions = currentRx
                    if activePickerMenu then
                        ActiveReactorMenus[activePickerMenu] = nil
                        activePickerMenu:Destroy()
                        activePickerMenu = nil
                    end
                    SendToEndpoint(sender, text, msgIdStr, replyData, currentRx, nil)
                end

                emojiBtn.MouseButton1Down:Connect(OnEmojiActivated)
                emojiBtn.InputEnded:Connect(function(input)
                    if input.UserInputType == Enum.UserInputType.Touch then
                        OnEmojiActivated()
                    end
                end)
            end

            -- Make picker bigger on mobile
            if isMobile then
                activePickerMenu.Size = UDim2.fromOffset(180, 44)
            end

            ActiveReactorMenus[activePickerMenu] = function()
                if tick() - menuOpenedTick < 0.5 then return false end
                if not activePickerMenu or not activePickerMenu.Parent then return true end
                if isMobile then return false end
                local mousePos = game:GetService("UserInputService"):GetMouseLocation()
                local absPos = activePickerMenu.AbsolutePosition
                local absSize = activePickerMenu.AbsoluteSize
                local heartPos = HeartBtn.AbsolutePosition
                local heartSize = HeartBtn.AbsoluteSize
                return not ((mousePos.X >= absPos.X and mousePos.X <= absPos.X + absSize.X and mousePos.Y >= absPos.Y and mousePos.Y <= absPos.Y + absSize.Y) or (mousePos.X >= heartPos.X and mousePos.X <= heartPos.X + heartSize.X and mousePos.Y >= heartPos.Y and mousePos.Y <= heartPos.Y + heartSize.Y))
            end
        end

        ConnectClick(HeartBtn, OnHeartActivated)
        local isHoldingDelete = false
        BinBtn.MouseButton1Down:Connect(function()
            isHoldingDelete = true
            BinProgressGui.Visible = true
            BinProgressGradient.Rotation = 0

            local startTime = tick()
            task.spawn(function()
                while isHoldingDelete do
                    local elapsed = tick() - startTime
                    local progress = math.clamp(elapsed / 2.0, 0, 1)
                    BinProgressGradient.Rotation = progress * 360

                    if elapsed >= 2.0 then
                        ActiveMessageRows[msgIdStr] = nil
                        Row:Destroy()
                        SendToEndpoint(sender, text, msgIdStr, replyData, nil, nil, msgIdStr)
                        break
                    end
                    task.wait(0.016)
                end
            end)
        end)

        local function CancelDeleteHold()
            if isHoldingDelete then
                isHoldingDelete = false
                BinProgressGui.Visible = false
            end
        end

        BinBtn.MouseButton1Up:Connect(CancelDeleteHold)
        BinBtn.MouseLeave:Connect(CancelDeleteHold)

        -- Must be declared before the button handlers below so they share this local
        local touchStartedOnButton = false
        ReplyBtn.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                touchStartedOnButton = true
            end
        end)
        HeartBtn.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                touchStartedOnButton = true
                OnHeartActivated()
            end
        end)
        BinBtn.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                touchStartedOnButton = true
            end
        end)

        Row.MouseEnter:Connect(function()
            if not isSystem then ActionBar.Visible = true end
        end)
        Row.MouseLeave:Connect(function()
            ActionBar.Visible = false
            CancelDeleteHold()
        end)

        -- Mobile: tap row to toggle action bar (fires on finger LIFT, not press)
        local actionBarShown = false
        local rowTouchStart = nil
        Row.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch and not isSystem then
                rowTouchStart = tick()
            end
        end)
        Row.InputEnded:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch and not isSystem then
                if touchStartedOnButton then
                    touchStartedOnButton = false
                    return
                end
                -- Don't toggle the action bar if the emoji picker is currently open
                if activePickerMenu then return end
                local elapsed = rowTouchStart and (tick() - rowTouchStart) or 999
                if elapsed < 0.1 then
                    if actionBarShown then
                        actionBarShown = false
                        ActionBar.Visible = false
                    else
                        for _, rowData in pairs(ActiveMessageRows) do
                            if rowData.HideActionBar then rowData.HideActionBar() end
                        end
                        actionBarShown = true
                        ActionBar.Visible = true
                    end
                end
            end
        end)

        local ContentLayout = New("Frame", {
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 0),
            AutomaticSize = Enum.AutomaticSize.Y,
            ZIndex = 503,
            Parent = MessageContentWrapper,
        })
        New("UIListLayout", { FillDirection = Enum.FillDirection.Vertical, Padding = UDim.new(0, 2), Parent = ContentLayout })

        local ReplyTextLabel = nil
        if replyData and replyData.Username and replyData.Text then
            ReplyTextLabel = New("TextLabel", {
                AutomaticSize = Enum.AutomaticSize.Y,
                BackgroundTransparency = 1,
                Size = UDim2.new(1, 0, 0, 0),
                Text = "┌ ↩ " .. GetDisplayName(replyData.Username) .. ": " .. replyData.Text,
                TextColor3 = Color3.fromRGB(150, 150, 150),
                TextSize = 12,
                TextTruncate = Enum.TextTruncate.AtEnd,
                TextXAlignment = Enum.TextXAlignment.Left,
                ZIndex = 504,
                Parent = ContentLayout,
            })
        end

        local function GetNameColor()
            if isSystem then return Color3.fromRGB(255, 100, 100)
            elseif MutedUsernamesMap[sender:lower()] then return Color3.fromRGB(139, 0, 0)
            elseif sender == LocalPlayer.Name then return Library.Scheme.AccentColor
            else return Color3.fromRGB(255, 90, 90) end
        end

        local function FormatDisplayName()
            local nick = GetDisplayName(sender)
            if not isSystem and IsAdmin(senderUserId, sender) then return nick .. " 👑" end
            return nick
        end

        local HeaderContainer = New("Frame", {
            BackgroundTransparency = 1,
            AutomaticSize = Enum.AutomaticSize.XY,
            Size = UDim2.new(1, 0, 0, 0),
            ZIndex = 504,
            Parent = ContentLayout,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            SortOrder = Enum.SortOrder.LayoutOrder,
            Padding = UDim.new(0, 6),
            VerticalAlignment = Enum.VerticalAlignment.Bottom,
            Parent = HeaderContainer,
        })

        local NameBtn = New("TextButton", {
            AutomaticSize = Enum.AutomaticSize.XY,
            BackgroundTransparency = 1,
            Text = FormatDisplayName(),
            TextColor3 = GetNameColor(),
            TextSize = 13,
            TextXAlignment = Enum.TextXAlignment.Left,
            LayoutOrder = 1,
            ZIndex = 504,
            Parent = HeaderContainer,
        })

        local TimeText = FormatDiscordTime(msgTime)
        if TimeText ~= "" then
            New("TextLabel", {
                AutomaticSize = Enum.AutomaticSize.XY,
                BackgroundTransparency = 1,
                Text = TimeText,
                TextColor3 = Color3.fromRGB(150, 150, 150),
                TextSize = 11,
                TextXAlignment = Enum.TextXAlignment.Left,
                LayoutOrder = 2,
                ZIndex = 504,
                Parent = HeaderContainer,
            })
        end

        NameBtn.MouseButton2Click:Connect(function()
            if not isSystem then OpenUserContextMenu(sender, senderUserId) end
        end)

        -- PC: right click name for context menu
        -- Mobile: long press NAME for context menu, tap ROW to toggle action bar

        local holdThread = nil
        local holdStarted = false
        local holdStartPos = nil

        NameBtn.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                holdStarted = true
                holdStartPos = Vector2.new(input.Position.X, input.Position.Y)
                holdThread = task.delay(1, function()
                    if holdStarted then
                        holdStarted = false
                        holdThread = nil
                        if not isSystem then
                            OpenUserContextMenu(sender, senderUserId)
                        end
                    end
                end)
            end
        end)

        NameBtn.InputEnded:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                holdStarted = false
                if holdThread then
                    task.cancel(holdThread)
                    holdThread = nil
                end
            end
        end)

        NameBtn.InputChanged:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch and holdStartPos then
                local dx = math.abs(input.Position.X - holdStartPos.X)
                local dy = math.abs(input.Position.Y - holdStartPos.Y)
                if dx > 10 or dy > 10 then
                    holdStarted = false
                    if holdThread then
                        task.cancel(holdThread)
                        holdThread = nil
                    end
                end
            end
        end)
        local MsgBodyLabel = New("TextLabel", {
            AutomaticSize = Enum.AutomaticSize.Y,
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 0),
            Text = text,
            TextColor3 = isSystem and Color3.fromRGB(255, 150, 150) or Library.Scheme.FontColor,
            TextSize = ChatSettings.ChatTextSize,
            TextWrapped = true,
            TextXAlignment = Enum.TextXAlignment.Left,
            ZIndex = 504,
            Parent = ContentLayout,
        })
        table.insert(MessageBodyLabels, MsgBodyLabel)
        -- 📻 Translate (local only, only changes YOUR screen)
        local originalText = text
        local translatedText = nil
        local showingTranslation = false
        local isTranslating = false

        ConnectClick(TranslateBtn, function()
            if isTranslating then return end

            -- Toggle back to the original
            if showingTranslation then
                showingTranslation = false
                MsgBodyLabel.Text = originalText
                TranslateBtn.TextColor3 = Color3.fromRGB(200, 200, 200)
                return
            end

            -- Use the cached translation if we already have it
            if translatedText then
                showingTranslation = true
                MsgBodyLabel.Text = translatedText
                TranslateBtn.TextColor3 = Color3.fromRGB(88, 101, 242)
                return
            end

            isTranslating = true
            MsgBodyLabel.Text = "Translating..."
            task.spawn(function()
                local result = translateToEnglish(originalText)
                translatedText = result
                isTranslating = false
                if MsgBodyLabel and MsgBodyLabel.Parent then
                    showingTranslation = true
                    MsgBodyLabel.Text = translatedText
                    TranslateBtn.TextColor3 = Color3.fromRGB(88, 101, 242)
                end
            end)
        end)

        -- Mobile: stop the row tap handler from toggling the bar when you press this button
        TranslateBtn.InputBegan:Connect(function(input)
            if input.UserInputType == Enum.UserInputType.Touch then
                touchStartedOnButton = true
            end
        end)

        local reactionContainer = New("Frame", {
            AutomaticSize = Enum.AutomaticSize.XY,
            BackgroundTransparency = 1,
            Size = UDim2.new(1, 0, 0, 0),
            ZIndex = 504,
            Parent = ContentLayout,
        })
        New("UIListLayout", {
            FillDirection = Enum.FillDirection.Horizontal,
            SortOrder = Enum.SortOrder.LayoutOrder,
            Padding = UDim.new(0, 4),
            Parent = reactionContainer,
        })

        local function RenderReactions(rxData)
            for _, child in ipairs(reactionContainer:GetChildren()) do
                if child:IsA("GuiObject") then child:Destroy() end
            end

            if not rxData then return end
            for emojiStr, userList in pairs(rxData) do
                if type(userList) == "table" and #userList > 0 then
                    local pill = New("TextButton", {
                        BackgroundColor3 = Color3.fromRGB(50, 52, 58),
                        AutoButtonColor = false,
                        Size = UDim2.fromOffset(36, 20),
                        Text = emojiStr .. " " .. #userList,
                        TextColor3 = Color3.fromRGB(200, 200, 200),
                        TextSize = 11,
                        ZIndex = 505,
                        Parent = reactionContainer,
                    })
                    New("UICorner", { CornerRadius = UDim.new(0, 4), Parent = pill })
                    New("UIStroke", { Color = Color3.fromRGB(70, 72, 78), Parent = pill })

                    pill.MouseButton1Down:Connect(function()
                        local currentRx = {}
                        for e, list in pairs(currentRowReactions) do
                            currentRx[e] = {}
                            for _, u in ipairs(list) do table.insert(currentRx[e], u) end
                        end

                        if not currentRx[emojiStr] then currentRx[emojiStr] = {} end
                        local foundIndex = nil
                        for i, user in ipairs(currentRx[emojiStr]) do
                            if user == LocalPlayer.Name then foundIndex = i; break end
                        end

                        if foundIndex then
                            table.remove(currentRx[emojiStr], foundIndex)
                            if #currentRx[emojiStr] == 0 then currentRx[emojiStr] = nil end
                        else
                            table.insert(currentRx[emojiStr], LocalPlayer.Name)
                        end

                        currentRowReactions = currentRx
                        RenderReactions(currentRx)
                        SendToEndpoint(sender, text, msgIdStr, replyData, currentRx, nil)
                    end)
                end
            end
        end

        RenderReactions(currentRowReactions)

        ActiveMessageRows[msgIdStr] = {

            Row = Row,
            Text = tostring(text),
            SetHighlight = SetRowHighlight,
            HideActionBar = function()
                actionBarShown = false
                ActionBar.Visible = false
            end,
            UpdateReactions = function(newRx)
                currentRowReactions = newRx or {}
                RenderReactions(currentRowReactions)
            end,
            RefreshName = function()
                NameBtn.Text = FormatDisplayName()
                NameBtn.TextColor3 = GetNameColor()
            end
        }

        task.defer(function()
            ChatScroll.CanvasPosition = Vector2.new(0, ChatList.AbsoluteContentSize.Y)
        end)
        return Row
    end

    local function SendMessage()
        if IsLocallyMuted() then return end

        if NicknameTarget then
            local newNick = ChatInput.Text:gsub("^%s*(.-)%s*$", "%1")
            if newNick ~= "" then CustomNicknames[NicknameTarget] = newNick
            else CustomNicknames[NicknameTarget] = nil end
            SaveNicknames()

            for _, rowData in pairs(ActiveMessageRows) do
                if rowData.RefreshName then rowData.RefreshName() end
            end

            NicknameTarget = nil
            ChatInput.Text = ""
            UpdateInputLayout()
            return
        end

        if MuteDurationTarget then
            local duration = ChatInput.Text:gsub("^%s*(.-)%s*$", "%1")
            if duration == "" then duration = "1h" end

            local commandText = ",mute " .. MuteDurationTarget .. " " .. duration
            if IsAdmin(LocalPlayer.UserId, LocalPlayer.Name) then
                local success, targetUserId = pcall(function() return game:GetService("Players"):GetUserIdFromNameAsync(MuteDurationTarget) end)
                local timestamp = os.date("!%Y-%m-%dT%H:%M:%SZ")
                local payload = {
                    Username = LocalPlayer.Name,
                    UserId = tostring(LocalPlayer.UserId),
                    Roles = {"user"},
                    Message = commandText,
                    Time = timestamp,
                    MuteUser = MuteDurationTarget,
                    MuteDuration = duration,
                    MuteUserId = tostring(success and targetUserId or 0)
                }
                if HttpRequest then
                    task.spawn(function()
                        pcall(function()
                            HttpRequest({
                                Url = "http://167.99.144.89:8081/chatbox",
                                Method = "POST",
                                Headers = { ["Content-Type"] = "application/json", ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "") },
                                Body = game:GetService("HttpService"):JSONEncode(payload),
                            })
                        end)
                    end)
                end
                AddMessage("System", "Executed command: " .. commandText, true)
            end

            MuteDurationTarget = nil
            ChatInput.Text = ""
            UpdateInputLayout()
            return
        end
        if BanTarget then
            local input = ChatInput.Text:gsub("^%s+", ""):gsub("%s+$", "")

            if input == "" then
                return
            end

            -- First word = duration, everything after = reason
            local duration, reason = input:match("^(%S+)%s+(.+)$")

            if not duration or not reason then
                return
            end

            local payload = {
                Username = LocalPlayer.Name,
                UserId = tostring(LocalPlayer.UserId),
                Roles = {"user"},
                Message = reason,
                MessageId = "ban_" .. math.random(100000, 999999),
                Time = os.time(),

                BanUsername = BanTarget,
                BanDuration = duration,
                BanReason = reason,
                BanUser = BanTarget
            }

            if HttpRequest then
                task.spawn(function()
                    pcall(function()
                        HttpRequest({
                            Url = "http://167.99.144.89:8081/chatbox",
                            Method = "POST",
                            Headers = {
                                ["Content-Type"] = "application/json",
                                ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                            },
                            Body = game:GetService("HttpService"):JSONEncode(payload)
                        })
                    end)
                end)
            else
                return
            end

            BanTarget = nil
            ChatInput.Text = ""
            UpdateInputLayout()
            return
        end
        local Msg = ChatInput.Text
        if not Msg or Msg:gsub("%s", "") == "" then return end

        if Msg:sub(1, 5) == ",mute" or Msg:sub(1, 7) == ",unmute" then
            if IsAdmin(LocalPlayer.UserId, LocalPlayer.Name) then
                local args = {}
                for word in Msg:gmatch("%S+") do table.insert(args, word) end
                local targetUsername = args[2]
                if targetUsername then
                    local success, targetUserId = pcall(function() return game:GetService("Players"):GetUserIdFromNameAsync(targetUsername) end)
                    local timestamp = os.date("!%Y-%m-%dT%H:%M:%SZ")
                    local payload = {
                        Username = LocalPlayer.Name,
                        UserId = tostring(LocalPlayer.UserId),
                        Roles = {"user"},
                        Message = Msg,
                        Time = timestamp,
                        MuteUser = targetUsername,
                        MuteDuration = Msg:sub(1, 5) == ",mute" and (args[3] or "1h") or "unmute",
                        MuteUserId = tostring(success and targetUserId or 0)
                    }
                    if HttpRequest then
                        task.spawn(function()
                            pcall(function()
                                HttpRequest({
                                    Url = "http://167.99.144.89:8081/chatbox",
                                    Method = "POST",
                                    Headers = { ["Content-Type"] = "application/json", ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "") },
                                    Body = game:GetService("HttpService"):JSONEncode(payload),
                                })
                            end)
                        end)
                    end
                    AddMessage("System", "Executed command: " .. Msg, true)
                end
                ChatInput.Text = ""
                return
            end
        end

        if #Msg > 500 then AddMessage("System", "Message too long max 500 char.", true); return end
        if tick() - LastMessageTime < SpamCooldown then AddMessage("System", "Slow down.", true); return end
        if ContainsBannedWord(Msg) then AddMessage("System", "Your message contains a blocked word.", true); return end

        LastMessageTime = tick()
        local CurrentMsg = Msg
        ChatInput.Text = ""
        MentionMenu.Visible = false

        local UniqueId = GetUniqueMessageId()
        local currentReply = ReplyTarget
        ReplyTarget = nil
        UpdateInputLayout()

        for _, rData in pairs(ActiveMessageRows) do
            if rData.SetHighlight then rData.SetHighlight(false) end
        end

        -- Parse out any @mentions to automatically trigger server pings
        local targetPingUser = nil
        for word in CurrentMsg:gmatch("%S+") do
            if word:sub(1, 1) == "@" then
                local possibleName = word:sub(2)
                if possibleName ~= "" then
                    targetPingUser = possibleName
                    break
                end
            end
        end

        AddMessage(LocalPlayer.Name, CurrentMsg, false, LocalPlayer.UserId, UniqueId, currentReply, nil)
        SendToEndpoint(LocalPlayer.Name, CurrentMsg, UniqueId, currentReply, nil, targetPingUser, nil, false)
    end

    local function FetchMessages()

        -- Remove already-rendered messages that are now banned.
        for msgId, rowData in pairs(ActiveMessageRows) do
            if rowData.Text and ContainsBannedWord(rowData.Text) then
                if rowData.Row and rowData.Row.Parent then
                    rowData.Row:Destroy()
                end

                ActiveMessageRows[msgId] = nil
            end
        end
        pcall(function()
            if HttpRequest then
                local Result = HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox",
                    Method = "GET",
                    Headers = { ["Content-Type"] = "application/json" },
                })
                if Result and Result.StatusCode == 200 and Result.Body then
                    local Success, Decoded = pcall(function() return game:GetService("HttpService"):JSONDecode(Result.Body) end)
                    if Success and type(Decoded) == "table" then

                        if Decoded.Invites then
                            if not ChatSettings.EnableInvites then
                                -- On every poll while invites are off, delete any that arrived
                                for _, inv in ipairs(Decoded.Invites) do
                                    if inv.InvitedUsername and inv.InvitedUsername:lower() == LocalPlayer.Name:lower() then
                                        local invIdStr = tostring(inv.Id)
                                        if not DeniedInviteIds[invIdStr] then
                                            DeniedInviteIds[invIdStr] = true
                                            if HttpRequest then
                                                task.spawn(function()
                                                    pcall(function()
                                                        HttpRequest({
                                                            Url = "http://167.99.144.89:8081/chatbox/invites/deleteall",
                                                            Method = "POST",
                                                            Headers = {
                                                                ["Content-Type"] = "application/json",
                                                                ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                                                            },
                                                            Body = game:GetService("HttpService"):JSONEncode({
                                                                Username = LocalPlayer.Name
                                                            })
                                                        })
                                                    end)
                                                end)
                                            end
                                        end
                                    end
                                end
                                -- Still call RenderInvites so UI stays cleared
                                RenderInvites(Decoded.Invites)
                            else
                                RenderInvites(Decoded.Invites)
                            end
                        end

                        -- FIX: Rebuild SeenUsers strictly from VPS KnownUsers data. No local server player auto-discovery.
                        local KnownUsersList = Decoded.KnownUsers or {}
                        SeenUsers = {}
                        if game:GetService("Players").LocalPlayer then
                            RegisterSeenUser(game:GetService("Players").LocalPlayer.Name)
                        end
                        for _, kUser in ipairs(KnownUsersList) do
                            RegisterSeenUser(kUser)
                        end

                        local MutedUsersList = Decoded.MutedUsers or {}
                        MutedUsernamesMap = {}
                        local wasPreviouslyMuted = IsLocallyMuted()
                        local foundLocalMute = false

                        for _, muteObj in ipairs(MutedUsersList) do
                            if muteObj.Target then MutedUsernamesMap[tostring(muteObj.Target):lower()] = true end
                            if muteObj.TargetUserId then MutedUsernamesMap[tostring(muteObj.TargetUserId):lower()] = true end

                            local isTargetMatch = (muteObj.Target and muteObj.Target:lower() == LocalPlayer.Name:lower()) or
                            (muteObj.TargetUserId and tostring(muteObj.TargetUserId) == tostring(LocalPlayer.UserId))

                            if isTargetMatch then
                                foundLocalMute = true
                                local durationSec = muteObj.RemainingSeconds or 3600
                                if not LocalMuteExpiration or math.abs((LocalMuteExpiration - tick()) - durationSec) > 5 then
                                    LocalMuteExpiration = tick() + durationSec
                                end
                            end
                        end

                        if not foundLocalMute then
                            LocalMuteExpiration = 0
                        end

                        if wasPreviouslyMuted ~= IsLocallyMuted() then
                            UpdateInputLayout()
                        end

                        -- Handle Pings polling and processing
                        local pingsList = Decoded.Pings or {}
                        local localNameLower = game:GetService("Players").LocalPlayer and game:GetService("Players").LocalPlayer.Name:lower() or ""
                        local acknowledgedPingIds = {}

                        for _, pingObj in ipairs(pingsList) do
                            if pingObj.Id and not ProcessedPings[pingObj.Id] then
                                local targetUser = pingObj.TargetUser or ""
                                if targetUser:lower() == localNameLower then
                                    ProcessedPings[pingObj.Id] = true
                                    table.insert(acknowledgedPingIds, pingObj.Id)

                                    -- Fire notification with the requested sound ID
                                    if ChatSettings.EnablePings then
                                        pcall(function()
                                            Library:Notify({
                                                Title = "Mentioned!",
                                                Description = (pingObj.Sender or "Someone") .. " mentioned you in chat.",
                                                Time = 5,
                                                SoundId = "rbxassetid://18595195017"
                                            })
                                        end)
                                    end
                                end
                            end
                        end

                        -- Acknowledge processed pings back to the VPS endpoint
                        if #acknowledgedPingIds > 0 then
                            task.spawn(function()
                                pcall(function()
                                    HttpRequest({
                                        Url = "http://167.99.144.89:8081/chatbox/pings/acknowledge",
                                        Method = "POST",
                                        Headers = {
                                            ["Content-Type"] = "application/json",
                                            ["Authorization"] = "Bearer " .. (_G.ChatboxSecretKey or "")
                                        },
                                        Body = game:GetService("HttpService"):JSONEncode({
                                            Username = game:GetService("Players").LocalPlayer.Name,
                                            PingIds = acknowledgedPingIds
                                        })
                                    })
                                end)
                            end)
                        end

                        local messageList = Decoded.Messages or Decoded
                        if type(messageList) == "table" then
                            for _, msgData in ipairs(messageList) do
                                if msgData.Username and msgData.Message then
                                    local replyData = msgData.ReplyToId and { Id = msgData.ReplyToId, Username = msgData.ReplyToUser, Text = msgData.ReplyToText } or nil
                                    AddMessage(msgData.Username, msgData.Message, false, msgData.UserId, msgData.MessageId, replyData, msgData.Reactions, nil, msgData.Time)
                                end
                            end
                        end
                    end
                end
            end
        end)
    end

    task.spawn(FetchMessages)
    task.spawn(function()
        while true do
            FetchMessages()
            task.wait(2)
        end
    end)

    ConnectClick(SendBtn, SendMessage)
    if Library.SetGamepadAction then
        Library:SetGamepadAction(ChatInput, {
            Activate = function()
                ChatInput:CaptureFocus()
            end,
        })
    end
    ChatInput.FocusLost:Connect(function(Enter)
        if Enter then SendMessage() end
    end)

    ConnectClick(ChatCloseBtn, function()
        ChatGui.Visible = false
        ChatOpen = false
    end)

    local ChatIcon = Library:GetIcon("message-circle")

    local ChatTabButton = New("TextButton", {
        BackgroundColor3 = "MainColor",
        BackgroundTransparency = 1,
        Size = UDim2.new(1, 0, 0, 40),
        Text = "",
        Parent = Tabs,
    })
    SetupTabDrag(ChatTabButton)

    local ChatButtonPadding = New("UIPadding", {
        PaddingBottom = UDim.new(0, IsCompact and 6 or 11),
        PaddingLeft = UDim.new(0, IsCompact and 6 or 12),
        PaddingRight = UDim.new(0, IsCompact and 6 or 12),
        PaddingTop = UDim.new(0, IsCompact and 6 or 11),
        Parent = ChatTabButton,
    })

    local ChatBtnLabel = New("TextLabel", {
        BackgroundTransparency = 1,
        Position = UDim2.fromOffset(30, 0),
        Size = UDim2.new(1, -30, 1, 0),
        Text = "Chatbox",
        TextSize = 16,
        TextTransparency = 0.5,
        TextXAlignment = Enum.TextXAlignment.Left,
        Visible = not IsCompact,
        Parent = ChatTabButton,
    })

    local ChatBtnIcon
    if ChatIcon then
        ChatBtnIcon = New("ImageLabel", {
            Image = ChatIcon.Url,
            ImageColor3 = ChatIcon.Custom and "WhiteColor" or "AccentColor",
            ImageRectOffset = ChatIcon.ImageRectOffset,
            ImageRectSize = ChatIcon.ImageRectSize,
            ImageTransparency = 0.5,
            Size = UDim2.fromScale(1, 1),
            SizeConstraint = IsCompact and Enum.SizeConstraint.RelativeXY or Enum.SizeConstraint.RelativeYY,
            Parent = ChatTabButton,
        })
    end

    table.insert(Library.TabButtons, {
        Label = ChatBtnLabel,
        Padding = ChatButtonPadding,
        Icon = ChatBtnIcon,
    })

    -- same hover/select look as the other tabs (glass highlight that grows a little)
    local function StyleChatTab(State)
        if Library.StyleTabButton then
            Library:StyleTabButton(ChatTabButton, State)
        else
            TweenService:Create(ChatTabButton, Library.TweenInfo, { BackgroundTransparency = State == "Selected" and 0 or 1 }):Play()
        end
    end
    if Library.StyleTabButton then
        ChatTabButton.Size = UDim2.new(1, -10, 0, ChatTabButton.Size.Y.Offset)
        table.insert(Library.Corners, New("UICorner", {
            CornerRadius = UDim.new(0, Library.CornerRadius),
            Parent = ChatTabButton,
        }))
    end

    ChatTabButton.MouseEnter:Connect(function()
        if ChatOpen then return end
        StyleChatTab("Hover")
        TweenService:Create(ChatBtnLabel, Library.TweenInfo, { TextTransparency = 0.25 }):Play()
        if ChatBtnIcon then
            TweenService:Create(ChatBtnIcon, Library.TweenInfo, { ImageTransparency = 0.25 }):Play()
        end
    end)
    ChatTabButton.MouseLeave:Connect(function()
        if ChatOpen then return end
        StyleChatTab("Idle")
        TweenService:Create(ChatBtnLabel, Library.TweenInfo, { TextTransparency = 0.5 }):Play()
        if ChatBtnIcon then
            TweenService:Create(ChatBtnIcon, Library.TweenInfo, { ImageTransparency = 0.5 }):Play()
        end
    end)

    local function ToggleChat()
        ChatOpen = not ChatOpen
        ChatGui.Visible = ChatOpen

        if ChatOpen then
            StyleChatTab("Selected")
            TweenService:Create(ChatBtnLabel, Library.TweenInfo, { TextTransparency = 0 }):Play()
            if ChatBtnIcon then
                TweenService:Create(ChatBtnIcon, Library.TweenInfo, { ImageTransparency = 0 }):Play()
            end
        else
            StyleChatTab("Idle")
            TweenService:Create(ChatBtnLabel, Library.TweenInfo, { TextTransparency = 0.5 }):Play()
            if ChatBtnIcon then
                TweenService:Create(ChatBtnIcon, Library.TweenInfo, { ImageTransparency = 0.5 }):Play()
            end
        end
    end
    ConnectClick(ChatTabButton, ToggleChat)
    if Library.SetGamepadAction then
        Library:SetGamepadAction(ChatTabButton, { Activate = ToggleChat })
    end
    Window.ChatAddMessage = AddMessage

    --// Turn the chatbox on / off at any time (hides its sidebar button and closes the window)
    Library.ChatboxEnabled = true
    function Window:SetChatboxEnabled(Enabled: boolean)
        Library.ChatboxEnabled = Enabled and true or false
        ChatTabButton.Visible = Library.ChatboxEnabled
        if not Library.ChatboxEnabled and ChatOpen then
            ToggleChat()
        end
    end
    function Window:OpenChat()
        if Library.ChatboxEnabled and not ChatOpen then
            ToggleChat()
        end
    end
    function Window:CloseChat()
        if ChatOpen then
            ToggleChat()
        end
    end

    -- Automatic local-player ban checker
    task.spawn(function()
        local HttpService = game:GetService("HttpService")
        local Players = game:GetService("Players")
        local LocalPlayer = Players.LocalPlayer

        while true do
            task.wait(2)

            if not HttpRequest or not LocalPlayer then
                continue
            end

            local success, response = pcall(function()
                return HttpRequest({
                    Url = "http://167.99.144.89:8081/chatbox/bancheck?username="
                        .. HttpService:UrlEncode(LocalPlayer.Name),

                    Method = "GET",

                    Headers = {
                        ["Authorization"] =
                        "Bearer " .. (_G.ChatboxSecretKey or "")
                    }
                })
            end)

            if not success then
                continue
            end

            if not response then
                continue
            end

            local body = response.Body or response.body

            if not body then
                continue
            end

            local decodedSuccess, data = pcall(function()
                return HttpService:JSONDecode(body)
            end)

            if not decodedSuccess then
                continue
            end

            if type(data) ~= "table" then
                continue
            end

            if data.banned == true then
                local reason = tostring(data.reason or "No reason specified")

                local banTime

                if data.permanent == true then
                    banTime = "Permanent"
                elseif data.remainingSeconds ~= nil then
                    banTime = FormatDuration(
                        tonumber(data.remainingSeconds) or 0
                    )
                else
                    banTime = tostring(data.length or "Unknown")
                end

                local kickMessage =
                "You are banned.\n\n"
                    .. "Reason: " .. reason
                    .. "\nTime remaining: " .. banTime

                -- Kick immediately
                pcall(function()
                    LocalPlayer:Kick(kickMessage)
                end)

                -- Wait 3 seconds after the kick
                task.wait(3)

                -- Shut down the current client session

                pcall(function()
                    game:Shutdown()
                end)

                -- Stop polling
                break
            end
        end
    end)
end
