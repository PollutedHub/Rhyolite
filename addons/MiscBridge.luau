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

local function captured_run(source, onLine)
    -- rove's Luau doesn't guarantee setfenv/getfenv (they're Lua-5.1-era).
    -- Let the user's script use the real global print/warn (captured by rove's
    -- stdout, which rhyolite tees into the Misc session log). Just loadstring
    -- and pcall — any compile or runtime error comes back as the result.
    local chunk, err = loadstring(source, "=misc-submission")
    if not chunk then return false, tostring(err) end
    local ok, res = pcall(chunk)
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

local function send(ws, obj)
    local ok, frame = pcall(encode, obj)
    if not ok then return end
    pcall(function() ws:Send(frame) end)
end

local function loop()
    while true do
        local ws = connect()
        if ws then
            send(ws, { op = "hello", version = VERSION, identity = identity() })
            local onMsg = ws.OnMessage or ws.MessageReceived
            if onMsg and onMsg.Connect then
                onMsg:Connect(function(raw)
                    local ok, frame = pcall(decode, raw)
                    if not ok or type(frame) ~= "table" then
                        print("[misc-bridge] malformed frame: " .. tostring(raw))
                        return
                    end
                    if frame.op == "execute" then
                        local id = frame.id or 0
                        local src = frame.source or ""
                        print("[misc-bridge] executing submission " .. tostring(id) .. " (" .. #src .. " bytes)")
                        task.spawn(function()
                            local runOk, runErr = captured_run(src, function(line) print(line) end)
                            if runErr then print("[misc-bridge] submission " .. tostring(id) .. " error: " .. runErr) end
                            send(ws, { op = "result", id = id, ok = runOk, error = runErr or "" })
                        end)
                    elseif frame.op == "ping" then
                        send(ws, { op = "pong", at = os.clock() })
                    end
                end)
            else
                warn("[misc-bridge] no OnMessage/MessageReceived event on the socket")
            end
            -- keep the script alive; the VM's scheduler keeps the WS open
            while ws and ws.State ~= "Closed" and ws.State ~= 3 do
                task.wait(1)
            end
        end
        task.wait(2) -- reconnect after a short pause
    end
end

task.spawn(loop)
-- Return a handle (VM may inspect it)
return { bridge = "misc-client", version = VERSION }
