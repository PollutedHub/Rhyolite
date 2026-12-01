"use strict";
/* UI Builder: lay out a Rhyolite / Obsidian UI (tabs, groupboxes, toggles, sliders, ...) by clicking or dragging,
   then export it as ready-to-run Lua for Rhyolite, Obsidian, LinoriaLib, Rayfield, Fluent or Kavo (or as a
   JSON layout that can be imported again). */
const Builder = (() => {
  const KINDS = {
    toggle: { name: "Toggle", icon: "toggle-right" },
    checkbox: { name: "Checkbox", icon: "square-check" },
    button: { name: "Button", icon: "mouse-pointer-click" },
    slider: { name: "Slider", icon: "sliders-horizontal" },
    input: { name: "Input", icon: "text-cursor-input" },
    dropdown: { name: "Dropdown", icon: "chevrons-up-down" },
    label: { name: "Label", icon: "type" },
    divider: { name: "Divider", icon: "minus" },
    keybind: { name: "Keybind", icon: "keyboard" },
    color: { name: "Colour picker", icon: "palette" },
  };
  const HAS_FLAG = new Set(["toggle", "checkbox", "slider", "input", "dropdown", "keybind", "color"]);
  const HAS_TIP = new Set(["toggle", "checkbox", "button", "slider", "input", "dropdown"]);
  const TARGETS = [
    { id: "rhyolite", name: "Rhyolite", lang: "Lua", ext: "lua" },
    { id: "obsidian", name: "Obsidian", lang: "Lua", ext: "lua" },
    { id: "linoria", name: "LinoriaLib", lang: "Lua", ext: "lua" },
    { id: "rayfield", name: "Rayfield", lang: "Lua", ext: "lua" },
    { id: "fluent", name: "Fluent", lang: "Lua", ext: "lua" },
    { id: "kavo", name: "Kavo", lang: "Lua", ext: "lua" },
    { id: "json", name: "Layout", lang: "JSON", ext: "json" },
  ];
  const NOTES = {
    linoria: "LinoriaLib has no checkboxes or tab icons: checkboxes become toggles.",
    rayfield: "Rayfield has one column: right groupboxes come after the left ones. No tooltips.",
    fluent: "Fluent has one column and no dividers: labels become paragraphs.",
    kavo: "Kavo has no default values, dividers or mouse keybinds.",
    json: "Import this in the UI Builder to keep editing.",
  };

  /* ---------- state ---------- */
  const LUA_KW = new Set("and break do else elseif end false for function goto if in local nil not or repeat return then true until while continue".split(" "));
  let uid = 1;
  const nid = () => uid++;
  function defaults(t) {
    switch (t) {
      case "toggle": case "checkbox": return { text: KINDS[t].name, def: false };
      case "button": return { text: "Button" };
      case "slider": return { text: "Slider", def: 50, min: 0, max: 100, round: 0, suffix: "" };
      case "input": return { text: "Input", def: "", ph: "Type here" };
      case "dropdown": return { text: "Dropdown", values: ["Option 1", "Option 2", "Option 3"], def: "Option 1", multi: false };
      case "label": return { text: "Label" };
      case "keybind": return { text: "Keybind", key: "F", mode: "Toggle" };
      case "color": return { text: "Colour", color: "#7d55ff" };
      default: return {};
    }
  }
  function fresh() {
    uid = 1;
    const tab = { id: nid(), name: "Main", icon: "house", boxes: [] };
    const box = { id: nid(), name: "Groupbox", icon: "boxes", side: "left", items: [] };
    const box2 = { id: nid(), name: "Groupbox", icon: "boxes", side: "right", items: [] };
    tab.boxes.push(box, box2);
    const s = { lib: "rhyolite", win: { title: "My Script", footer: "version 1.0", icon: "", settings: true, folder: "MyScriptHub" }, tabs: [tab], tab: tab.id, sel: null };
    for (const t of ["toggle", "slider", "button"]) box.items.push(newItem(t, s));
    for (const t of ["dropdown", "keybind"]) box2.items.push(newItem(t, s));
    return s;
  }
  function newItem(t, s) {
    const it = { id: nid(), t, ...defaults(t) };
    if (HAS_FLAG.has(t)) it.flag = uniqueFlag(ident(it.text), s || st);
    return it;
  }
  function load() {
    try {
      const j = JSON.parse(localStorage.getItem("uiBuilder") || "null");
      if (j && valid(j)) { uid = maxId(j) + 1; return j; }
    } catch {}
    return fresh();
  }
  const valid = j => j && Array.isArray(j.tabs) && j.tabs.length && j.win && j.tabs.every(t => Array.isArray(t.boxes) && t.boxes.every(b => Array.isArray(b.items)));
  function maxId(j) { let m = 0; for (const t of j.tabs) { m = Math.max(m, t.id); for (const b of t.boxes) { m = Math.max(m, b.id); for (const i of b.items) m = Math.max(m, i.id); } } return m; }
  let st = null; // loaded at the end, once everything it uses exists
  const save = () => { try { localStorage.setItem("uiBuilder", JSON.stringify(st)); } catch {} };

  // undo / redo (typing in one field counts as one step)
  const hist = [], fut = [];
  let lastKey = "", lastAt = 0;
  function change(key) {
    const now = Date.now();
    if (!(key && key === lastKey && now - lastAt < 1200)) { hist.push(JSON.stringify(st)); if (hist.length > 100) hist.shift(); fut.length = 0; }
    lastKey = key || ""; lastAt = now;
  }
  function restore(json) { st = JSON.parse(json); uid = maxId(st) + 1; lastKey = ""; save(); draw(); }
  function undo() { if (hist.length) { fut.push(JSON.stringify(st)); restore(hist.pop()); } }
  function redo() { if (fut.length) { hist.push(JSON.stringify(st)); restore(fut.pop()); } }

  /* ---------- lookups ---------- */
  const curTab = () => st.tabs.find(t => t.id === st.tab) || st.tabs[0];
  function findItem(id) { for (const t of st.tabs) for (const b of t.boxes) { const i = b.items.findIndex(x => x.id === id); if (i >= 0) return { t, b, i, it: b.items[i] }; } return null; }
  function findBox(id) { for (const t of st.tabs) { const i = t.boxes.findIndex(b => b.id === id); if (i >= 0) return { t, b: t.boxes[i], i }; } return null; }
  const allItems = s => (s || st).tabs.flatMap(t => t.boxes.flatMap(b => b.items));
  function ident(s, fallback) {
    let v = String(s || "").replace(/[^A-Za-z0-9 _]/g, " ").trim().split(/\s+/).map(w => w ? w[0].toUpperCase() + w.slice(1) : "").join("");
    if (!v) v = fallback || "Element";
    if (/^\d/.test(v)) v = "_" + v;
    return LUA_KW.has(v) ? v + "_" : v;
  }
  function uniqueFlag(base, s, skip) {
    const used = new Set(allItems(s).filter(i => i !== skip && i.flag).map(i => i.flag));
    let f = base, n = 2; while (used.has(f)) f = base + n++;
    return f;
  }

  /* ---------- editing ---------- */
  function select(k, id) { st.sel = k ? { k, id } : null; save(); drawStage(); drawProps(); }
  function selected() {
    const s = st.sel; if (!s) return null;
    if (s.k === "item") { const f = findItem(s.id); return f && { k: "item", ...f }; }
    if (s.k === "box") { const f = findBox(s.id); return f && { k: "box", ...f }; }
    if (s.k === "tab") { const t = st.tabs.find(x => x.id === s.id); return t && { k: "tab", t }; }
    if (s.k === "win") return { k: "win" };
    return null;
  }
  function addTab() {
    change();
    const t = { id: nid(), name: "Tab " + (st.tabs.length + 1), icon: "layers", boxes: [] };
    st.tabs.push(t); st.tab = t.id; st.sel = { k: "tab", id: t.id }; save(); draw();
  }
  function addBox(side, tab, at) {
    change();
    tab = tab || curTab();
    if (!side) { const l = tab.boxes.filter(b => b.side !== "right").length, r = tab.boxes.length - l; side = r < l ? "right" : "left"; }
    const b = { id: nid(), name: "Groupbox", icon: "boxes", side, items: [] };
    placeBox(tab, b, side, at); st.tab = tab.id; st.sel = { k: "box", id: b.id }; save(); draw();
    return b;
  }
  // put a groupbox at position `at` among the boxes on that side
  function placeBox(tab, b, side, at) {
    b.side = side;
    const same = tab.boxes.filter(x => x.side === side);
    const before = at != null && at < same.length ? same[at] : null;
    if (before) tab.boxes.splice(tab.boxes.indexOf(before), 0, b); else tab.boxes.push(b);
  }
  function addItem(t, box, at) {
    change();
    let target = box;
    if (!target) {
      const s = selected();
      if (s && s.k === "item") { target = s.b; at = s.i + 1; }
      else if (s && s.k === "box") target = s.b;
      else target = curTab().boxes[0];
    }
    if (!target) { const tab = curTab(); target = { id: nid(), name: "Groupbox", icon: "boxes", side: "left", items: [] }; tab.boxes.push(target); }
    const it = newItem(t);
    target.items.splice(at == null ? target.items.length : at, 0, it);
    const owner = st.tabs.find(tb => tb.boxes.includes(target)); if (owner) st.tab = owner.id;
    st.sel = { k: "item", id: it.id }; save(); draw();
  }
  function moveItem(id, box, at) {
    const f = findItem(id); if (!f) return;
    change();
    f.b.items.splice(f.i, 1);
    if (f.b === box && at > f.i) at--;
    box.items.splice(Math.min(at, box.items.length), 0, f.it);
    st.sel = { k: "item", id }; save(); draw();
  }
  function moveBox(id, tab, side, at) {
    const f = findBox(id); if (!f) return;
    change();
    const sameBefore = f.t === tab && f.b.side === side ? tab.boxes.filter(x => x.side === side).indexOf(f.b) : -1;
    f.t.boxes.splice(f.i, 1);
    if (sameBefore >= 0 && at != null && at > sameBefore) at--;
    placeBox(tab, f.b, side, at);
    st.tab = tab.id; st.sel = { k: "box", id }; save(); draw();
  }
  function remove() {
    const s = selected(); if (!s) return;
    change();
    if (s.k === "item") { s.b.items.splice(s.i, 1); const n = s.b.items[Math.min(s.i, s.b.items.length - 1)]; st.sel = n ? { k: "item", id: n.id } : { k: "box", id: s.b.id }; }
    else if (s.k === "box") { s.t.boxes.splice(s.i, 1); st.sel = null; }
    else if (s.k === "tab" && st.tabs.length > 1) { const i = st.tabs.indexOf(s.t); st.tabs.splice(i, 1); st.tab = st.tabs[Math.max(0, i - 1)].id; st.sel = null; }
    save(); draw();
  }
  function duplicate() {
    const s = selected(); if (!s) return;
    change();
    const copyItem = it => { const c = { ...JSON.parse(JSON.stringify(it)), id: nid() }; if (c.flag) c.flag = uniqueFlag(c.flag.replace(/\d+$/, ""), st); return c; };
    if (s.k === "item") { const c = copyItem(s.it); s.b.items.splice(s.i + 1, 0, c); st.sel = { k: "item", id: c.id }; }
    else if (s.k === "box") { const c = { ...s.b, id: nid(), items: [] }; s.t.boxes.splice(s.i + 1, 0, c); for (const it of s.b.items) c.items.push(copyItem(it)); st.sel = { k: "box", id: c.id }; }
    else if (s.k === "tab") { const c = { ...s.t, id: nid(), name: s.t.name + " copy", boxes: [] }; for (const b of s.t.boxes) { const nb = { ...b, id: nid(), items: [] }; for (const it of b.items) nb.items.push(copyItem(it)); c.boxes.push(nb); } st.tabs.splice(st.tabs.indexOf(s.t) + 1, 0, c); st.tab = c.id; st.sel = { k: "tab", id: c.id }; }
    save(); draw();
  }
  function shift(d) {
    const s = selected(); if (!s) return;
    const swap = (arr, i, j) => { if (j < 0 || j >= arr.length) return false; change(); [arr[i], arr[j]] = [arr[j], arr[i]]; return true; };
    let ok = false;
    if (s.k === "item") ok = swap(s.b.items, s.i, s.i + d);
    else if (s.k === "tab") { const i = st.tabs.indexOf(s.t); ok = swap(st.tabs, i, i + d); }
    else if (s.k === "box") {
      const same = s.t.boxes.filter(x => x.side === s.b.side); const j = same.indexOf(s.b) + d;
      if (j >= 0 && j < same.length) ok = swap(s.t.boxes, s.i, s.t.boxes.indexOf(same[j]));
    }
    if (ok) { save(); draw(); }
  }

  /* ---------- view ---------- */
  let ui = null;
  function render(c) {
    c.innerHTML = "";
    const root = el("div", "ub");
    const bar = el("div", "ubbar");
    const seg = el("div", "seg"); seg.title = "Which UI library the preview looks like (and exports to by default)";
    for (const [id, name] of [["rhyolite", "Rhyolite"], ["obsidian", "Obsidian"]]) {
      const b = el("button", st.lib === id ? "on" : "", name);
      b.onclick = () => { change(); st.lib = id; save(); draw(); };
      seg.append(b);
    }
    const btn = (txt, title, fn, cls) => { const b = el("button", "ubtn" + (cls ? " " + cls : ""), txt); b.title = title; b.onclick = fn; return b; };
    const fileIn = el("input"); fileIn.type = "file"; fileIn.accept = ".json"; fileIn.hidden = true;
    fileIn.onchange = async () => {
      const f = fileIn.files[0]; fileIn.value = ""; if (!f) return;
      try { const j = JSON.parse(await f.text()); const lay = j.layout || j; if (!valid(lay)) throw 0; change(); st = { lib: lay.lib || "rhyolite", win: { ...fresh().win, ...lay.win }, tabs: lay.tabs, tab: lay.tabs[0].id, sel: null }; uid = maxId(st) + 1; save(); draw(); }
      catch { alert("That isn't a UI Builder layout"); }
    };
    bar.append(el("b", null, "UI Builder"), seg, el("div", "grow"),
      btn("Undo", "Undo (Ctrl+Z)", undo), btn("Redo", "Redo (Ctrl+Y)", redo),
      btn("New", "Start over (Undo brings it back)", () => { change(); const lib = st.lib; st = fresh(); st.lib = lib; save(); draw(); }),
      btn("Import", "Open a layout exported as JSON", () => fileIn.click()), fileIn,
      btn("Export", "Get the code", openExport, "pri"));
    const pal = el("div", "ubpal"), stage = el("div", "ubstage"), props = el("div", "ubprops");
    root.append(bar, pal, stage, props); c.append(root);
    ui = { c, root, pal, stage, props };
    drawPalette(); drawStage(); drawProps();
  }
  function draw() { if (ui && ui.root.isConnected) render(ui.c); }

  let drag = null; // { k: "new", t } | { k: "item", id } | { k: "box", id } | { k: "newbox" } | { k: "newtab" }
  const clearDrop = () => document.querySelectorAll(".ubdrop,.ubtab-drop").forEach(x => x.classList.contains("ubdrop") ? x.remove() : x.classList.remove("ubtab-drop"));
  function startDrag(ev, d) { drag = d; ev.dataTransfer.effectAllowed = "copyMove"; try { ev.dataTransfer.setData("text/plain", ""); } catch {} ev.stopPropagation(); }
  function endDrag() { drag = null; clearDrop(); }
  // where among `kids` the pointer is (index to insert at)
  function slot(kids, y) { for (let i = 0; i < kids.length; i++) { const r = kids[i].getBoundingClientRect(); if (y < r.top + r.height / 2) return i; } return kids.length; }
  function showLine(parent, kids, i) { clearDrop(); const d = el("div", "ubdrop"); if (i < kids.length) parent.insertBefore(d, kids[i]); else parent.append(d); }

  function drawPalette() {
    const p = ui.pal; p.innerHTML = "";
    const item = (name, icon, d, click) => {
      const b = el("div", "ubp"); b.append(iconEl(icon), el("span", null, name));
      b.draggable = true; b.ondragstart = ev => startDrag(ev, d); b.ondragend = endDrag; b.onclick = click;
      return b;
    };
    p.append(el("div", "ubh", "Layout"),
      item("Tab", "panel-top", { k: "newtab" }, addTab),
      item("Groupbox", "square", { k: "newbox" }, () => addBox()));
    p.append(el("div", "ubh", "Elements"));
    for (const [t, k] of Object.entries(KINDS)) p.append(item(k.name, k.icon, { k: "new", t }, () => addItem(t)));
    p.append(el("div", "ubhint", "Click to add, or drag into the preview"));
    icons();
  }

  function itemView(it) {
    switch (it.t) {
      case "toggle": { const r = el("div", "row" + (it.def ? " on" : "") + (it.risky ? " risky" : "")); r.append(el("span", "t", it.text), el("div", "sw")); return r; }
      case "checkbox": { const r = el("div", "row" + (it.def ? " on" : "") + (it.risky ? " risky" : "")); const b = el("div", "cb"); b.innerHTML = check; r.append(b, el("span", "t", it.text)); return r; }
      case "button": { const w = el("div", "btns"); w.append(el("button", "btn" + (it.risky ? " risky" : ""), it.text)); return w; }
      case "slider": {
        const w = el("div", "sl"), top = el("div", "top2"); top.append(el("span", null, it.text), el("span", null, fmt(it.def, it.round) + "/" + fmt(it.max, it.round) + (it.suffix || "")));
        const bar = el("div", "bar"), fill = el("i"); const p = it.max > it.min ? (it.def - it.min) / (it.max - it.min) : 0; fill.style.width = Math.max(0, Math.min(1, p)) * 100 + "%"; bar.append(fill);
        w.append(top, bar); return w;
      }
      case "input": { const w = el("div", "fld"); if (it.text) w.append(el("div", "lt", it.text)); const i = el("input", "inp"); i.readOnly = true; i.tabIndex = -1; i.placeholder = it.ph || ""; i.value = it.def || ""; w.append(i); return w; }
      case "dropdown": {
        const w = el("div", "fld dd"); if (it.text) w.append(el("div", "lt", it.text));
        const box = el("div", "box"); const v = it.multi ? (Array.isArray(it.def) && it.def.length ? it.def.join(", ") : "---") : (it.def || "---");
        box.append(el("span", null, v)); box.insertAdjacentHTML("beforeend", '<svg class="i" viewBox="0 0 24 24"><path d="m6 9 6 6 6-6"/></svg>'); w.append(box); return w;
      }
      case "label": { const w = el("div", "lbl"); w.append(el("span", "t" + (it.wrap ? " wrap" : ""), it.text)); return w; }
      case "divider": return el("div", "dv");
      case "keybind": { const w = el("div", "lbl"), a = el("div", "addons"); a.append(el("div", "kp", KEYSHOW[it.key] || it.key || "None")); w.append(el("span", "t", it.text), a); return w; }
      case "color": { const w = el("div", "lbl"), a = el("div", "addons"), s = el("div", "sv"); s.style.background = it.color; a.append(s); w.append(el("span", "t", it.text), a); return w; }
    }
    return el("div", "muted", it.t);
  }

  function drawStage() {
    const s = ui.stage; const keep = s.querySelector(".ubw-page"); const scroll = keep ? keep.scrollTop : 0;
    s.innerHTML = "";
    const sel = st.sel || {};
    const w = el("div", "ubw " + (st.lib === "obsidian" ? "obs" : "rhy"));
    // top: icon + title, search
    const top = el("div", "ubw-top"), ttl = el("div", "ubw-ttl" + (sel.k === "win" ? " ubsel" : ""));
    ttl.append(el("span", "ubw-ico"), el("b", null, st.win.title || "Title")); ttl.title = "Window settings"; ttl.onclick = () => select("win");
    const srch = el("div", "ubw-srch"); srch.append(iconEl("search"), el("span", null, "Search"));
    top.append(ttl, srch);
    // tabs
    const mid = el("div", "ubw-mid"), tabs = el("div", "ubw-tabs");
    for (const t of st.tabs) {
      const b = el("button", "tabb" + (t.id === curTab().id ? " on" : "") + (sel.k === "tab" && sel.id === t.id ? " ubsel" : ""));
      b.append(iconEl(t.icon), el("span", null, t.name || "Tab"));
      b.onclick = () => { st.tab = t.id; select("tab", t.id); };
      // drop a groupbox on a tab to move it there
      b.ondragover = ev => { if (!drag || drag.k !== "box") return; ev.preventDefault(); clearDrop(); b.classList.add("ubtab-drop"); };
      b.ondrop = ev => { if (!drag || drag.k !== "box") return; ev.preventDefault(); const f = findBox(drag.id); const id = drag.id; endDrag(); if (f) moveBox(id, t, f.b.side, null); };
      tabs.append(b);
    }
    const plus = el("button", "ubw-add", "+ Tab"); plus.onclick = addTab; tabs.append(plus);
    tabs.ondragover = ev => { if (drag && drag.k === "newtab") { ev.preventDefault(); plus.classList.add("ubtab-drop"); } };
    tabs.ondragleave = () => plus.classList.remove("ubtab-drop");
    tabs.ondrop = ev => { if (drag && drag.k === "newtab") { ev.preventDefault(); endDrag(); addTab(); } };
    // page: two columns of groupboxes
    const page = el("div", "ubw-page"), cols = el("div", "cols");
    const tab = curTab();
    for (const side of ["left", "right"]) {
      const col = el("div", "col ubcol");
      for (const b of tab.boxes.filter(x => (x.side === "right" ? "right" : "left") === side)) col.append(boxView(tab, b, sel));
      const kids = () => [...col.querySelectorAll(":scope > .gb")];
      col.ondragover = ev => { if (!drag || (drag.k !== "box" && drag.k !== "newbox")) return; ev.preventDefault(); showLine(col, kids(), slot(kids(), ev.clientY)); };
      col.ondrop = ev => {
        if (!drag || (drag.k !== "box" && drag.k !== "newbox")) return; ev.preventDefault();
        const at = slot(kids(), ev.clientY), d = drag; endDrag();
        if (d.k === "newbox") addBox(side, tab, at); else moveBox(d.id, tab, side, at);
      };
      if (!col.children.length) { const e = el("div", "ubempty", "Drop a groupbox here"); e.onclick = () => addBox(side, tab); col.append(e); }
      cols.append(col);
    }
    page.append(cols); mid.append(tabs, page);
    const foot = el("div", "ubw-foot", st.win.footer || "");
    w.append(top, mid, foot); s.append(w);
    page.scrollTop = scroll;
    icons();
  }
  function boxView(tab, b, sel) {
    const g = el("section", "gb" + (sel.k === "box" && sel.id === b.id ? " ubsel" : ""));
    const h = el("header"); if (b.icon) h.append(iconEl(b.icon)); h.append(el("span", null, b.name || "Groupbox"));
    h.draggable = true; h.ondragstart = ev => startDrag(ev, { k: "box", id: b.id }); h.ondragend = endDrag;
    h.onclick = () => select("box", b.id);
    const body = el("div", "body");
    for (const it of b.items) {
      const w = el("div", "ubi" + (sel.k === "item" && sel.id === it.id ? " ubsel" : ""));
      w.append(itemView(it)); if (it.tip) w.title = it.tip;
      w.draggable = true; w.ondragstart = ev => startDrag(ev, { k: "item", id: it.id }); w.ondragend = endDrag;
      w.onclick = ev => { ev.stopPropagation(); select("item", it.id); };
      body.append(w);
    }
    if (!b.items.length) body.append(el("div", "ubempty", "Drop elements here"));
    const kids = () => [...body.querySelectorAll(":scope > .ubi")];
    body.ondragover = ev => { if (!drag || (drag.k !== "item" && drag.k !== "new")) return; ev.preventDefault(); ev.stopPropagation(); showLine(body, kids(), slot(kids(), ev.clientY)); };
    body.ondrop = ev => {
      if (!drag || (drag.k !== "item" && drag.k !== "new")) return; ev.preventDefault(); ev.stopPropagation();
      const at = slot(kids(), ev.clientY), d = drag; endDrag();
      if (d.k === "new") addItem(d.t, b, at); else moveItem(d.id, b, at);
    };
    body.onclick = ev => { if (ev.target === body || ev.target.classList.contains("ubempty")) select("box", b.id); };
    g.append(h, body); return g;
  }

  /* ---------- properties ---------- */
  function drawProps() {
    const p = ui.props; p.innerHTML = "";
    const s = selected() || { k: "win" };
    const set = (obj, key, v, redraw) => { change((st.sel ? st.sel.k + st.sel.id : "win") + key); obj[key] = v; save(); if (redraw) draw(); else drawStage(); };
    const field = (label, node, note) => { const f = el("div", "ubf"); f.append(el("label", null, label), node); if (note) f.append(note); p.append(f); return f; };
    const text = (label, obj, key, opts = {}) => {
      const i = el("input", "inp"); i.value = obj[key] ?? ""; if (opts.ph) i.placeholder = opts.ph; i.spellcheck = false;
      i.oninput = () => { const v = opts.fix ? opts.fix(i.value) : i.value; if (v !== i.value) i.value = v; set(obj, key, v); };
      return field(label, i);
    };
    const num = (label, obj, key, after) => {
      const i = el("input", "inp"); i.type = "number"; i.value = obj[key] ?? 0; i.step = "any";
      i.oninput = () => { if (i.value === "" || isNaN(+i.value)) return; set(obj, key, +i.value); if (after) after(); };
      return field(label, i);
    };
    const sw = (label, obj, key, redraw) => {
      const r = el("div", "row" + (obj[key] ? " on" : "")); r.append(el("span", "t", label), el("div", "sw"));
      r.onclick = () => { r.classList.toggle("on"); set(obj, key, r.classList.contains("on"), redraw); };
      p.append(r); return r;
    };
    const seg = (label, opts, cur, pick) => {
      const sg = el("div", "seg");
      for (const [v, name] of opts) { const b = el("button", v === cur ? "on" : "", name); b.onclick = () => pick(v); sg.append(b); }
      return field(label, sg);
    };
    const actions = (...list) => { const r = el("div", "ubacts"); for (const [txt, fn, cls] of list) { const b = el("button", "ubtn" + (cls ? " " + cls : ""), txt); b.onclick = fn; r.append(b); } p.append(r); };

    if (s.k === "win") {
      p.append(el("div", "ubtitle", "Window"));
      text("Title", st.win, "title");
      text("Footer", st.win, "footer");
      text("Icon (Roblox image ID)", st.win, "icon", { ph: "95816097006870", fix: v => v.replace(/\D/g, "") });
      sw("UI Settings tab (themes, configs, menu key)", st.win, "settings");
      text("Config folder", st.win, "folder", { fix: v => v.replace(/[\\:*?"<>|]/g, "") });
      return;
    }
    if (s.k === "tab") {
      p.append(el("div", "ubtitle", "Tab"));
      text("Name", s.t, "name");
      text("Icon (lucide.dev name)", s.t, "icon", { ph: "house" });
      actions(["Move up", () => shift(-1)], ["Move down", () => shift(1)]);
      actions(["Duplicate", duplicate], ...(st.tabs.length > 1 ? [["Delete", remove, "risky"]] : []));
      return;
    }
    if (s.k === "box") {
      p.append(el("div", "ubtitle", "Groupbox"));
      text("Name", s.b, "name");
      text("Icon (lucide.dev name)", s.b, "icon", { ph: "boxes" });
      seg("Side", [["left", "Left"], ["right", "Right"]], s.b.side === "right" ? "right" : "left", v => { if (v !== s.b.side) moveBox(s.b.id, s.t, v, null); });
      actions(["Move up", () => shift(-1)], ["Move down", () => shift(1)]);
      actions(["Duplicate", duplicate], ["Delete", remove, "risky"]);
      return;
    }
    const it = s.it;
    p.append(el("div", "ubtitle", KINDS[it.t].name));
    if (it.t !== "divider") text("Text", it, "text");
    if (HAS_FLAG.has(it.t)) {
      const warn = el("div", "ubwarn");
      const check2 = () => { warn.textContent = allItems().some(x => x !== it && x.flag === it.flag) ? "Another element already uses this ID" : !it.flag ? "Needs an ID" : ""; };
      const f = text("ID (Toggles / Options key)", it, "flag", { fix: v => v.replace(/[^A-Za-z0-9_]/g, "") }); f.append(warn); check2();
      f.querySelector("input").addEventListener("input", check2);
    }
    if (HAS_TIP.has(it.t)) text("Tooltip", it, "tip");
    switch (it.t) {
      case "toggle": case "checkbox": sw("On by default", it, "def"); sw("Risky (red text)", it, "risky"); break;
      case "button": sw("Risky (red text)", it, "risky"); sw("Double click to confirm", it, "dbl"); break;
      case "slider": {
        const r = el("div", "ubrow2"); p.append(r);
        const keep = () => { if (it.def < it.min) it.def = it.min; if (it.def > it.max) it.def = it.max; };
        for (const [l, k] of [["Min", "min"], ["Max", "max"], ["Default", "def"], ["Decimals", "round"]]) { const f = num(l, it, k, () => { if (k === "round") it.round = Math.max(0, Math.min(6, Math.round(it.round))); keep(); drawStage(); }); r.append(f); }
        text("Suffix", it, "suffix", { ph: "%" });
        break;
      }
      case "input": text("Default", it, "def"); text("Placeholder", it, "ph"); sw("Numbers only", it, "num"); sw("Only when Enter is pressed", it, "fin"); break;
      case "dropdown": {
        const ta = el("textarea", "inp ubta"); ta.value = it.values.join("\n"); ta.spellcheck = false;
        ta.oninput = () => {
          const vals = ta.value.split("\n").map(x => x.trim()).filter(Boolean);
          change("vals" + it.id); it.values = vals;
          if (it.multi) it.def = (it.def || []).filter(v => vals.includes(v)); else if (!vals.includes(it.def)) it.def = vals[0] || "";
          save(); drawStage(); drawDefaults();
        };
        field("Options (one per line)", ta);
        sw("Pick more than one", it, "multi");
        p.lastChild.addEventListener("click", () => { it.def = it.multi ? (it.def ? [it.def].flat().filter(v => it.values.includes(v)) : []) : ([it.def].flat()[0] || it.values[0] || ""); save(); draw(); });
        const holder = el("div"); p.append(holder);
        const drawDefaults = () => {
          holder.innerHTML = "";
          const sg = el("div", "seg"); const cur = [it.def].flat();
          for (const v of it.values) {
            const b = el("button", cur.includes(v) ? "on" : "", v);
            b.onclick = () => { change(); if (it.multi) { const set2 = new Set(it.def || []); set2.has(v) ? set2.delete(v) : set2.add(v); it.def = it.values.filter(x => set2.has(x)); } else it.def = v; save(); drawStage(); drawDefaults(); };
            sg.append(b);
          }
          const f = el("div", "ubf"); f.append(el("label", null, "Default"), sg); holder.append(f);
        };
        drawDefaults();
        break;
      }
      case "label": sw("Wrap long text", it, "wrap"); break;
      case "keybind": {
        const k = el("button", "ubtn ubkey", KEYSHOW[it.key] || it.key || "None"); k.title = "Click, then press a key (Esc for none)";
        k.onclick = () => {
          k.textContent = "Press a key..."; k.classList.add("pri");
          const done = name => { window.removeEventListener("keydown", kd, true); window.removeEventListener("mousedown", md, true); k.classList.remove("pri"); if (name) set(it, "key", name); k.textContent = KEYSHOW[it.key] || it.key || "None"; };
          const kd = e2 => { e2.preventDefault(); e2.stopPropagation(); done(e2.key === "Escape" ? "None" : keyName(e2)); };
          const md = e2 => { if (e2.target === k) return; e2.preventDefault(); e2.stopPropagation(); done(e2.button === 0 ? "MB1" : e2.button === 2 ? "MB2" : null); };
          setTimeout(() => { window.addEventListener("keydown", kd, true); window.addEventListener("mousedown", md, true); });
        };
        field("Key", k);
        seg("Mode", [["Toggle", "Toggle"], ["Hold", "Hold"], ["Always", "Always"]], it.mode, v => { set(it, "mode", v); drawProps(); });
        break;
      }
      case "color": {
        const c = el("input", "ubcolor"); c.type = "color"; c.value = it.color || "#ffffff";
        c.oninput = () => set(it, "color", c.value);
        field("Default colour", c);
        break;
      }
    }
    if (it.t !== "label" && it.t !== "divider") {
      const ta = el("textarea", "inp ubta ubcode-in"); ta.spellcheck = false; ta.value = it.cb ?? defaultCb(it); ta.placeholder = "-- Lua, runs when it changes";
      ta.oninput = () => set(it, "cb", ta.value);
      ta.onkeydown = ev => { if (ev.key === "Tab") { ev.preventDefault(); const a = ta.selectionStart; ta.setRangeText("\t", a, ta.selectionEnd, "end"); ta.oninput(); } };
      field(it.t === "button" ? "When pressed (Lua)" : "When it changes (Lua, the new value is Value)", ta);
    }
    actions(["Move up", () => shift(-1)], ["Move down", () => shift(1)]);
    actions(["Duplicate", duplicate], ["Delete", remove, "risky"]);
  }
  function defaultCb(it) {
    if (it.t === "button") return `print(${q(it.text + " pressed")})`;
    return `print(${q((it.text || KINDS[it.t].name) + ":")}, Value)`;
  }

  /* ---------- export ---------- */
  const q = s => '"' + String(s ?? "").replace(/\\/g, "\\\\").replace(/"/g, '\\"').replace(/\r/g, "").replace(/\n/g, "\\n") + '"';
  const keyOf = s => /^[A-Za-z_][A-Za-z0-9_]*$/.test(s) && !LUA_KW.has(s) ? s : "[" + q(s) + "]";
  const index = (tbl, s) => /^[A-Za-z_][A-Za-z0-9_]*$/.test(s) && !LUA_KW.has(s) ? tbl + "." + s : tbl + "[" + q(s) + "]";
  const n = v => { const x = Number(v); return isFinite(x) ? String(x) : "0"; };
  const rgb = hex => { const v = parseInt(String(hex || "#ffffff").slice(1), 16) || 0; return `Color3.fromRGB(${v >> 16 & 255}, ${v >> 8 & 255}, ${v & 255})`; };
  const luaList = arr => "{ " + arr.map(q).join(", ") + " }";
  const cbBody = it => (it.cb ?? defaultCb(it)).replace(/\s+$/, "");
  function fn(it, args, ind) {
    const body = cbBody(it);
    if (!body.trim()) return `function(${args}) end`;
    return `function(${args})\n` + body.split("\n").map(l => ind + "\t" + l).join("\n") + `\n${ind}end`;
  }
  // a Lua table literal spread over lines: [["Text", '"x"'], ...] (null values are skipped)
  function tbl(pairs, ind) {
    const ps = pairs.filter(p => p && p[1] != null);
    return "{\n" + ps.map(([k, v]) => `${ind}\t${k} = ${v},`).join("\n") + `\n${ind}}`;
  }
  function names() {
    // unique Lua variable names for tabs and groupboxes
    const used = new Set(["Library", "Window", "Tabs", "Options", "Toggles", "ThemeManager", "SaveManager", "InterfaceManager", "Rayfield", "Fluent", "MenuGroup"]);
    const pick = base => { let v = base, i = 2; while (used.has(v)) v = base + i++; used.add(v); return v; };
    const tab = new Map(), box = new Map();
    for (const t of st.tabs) {
      tab.set(t.id, pick(ident(t.name, "Tab") + "Tab"));
      let l = 0, r = 0;
      for (const b of t.boxes) box.set(b.id, pick(ident(t.name, "Tab") + (b.side === "right" ? "Right" : "Left") + (b.side === "right" ? ++r : ++l)));
    }
    return { tab, box };
  }
  const ordered = t => [...t.boxes.filter(b => b.side !== "right"), ...t.boxes.filter(b => b.side === "right")];
  const settingsKey = () => { let k = "UI Settings", i = 2; while (st.tabs.some(t => t.name === k)) k = "UI Settings " + i++; return k; };
  const folder = () => (st.win.folder || "MyScriptHub").trim() || "MyScriptHub";

  function exportObsidian(lib) {
    const lin = lib === "linoria";
    const repo = { rhyolite: "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/", obsidian: "https://raw.githubusercontent.com/deividcomsono/Obsidian/main/", linoria: "https://raw.githubusercontent.com/mstudio45/LinoriaLib/main/" }[lib];
    const o = [];
    o.push(`local repo = ${q(repo)}`, `local Library = loadstring(game:HttpGet(repo .. "Library.lua"))()`);
    if (st.win.settings) o.push(`local ThemeManager = loadstring(game:HttpGet(repo .. "addons/ThemeManager.lua"))()`, `local SaveManager = loadstring(game:HttpGet(repo .. "addons/SaveManager.lua"))()`);
    o.push("", "local Options = Library.Options", "local Toggles = Library.Toggles", "");
    const win = lin
      ? [["Title", q(st.win.title)], ["Center", "true"], ["AutoShow", "true"], ["Resizable", "true"], ["ShowCustomCursor", "true"], ["NotifySide", '"Right"']]
      : [["Title", q(st.win.title)], ["Footer", q(st.win.footer)], st.win.icon ? ["Icon", n(st.win.icon)] : null, ["NotifySide", '"Right"'], ["ShowCustomCursor", "true"]];
    o.push("local Window = Library:CreateWindow(" + tbl(win, "") + ")", "");
    const N = names(), sk = settingsKey();
    o.push("local Tabs = {");
    for (const t of st.tabs) o.push(`\t${keyOf(t.name)} = Window:AddTab(${q(t.name)}${!lin && t.icon ? ", " + q(t.icon) : ""}),`);
    if (st.win.settings) o.push(`\t${keyOf(sk)} = Window:AddTab(${q(sk)}${lin ? "" : ', "settings"'}),`);
    o.push("}");
    for (const t of st.tabs) {
      const T = index("Tabs", t.name);
      for (const b of ordered(t)) {
        const B = N.box.get(b.id);
        o.push("", `local ${B} = ${T}:Add${b.side === "right" ? "Right" : "Left"}Groupbox(${q(b.name)}${!lin && b.icon ? ", " + q(b.icon) : ""})`);
        for (const it of b.items) o.push(obsItem(it, B, lin));
      }
    }
    if (st.win.settings) {
      const S = index("Tabs", sk);
      o.push("", `local MenuGroup = ${S}:AddLeftGroupbox("Menu"${lin ? "" : ', "wrench"'})`,
        `MenuGroup:AddToggle("KeybindMenuOpen", {`, `\tDefault = Library.KeybindFrame.Visible,`, `\tText = "Open Keybind Menu",`, `\tCallback = function(Value)`, `\t\tLibrary.KeybindFrame.Visible = Value`, `\tend,`, `})`,
        `MenuGroup:AddLabel("Menu bind"):AddKeyPicker("MenuKeybind", { Default = "RightShift", NoUI = true, Text = "Menu keybind" })`,
        `MenuGroup:AddButton("Unload", function()`, `\tLibrary:Unload()`, `end)`, "",
        `Library.ToggleKeybind = Options.MenuKeybind`, "",
        `ThemeManager:SetLibrary(Library)`, `SaveManager:SetLibrary(Library)`, `SaveManager:IgnoreThemeSettings()`, `SaveManager:SetIgnoreIndexes({ "MenuKeybind" })`,
        `ThemeManager:SetFolder(${q(folder())})`, `SaveManager:SetFolder(${q(folder() + "/" + "game")})`,
        `SaveManager:BuildConfigSection(${S})`, `ThemeManager:ApplyToTab(${S})`, `SaveManager:LoadAutoloadConfig()`);
    }
    return o.join("\n") + "\n";
  }
  function obsItem(it, B, lin) {
    const tip = it.tip ? q(it.tip) : null;
    switch (it.t) {
      case "toggle": case "checkbox":
        return `${B}:Add${it.t === "checkbox" && !lin ? "Checkbox" : "Toggle"}(${q(it.flag)}, ` + tbl([["Text", q(it.text)], ["Default", it.def ? "true" : "false"], ["Tooltip", tip], it.risky ? ["Risky", "true"] : null, ["Callback", fn(it, "Value", "\t")]], "") + ")";
      case "button":
        return `${B}:AddButton(` + tbl([["Text", q(it.text)], ["Func", fn(it, "", "\t")], ["DoubleClick", it.dbl ? "true" : "false"], ["Tooltip", tip], it.risky && !lin ? ["Risky", "true"] : null], "") + ")";
      case "slider":
        return `${B}:AddSlider(${q(it.flag)}, ` + tbl([["Text", q(it.text)], ["Default", n(it.def)], ["Min", n(it.min)], ["Max", n(it.max)], ["Rounding", n(it.round || 0)], ["Compact", "false"], it.suffix ? ["Suffix", q(it.suffix)] : null, ["Tooltip", tip], ["Callback", fn(it, "Value", "\t")]], "") + ")";
      case "input":
        return `${B}:AddInput(${q(it.flag)}, ` + tbl([["Text", q(it.text)], ["Default", q(it.def)], ["Numeric", it.num ? "true" : "false"], ["Finished", it.fin ? "true" : "false"], ["ClearTextOnFocus", "false"], ["Placeholder", q(it.ph)], ["Tooltip", tip], ["Callback", fn(it, "Value", "\t")]], "") + ")";
      case "dropdown": {
        let s = `${B}:AddDropdown(${q(it.flag)}, ` + tbl([["Values", luaList(it.values)], !it.multi && it.def ? ["Default", q(it.def)] : null, ["Multi", it.multi ? "true" : "false"], ["Text", q(it.text)], ["Tooltip", tip], ["Callback", fn(it, "Value", "\t")]], "") + ")";
        if (it.multi && Array.isArray(it.def) && it.def.length) s += `\n${index("Options", it.flag)}:SetValue({ ${it.def.map(v => "[" + q(v) + "] = true").join(", ")} })`;
        return s;
      }
      case "label": return `${B}:AddLabel(${q(it.text)}${it.wrap ? ", true" : ""})`;
      case "divider": return `${B}:AddDivider()`;
      case "keybind":
        return `${B}:AddLabel(${q(it.text)}):AddKeyPicker(${q(it.flag)}, ` + tbl([["Default", q(it.key || "None")], ["Mode", q(it.mode || "Toggle")], ["Text", q(it.text)], ["NoUI", "false"], ["Callback", fn(it, "Value", "\t")]], "") + ")";
      case "color":
        return `${B}:AddLabel(${q(it.text)}):AddColorPicker(${q(it.flag)}, ` + tbl([["Default", rgb(it.color)], ["Title", q(it.text)], ["Callback", fn(it, "Value", "\t")]], "") + ")";
    }
    return "";
  }

  function exportRayfield() {
    const o = [`local Rayfield = loadstring(game:HttpGet("https://sirius.menu/rayfield"))()`, ""];
    o.push("local Window = Rayfield:CreateWindow(" + tbl([["Name", q(st.win.title)], ["Icon", "0"], ["LoadingTitle", q(st.win.title)], ["LoadingSubtitle", q(st.win.footer)], ["Theme", '"Default"'], ["ToggleUIKeybind", '"K"'],
      ["ConfigurationSaving", `{ Enabled = ${st.win.settings ? "true" : "false"}, FolderName = ${q(folder())}, FileName = "Config" }`], ["KeySystem", "false"]], "") + ")");
    const N = names();
    const key = k => /^MB/.test(k || "") || !k || k === "None" ? "Q" : k;
    for (const t of st.tabs) {
      const T = N.tab.get(t.id);
      o.push("", `local ${T} = Window:CreateTab(${q(t.name)}, ${t.icon ? q(t.icon) : "0"})`);
      for (const b of ordered(t)) {
        o.push("", `${T}:CreateSection(${q(b.name)})`);
        for (const it of b.items) {
          const flag = it.flag ? ["Flag", q(it.flag)] : null;
          switch (it.t) {
            case "toggle": case "checkbox": o.push(`${T}:CreateToggle(` + tbl([["Name", q(it.text)], ["CurrentValue", it.def ? "true" : "false"], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "button": o.push(`${T}:CreateButton(` + tbl([["Name", q(it.text)], ["Callback", fn(it, "", "\t")]], "") + ")"); break;
            case "slider": o.push(`${T}:CreateSlider(` + tbl([["Name", q(it.text)], ["Range", `{ ${n(it.min)}, ${n(it.max)} }`], ["Increment", n(Math.pow(10, -(it.round || 0)))], ["Suffix", q(it.suffix || "")], ["CurrentValue", n(it.def)], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "input": o.push(`${T}:CreateInput(` + tbl([["Name", q(it.text)], ["CurrentValue", q(it.def)], ["PlaceholderText", q(it.ph)], ["RemoveTextAfterFocusLost", "false"], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "dropdown": o.push(`${T}:CreateDropdown(` + tbl([["Name", q(it.text)], ["Options", luaList(it.values)], ["CurrentOption", luaList([it.def].flat().filter(Boolean))], ["MultipleOptions", it.multi ? "true" : "false"], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "label": o.push(`${T}:CreateLabel(${q(it.text)})`); break;
            case "divider": o.push(`${T}:CreateDivider()`); break;
            case "keybind": o.push(`${T}:CreateKeybind(` + tbl([["Name", q(it.text)], ["CurrentKeybind", q(key(it.key))], ["HoldToInteract", it.mode === "Hold" ? "true" : "false"], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "color": o.push(`${T}:CreateColorPicker(` + tbl([["Name", q(it.text)], ["Color", rgb(it.color)], flag, ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
          }
        }
      }
    }
    if (st.win.settings) o.push("", "Rayfield:LoadConfiguration()");
    return o.join("\n") + "\n";
  }

  function exportFluent() {
    const o = [`local Fluent = loadstring(game:HttpGet("https://github.com/dawid-scripts/Fluent/releases/latest/download/main.lua"))()`];
    if (st.win.settings) o.push(`local SaveManager = loadstring(game:HttpGet("https://raw.githubusercontent.com/dawid-scripts/Fluent/master/Addons/SaveManager.lua"))()`, `local InterfaceManager = loadstring(game:HttpGet("https://raw.githubusercontent.com/dawid-scripts/Fluent/master/Addons/InterfaceManager.lua"))()`);
    o.push("", "local Window = Fluent:CreateWindow(" + tbl([["Title", q(st.win.title)], ["SubTitle", q(st.win.footer)], ["TabWidth", "160"], ["Size", "UDim2.fromOffset(580, 460)"], ["Acrylic", "true"], ["Theme", '"Dark"'], ["MinimizeKey", "Enum.KeyCode.LeftControl"]], "") + ")", "", "local Options = Fluent.Options");
    const N = names(), sk = settingsKey();
    o.push("", "local Tabs = {");
    for (const t of st.tabs) o.push(`\t${keyOf(t.name)} = Window:AddTab({ Title = ${q(t.name)}, Icon = ${q(t.icon || "")} }),`);
    if (st.win.settings) o.push(`\t${keyOf(sk)} = Window:AddTab({ Title = ${q(sk)}, Icon = "settings" }),`);
    o.push("}");
    for (const t of st.tabs) {
      for (const b of ordered(t)) {
        const B = N.box.get(b.id);
        o.push("", `local ${B} = ${index("Tabs", t.name)}:AddSection(${q(b.name)})`);
        for (const it of b.items) {
          const desc = it.tip ? ["Description", q(it.tip)] : null;
          switch (it.t) {
            case "toggle": case "checkbox": o.push(`${B}:AddToggle(${q(it.flag)}, ` + tbl([["Title", q(it.text)], desc, ["Default", it.def ? "true" : "false"], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "button": o.push(`${B}:AddButton(` + tbl([["Title", q(it.text)], desc, ["Callback", fn(it, "", "\t")]], "") + ")"); break;
            case "slider": o.push(`${B}:AddSlider(${q(it.flag)}, ` + tbl([["Title", q(it.text)], desc, ["Default", n(it.def)], ["Min", n(it.min)], ["Max", n(it.max)], ["Rounding", n(it.round || 0)], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "input": o.push(`${B}:AddInput(${q(it.flag)}, ` + tbl([["Title", q(it.text)], desc, ["Default", q(it.def)], ["Placeholder", q(it.ph)], ["Numeric", it.num ? "true" : "false"], ["Finished", it.fin ? "true" : "false"], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "dropdown": o.push(`${B}:AddDropdown(${q(it.flag)}, ` + tbl([["Title", q(it.text)], desc, ["Values", luaList(it.values)], ["Multi", it.multi ? "true" : "false"], ["Default", it.multi ? luaList([it.def].flat().filter(Boolean)) : (it.def ? q(it.def) : null)], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "label": o.push(`${B}:AddParagraph({ Title = ${q(it.text)}, Content = "" })`); break;
            case "divider": break;
            case "keybind": o.push(`${B}:AddKeybind(${q(it.flag)}, ` + tbl([["Title", q(it.text)], ["Mode", q(it.mode || "Toggle")], ["Default", q(it.key && it.key !== "None" ? it.key : "LeftControl")], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
            case "color": o.push(`${B}:AddColorpicker(${q(it.flag)}, ` + tbl([["Title", q(it.text)], ["Default", rgb(it.color)], ["Callback", fn(it, "Value", "\t")]], "") + ")"); break;
          }
        }
      }
    }
    if (st.win.settings) {
      const S = index("Tabs", sk);
      o.push("", "SaveManager:SetLibrary(Fluent)", "InterfaceManager:SetLibrary(Fluent)", "SaveManager:IgnoreThemeSettings()", "SaveManager:SetIgnoreIndexes({})",
        `InterfaceManager:SetFolder(${q(folder())})`, `SaveManager:SetFolder(${q(folder() + "/game")})`, `InterfaceManager:BuildInterfaceSection(${S})`, `SaveManager:BuildConfigSection(${S})`);
    }
    o.push("", "Window:SelectTab(1)");
    if (st.win.settings) o.push("SaveManager:LoadAutoloadConfig()");
    return o.join("\n") + "\n";
  }

  function exportKavo() {
    const o = [`local Library = loadstring(game:HttpGet("https://raw.githubusercontent.com/xHeptc/Kavo-UI-Library/main/source.lua"))()`, `local Window = Library.CreateLib(${q(st.win.title)}, "DarkTheme")`];
    const N = names();
    const key = k => !k || k === "None" || /^MB/.test(k) ? "F" : k;
    for (const t of st.tabs) {
      const T = N.tab.get(t.id);
      o.push("", `local ${T} = Window:NewTab(${q(t.name)})`);
      for (const b of ordered(t)) {
        const B = N.box.get(b.id);
        o.push(`local ${B} = ${T}:NewSection(${q(b.name)})`);
        for (const it of b.items) {
          const tip = q(it.tip || "");
          switch (it.t) {
            case "toggle": case "checkbox": o.push(`${B}:NewToggle(${q(it.text)}, ${tip}, ${fn(it, "Value", "")})`); break;
            case "button": o.push(`${B}:NewButton(${q(it.text)}, ${tip}, ${fn(it, "", "")})`); break;
            case "slider": o.push(`${B}:NewSlider(${q(it.text)}, ${tip}, ${n(it.max)}, ${n(it.min)}, ${fn(it, "Value", "")})`); break;
            case "input": o.push(`${B}:NewTextBox(${q(it.text)}, ${tip}, ${fn(it, "Value", "")})`); break;
            case "dropdown": o.push(`${B}:NewDropdown(${q(it.text)}, ${tip}, ${luaList(it.values)}, ${fn(it, "Value", "")})`); break;
            case "label": o.push(`${B}:NewLabel(${q(it.text)})`); break;
            case "divider": break;
            case "keybind": o.push(`${B}:NewKeybind(${q(it.text)}, ${tip}, Enum.KeyCode.${key(it.key)}, ${fn(it, "", "")})`); break;
            case "color": o.push(`${B}:NewColorPicker(${q(it.text)}, ${tip}, ${rgb(it.color)}, ${fn(it, "Value", "")})`); break;
          }
        }
      }
    }
    return o.join("\n") + "\n";
  }

  function exportCode(target) {
    switch (target) {
      case "rhyolite": case "obsidian": case "linoria": return exportObsidian(target);
      case "rayfield": return exportRayfield();
      case "fluent": return exportFluent();
      case "kavo": return exportKavo();
      case "json": return JSON.stringify({ format: "rhyolite-ui-builder", version: 1, layout: { lib: st.lib, win: st.win, tabs: st.tabs } }, null, 2) + "\n";
    }
    return "";
  }
  function highlight(code, json) {
    const esc = s => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
    const re = json ? /("(?:\\.|[^"\\])*")(\s*:)?|\b(true|false|null)\b|(-?\d+(?:\.\d+)?)/g
      : /(--[^\n]*)|("(?:\\.|[^"\\\n])*")|\b(local|function|end|return|if|then|else|elseif|for|in|do|while|not|and|or|nil|true|false)\b|\b(\d+(?:\.\d+)?)\b/g;
    let out = "", last = 0, m;
    while ((m = re.exec(code))) {
      out += esc(code.slice(last, m.index)); last = re.lastIndex;
      const cls = json ? (m[1] ? (m[2] ? "k" : "s") : m[3] ? "w" : "n") : (m[1] ? "c" : m[2] ? "s" : m[3] ? "w" : "n");
      out += json && m[2] ? `<i class="${cls}">${esc(m[1])}</i>${esc(m[2])}` : `<i class="${cls}">${esc(m[0])}</i>`;
    }
    return out + esc(code.slice(last));
  }
  function openExport() {
    let target = TARGETS.some(t => t.id === st.target) ? st.target : st.lib;
    const ov = el("div", "ubov"), m = el("div", "ubm");
    const head = el("div", "ubmh"); head.append(el("b", null, "Export"), el("div", "grow"));
    const x = el("button", "ubtn", "Close"); x.onclick = () => ov.remove(); head.append(x);
    const list = el("div", "ubtl"), right = el("div", "ubcodewrap"), code = el("pre", "ubcode"), note = el("div", "ubnote");
    right.append(code);
    const foot = el("div", "ubmf");
    const copy = el("button", "ubtn pri", "Copy"), dl = el("button", "ubtn", "Download"), ed = el("button", "ubtn", "Open in Editor");
    foot.append(note, el("div", "grow"), ed, dl, copy);
    const show = () => {
      const t = TARGETS.find(t => t.id === target); const txt = exportCode(target);
      code.innerHTML = highlight(txt, target === "json"); note.textContent = NOTES[target] || "";
      [...list.children].forEach(b => b.classList.toggle("on", b.dataset.id === target));
      ed.hidden = target === "json";
      copy.onclick = async () => { try { await navigator.clipboard.writeText(txt); } catch { const ta = el("textarea"); ta.value = txt; document.body.append(ta); ta.select(); document.execCommand("copy"); ta.remove(); } copy.textContent = "Copied"; setTimeout(() => copy.textContent = "Copy", 1200); };
      dl.onclick = () => { const a = el("a"); a.href = URL.createObjectURL(new Blob([txt], { type: "text/plain" })); a.download = (ident(st.win.title, "UI") || "UI") + (target === "json" ? "" : "-" + t.name) + "." + t.ext; document.body.append(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 2000); };
      ed.onclick = () => { ov.remove(); Editor.openScript(st.win.title || "UI", txt); S.view = "editor"; renderAll(); };
    };
    for (const t of TARGETS) {
      const b = el("button", "ubtli"); b.dataset.id = t.id; b.append(el("span", null, t.name), el("small", null, t.lang));
      b.onclick = () => { target = t.id; st.target = t.id; save(); show(); };
      list.append(b);
    }
    m.append(head, list, right, foot); ov.append(m); document.body.append(ov);
    ov.onmousedown = ev => { if (ev.target === ov) ov.remove(); };
    show();
  }

  document.addEventListener("keydown", ev => {
    if (typeof S === "undefined" || S.view !== "builder" || !ui || !ui.root.isConnected) return;
    const ov = document.querySelector(".ubov");
    if (ov) { if (ev.key === "Escape") ov.remove(); return; }
    if (ev.target.closest && ev.target.closest("input,textarea,select,[contenteditable]")) return;
    const mod = ev.ctrlKey || ev.metaKey;
    if (mod && ev.key.toLowerCase() === "z") { ev.preventDefault(); ev.shiftKey ? redo() : undo(); }
    else if (mod && ev.key.toLowerCase() === "y") { ev.preventDefault(); redo(); }
    else if (mod && ev.key.toLowerCase() === "d") { ev.preventDefault(); duplicate(); }
    else if (ev.key === "Delete" || ev.key === "Backspace") { if (st.sel && st.sel.k !== "win") { ev.preventDefault(); remove(); } }
    else if (ev.key === "Escape") select(null);
  });

  st = load();

  return {
    render,
    activity() { return st.win.title || ""; },
    _export: exportCode, // tests
    _state: () => st,
  };
})();
