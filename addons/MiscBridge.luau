--[[
    Rhyolite MiscClient bridge
    Launched by rove via --script. Opens a WebSocket back to rhyolite's Misc tab,
    relays script submissions for live execution, and streams print/warn + remote
    calls (the "spy") back over the same socket.

    Frame shapes (JSON, one per WS message):
      app -> bridge:   {"op":"execute","id":N,"source":"...","timeout_ms":N}
      bridge -> app:   {"op":"hello","version":N,"identity":{...}}
                       {"op":"print","id":N,"line":"..."}
                       {"op":"result","id":N,"ok":bool,"error":"..."}
                       {"op":"spy","kind":"FireServer"|"InvokeServer"|"Fire"|"Invoke",
                                    "path":"Game.ReplicatedStorage.Event",
                                    "args":"<tostring args joined by | >",
                                    "at":clock}
]]

local BRIDGE_URL = getgenv and getgenv().MiscClientBridgeURL or "ws://127.0.0.1:47821/misc"
local VERSION = 2

local ok_ws, WebSocket = pcall(function() return WebSocket or (getgenv and getgenv().WebSocket) end)
if not ok_ws or not WebSocket or not WebSocket.connect then
    warn("MiscBridge: WebSocket.connect unavailable in this VM")
    return
end

local HttpService
pcall(function() HttpService = game:GetService("HttpService") end)

local function encode(t) return HttpService:JSONEncode(t) end
local function decode(s) return HttpService:JSONDecode(s) end

-- original print/warn so tee_print can also go through rove's stdout (captured by
-- rhyolite into the session log even if the socket delivery hiccups).
local _orig_print = print
local _orig_warn = warn

local function identity()
    local player; pcall(function() player = game:GetService("Players").LocalPlayer end)
    local placeId = 0; pcall(function() placeId = game.PlaceId end)
    local jobId = ""; pcall(function() jobId = game.JobId end)
    return {
        placeId = placeId, jobId = jobId,
        userId = player and player.UserId or 0,
        userName = player and player.Name or "",
        displayName = player and player.DisplayName or "",
        version = VERSION,
    }
end

local _active_ws = nil

local function send(ws, obj)
    local ok, frame = pcall(encode, obj)
    if not ok then return end
    pcall(function() ws:Send(frame) end)
end

-- Run a submission: inject print + warn as chunk locals so the user's
-- print() calls resolve to our teeing versions regardless of Luau safeenv.
local PRELUDE = "local print, warn = ...; "
local function captured_run(source, onLine)
    local tee_print = function(...)
        local n = select("#", ...)
        local parts = table.create(n)
        for i = 1, n do parts[i] = tostring(select(i, ...)) end
        local line = table.concat(parts, "\t")
        pcall(onLine, line)
        pcall(_orig_print, line)   -- also go through rove stdout for the session log
    end
    local tee_warn = function(...)
        local n = select("#", ...)
        local parts = table.create(n)
        for i = 1, n do parts[i] = tostring(select(i, ...)) end
        local line = "[warn] " .. table.concat(parts, "\t")
        pcall(onLine, line)
        pcall(_orig_warn, line)
    end
    local chunk, err = loadstring(PRELUDE .. source, "=misc-submission")
    if not chunk then return false, tostring(err) end
    local ok, res = pcall(chunk, tee_print, tee_warn)
    if not ok then return false, tostring(res) end
    return true, nil
end

-- Remote spy: hook __namecall on game's metatable to catch FireServer /
-- InvokeServer / Fire / Invoke. Best-effort — requires executor-style access
-- (getrawmetatable / setreadonly / newcclosure / getnamecallmethod). If any
-- is missing, we bail quietly.
local _spy_installed = false
local function install_spy()
    if _spy_installed then return true end
    local grm = getrawmetatable or (getgenv and getgenv().getrawmetatable)
    local sro = setreadonly or (getgenv and getgenv().setreadonly) or function() end
    local ncc = newcclosure or function(f) return f end
    local gnc = getnamecallmethod or (getgenv and getgenv().getnamecallmethod)
    if not grm or not gnc then return false end
    local mt = grm(game)
    if not mt then return false end
    local original_namecall = mt.__namecall
    -- CRITICAL: if rove's __namecall is a C binding that reads as nil from Lua,
    -- replacing it with a wrapper that calls it as `original_namecall(self,...)`
    -- would break every method call on every Instance — killing every script.
    -- Only install the hook if we can safely preserve the original.
    if type(original_namecall) ~= "function" then
        return false
    end
    pcall(sro, mt, false)
    mt.__namecall = ncc(function(self, ...)
        local ok_method, method = pcall(gnc)
        if ok_method and (method == "FireServer" or method == "InvokeServer" or method == "Fire" or method == "Invoke") then
            local path = "?"; pcall(function() path = self:GetFullName() end)
            local args = {...}
            local parts = table.create(#args)
            for i = 1, math.min(#args, 12) do parts[i] = tostring(args[i]) end
            local joined = table.concat(parts, " | ")
            if #args > 12 then joined = joined .. " | ... +" .. tostring(#args - 12) .. " more" end
            if _active_ws then
                send(_active_ws, { op = "spy", kind = method, path = path, args = joined, at = os.clock() })
            end
        end
        return original_namecall(self, ...)
    end)
    pcall(sro, mt, true)
    _spy_installed = true
    return true
end

local function loop()
    while true do
        local ok, wsOrErr = pcall(WebSocket.connect, BRIDGE_URL)
        local ws = ok and wsOrErr or nil
        if ws then
            _active_ws = ws
            send(ws, { op = "hello", version = VERSION, identity = identity() })
            -- install spy once the socket is up
            task.spawn(function()
                local ok_spy, _ = pcall(install_spy)
                if not ok_spy then
                    send(ws, { op = "print", id = 0, line = "[misc-bridge] spy install failed (non-fatal)" })
                end
            end)
            local onMsg = ws.OnMessage or ws.MessageReceived
            if onMsg and onMsg.Connect then
                onMsg:Connect(function(raw)
                    local ok_p, frame = pcall(decode, raw)
                    if not ok_p or type(frame) ~= "table" then
                        send(ws, { op = "print", id = 0, line = "[misc-bridge] malformed: " .. tostring(raw) })
                        return
                    end
                    if frame.op == "execute" then
                        local id = frame.id or 0
                        local src = frame.source or ""
                        send(ws, { op = "print", id = id, line = "[misc-bridge] submission " .. tostring(id) .. " (" .. tostring(#src) .. " bytes)" })
                        local runOk, runErr = captured_run(src, function(line)
                            send(ws, { op = "print", id = id, line = line })
                        end)
                        if runErr then send(ws, { op = "print", id = id, line = "[misc-bridge] error: " .. tostring(runErr) }) end
                        send(ws, { op = "result", id = id, ok = runOk, error = runErr or "" })
                    elseif frame.op == "ping" then
                        send(ws, { op = "pong", at = os.clock() })
                    elseif frame.op == "spy-ctrl" then
                        -- reserved for future on/off toggles
                    end
                end)
            end
            while ws and ws.State ~= "Closed" and ws.State ~= 3 do
                task.wait(1)
            end
            _active_ws = nil
        end
        task.wait(2)
    end
end

task.spawn(loop)
return { bridge = "misc-client", version = VERSION }
