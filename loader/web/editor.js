"use strict";
/* RhyoliteLoader script editor: write Luau, check it, and execute it on a linked device.
   - VS Code style colours, line numbers, auto-indent, bracket pairs, suggestions
   - problems: a quick built-in check while typing, then Roblox's own compiler (on the picked
     device) for exact Luau errors
   - output: print / warn / errors from the script come back from the device */
const Editor = (() => {
  const KW_CTRL = new Set("if then else elseif end for in while do repeat until return break continue".split(" "));
  const KW_OTHER = new Set("and or not local function nil true false".split(" "));
  const KW_SOFT = new Set(["export", "type", "typeof"]);
  const GLOBALS = new Set(("print warn error pcall xpcall require typeof type tostring tonumber pairs ipairs next select unpack " +
    "setmetatable getmetatable rawget rawset rawequal rawlen assert newproxy collectgarbage gcinfo tick time wait spawn delay elapsedTime " +
    "game workspace Workspace script shared _G plugin Instance Vector3 Vector2 Vector3int16 Vector2int16 CFrame Color3 UDim UDim2 Enum Ray " +
    "TweenInfo BrickColor NumberSequence NumberSequenceKeypoint ColorSequence ColorSequenceKeypoint NumberRange Region3 Rect Random DateTime " +
    "PhysicalProperties Font Axes Faces PathWaypoint OverlapParams RaycastParams SharedTable Content " +
    "math string table task coroutine os debug utf8 bit32 buffer " +
    "getgenv getrenv getsenv getreg getgc getinstances getnilinstances loadstring hookfunction hookmetamethod getnamecallmethod " +
    "newcclosure checkcaller islclosure iscclosure setclipboard fireclickdetector firetouchinterest fireproximityprompt firesignal " +
    "getconnections request http_request syn identifyexecutor getexecutorname writefile readfile appendfile isfile isfolder makefolder " +
    "listfiles delfile delfolder gethui cloneref Drawing setfpscap getfpscap getcustomasset queue_on_teleport setfenv getfenv " +
    "getrawmetatable setrawmetatable setreadonly isreadonly getscriptbytecode decompile getcallingscript getthreadidentity setthreadidentity").split(" "));
  const LIBS = {
    math: "abs acos asin atan atan2 ceil clamp cos cosh deg exp floor fmod frexp huge ldexp log log10 lerp max min modf noise pi pow rad random randomseed round sign sin sinh sqrt tan tanh".split(" "),
    string: "byte char find format gmatch gsub len lower match pack packsize rep reverse split sub unpack upper".split(" "),
    table: "clear clone concat create find freeze insert isfrozen maxn move pack remove sort unpack".split(" "),
    task: "spawn defer delay wait cancel synchronize desynchronize".split(" "),
    coroutine: "close create isyieldable resume running status wrap yield".split(" "),
    os: "clock date difftime time".split(" "),
    debug: "info traceback profilebegin profileend getinfo".split(" "),
    utf8: "char charpattern codepoint codes len offset".split(" "),
    bit32: "arshift band bnot bor btest bxor extract lrotate lshift replace rrotate rshift countlz countrz".split(" "),
    buffer: "create fromstring tostring len copy fill readu8 writeu8 readi32 writei32 readf32 writef32 readstring writestring".split(" "),
    Instance: ["new", "fromExisting"], Vector3: "new zero one xAxis yAxis zAxis FromNormalId FromAxis".split(" "),
    Vector2: ["new", "zero", "one", "xAxis", "yAxis"], CFrame: "new lookAt fromEulerAnglesXYZ fromEulerAnglesYXZ Angles fromOrientation fromAxisAngle fromMatrix identity".split(" "),
    Color3: ["new", "fromRGB", "fromHSV", "fromHex"], UDim2: ["new", "fromScale", "fromOffset"], UDim: ["new"], TweenInfo: ["new"],
    Enum: "KeyCode UserInputType UserInputState Material EasingStyle EasingDirection HumanoidStateType Font PartType SurfaceType RaycastFilterType ZIndexBehavior ScaleType TextXAlignment TextYAlignment AutomaticSize SortOrder FillDirection HorizontalAlignment VerticalAlignment CameraType".split(" "),
    Drawing: ["new", "Fonts"],
  };
  const METHODS = ("GetService FindFirstChild WaitForChild FindFirstChildOfClass FindFirstChildWhichIsA FindFirstAncestor FindFirstAncestorOfClass " +
    "FindFirstAncestorWhichIsA GetChildren GetDescendants IsA IsDescendantOf IsAncestorOf Destroy Clone ClearAllChildren GetFullName " +
    "Connect Once Wait Disconnect Fire FireServer FireClient FireAllClients InvokeServer GetAttribute SetAttribute GetAttributes " +
    "GetPropertyChangedSignal HttpGet HttpGetAsync HttpPost JSONEncode JSONDecode GenerateGUID RequestAsync Create Play Pause Cancel Stop " +
    "MoveTo PivotTo GetPivot SetPrimaryPartCFrame GetPrimaryPartCFrame BreakJoints TakeDamage LoadAnimation ChangeState GetState " +
    "Raycast GetPartBoundsInBox GetPartsInPart Lerp ToWorldSpace ToObjectSpace PointToWorldSpace PointToObjectSpace Inverse " +
    "Dot Cross Kick GetPlayers GetPlayerFromCharacter GetMouse IsKeyDown GetMouseLocation SendKeyEvent SendMouseButtonEvent " +
    "SendMouseMoveEvent Teleport TeleportToPlaceInstance BindToRenderStep UnbindFromRenderStep IsStudio IsClient IsServer").split(" ");
  const SERVICES = ("Players Workspace ReplicatedStorage RunService UserInputService TweenService HttpService Lighting StarterGui CoreGui " +
    "TeleportService MarketplaceService VirtualInputManager VirtualUser CollectionService Debris SoundService TextChatService " +
    "ContextActionService GuiService PathfindingService ProximityPromptService Teams ReplicatedFirst StarterPlayer StarterPack " +
    "LogService Stats ContentProvider GroupService BadgeService PhysicsService InsertService Chat").split(" ");
  const MEMBERS = "Name Parent ClassName Position Size CFrame Character Humanoid HumanoidRootPart LocalPlayer WalkSpeed JumpPower Health MaxHealth Value Text Visible Enabled Transparency Anchored CanCollide Color Material Velocity AssemblyLinearVelocity PlayerGui Backpack Team UserId DisplayName Magnitude Unit X Y Z".split(" ");

  /* ---------- tokens ---------- */
  function lex(src) {
    const out = []; let i = 0, line = 1;
    const push = (t, s, e) => { out.push({ t, s, e, v: src.slice(s, e), line }); };
    const longBracket = at => { // [==[ at index -> [level, contentStart] or null
      if (src[at] !== "[") return null; let j = at + 1, lv = 0;
      while (src[j] === "=") { lv++; j++; }
      return src[j] === "[" ? [lv, j + 1] : null;
    };
    while (i < src.length) {
      const c = src[i], s = i;
      if (c === "\n") { i++; push("ws", s, i); line++; continue; }
      if (c === " " || c === "\t" || c === "\r") { while (i < src.length && /[ \t\r]/.test(src[i])) i++; push("ws", s, i); continue; }
      if (c === "-" && src[i + 1] === "-") {
        const lb = longBracket(i + 2);
        if (lb) {
          const close = "]" + "=".repeat(lb[0]) + "]"; const k = src.indexOf(close, lb[1]);
          const end = k < 0 ? src.length : k + close.length; const startLine = line;
          for (let j = s; j < end; j++) if (src[j] === "\n") line++;
          out.push({ t: "com", s, e: end, v: src.slice(s, end), line: startLine, open: k < 0 }); i = end; continue;
        }
        while (i < src.length && src[i] !== "\n") i++; push("com", s, i); continue;
      }
      if (c === "[") {
        const lb = longBracket(i);
        if (lb) {
          const close = "]" + "=".repeat(lb[0]) + "]"; const k = src.indexOf(close, lb[1]);
          const end = k < 0 ? src.length : k + close.length; const startLine = line;
          for (let j = s; j < end; j++) if (src[j] === "\n") line++;
          out.push({ t: "str", s, e: end, v: src.slice(s, end), line: startLine, open: k < 0 }); i = end; continue;
        }
      }
      if (c === '"' || c === "'" || c === "`") {
        i++; let open = true;
        while (i < src.length) {
          if (src[i] === "\\") { i += 2; continue; }
          if (src[i] === c) { i++; open = false; break; }
          if (src[i] === "\n") break;
          i++;
        }
        out.push({ t: "str", s, e: i, v: src.slice(s, i), line, open }); continue;
      }
      if (/[0-9]/.test(c) || (c === "." && /[0-9]/.test(src[i + 1] || ""))) {
        const m = /^(0[xX][0-9a-fA-F_]*|0[bB][01_]*|(\d[\d_]*\.?[\d_]*|\.\d[\d_]*)([eE][+-]?\d+)?)/.exec(src.slice(i, i + 80));
        i += m ? m[0].length : 1; push("num", s, i); continue;
      }
      if (/[A-Za-z_]/.test(c)) {
        while (i < src.length && /[A-Za-z0-9_]/.test(src[i])) i++;
        const v = src.slice(s, i); push(KW_CTRL.has(v) || KW_OTHER.has(v) ? "kw" : "name", s, i); continue;
      }
      const three = src.substr(i, 3), two = src.substr(i, 2);
      if (three === "..." || three === "..=") { i += 3; push("op", s, i); continue; }
      if (["..", "==", "~=", "<=", ">=", "//", "->", "::", "+=", "-=", "*=", "/=", "%=", "^=", "!=", "&&", "||"].includes(two)) { i += 2; push("op", s, i); continue; }
      i++; push("op", s, i);
    }
    return out;
  }

  /* ---------- quick check (structure, common mistakes) ---------- */
  function check(src) {
    const toks = lex(src).filter(t => t.t !== "ws");
    const diags = []; const stack = [];
    const err = (t, msg, sev = "error") => { if (diags.length < 60) diags.push({ s: t.s, e: Math.max(t.e, t.s + 1), line: t.line, msg, sev, from: "check" }); };
    const STMT = new Set(["local", "return", "if", "for", "while", "repeat", "end", "else", "elseif", "break", "continue", "until"]);
    const names = { function: "function", if: "if", for: "for", while: "while", do: "do", repeat: "repeat", "(": "(", "[": "[", "{": "{" };
    const closer = { "(": ")", "[": "]", "{": "}" };
    for (const t of toks) {
      if ((t.t === "str" || t.t === "com") && t.open) { err(t, t.t === "str" ? "This string is never closed" : "This comment is never closed (missing ]])"); continue; }
      if (t.t === "com" || t.t === "str" || t.t === "num" || t.t === "name") continue;
      const top = stack[stack.length - 1];
      if (t.t === "kw") {
        const v = t.v;
        if (top && top.cond && STMT.has(v) && !(v === "end" && false)) {
          err(top.tok, top.k === "if" ? "'then' is missing after this if's condition" : "'do' is missing after this " + top.k + " loop's header");
          top.cond = false;
        }
        switch (v) {
          case "function": stack.push({ k: "function", tok: t }); break;
          case "if": stack.push({ k: "if", tok: t, cond: true }); break;
          case "then": if (top && top.k === "if" && top.cond) top.cond = false; else err(t, "'then' without an 'if' or 'elseif' before it"); break;
          case "elseif": if (top && top.k === "if") top.cond = true; else err(t, "'elseif' without an 'if'"); break;
          case "else": if (!(top && top.k === "if")) err(t, "'else' without an 'if'"); break;
          case "for": case "while": stack.push({ k: v, tok: t, cond: true }); break;
          case "do": if (top && (top.k === "for" || top.k === "while") && top.cond) top.cond = false; else stack.push({ k: "do", tok: t }); break;
          case "repeat": stack.push({ k: "repeat", tok: t }); break;
          case "until": if (top && top.k === "repeat") stack.pop(); else err(t, "'until' without a 'repeat'"); break;
          case "end":
            if (!top) err(t, "This 'end' has nothing to close (one 'end' too many)");
            else if (closer[top.k]) err(t, `'${closer[top.k]}' expected (to close '${top.k}' at line ${top.tok.line}) before 'end'`);
            else if (top.k === "repeat") { err(t, `'until' expected to close 'repeat' at line ${top.tok.line}, got 'end'`); stack.pop(); }
            else stack.pop();
            break;
        }
        continue;
      }
      // operators
      const v = t.v;
      if (v === "(" || v === "[" || v === "{") { stack.push({ k: v, tok: t }); continue; }
      if (v === ")" || v === "]" || v === "}") {
        if (top && closer[top.k] === v) stack.pop();
        else if (top && closer[top.k]) err(t, `Expected '${closer[top.k]}' (to close '${top.k}' at line ${top.tok.line}), got '${v}'`);
        else if (top) err(t, `Unexpected '${v}': '${top.k === "if" ? "end" : "end"}' expected to close '${names[top.k] || top.k}' at line ${top.tok.line}`);
        else err(t, `Unexpected '${v}' (nothing to close)`);
        continue;
      }
      if (v === "!=") err(t, "Luau uses ~= for 'not equal'");
      else if (v === "&&") err(t, "Luau uses 'and' instead of &&");
      else if (v === "||") err(t, "Luau uses 'or' instead of ||");
      else if (v === "!") err(t, "Luau uses 'not' instead of !");
      else if (v === "=" && top && top.k === "if" && top.cond) err(t, "Use == to compare (= is for setting a value)");
      else if (/^[@$?]$/.test(v)) err(t, `Unexpected '${v}'`);
    }
    const last = toks[toks.length - 1] || { s: 0, e: 0, line: 1 };
    for (let k = stack.length - 1; k >= 0; k--) {
      const b = stack[k];
      err(b.tok, closer[b.k] ? `'${closer[b.k]}' expected to close this '${b.k}'` : b.k === "repeat" ? "'until' expected to close this 'repeat'" : `'end' expected to close this '${b.k}' (line ${b.tok.line})`);
    }
    void last;
    return diags;
  }

  /* ---------- colours ---------- */
  const esc = s => s.replace(/&/g, "&amp;").replace(/</g, "&lt;");
  function highlight(src, diags) {
    const toks = lex(src); let html = "";
    const sig = toks.map((t, i) => i).filter(i => toks[i].t !== "ws" && toks[i].t !== "com");
    const pos = new Map(sig.map((ti, k) => [ti, k]));
    for (let i = 0; i < toks.length; i++) {
      const t = toks[i]; let cls = "";
      if (t.t === "com") cls = "c-com";
      else if (t.t === "str") cls = "c-str";
      else if (t.t === "num") cls = "c-num";
      else if (t.t === "kw") cls = KW_CTRL.has(t.v) ? "c-ctl" : (t.v === "true" || t.v === "false" || t.v === "nil") ? "c-con" : "c-kw";
      else if (t.t === "name") {
        const k = pos.get(i); const prev = sig[k - 1] != null ? toks[sig[k - 1]] : null; const next = sig[k + 1] != null ? toks[sig[k + 1]] : null;
        const call = next && (next.v === "(" || next.t === "str" || next.v === "{");
        if (prev && (prev.v === "." || prev.v === ":")) cls = call ? "c-fn" : "c-prop";
        else if (KW_SOFT.has(t.v) && next && next.t === "name") cls = "c-kw";
        else if (call) cls = GLOBALS.has(t.v) ? "c-glob c-fn" : "c-fn";
        else if (GLOBALS.has(t.v) || LIBS[t.v]) cls = "c-glob";
        else cls = "c-var";
      } else if (t.t === "op") cls = "c-op";
      let body = esc(t.v);
      const d = diags.find(x => x.s < t.e && x.e > t.s && t.t !== "ws");
      if (d) cls += d.sev === "error" ? " sq-err" : " sq-warn";
      html += cls ? `<span class="${cls}">${body}</span>` : body;
    }
    return html + "\n";
  }

  /* ---------- files ---------- */
  const store = {
    load() { try { const j = JSON.parse(localStorage.getItem("editorFiles") || "null"); if (j && j.files && j.files.length) return j; } catch {} return { files: [{ id: 1, name: "Script 1", code: '-- Write Luau here, pick a device, then press Execute (Ctrl+Enter)\nlocal Players = game:GetService("Players")\nlocal player = Players.LocalPlayer\n\nprint("Hello from RhyoliteLoader,", player.Name)\n' }], active: 1, device: 0 }; },
    save(st) { try { localStorage.setItem("editorFiles", JSON.stringify(st)); } catch {} },
  };
  let st = store.load();
  let ui = null; // DOM refs while the editor is open
  let localDiags = [], remoteDiag = null, runtimeDiag = null;
  let checkTimer = null, checkSeq = 0, runSeq = 0;
  const output = []; // {kind, text, time}
  let panelTab = "output";
  const file = () => st.files.find(f => f.id === st.active) || st.files[0];

  function devices() { return (S.devices || []).slice().sort((a, b) => (b.active ? 1 : 0) - (a.active ? 1 : 0)); }
  function pickedDevice() {
    const list = devices();
    return list.find(d => d.id === st.device) || list.find(d => d.active) || null;
  }
  const verOK = d => { const [a, b] = String(d.bridge || "0").split(".").map(Number); return (a || 0) * 1000 + (b || 0) >= 1013; };

  /* ---------- view ---------- */
  function render(c) {
    c.innerHTML = "";
    const root = el("div", "ed");
    // top bar: tabs, device, execute
    const bar = el("div", "edbar"); const tabs = el("div", "edtabs");
    for (const f of st.files) {
      const t = el("div", "edtab" + (f.id === st.active ? " on" : ""));
      const nm = el("span", null, f.name); t.append(nm);
      if (st.files.length > 1) { const x = el("button", "edx", "×"); x.title = "Close"; x.onclick = e => { e.stopPropagation(); closeFile(f.id); }; t.append(x); }
      t.onclick = () => { st.active = f.id; store.save(st); remoteDiag = runtimeDiag = null; render(c); };
      nm.ondblclick = () => rename(f, nm);
      tabs.append(t);
    }
    const add = el("button", "edtab edadd", "+"); add.title = "New script"; add.onclick = () => { const id = Math.max(...st.files.map(f => f.id)) + 1; st.files.push({ id, name: "Script " + id, code: "" }); st.active = id; store.save(st); render(c); };
    tabs.append(add); bar.append(tabs, el("div", "grow"));
    const openB = el("button", "edbtn", "Open"); openB.title = "Open a .lua / .luau / .txt file";
    const fileIn = el("input"); fileIn.type = "file"; fileIn.accept = ".lua,.luau,.txt"; fileIn.hidden = true;
    openB.onclick = () => fileIn.click();
    fileIn.onchange = async () => { const f = fileIn.files[0]; if (!f) return; const id = Math.max(...st.files.map(x => x.id)) + 1; st.files.push({ id, name: f.name.replace(/\.(lua|luau|txt)$/i, ""), code: await f.text() }); st.active = id; store.save(st); render(c); };
    const saveB = el("button", "edbtn", "Save"); saveB.title = "Download this script as a .lua file";
    saveB.onclick = () => {
      // the Mac app's own window: its Save panel (WebKit there has no downloads)
      const mac = window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.rhyolite;
      if (mac) { mac.postMessage(JSON.stringify({ action: "save", name: file().name + ".lua", text: file().code })); return; }
      const a = document.createElement("a"); a.href = URL.createObjectURL(new Blob([file().code], { type: "text/plain" })); a.download = file().name + ".lua"; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 2000); };
    const dev = el("select", "edsel"); dev.title = "Which linked device runs the script";
    const run = el("button", "edrun"); run.innerHTML = '<svg class="i" viewBox="0 0 24 24"><polygon points="6 4 20 12 6 20 6 4" fill="currentColor"/></svg>Execute'; run.title = "Run on the picked device (Ctrl+Enter)";
    run.onclick = execute;
    bar.append(openB, saveB, fileIn, dev, run);
    root.append(bar);

    // code area
    const scroll = el("div", "edscroll"); const row = el("div", "edrow");
    const gut = el("div", "edgut"); const layer = el("div", "edlayer");
    const cur = el("div", "edcur"); const pre = el("pre", "edhl"); const ta = el("textarea", "edta");
    ta.spellcheck = false; ta.wrap = "off"; ta.setAttribute("autocapitalize", "off"); ta.setAttribute("autocomplete", "off");
    ta.value = file().code;
    layer.append(cur, pre, ta); row.append(gut, layer); scroll.append(row);
    const pop = el("div", "edpop"); pop.hidden = true; scroll.append(pop);
    root.append(scroll);

    // problems / output panel
    const panel = el("div", "edpanel"); const ptabs = el("div", "edptabs");
    const tProb = el("button", "edptab"), tOut = el("button", "edptab", "Output");
    const clear = el("button", "edbtn small", "Clear"); clear.onclick = () => { output.length = 0; drawPanel(); };
    ptabs.append(tProb, tOut, el("div", "grow"), clear);
    const plist = el("div", "edplist"); panel.append(ptabs, plist);
    tProb.onclick = () => { panelTab = "problems"; drawPanel(); }; tOut.onclick = () => { panelTab = "output"; drawPanel(); };
    root.append(panel);
    const status = el("div", "edstatus"); root.append(status);
    c.append(root);
    ui = { c, ta, pre, gut, cur, scroll, pop, dev, run, plist, tProb, tOut, status, clear };

    fillDevices(); refresh(); drawPanel();
    ta.addEventListener("input", onInput);
    ta.addEventListener("keydown", onKey);
    ta.addEventListener("click", () => { closePop(); caretInfo(); });
    ta.addEventListener("keyup", e => { if (!["ArrowUp", "ArrowDown", "Enter", "Tab", "Escape"].includes(e.key) || ui.pop.hidden) caretInfo(); });
    ta.addEventListener("blur", () => setTimeout(closePop, 150));
    dev.onchange = () => { st.device = Number(dev.value); store.save(st); remoteCheckSoon(); caretInfo(); };
    setTimeout(() => ta.focus(), 0);
  }

  function rename(f, span) {
    const inp = el("input", "edren"); inp.value = f.name; span.replaceWith(inp); inp.focus(); inp.select();
    const done = () => { f.name = inp.value.trim().slice(0, 40) || f.name; store.save(st); render(ui.c); };
    inp.onblur = done; inp.onkeydown = e => { if (e.key === "Enter") inp.blur(); if (e.key === "Escape") { inp.value = f.name; inp.blur(); } };
  }
  function closeFile(id) {
    const f = st.files.find(x => x.id === id);
    if (f && f.code.trim() && !confirmClose(f)) return;
    st.files = st.files.filter(x => x.id !== id);
    if (st.active === id) st.active = st.files[0].id;
    store.save(st); render(ui.c);
  }
  // closing a script with code in it needs a second click within 2 s
  let closeArm = null;
  function confirmClose(f) {
    if (closeArm === f.id) { closeArm = null; return true; }
    closeArm = f.id; toast(`Click × again to close "${f.name}" (its code is deleted)`); setTimeout(() => { if (closeArm === f.id) closeArm = null; }, 2000); return false;
  }

  function fillDevices() {
    if (!ui) return;
    const list = devices(); const sel = ui.dev; sel.innerHTML = "";
    if (!list.length) { const o = el("option", null, "No device linked"); o.value = 0; sel.append(o); sel.disabled = true; ui.run.disabled = true; return; }
    sel.disabled = false; ui.run.disabled = false;
    const picked = pickedDevice();
    for (const d of list) {
      const k = deviceKind(d);
      const o = el("option", null, `${k.name}${d.player && d.player !== "?" ? " · @" + d.player : ""}${d.executor ? " · " + d.executor : ""}${d.active ? " (shown)" : ""}`);
      o.value = d.id; if (picked && d.id === picked.id) o.selected = true; sel.append(o);
    }
  }

  /* ---------- drawing ---------- */
  const LH = 20;
  function diags() {
    const all = [...localDiags];
    for (const d of [remoteDiag, runtimeDiag]) if (d) { for (let i = all.length - 1; i >= 0; i--) if (all[i].line === d.line) all.splice(i, 1); all.unshift(d); }
    return all;
  }
  let drawQueued = false;
  function refresh() {
    if (drawQueued) return; drawQueued = true;
    requestAnimationFrame(() => {
      drawQueued = false; if (!ui) return;
      const code = ui.ta.value; const ds = diags();
      ui.pre.innerHTML = highlight(code, ds);
      const lines = code.split("\n").length; const bad = new Set(ds.filter(d => d.sev === "error").map(d => d.line));
      let g = ""; for (let i = 1; i <= lines; i++) g += `<div${bad.has(i) ? ' class="bad"' : ""}>${i}</div>`;
      ui.gut.innerHTML = g;
      ui.tProb.textContent = "Problems" + (ds.length ? ` (${ds.length})` : "");
      ui.tProb.classList.toggle("has", ds.some(d => d.sev === "error"));
      if (panelTab === "problems") drawPanel();
      caretInfo();
    });
  }
  function caretInfo() {
    if (!ui) return;
    const ta = ui.ta, before = ta.value.slice(0, ta.selectionStart); const line = before.split("\n").length; const col = before.length - before.lastIndexOf("\n");
    ui.cur.style.top = (line - 1) * LH + 8 + "px";
    const sel = ta.selectionEnd - ta.selectionStart; const ds = diags(); const errs = ds.filter(d => d.sev === "error").length;
    const d = pickedDevice();
    ui.status.innerHTML = "";
    ui.status.append(el("span", null, `Ln ${line}, Col ${col}${sel ? ` (${sel} selected)` : ""}`), el("span", null, "Luau"),
      el("span", errs ? "bad" : null, errs ? `${errs} problem${errs > 1 ? "s" : ""}` : "No problems"),
      el("span", "grow"), el("span", null, d ? (verOK(d) ? "Checked by Roblox on " + deviceKind(d).name : "Run the newest bridge on that device for Roblox's checks") : "Link a device to execute"));
  }
  function drawPanel() {
    if (!ui) return;
    ui.tProb.classList.toggle("on", panelTab === "problems"); ui.tOut.classList.toggle("on", panelTab === "output");
    ui.clear.hidden = panelTab !== "output";
    const l = ui.plist; l.innerHTML = "";
    if (panelTab === "problems") {
      const ds = diags();
      if (!ds.length) { l.append(el("div", "edempty", "No problems found")); return; }
      for (const d of ds) {
        const r = el("div", "edprob " + d.sev);
        r.append(el("span", "ic", d.sev === "error" ? "⨯" : "!"), el("span", "msg", d.msg), el("span", "src", (d.from === "roblox" ? "Roblox" : d.from === "runtime" ? "while running" : "check") + ` · Ln ${d.line}`));
        r.onclick = () => goLine(d.line); l.append(r);
      }
    } else {
      if (!output.length) { l.append(el("div", "edempty", "Output from print / warn and errors shows here when you execute")); return; }
      for (const o of output) { const r = el("div", "edout " + o.kind); r.append(el("span", "t", o.time), el("span", "m", o.text)); if (o.line) r.onclick = () => goLine(o.line); l.append(r); }
      l.scrollTop = l.scrollHeight;
    }
  }
  function goLine(n) {
    const ta = ui.ta; const lines = ta.value.split("\n"); let at = 0;
    for (let i = 0; i < n - 1 && i < lines.length; i++) at += lines[i].length + 1;
    ta.focus(); ta.setSelectionRange(at, at + (lines[n - 1] || "").length);
    ui.scroll.scrollTop = Math.max(0, (n - 5) * LH); caretInfo();
  }
  function log(kind, text, line) {
    const d = new Date(); output.push({ kind, text: String(text), line, time: d.toTimeString().slice(0, 8) });
    if (output.length > 800) output.splice(0, output.length - 800);
    if (ui && panelTab === "output") drawPanel();
  }

  /* ---------- typing ---------- */
  let localTimer = null;
  function onInput() {
    file().code = ui.ta.value; store.save(st);
    runtimeDiag = null;
    clearTimeout(localTimer); localTimer = setTimeout(() => { localDiags = check(ui.ta.value); refresh(); }, 120);
    refresh(); remoteCheckSoon(); suggest();
  }
  const insert = text => { document.execCommand("insertText", false, text); };
  function lineStart(v, at) { return v.lastIndexOf("\n", at - 1) + 1; }
  function onKey(e) {
    const ta = ui.ta, v = ta.value, a = ta.selectionStart, b = ta.selectionEnd;
    if (!ui.pop.hidden) {
      if (e.key === "ArrowDown" || e.key === "ArrowUp") { e.preventDefault(); movePop(e.key === "ArrowDown" ? 1 : -1); return; }
      // Tab always takes the suggestion; Enter only once one was picked (arrows / Ctrl+Space),
      // so typing "then" + Enter still starts a new line
      if (e.key === "Tab" || (e.key === "Enter" && popPicked)) { e.preventDefault(); acceptPop(); return; }
      if (e.key === "Enter") closePop();
      if (e.key === "Escape") { e.preventDefault(); closePop(); return; }
    }
    if ((e.ctrlKey || e.metaKey) && e.key === "Enter" || e.key === "F5") { e.preventDefault(); execute(); return; }
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s") { e.preventDefault(); toast("Saved (scripts save by themselves)"); return; }
    if ((e.ctrlKey || e.metaKey) && e.key === " ") { e.preventDefault(); suggest(true); return; }
    if ((e.ctrlKey || e.metaKey) && e.key === "/") { e.preventDefault(); toggleComment(); return; }
    if (e.key === "Tab") {
      e.preventDefault();
      if (a !== b && v.slice(a, b).includes("\n") || e.shiftKey) { indentLines(e.shiftKey ? -1 : 1); return; }
      insert("\t"); return;
    }
    if (e.key === "Enter") {
      e.preventDefault();
      const ls = lineStart(v, a); const line = v.slice(ls, a); const ind = (/^[\t ]*/.exec(line) || [""])[0];
      const opens = /(\bthen|\bdo|\belse|\brepeat|\bfunction\b[^)]*\)|[{(\[])\s*(--.*)?$/.test(line) && !/\bend\b\s*[)}\],]*\s*$/.test(line);
      const nextChar = v[a];
      if (opens && (nextChar === "}" || nextChar === ")" || nextChar === "]") && /[{(\[]\s*$/.test(line)) { insert("\n" + ind + "\t\n" + ind); const p = ta.selectionStart - ind.length - 1; ta.setSelectionRange(p, p); return; }
      if (opens && needsEnd(line)) {
        // close the block like Studio does, unless the next lines are already inside it
        // by indentation, like Studio: the block is already closed if the next line in it is indented
        // further, or is an end / until / else at the same indent
        const rest = v.slice(b).split("\n").slice(1); const nextLine = rest.find(l => l.trim()) || "";
        const width = x => x.replace(/\t/g, "    ").length;
        const nextInd = width((/^[\t ]*/.exec(nextLine) || [""])[0]), myInd = width(ind);
        const closed = nextLine.trim() && (nextInd > myInd || (nextInd === myInd && /^\s*(end|until|else|elseif)\b/.test(nextLine)));
        if (!closed) {
          const closeWord = /\brepeat\s*$/.test(line) ? "until " : "end";
          insert("\n" + ind + "\t\n" + ind + closeWord); const p = ta.selectionStart - ind.length - closeWord.length - 1; ta.setSelectionRange(p, p); return;
        }
      }
      insert("\n" + ind + (opens ? "\t" : "")); return;
    }
    const pairs = { "(": ")", "[": "]", "{": "}", '"': '"', "'": "'" };
    if (pairs[e.key] && !e.ctrlKey) {
      const after = v[a] || "";
      if ((e.key === '"' || e.key === "'") && after === e.key) { e.preventDefault(); ta.setSelectionRange(a + 1, a + 1); return; }
      if (a !== b) { e.preventDefault(); insert(e.key + v.slice(a, b) + pairs[e.key]); return; }
      if (/^$|[\s)\]},]/.test(after)) {
        if ((e.key === '"' || e.key === "'") && /\w/.test(v[a - 1] || "")) return;
        e.preventDefault(); insert(e.key + pairs[e.key]); ta.setSelectionRange(a + 1, a + 1); return;
      }
    }
    if ((e.key === ")" || e.key === "]" || e.key === "}") && v[a] === e.key && a === b) { e.preventDefault(); ta.setSelectionRange(a + 1, a + 1); return; }
    if (e.key === "Backspace" && a === b && pairs[v[a - 1]] && v[a] === pairs[v[a - 1]]) { e.preventDefault(); ta.setSelectionRange(a - 1, a + 1); insert(""); return; }
    // typing "end" / "else" lines up with the block they belong to
    if (/^[a-z]$/.test(e.key)) setTimeout(() => outdentKeyword(), 0);
  }
  function needsEnd(line) { return /(\bthen|\bdo|\brepeat|\bfunction\b[^)]*\))\s*(--.*)?$/.test(line); }
  function outdentKeyword() {
    const ta = ui.ta, v = ta.value, a = ta.selectionStart; const ls = lineStart(v, a); const line = v.slice(ls, a);
    const m = /^([\t ]+)(end|else|elseif|until)$/.exec(line); if (!m || v[a] && v[a] !== "\n") return;
    // indent of the line that opened the block
    const prev = v.slice(0, ls).split("\n"); let depth = 0, target = null;
    for (let i = prev.length - 2; i >= 0; i--) {
      const L = prev[i]; if (!L.trim()) continue;
      if (/^\s*(end|until)\b/.test(L)) depth++;
      if (/(\bthen|\bdo|\brepeat|\bfunction\b[^)]*\))\s*(--.*)?$/.test(L) && !/\bend\b/.test(L) || /^\s*(else|elseif)\b/.test(L)) {
        if (depth === 0) { target = (/^[\t ]*/.exec(L) || [""])[0]; break; }
        if (!/^\s*(else|elseif)\b/.test(L)) depth--;
      }
    }
    if (target == null || target === m[1]) return;
    ta.setSelectionRange(ls, ls + m[1].length); insert(target); const p = ls + target.length + m[2].length; ta.setSelectionRange(p, p);
  }
  function indentLines(dir) {
    const ta = ui.ta, v = ta.value; const a = lineStart(v, ta.selectionStart); let b = ta.selectionEnd; if (v[b - 1] === "\n") b--;
    const block = v.slice(a, b); const lines = block.split("\n");
    const out = lines.map(l => dir > 0 ? "\t" + l : l.replace(/^(\t| {1,4})/, "")).join("\n");
    ta.setSelectionRange(a, b); insert(out); ta.setSelectionRange(a, a + out.length);
  }
  function toggleComment() {
    const ta = ui.ta, v = ta.value; const a = lineStart(v, ta.selectionStart); let b = ta.selectionEnd; const endNl = v.indexOf("\n", b); b = endNl < 0 ? v.length : endNl;
    const lines = v.slice(a, b).split("\n"); const all = lines.filter(l => l.trim()).every(l => /^\s*--/.test(l));
    const out = lines.map(l => !l.trim() ? l : all ? l.replace(/^(\s*)-- ?/, "$1") : l.replace(/^(\s*)/, "$1-- ")).join("\n");
    ta.setSelectionRange(a, b); insert(out); ta.setSelectionRange(a, a + out.length);
  }

  /* ---------- suggestions ---------- */
  let popItems = [], popIndex = 0, popFrom = 0, popPicked = false;
  function suggest(force) {
    const ta = ui.ta, v = ta.value, a = ta.selectionStart;
    if (ta.selectionEnd !== a) return closePop();
    const before = v.slice(0, a); const m = /([A-Za-z_][A-Za-z0-9_]*)?$/.exec(before); const word = m[1] || "";
    const lineText = before.slice(before.lastIndexOf("\n") + 1);
    // inside a comment or a string: only GetService("...") names
    const svc = /GetService\(\s*["']([A-Za-z]*)$/.exec(lineText);
    if (!svc && (/--/.test(lineText.replace(/(["'])(?:\\.|(?!\1).)*\1/g, "")) || /(["'])(?:\\.|(?!\1).)*$/.test(lineText))) return closePop();
    const sep = before[before.length - word.length - 1];
    let pool;
    if (svc) pool = SERVICES.map(s => ({ t: s, k: "service" }));
    else if (sep === ":") pool = METHODS.map(s => ({ t: s, k: "method" }));
    else if (sep === ".") {
      const obj = (/([A-Za-z_][A-Za-z0-9_]*)\.[A-Za-z0-9_]*$/.exec(before) || [])[1];
      pool = (LIBS[obj] || MEMBERS).map(s => ({ t: s, k: LIBS[obj] ? "function" : "property" }));
    } else {
      if (!word && !force) return closePop();
      const seen = new Set(); pool = [];
      const addAll = (arr, k) => { for (const s of arr) if (!seen.has(s)) { seen.add(s); pool.push({ t: s, k }); } };
      addAll([...KW_CTRL, ...KW_OTHER], "keyword"); addAll([...GLOBALS], "global");
      addAll((v.match(/[A-Za-z_][A-Za-z0-9_]{2,}/g) || []).filter(s => s !== word), "name");
    }
    if (!svc && sep !== "." && sep !== ":" && (KW_CTRL.has(word) || KW_OTHER.has(word))) return closePop(); // a finished keyword
    const lw = (svc ? svc[1] : word).toLowerCase();
    let items = pool.filter(p => p.t.toLowerCase().startsWith(lw) && p.t !== (svc ? svc[1] : word));
    if (lw.length >= 3) items = items.concat(pool.filter(p => !p.t.toLowerCase().startsWith(lw) && p.t.toLowerCase().includes(lw)));
    if (!items.length || (!force && !svc && sep !== "." && sep !== ":" && word.length < 2)) return closePop();
    popItems = items.slice(0, 9); popIndex = 0; popFrom = a - (svc ? svc[1].length : word.length); popPicked = !!force;
    drawPop();
  }
  function drawPop() {
    const ta = ui.ta, pop = ui.pop; pop.innerHTML = "";
    popItems.forEach((p, i) => { const r = el("div", "edopt" + (i === popIndex ? " on" : "")); r.append(el("span", "k k-" + p.k, p.k[0].toUpperCase()), el("span", null, p.t)); r.onmousedown = e => { e.preventDefault(); popIndex = i; acceptPop(); }; pop.append(r); });
    // place it under the caret
    const before = ta.value.slice(0, popFrom); const line = before.split("\n").length; const lineText = before.slice(before.lastIndexOf("\n") + 1);
    const col = lineText.replace(/\t/g, "    ").length; const cw = charWidth();
    pop.style.left = (ui.gut.offsetWidth + 10 + col * cw - ui.scroll.scrollLeft) + "px";
    pop.style.top = (line * LH + 10 - ui.scroll.scrollTop) + "px";
    pop.hidden = false;
  }
  let cwCache = 0;
  function charWidth() { if (cwCache) return cwCache; const s = el("span", null, "x".repeat(50)); s.style.cssText = "font:13px/20px Consolas,'Cascadia Code',monospace;position:absolute;visibility:hidden;white-space:pre"; document.body.append(s); cwCache = s.getBoundingClientRect().width / 50; s.remove(); return cwCache; }
  function movePop(d) { popIndex = (popIndex + d + popItems.length) % popItems.length; popPicked = true; drawPop(); }
  function acceptPop() {
    const p = popItems[popIndex]; if (!p) return closePop();
    const ta = ui.ta; ta.setSelectionRange(popFrom, ta.selectionStart); insert(p.t); closePop();
  }
  function closePop() { if (ui) ui.pop.hidden = true; popItems = []; }

  /* ---------- checking on the device, executing ---------- */
  function remoteCheckSoon() {
    clearTimeout(checkTimer);
    checkTimer = setTimeout(() => {
      const d = pickedDevice(); if (!d || !verOK(d) || !ui) return;
      send({ type: "check", device: d.id, source: ui.ta.value, tag: "chk-" + (++checkSeq) });
    }, 900);
  }
  let running = null; // { tag, device, timer }
  function execute() {
    if (!ui) return;
    const d = pickedDevice();
    if (!d) return toast("Link a device first (run the bridge in Roblox)");
    const errs = diags().filter(x => x.sev === "error");
    if (errs.length && errs[0].from !== "runtime") { panelTab = "problems"; drawPanel(); toast("Fix the problems first (" + errs[0].msg + ")"); goLine(errs[0].line); return; }
    const tag = "run-" + (++runSeq);
    runtimeDiag = null; refresh();
    panelTab = "output";
    log("info", `▶ ${file().name} on ${deviceKind(d).name}${d.player && d.player !== "?" ? " (@" + d.player + ")" : ""}`);
    clearTimeout(running && running.timer);
    running = { tag, device: d.id, timer: setTimeout(() => { if (running && running.tag === tag) { log("error", verOK(d) ? "No answer from that device" : "No answer: run the newest bridge on that device (it can execute from the editor from version 1.13)"); running = null; } }, 6000) };
    send({ type: "execute", device: d.id, source: ui.ta.value, tag });
    ui.run.classList.add("busy"); setTimeout(() => ui && ui.run.classList.remove("busy"), 500);
  }
  function lineOf(msg) { const m = /:(\d+):/.exec(String(msg || "")); return m ? Number(m[1]) : null; }
  function cleanErr(msg) { return String(msg || "").replace(/^Editor:\d+:\s*/, "").replace(/^\[string "[^"]*"\]:\d+:\s*/, ""); }
  function diagAt(line, msg, from) {
    const code = ui ? ui.ta.value : file().code; const lines = code.split("\n"); let s = 0;
    for (let i = 0; i < line - 1 && i < lines.length; i++) s += lines[i].length + 1;
    const L = lines[line - 1] || ""; const ind = (/^[\t ]*/.exec(L) || [""])[0].length;
    return { s: s + ind, e: s + Math.max(L.length, ind + 1), line, msg, sev: "error", from };
  }
  function onMessage(m) {
    if (m.type === "check") {
      if (!String(m.tag || "").startsWith("chk-") || Number(m.tag.slice(4)) !== checkSeq) return;
      remoteDiag = !m.ok && m.error ? diagAt(m.line || lineOf(m.error) || 1, cleanErr(m.error), "roblox") : null;
      refresh(); return;
    }
    if (m.type === "exec") {
      if (m.check) return;
      const ours = running && running.tag === m.tag;
      if (m.started) { if (ours) clearTimeout(running.timer); if (!m.captured) log("info", "(this executor can't send print output back; it still shows in Roblox's console)"); return; }
      if (ours) { clearTimeout(running.timer); if (m.done || !m.ok) running = null; }
      if (m.ok && m.done) log("ok", `✓ Finished in ${m.ms} ms`);
      else if (!m.ok) {
        const line = m.line || lineOf(m.error);
        log("error", (m.done ? "Error while running: " : "Error: ") + cleanErr(m.error) + (line ? ` (line ${line})` : ""), line);
        if (line) { if (m.done) runtimeDiag = diagAt(line, cleanErr(m.error), "runtime"); else remoteDiag = diagAt(line, cleanErr(m.error), "roblox"); refresh(); }
      }
      return;
    }
    if (m.type === "output") log(m.kind === "warn" ? "warn" : "print", m.text);
  }

  return {
    render, onMessage, _check: check, // _check: used by tests
    devicesChanged() { if (ui && document.body.contains(ui.ta)) { fillDevices(); caretInfo(); } },
    closed() { ui = null; closePop(); },
    activity() { return file().name; },
    // the UI Builder hands its exported code over (it replaces that UI's earlier export)
    openScript(name, code) {
      name = String(name || "UI").slice(0, 40);
      let f = st.files.find(x => x.name === name && x.fromBuilder);
      if (f) f.code = code; else { f = { id: Math.max(...st.files.map(x => x.id)) + 1, name, code, fromBuilder: true }; st.files.push(f); }
      st.active = f.id; store.save(st); remoteDiag = runtimeDiag = null;
    },
  };
})();
