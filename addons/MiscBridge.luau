--[[
    Rhyolite MiscClient bridge

    Launched inside a rove session (rove join --script MiscBridge.luau). Keeps the
    VM alive for the full session duration and relays script submissions from the
    Misc tab's Editor back and forth over a WebSocket.

    Protocol (JSON frames, newline-delimited):
      app -> bridge:  {"op":"execute","id":N,"source":"...","timeout_ms":N}
      bridge -> app:  {"op":"hello","version":1,"identity":...}
                      {"op":"print","id":N,"line":"..."}
                      {"op":"result","id":N,"ok":bool,"error":"..."}
                      {"op":"exit","reason":"..."}
]]

local BRIDGE_URL = getgenv and getgenv().MiscClientBridgeURL or "ws://127.0.0.1:47821/misc"
local VERSION = 1

-- rove exposes WebSocket.connect(url) in its Luau env (same as a normal executor).
local ok_ws, WebSocket = pcall(function() return WebSocket or (getgenv and getgenv().WebSocket) end)
if not ok_ws or not WebSocket or not WebSocket.connect then
    warn("MiscBridge: WebSocket.connect is not available in this environment")
    return
end

local HttpService
pcall(function() HttpService = game:GetService("HttpService") end)

local function encode(t)
    if HttpService and HttpService.JSONEncode then return HttpService:JSONEncode(t) end
    error("JSONEncode unavailable")
end
local function decode(s)
    if HttpService and HttpService.JSONDecode then return HttpService:JSONDecode(s) end
    error("JSONDecode unavailable")
end

local function identity()
    local player
    pcall(function() player = game:GetService("Players").LocalPlayer end)
    local placeId = 0
    pcall(function() placeId = game.PlaceId end)
    local jobId = ""
    pcall(function() jobId = game.JobId end)
    return {
        placeId = placeId, jobId = jobId,
        userId = player and player.UserId or 0,
        userName = player and player.Name or "",
        displayName = player and player.DisplayName or "",
        version = VERSION,
    }
end

-- Run a submission with `print` and `warn` injected as locals at the top of
-- the chunk. This works under Luau's safeenv (which bakes builtin `print`
-- calls in the user's code into fast paths that ignore `_G.print` overrides):
-- loadstring sees the local first, so every `print(...)` in the source
-- resolves to our teeing version that streams lines back over the socket.
local PRELUDE = "local print, warn = ...; "
-- Accumulate prints into a local buffer and flush them in a single WS frame
-- once the chunk returns. Each individual ws:Send yields rove's scheduler, so
-- a script with 20 prints used to trigger 20 serialized round-trips. Batching
-- collapses that to one send.
local function captured_run(source, onFlush)
    local buf = {}
    local tee_print = function(...)
        local n = select("#", ...)
        local parts = table.create(n)
        for i = 1, n do parts[i] = tostring(select(i, ...)) end
        buf[#buf + 1] = table.concat(parts, "\t")
    end
    local tee_warn = function(...)
        local n = select("#", ...)
        local parts = table.create(n)
        for i = 1, n do parts[i] = tostring(select(i, ...)) end
        buf[#buf + 1] = "[warn] " .. table.concat(parts, "\t")
    end
    local chunk, err = loadstring(PRELUDE .. source, "=misc-submission")
    if not chunk then
        pcall(onFlush, buf)
        return false, tostring(err)
    end
    local ok, res = pcall(chunk, tee_print, tee_warn)
    pcall(onFlush, buf)
    if not ok then return false, tostring(res) end
    return true, nil
end

local function connect()
    local ok, wsOrErr = pcall(WebSocket.connect, BRIDGE_URL)
    if not ok or not wsOrErr then
        warn("MiscBridge: connect failed: " .. tostring(wsOrErr))
        return nil
    end
    return wsOrErr
end

local _active_ws = nil
local function send(ws, obj)
    local ok, frame = pcall(encode, obj)
    if not ok then return end
    pcall(function() ws:Send(frame) end)
end

local function loop()
    while true do
        local ws = connect()
        if ws then
            _active_ws = ws
            send(ws, { op = "hello", version = VERSION, identity = identity() })
            local onMsg = ws.OnMessage or ws.MessageReceived
            if onMsg and onMsg.Connect then
                onMsg:Connect(function(raw)
                    -- Hand the work off the BindableEvent thread immediately so the
                    -- user script gets its own scheduler slot, even when physics is busy.
                    task.spawn(function()
                        local ok, frame = pcall(decode, raw)
                        if not ok or type(frame) ~= "table" then return end
                        if frame.op == "execute" then
                            local id = frame.id or 0
                            local src = frame.source or ""
                            local captured_lines = {}
                            local runOk, runErr = captured_run(src, function(lines)
                                captured_lines = lines
                            end)
                            send(ws, {
                                op = "done",
                                id = id,
                                ok = runOk,
                                error = runErr or "",
                                lines = captured_lines,
                            })
                        elseif frame.op == "load_source" then
                            -- Rhyolite sends helper scripts (e.g. RemoteBridge for OffLoad)
                            -- this way, AFTER the session is live. loadstring+pcall isolates
                            -- any failure to this chunk without touching MiscBridge itself.
                            local id = frame.id or 0
                            local name = frame.name or "helper"
                            local src = frame.source or ""
                            local chunk, err = loadstring(src, "=" .. name)
                            if not chunk then
                                send(ws, { op = "print", line = "[misc-bridge] load_source '" .. name .. "' compile error: " .. tostring(err) })
                            else
                                task.spawn(function()
                                    local ok, runErr = pcall(chunk)
                                    if not ok then
                                        send(ws, { op = "print", line = "[misc-bridge] load_source '" .. name .. "' runtime error: " .. tostring(runErr) })
                                    else
                                        send(ws, { op = "print", line = "[misc-bridge] load_source '" .. name .. "' ok" })
                                    end
                                end)
                            end
                        elseif frame.op == "ping" then
                            send(ws, { op = "pong", at = os.clock() })
                        end
                    end)
                end)
            else
                warn("[misc-bridge] no OnMessage/MessageReceived event on the socket")
            end
            -- keep the script alive; the VM's scheduler keeps the WS open
            while ws and ws.State ~= "Closed" and ws.State ~= 3 do
                task.wait(1)
            end
            _active_ws = nil
        end
        task.wait(2) -- reconnect after a short pause
    end
end

-- Stats reporter: every 2s, send FPS + live JobId over the socket.
task.spawn(function()
    local RunService
    pcall(function() RunService = game:GetService("RunService") end)
    local frames, windowStart = 0, os.clock()
    if RunService and RunService.Heartbeat then
        RunService.Heartbeat:Connect(function() frames = frames + 1 end)
    end
    while true do
        task.wait(2)
        local now = os.clock()
        local dt = now - windowStart
        local fps = dt > 0 and frames / dt or 0
        frames = 0; windowStart = now
        if _active_ws then
            local jobId = ""; pcall(function() jobId = game.JobId end)
            send(_active_ws, { op = "stats", fps = fps, jobId = jobId })
        end
    end
end)

task.spawn(loop)
-- Return a handle (VM may inspect it)
return { bridge = "misc-client", version = VERSION }
