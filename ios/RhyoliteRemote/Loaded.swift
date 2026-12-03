import UIKit

/// A mirrored UI (one that isn't Rhyolite): its parts with where they are, colours, text and images.
final class MirrorModel {
    var w: Double = 0, h: Double = 0, title = ""
    var nodes: [Int: J] = [:]
    var order: [Int] = []
    var index: [Int: Int] = [:]
}

/// What the PC app's own window knows about the UI loaded in Roblox (the "hub" messages), kept for the phone.
final class Loaded {
    static let shared = Loaded()
    var game = false, player = ""
    var libs: [J] = [], selected = ""
    var layout: J?
    var values: [String: Any] = [:]
    var shown = true
    var mirrors: [String: MirrorModel] = [:]
    private var watchers: [String: [(Any?) -> Void]] = [:]
    var onChange: ((String) -> Void)?
    var onHint: ((String) -> Void)?

    func watch(_ k: String, _ f: @escaping (Any?) -> Void) { watchers[k, default: []].append(f) }
    func clearWatchers() { watchers = [:] }

    static func idString(_ v: Any?) -> String {
        if let n = v as? NSNumber { let d = n.doubleValue; return d == d.rounded() ? String(Int64(d)) : String(d) }
        if let s = v as? String { return s }
        return ""
    }

    func handle(_ m: J) {
        switch m.s("type") {
        case "game": game = m.b("connected"); if !game { layout = nil; libs = []; mirrors = [:] }; onChange?("libs")
        case "hello": player = m.s("player"); onChange?("libs")
        case "libs":
            libs = m.a("libs").compactMap { $0 as? J }; selected = Loaded.idString(m["selected"])
            if libs.isEmpty { layout = nil }
            onChange?("libs")
        case "layout":
            layout = m.o("layout"); values = m.o("values") ?? [:]; shown = m.b("shown", true)
            onChange?("layout")
        case "values":
            for (k, v) in m.o("values") ?? [:] { values[k] = v; watchers[k]?.forEach { $0(v) } }
        case "shown": shown = m.b("shown"); onChange?("libs")
        case "mirror": let id = applyMirror(m); onChange?("mirror:" + id)
        case "hint", "error": onHint?(m.s("text"))
        default: break
        }
    }

    private func applyMirror(_ m: J) -> String {
        let id = Loaded.idString(m["id"])
        let prev = mirrors[id]
        var mm = prev
        if let whole = m.o("mirror") {
            let n = MirrorModel(); n.w = whole.d("w"); n.h = whole.d("h"); n.title = whole.s("title")
            for x in whole.a("nodes").compactMap({ $0 as? J }) { let k = x.i("i"); n.nodes[k] = x; n.order.append(k) }
            mm = n
        } else {
            if m.b("full") || mm == nil { let n = MirrorModel(); n.w = prev?.w ?? 0; n.h = prev?.h ?? 0; n.title = prev?.title ?? ""; n.order = prev?.order ?? []; mm = n }
            if let hd = m.o("head") { if hd.has("w") { mm!.w = hd.d("w") }; if hd.has("h") { mm!.h = hd.d("h") }; if hd.has("title") { mm!.title = hd.s("title") } }
            for x in m.a("set").compactMap({ $0 as? J }) { mm!.nodes[x.i("i")] = x }
            for d in m.a("del") { if let n = d as? NSNumber { mm!.nodes[n.intValue] = nil } }
            if let o = m["order"] as? [Any] { mm!.order = o.compactMap { ($0 as? NSNumber)?.intValue } }
        }
        if m["order"] != nil || m["mirror"] != nil || mm!.index.isEmpty { var ix: [Int: Int] = [:]; for (n, k) in mm!.order.enumerated() { ix[k] = n }; mm!.index = ix }
        mirrors[id] = mm
        return id
    }
}

protocol LoadedHost: AnyObject {
    func ui(_ m: J)
    func pick(_ title: String, _ opts: [String], _ checked: Set<String>, _ done: @escaping (Int) -> Void)
    func prompt(_ title: String, _ value: String, _ hint: String, _ done: @escaping (String) -> Void)
    func toast(_ s: String)
}

/// a loaded Rhyolite / Obsidian UI's tab: its groupboxes, every element live (LayoutView on the PC)
enum LayoutPage {
    static var closed = Set<String>()

    static func build(tab name: String, host: LoadedHost, mirrors: inout [MirrorView]) -> NV {
        let L = Loaded.shared
        L.clearWatchers()
        guard let layout = L.layout else { return Kit.text("No UI loaded", 13, op: 0.5) }
        let tabs = layout.a("tabs").compactMap { $0 as? J }
        guard let t = tabs.first(where: { $0.s("name") == name }) ?? tabs.first else { return Kit.text("Empty", 13, op: 0.5) }
        let col = ColView(); col.gap = 6
        for b in t.a("boxes").compactMap({ $0 as? J }) {
            col.addSubview(groupbox(b, clean(b.s("name")), t.s("name") + "/" + b.s("name"), host, &mirrors))
        }
        return col
    }

    private static func groupbox(_ b: J, _ name: String, _ key: String, _ host: LoadedHost, _ mirrors: inout [MirrorView]) -> NV {
        let box = BoxView(); box.style(bg: Th.bg, edge: Th.out, radius: 12)
        let col = ColView()
        let arrow = Kit.icon("chevron-up", 16, Th.font)
        let title = Kit.text(name, 15); title.flex = true
        let head = TapRow(Kit.row(8, [title, arrow])); head.fixedH = 40; head.margin = UIEdgeInsets(top: 0, left: 12, bottom: 0, right: 12)
        let line = NV(); line.backgroundColor = Th.out; line.fixedH = 1
        let body = ColView(); body.gap = 8; body.margin = UIEdgeInsets(top: 8, left: 8, bottom: 8, right: 8)
        if let embed = b["embed"], !(embed is NSNull) {
            let entry = Loaded.idString(embed)
            let mv = MirrorView(entry: entry, fill: false, host: host); mirrors.append(mv)
            body.addSubview(MirrorNV(mv))
            if Loaded.shared.mirrors[entry] == nil { body.addSubview(Kit.text("Loading live view...", 12, op: 0.5)) }
        }
        for e in b.a("elements").compactMap({ $0 as? J }) { if let v = element(e, host) { body.addSubview(v) } }
        if b.a("elements").isEmpty && b["embed"] == nil { body.addSubview(Kit.text("Empty", 13, op: 0.5)) }
        func show() { let c = closed.contains(key); body.isHidden = c; line.isHidden = c; arrow.transform = c ? CGAffineTransform(rotationAngle: .pi) : .identity }
        show()
        head.onTap = { if closed.contains(key) { closed.remove(key) } else { closed.insert(key) }; show(); relayoutUp(box) }
        col.addSubview(head); col.addSubview(line); col.addSubview(body)
        box.addSubview(col)
        return box
    }

    static func relayoutUp(_ v: UIView) {
        var s: UIView? = v
        while let x = s { if let p = x as? PageScroll { p.relayout(); return }; s = x.superview }
    }

    private static func set(_ host: LoadedHost, _ k: String, _ v: Any?) {
        Loaded.shared.values[k] = v
        host.ui(["type": "set", "k": k, "v": v ?? NSNull()])
    }

    static func element(_ e: J, _ host: LoadedHost) -> NV? {
        let v: NV
        switch e.s("t") {
        case "toggle": v = toggle(e, host)
        case "slider": v = slider(e, host)
        case "input": v = input(e, host)
        case "dropdown": v = dropdown(e, host)
        case "button": v = button(e, host)
        case "label": v = label(e, host)
        case "divider": v = divider(e)
        default: v = Kit.text(e.s("kind").isEmpty ? "" : "(\(e.s("kind")))", 13, op: 0.5)
        }
        if e.b("disabled") { v.alpha = 0.45; v.isUserInteractionEnabled = false }
        return v
    }

    private static func toggle(_ e: J, _ host: LoadedHost) -> NV {
        let k = e.s("k"), check = e.s("variant") == "checkbox"
        let sw = SwitchView(checkbox: check)
        let text = Kit.text(clean(e.s("text")), 13, color: e.b("risky") ? Th.risky : Th.font, wrap: true); text.flex = true
        let adds = addons(e.a("addons"), host)
        let swNV = Fixed(sw, check ? 20 : 36, 20)
        let row = TapRow(Kit.row(8, check ? [swNV, text, adds] : [text, adds, swNV]))
        row.fixedH = nil
        func show(_ v: Any?) { let on = truthy(v); sw.set(on, animated: true); text.alpha = on ? 1 : 0.6 }
        sw.set(truthy(Loaded.shared.values[k])); text.alpha = sw.on ? 1 : 0.6
        Loaded.shared.watch(k, show)
        row.onTap = { let v = !truthy(Loaded.shared.values[k]); show(v); set(host, k, v) }
        return row
    }

    private static func addons(_ list: [Any], _ host: LoadedHost) -> NV {
        var parts: [NV] = []
        for ad in list.compactMap({ $0 as? J }) {
            let k = ad.s("k")
            switch ad.s("t") {
            case "key", "pad":
                let chip = Kit.chip(keyName(Loaded.shared.values[k]), fg: Th.font, bg: Th.main, edge: Th.out)
                Loaded.shared.watch(k) { v in ((chip.child as? Leaf)?.v as? UILabel)?.text = keyName(v) }
                let tap = TapBox(); tap.stretch = false; tap.addSubview(chip); tap.onTap = { host.toast("Change keybinds on the PC (it needs a keyboard)") }
                parts.append(tap)
            case "color":
                let sw = UIView(); sw.layer.cornerRadius = 4; sw.layer.borderWidth = 1; sw.layer.borderColor = Th.out.cgColor
                func paint(_ v: Any?) { sw.backgroundColor = UIColor(hex: "#" + (((v as? J)?.s("hex")).flatMap { $0.isEmpty ? nil : $0 } ?? "ffffff")) }
                paint(Loaded.shared.values[k]); Loaded.shared.watch(k, paint)
                let tap = TapBox(); tap.fixedW = 22; tap.fixedH = 22; tap.stretch = false
                let f = Fixed(sw, 22, 22); tap.addSubview(f)
                tap.onTap = {
                    let cur = Loaded.shared.values[k] as? J
                    host.prompt(clean(ad.s("title", "Colour")), "#" + (cur?.s("hex", "ffffff") ?? "ffffff"), "#ff0000") { s in
                        var hex = s.trimmingCharacters(in: .whitespaces); if hex.hasPrefix("#") { hex.removeFirst() }
                        if hex.count == 6, hex.allSatisfy({ $0.isHexDigit }) { let v: J = ["hex": hex.lowercased(), "a": cur?.d("a") ?? 0]; paint(v); set(host, k, v) }
                        else { host.toast("Use a colour like #ff0000") }
                    }
                }
                parts.append(tap)
            default: break
            }
        }
        let r = Kit.row(6, parts); r.stretch = false
        return r
    }
    private static func keyName(_ v: Any?) -> String {
        let k = (v as? J)?.s("key") ?? ""
        if k.isEmpty { return "None" }
        return ["Return": "Enter", "LeftShift": "LShift", "RightShift": "RShift", "LeftControl": "LCtrl", "RightControl": "RCtrl", "LeftAlt": "LAlt", "RightAlt": "RAlt"][k] ?? k
    }

    private static func slider(_ e: J, _ host: LoadedHost) -> NV {
        let k = e.s("k"), lo = e.d("min"), hi = e.d("max"), round = max(0, min(6, e.i("rounding")))
        let suffix = clean(e.s("suffix")), step = pow(10, -Double(round))
        func fmt(_ v: Double) -> String { String(format: "%.\(round)f", v) }
        func cur() -> Double { (Loaded.shared.values[k] as? NSNumber)?.doubleValue ?? lo }
        let value = Kit.label(fmt(cur()) + "/" + fmt(hi) + suffix, 13, op: 0.8)
        let title = Kit.text(clean(e.s("text")), 13, op: 0.8); title.flex = true
        let bar = BarSlider(min: lo, max: hi, step: step, value: cur(), labels: nil)
        var lastSent = CACurrentMediaTime()
        bar.onChange = { v in value.text = fmt(v) + "/" + fmt(hi) + suffix; let now = CACurrentMediaTime(); if now - lastSent > 0.06 { lastSent = now; set(host, k, v) } }
        bar.done = { v in set(host, k, v) }
        Loaded.shared.watch(k) { v in if !bar.dragging { let d = (v as? NSNumber)?.doubleValue ?? lo; bar.value = d; bar.setNeedsDisplay(); value.text = fmt(d) + "/" + fmt(hi) + suffix } }
        let vl = Leaf(value); vl.natural = true
        return Kit.col(4, [Kit.row(8, [title, vl]), SliderNV(bar)])
    }

    private static func input(_ e: J, _ host: LoadedHost) -> NV {
        let k = e.s("k")
        let f = Kit.field(Loaded.shared.values[k] as? String ?? "", hint: clean(e.s("placeholder")))
        func commit() { let cur = Loaded.shared.values[k] as? String ?? ""; if (f.text ?? "") != cur { set(host, k, f.text ?? "") } }
        f.addAction(UIAction { _ in f.resignFirstResponder() }, for: .editingDidEndOnExit)
        f.addAction(UIAction { _ in commit(); f.layer.borderColor = Th.out.cgColor }, for: .editingDidEnd)
        f.addAction(UIAction { _ in f.layer.borderColor = Th.acc.cgColor }, for: .editingDidBegin)
        Loaded.shared.watch(k) { v in if !f.isFirstResponder { f.text = v as? String ?? "" } }
        let leaf = Leaf(f); leaf.minH = 36
        let text = clean(e.s("text"))
        return text.isEmpty ? leaf : Kit.col(5, [Kit.text(text, 13, op: 0.8), leaf])
    }

    private static func dropdown(_ e: J, _ host: LoadedHost) -> NV {
        let k = e.s("k"), multi = e.b("multi"), values = e.a("values").map { "\($0)" }
        let span = Kit.label("---", 13)
        let spanL = Leaf(span); spanL.flex = true
        let b = TapBox(); b.style(bg: Th.main, edge: Th.out, radius: 8); b.fixedH = 34; b.pad = UIEdgeInsets(top: 0, left: 10, bottom: 0, right: 8)
        b.addSubview(Kit.row(8, [spanL, Kit.icon("chevron-down", 16, Th.font)]))
        func strings(_ v: Any?) -> [String] { (v as? [Any])?.map { "\($0)" } ?? [] }
        func show(_ v: Any?) { span.text = multi ? (strings(v).isEmpty ? "---" : strings(v).joined(separator: ", ")) : (v as? String ?? "---") }
        show(Loaded.shared.values[k]); Loaded.shared.watch(k, show)
        func open() {
            let cur = Loaded.shared.values[k]
            let sel: Set<String> = multi ? Set(strings(cur)) : Set([cur as? String].compactMap { $0 })
            host.pick(clean(e.s("text", "Pick")), values, sel) { i in
                let name = values[i]
                var v: Any?
                if multi { var s = Set(strings(Loaded.shared.values[k])); if s.contains(name) { s.remove(name) } else { s.insert(name) }; v = values.filter { s.contains($0) } }
                else { v = (Loaded.shared.values[k] as? String) == name && e.b("allowNull") ? nil : name }
                show(v); set(host, k, v)
                if multi { open() }
            }
        }
        b.onTap = { open() }
        let text = clean(e.s("text"))
        return text.isEmpty ? b : Kit.col(5, [Kit.text(text, 13, op: 0.8), b])
    }

    private static func button(_ e: J, _ host: LoadedHost) -> NV {
        let k = e.s("k")
        func press(_ sub: Bool) { var m: J = ["type": "press", "k": k]; if sub { m["sub"] = true }; host.ui(m) }
        let a = Kit.button(clean(e.s("text")), risky: e.b("risky")) { press(false) }; a.flex = true
        var parts: [NV] = [a]
        if let sub = e.o("sub") { let b = Kit.button(clean(sub.s("text")), risky: sub.b("risky")) { press(true) }; b.flex = true; parts.append(b) }
        return Kit.row(8, parts)
    }

    private static func label(_ e: J, _ host: LoadedHost) -> NV {
        let t = Kit.text(clean(e.s("text")), 13, op: 0.8, wrap: e.b("wrap")); t.flex = true
        return Kit.row(8, [t, addons(e.a("addons"), host)])
    }

    private static func divider(_ e: J) -> NV {
        let text = clean(e.s("text"))
        func line() -> NV { let l = NV(); l.backgroundColor = Th.out; l.fixedH = 1; l.flex = true; return l }
        if text.isEmpty { let l = line(); l.flex = false; return l }
        let t = Kit.text(text, 12, op: 0.6); t.natural = true
        return Kit.row(8, [line(), t, line()])
    }
}

/// a mirrored UI as a part (as wide as its box, as tall as it is at that width)
final class MirrorNV: NV {
    let mv: MirrorView
    init(_ mv: MirrorView) { self.mv = mv; super.init(frame: .zero); addSubview(mv) }
    required init?(coder: NSCoder) { fatalError() }
    override func measure(_ w: CGFloat) -> CGSize {
        guard let m = Loaded.shared.mirrors[mv.entry], m.w > 0 else { return CGSize(width: w, height: 40) }
        let s = min(max(w / CGFloat(m.w), 0.2), 1.5)
        return CGSize(width: w, height: CGFloat(m.h) * s)
    }
    override func layoutSubviews() { mv.frame = bounds }
}

/**
 Draws one mirrored UI (an OffLoad) from its parts, and sends taps, drags, scrolling and typing back to it
 (MirrorView on the PC). fill: as big as the space allows; otherwise as wide as its box.
 */
final class MirrorView: UIView {
    let entry: String
    let fill: Bool
    weak var host: LoadedHost?
    private var scale: CGFloat = 1, ox: CGFloat = 0
    private var queued = false

    init(entry: String, fill: Bool, host: LoadedHost) {
        self.entry = entry; self.fill = fill; self.host = host
        super.init(frame: .zero); backgroundColor = .clear; contentMode = .redraw; isMultipleTouchEnabled = true
    }
    required init?(coder: NSCoder) { fatalError() }

    func changed() {
        if queued { return }; queued = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.queued = false; self.setNeedsDisplay()
            if !self.fill { LayoutPage.relayoutUp(self) }
        }
    }
    private var model: MirrorModel? { Loaded.shared.mirrors[entry] }

    private func rgba(_ hex: String?, _ tr: Double) -> UIColor {
        var s = hex ?? "ffffff"; if s.hasPrefix("#") { s.removeFirst() }
        let v = UInt64(s, radix: 16) ?? 0xffffff
        return UIColor(red: CGFloat((v >> 16) & 255) / 255, green: CGFloat((v >> 8) & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: CGFloat(min(max(1 - tr, 0), 1)))
    }
    private func mul(_ a: String, _ b: String) -> String {
        let x = UInt64(a.replacingOccurrences(of: "#", with: ""), radix: 16) ?? 0xffffff, y = UInt64(b.replacingOccurrences(of: "#", with: ""), radix: 16) ?? 0xffffff
        func ch(_ s: UInt64) -> UInt64 { ((x >> s) & 255) * ((y >> s) & 255) / 255 }
        return String(format: "%02x%02x%02x", ch(16), ch(8), ch(0))
    }
    private func trackLike(_ o: J, _ own: Bool) -> Bool {
        let h = o.d("h"), w = o.d("w")
        let round = o.has("sh") ? o.d("sr") >= h * 0.4 : own || o.d("r") >= h * 0.4
        return h <= 40 && w >= h * 1.4 && w <= h * 3.2 && round
    }
    private func pillish(_ n: J, _ m: MirrorModel) -> Bool {
        if trackLike(n, true) { return true }
        let x = n.d("x"), y = n.d("y"), w = n.d("w"), h = n.d("h")
        if abs(w - h) > 4 || w > 40 { return false }
        for o in m.nodes.values where o.i("i") != n.i("i") && trackLike(o, false) && o.d("h") <= h * 2.2 && o.d("x") <= x + 1 && o.d("y") <= y + 1 && o.d("x") + o.d("w") >= x + w - 1 && o.d("y") + o.d("h") >= y + h - 1 { return true }
        return false
    }
    private func dir(_ rot: Double, _ r: CGRect) -> (CGPoint, CGPoint) {
        let a = rot * .pi / 180, c = cos(a) / 2, s = sin(a) / 2
        return (CGPoint(x: r.minX + r.width * CGFloat(0.5 - c), y: r.minY + r.height * CGFloat(0.5 - s)), CGPoint(x: r.minX + r.width * CGFloat(0.5 + c), y: r.minY + r.height * CGFloat(0.5 + s)))
    }

    override func draw(_ rect: CGRect) {
        guard let m = model, m.w > 0, m.h > 0, let c = UIGraphicsGetCurrentContext() else { return }
        scale = fill ? min(max(min((bounds.width - 16) / CGFloat(m.w), (bounds.height - 16) / CGFloat(m.h)), 0.2), 2) : min(max(bounds.width / CGFloat(m.w), 0.2), 1.5)
        ox = (bounds.width - CGFloat(m.w) * scale) / 2
        c.saveGState(); c.translateBy(x: ox, y: 0); c.scaleBy(x: scale, y: scale)
        c.clip(to: CGRect(x: 0, y: 0, width: m.w, height: m.h))
        for id in m.nodes.keys.sorted(by: { (m.index[$0] ?? 0) < (m.index[$1] ?? 0) }) { if let n = m.nodes[id] { node(c, n, m) } }
        c.restoreGState()
    }

    private func node(_ c: CGContext, _ n: J, _ m: MirrorModel) {
        let r = CGRect(x: n.d("x"), y: n.d("y"), width: max(0, n.d("w")), height: max(0, n.d("h")))
        c.saveGState(); defer { c.restoreGState() }
        let cl = n.a("c").compactMap { ($0 as? NSNumber)?.doubleValue }
        if cl.count >= 4 { c.clip(to: CGRect(x: cl[0], y: cl[1], width: max(0, cl[2]), height: max(0, cl[3]))) }
        let ro = n.d("ro"); if ro != 0 { c.translateBy(x: r.midX, y: r.midY); c.rotate(by: CGFloat(ro * .pi / 180)); c.translateBy(x: -r.midX, y: -r.midY) }
        let g = n["g"] as? [Any]
        let fades = (g?.count ?? 0) > 2 ? g?[2] as? [Any] : nil
        if fades != nil { c.beginTransparencyLayer(in: r, auxiliaryInfo: nil) }
        let rad = CGFloat(n.d("r")), path = UIBezierPath(roundedRect: r, cornerRadius: rad).cgPath
        let bg = n.s("bg"), bt = n.d("bt")
        let space = CGColorSpaceCreateDeviceRGB()
        if !bg.isEmpty {
            if let stops = (g?.count ?? 0) > 1 ? g?[1] as? [Any] : nil, stops.count > 1 {
                let st = stops.compactMap { $0 as? [Any] }
                let cols = st.map { rgba(mul($0.count > 1 ? "\($0[1])" : "ffffff", bg), bt).cgColor }
                let locs = st.map { CGFloat(($0.first as? NSNumber)?.doubleValue ?? 0) }
                if let grad = CGGradient(colorsSpace: space, colors: cols as CFArray, locations: locs) {
                    let (a, b) = dir((g?.first as? NSNumber)?.doubleValue ?? 0, r)
                    c.saveGState(); c.addPath(path); c.clip(); c.drawLinearGradient(grad, start: a, end: b, options: [.drawsBeforeStartLocation, .drawsAfterEndLocation]); c.restoreGState()
                }
            } else { c.setFillColor(rgba(bg, bt).cgColor); c.addPath(path); c.fillPath() }
        }
        if let s = n["s"] as? [Any], s.count >= 3 {
            let th = CGFloat((s[1] as? NSNumber)?.doubleValue ?? 1)
            c.setStrokeColor(rgba("\(s[0])", (s[2] as? NSNumber)?.doubleValue ?? 0).cgColor); c.setLineWidth(th)
            c.addPath(UIBezierPath(roundedRect: r.insetBy(dx: th / 2, dy: th / 2), cornerRadius: max(0, rad - th / 2)).cgPath); c.strokePath()
        }
        let ic = n.s("ic", "ffffff"), it = n.d("it")
        if n.has("sh") {
            c.setFillColor(rgba(ic, it).cgColor); c.addPath(UIBezierPath(roundedRect: r, cornerRadius: CGFloat(n.d("sr"))).cgPath); c.fillPath()
        } else if !n.s("im").isEmpty && !n.has("sp") {
            if let img = Images.asset(n.s("im"), ready: { [weak self] in self?.changed() }) { drawImage(c, img, r, n.s("sc"), ic.lowercased() != "ffffff" ? rgba(ic, it) : nil, it) }
            else if pillish(n, m) { c.setFillColor(rgba(ic, it).cgColor); c.addPath(UIBezierPath(roundedRect: r, cornerRadius: min(r.width, r.height) / 2).cgPath); c.fillPath() }
        }
        let text: String? = n.has("t") ? n.s("t") : (n.b("box") && n.has("ph") ? n.s("ph") : nil)
        if let t = text, n.has("tc") { drawText(clean(t), n, r) }
        if let f = fades {
            let st = f.compactMap { $0 as? [Any] }
            let off = (g?.count ?? 0) > 3 ? ((g?[3] as? NSNumber)?.doubleValue ?? 0) : 0
            let cols = st.map { UIColor.black.withAlphaComponent(CGFloat(1 - ($0.count > 1 ? (($0[1] as? NSNumber)?.doubleValue ?? 0) : 0))).cgColor }
            let locs = st.map { CGFloat(min(max((($0.first as? NSNumber)?.doubleValue ?? 0) + off, 0), 1)) }
            if let grad = CGGradient(colorsSpace: space, colors: cols as CFArray, locations: locs) {
                let (a, b) = dir((g?.first as? NSNumber)?.doubleValue ?? 0, r)
                c.setBlendMode(.destinationIn); c.drawLinearGradient(grad, start: a, end: b, options: [.drawsBeforeStartLocation, .drawsAfterEndLocation]); c.setBlendMode(.normal)
            }
            c.endTransparencyLayer()
        }
    }

    private func drawImage(_ c: CGContext, _ img: UIImage, _ r: CGRect, _ sc: String, _ tint: UIColor?, _ tr: Double) {
        var dst = r
        c.saveGState(); defer { c.restoreGState() }
        if sc == "Fit" { dst = fit(img.size, r) }
        else if sc == "Crop" { let k = max(r.width / img.size.width, r.height / img.size.height); dst = CGRect(x: r.midX - img.size.width * k / 2, y: r.midY - img.size.height * k / 2, width: img.size.width * k, height: img.size.height * k); c.clip(to: r) }
        if let t = tint { img.withTintColor(t, renderingMode: .alwaysOriginal).draw(in: dst) }
        else { img.draw(in: dst, blendMode: .normal, alpha: CGFloat(min(max(1 - tr, 0), 1))) }
    }

    private func drawText(_ s: String, _ n: J, _ r: CGRect) {
        let ts = CGFloat(n.d("ts", 14))
        let color = rgba(n.s("tc"), n.has("t") ? n.d("tt") : 0.5)
        let pd = n.a("pd").compactMap { ($0 as? NSNumber).map { CGFloat($0.doubleValue) } }
        let box = pd.count >= 4 ? CGRect(x: r.minX + pd[0], y: r.minY + pd[1], width: r.width - pd[0] - pd[2], height: r.height - pd[1] - pd[3]) : r.insetBy(dx: 1, dy: 0)
        if box.width <= 1 { return }
        let para = NSMutableParagraphStyle()
        para.alignment = n.s("ax") == "Left" ? .left : n.s("ax") == "Right" ? .right : .center
        let wrap = n.b("wr") && r.height > ts * 1.7
        para.lineBreakMode = wrap ? .byWordWrapping : n.b("tr") ? .byTruncatingTail : .byClipping
        var font = UIFont.systemFont(ofSize: ts)
        var attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: color, .paragraphStyle: para]
        var line = wrap ? s : s.replacingOccurrences(of: "\n", with: " ")
        var size = (line as NSString).boundingRect(with: CGSize(width: wrap ? box.width : CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude), options: .usesLineFragmentOrigin, attributes: attrs, context: nil).size
        if !wrap && size.width > box.width && !n.b("tr") {   // shrunk to fit, like the PC's Viewbox
            font = UIFont.systemFont(ofSize: ts * box.width / size.width); attrs[.font] = font
            size = (line as NSString).boundingRect(with: CGSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude), options: .usesLineFragmentOrigin, attributes: attrs, context: nil).size
        }
        if !wrap && n.b("tr") { line = line.trimmingCharacters(in: .newlines) }
        let h = min(size.height, wrap ? box.height + ts : size.height)
        let y: CGFloat = n.s("ay") == "Top" ? box.minY : n.s("ay") == "Bottom" ? box.maxY - h : box.midY - h / 2
        (line as NSString).draw(with: CGRect(x: box.minX, y: y, width: box.width, height: h), options: .usesLineFragmentOrigin, attributes: attrs, context: nil)
    }

    /* ---------- input ---------- */
    private var down: CGPoint?, downId: Int?, downBox = false, lastMove = CACurrentMediaTime(), twoFinger = false, lastY2: CGFloat = 0

    private func stage(_ p: CGPoint) -> CGPoint { CGPoint(x: (p.x - ox) / scale, y: p.y / scale) }
    private func boxAt(_ p: CGPoint) -> Int? {
        guard let m = model else { return nil }
        for k in m.order.reversed() {
            guard let n = m.nodes[k], n.b("bn") || n.b("box") else { continue }
            var r = CGRect(x: n.d("x"), y: n.d("y"), width: n.d("w"), height: n.d("h"))
            let cl = n.a("c").compactMap { ($0 as? NSNumber)?.doubleValue }; if cl.count == 4 { r = CGRect(x: cl[0], y: cl[1], width: cl[2], height: cl[3]) }
            if r.contains(p) { return k }
        }
        return nil
    }
    private func hitAt(_ p: CGPoint) -> Int? {
        guard let m = model else { return nil }
        for k in m.order.reversed() {
            guard let n = m.nodes[k], !n.s("bg").isEmpty || n.has("sh") || !n.s("im").isEmpty else { continue }
            if CGRect(x: n.d("x"), y: n.d("y"), width: n.d("w"), height: n.d("h")).contains(p) { return k }
        }
        return nil
    }
    private func msg(_ ev: String) -> J { ["type": "mirrorInput", "e": (Int64(entry).map { NSNumber(value: $0) as Any }) ?? (entry as Any), "ev": ev] }
    private func r1(_ v: CGFloat) -> Double { (Double(v) * 10).rounded() / 10 }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard model != nil else { return }
        let all = event?.allTouches ?? touches
        if all.count >= 2 { twoFinger = true; lastY2 = all.map { $0.location(in: self).y }.reduce(0, +) / CGFloat(all.count); return }
        guard let t = touches.first else { return }
        let p = stage(t.location(in: self))
        let id = boxAt(p) ?? hitAt(p)
        down = p; downId = id; downBox = id.flatMap { model?.nodes[$0]?.b("box") } ?? false; twoFinger = false
        var m = msg("down"); m["x"] = r1(p.x); m["y"] = r1(p.y); m["id"] = id.map { NSNumber(value: $0) as Any } ?? NSNull()
        host?.ui(m)
    }
    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        let all = event?.allTouches ?? touches
        if twoFinger && all.count >= 2 {
            let y = all.map { $0.location(in: self).y }.reduce(0, +) / CGFloat(all.count)
            let dy = (y - lastY2) / scale
            if abs(dy) > 6 { var m = msg("wheel"); m["id"] = downId.map { NSNumber(value: $0) as Any } ?? NSNull(); m["dy"] = r1(-dy * 1.5); host?.ui(m); lastY2 = y }
            return
        }
        guard down != nil, let t = touches.first, CACurrentMediaTime() - lastMove > 0.03 else { return }
        lastMove = CACurrentMediaTime()
        let p = stage(t.location(in: self))
        var m = msg("move"); m["x"] = r1(p.x); m["y"] = r1(p.y); m["id"] = downId.map { NSNumber(value: $0) as Any } ?? NSNull(); host?.ui(m)
    }
    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard let d = down, let t = touches.first else { twoFinger = false; return }
        let p = stage(t.location(in: self))
        let click = !twoFinger && hypot(p.x - d.x, p.y - d.y) < 6
        var m = msg("up"); m["x"] = r1(p.x); m["y"] = r1(p.y); m["id"] = downId.map { NSNumber(value: $0) as Any } ?? NSNull(); m["click"] = click
        host?.ui(m)
        if click, downBox, let id = downId {
            let n = model?.nodes[id]
            host?.prompt("Type", n?.s("t") ?? "", n?.s("ph") ?? "") { [weak self] v in guard let self else { return }; var x = self.msg("text"); x["id"] = id; x["value"] = v; self.host?.ui(x) }
        }
        down = nil; twoFinger = false
    }
    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) { down = nil; twoFinger = false }
}
