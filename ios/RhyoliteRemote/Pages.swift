import UIKit

/// What a page needs from the screen around it.
protocol PageHost: AnyObject {
    func act(_ id: String, _ v: Any?)
    func pick(_ title: String, _ opts: [String], _ checked: Set<String>, _ done: @escaping (Int) -> Void)
    func prompt(_ title: String, _ value: String, _ hint: String, _ done: @escaping (String) -> Void)
    func openLive(_ pid: Int64)
}

/// Draws a page the PC built (UI/RemotePages.cs) in the app's look. A part that hasn't changed keeps its view
/// (so pictures, scroll position and text being typed stay put).
final class PageRenderer {
    weak var host: PageHost?
    private var cache: [String: (String, NV)] = [:]
    init(host: PageHost) { self.host = host }
    func reset() { cache = [:] }

    func render(_ ui: J) -> NV {
        var next: [String: (String, NV)] = [:]
        let v = build(ui, "r", &next)
        cache = next
        return v
    }

    private func key(_ o: J) -> String {
        (try? JSONSerialization.data(withJSONObject: o, options: [.sortedKeys])).flatMap { String(data: $0, encoding: .utf8) } ?? UUID().uuidString
    }

    private func build(_ o: J, _ path: String, _ next: inout [String: (String, NV)]) -> NV {
        let k = key(o)
        let t = o.s("t")
        if let old = cache[path], old.0 == k || ((t == "inp" || t == "num") && (old.1 as? Leaf)?.v.isFirstResponder == true) {
            old.1.removeFromSuperview()
            next[path] = old
            for (ck, cv) in cache where ck.hasPrefix(path + "/") { next[ck] = cv }
            return old.1
        }
        let v = make(o, t, path, &next)
        apply(o, t, v)
        next[path] = (k, v)
        return v
    }

    private func fixedType(_ t: String) -> Bool { ["ic", "av", "img", "icb"].contains(t) }

    private func apply(_ o: J, _ t: String, _ v: NV) {
        if o.i("fl") == 1 { v.flex = true }
        let m = o.a("m").compactMap { ($0 as? NSNumber).map { CGFloat($0.doubleValue) } }
        if m.count == 4 { v.margin = UIEdgeInsets(top: m[1], left: m[0], bottom: m[3], right: m[2]) }
        if o.has("wd") { v.fixedW = CGFloat(o.d("wd")) }
        if o.has("ht") { v.fixedH = CGFloat(o.d("ht")) }
        if o.has("op") { v.alpha = CGFloat(o.d("op")) }
        if fixedType(t) { v.stretch = false; v.centered = o.s("al") != "l" }
        if t == "chip" { v.stretch = false }
        if o.s("al") == "c" { v.centered = true; if t != "txt" { v.stretch = false } }
    }

    private func kids(_ o: J) -> [J] { o.a("k").compactMap { $0 as? J } }
    private func act(_ o: J) -> (() -> Void)? { let a = o.s("a"); return a.isEmpty ? nil : { [weak self] in self?.host?.act(a, nil) } }

    private func make(_ o: J, _ t: String, _ path: String, _ next: inout [String: (String, NV)]) -> NV {
        switch t {
        case "col":
            let c = ColView(); c.gap = CGFloat(o.d("g"))
            for (n, k) in kids(o).enumerated() { c.addSubview(build(k, "\(path)/\(n)", &next)) }
            return c
        case "row":
            let r = RowView(); r.gap = CGFloat(o.d("g"))
            for (n, k) in kids(o).enumerated() { r.addSubview(build(k, "\(path)/\(n)", &next)) }
            return r
        case "wrap":
            let f = FlowView(); f.gap = CGFloat(o.d("g"))
            for (n, k) in kids(o).enumerated() { f.addSubview(build(k, "\(path)/\(n)", &next)) }
            return f
        case "grid":
            let g = GridView(); g.minW = CGFloat(o.d("min", 160)); g.gap = CGFloat(o.d("g", 10)); g.n = o.i("n")
            for (n, k) in kids(o).enumerated() { g.addSubview(build(k, "\(path)/\(n)", &next)) }
            return g
        case "box":
            let b = TapBox()
            b.style(bg: Th.c(o.s("bg", "Main")), edge: Th.c(o.s("ed", "Out")), radius: CGFloat(o.d("r", 12)), border: CGFloat(o.d("bw", 1)))
            let p = CGFloat(o.d("p")); b.pad = UIEdgeInsets(top: p, left: p, bottom: p, right: p)
            if let k = o.o("k") { b.addSubview(build(k, "\(path)/k", &next)) }
            b.onTap = act(o)
            return b
        case "txt":
            let l = Kit.label(o.s("s"), CGFloat(o.d("z", 13)), op: CGFloat(o.d("o", 1)), bold: o.b("b"), color: Th.c(o.s("c", "Font")), wrap: o.b("w"))
            if o.has("ls") { l.attributedText = NSAttributedString(string: o.s("s"), attributes: [.kern: CGFloat(o.d("ls")) * CGFloat(o.d("z", 13)), .font: l.font as Any, .foregroundColor: l.textColor as Any]) }
            if o.s("al") == "c" { l.textAlignment = .center }
            let leaf = Leaf(l)
            if o.s("al") == "c" { leaf.natural = true }
            return leaf
        case "ic":
            return Kit.icon(o.s("n"), CGFloat(o.d("z", 16)), Th.c(o.s("c", "Acc")))
        case "btn":
            let a = o.s("a")
            var tap: (() -> Void)? = nil
            if !a.isEmpty && !o.b("dis") { tap = { [weak self] in self?.host?.act(a, nil) } }
            let icon: String? = o.s("ic").isEmpty ? nil : o.s("ic")
            return Kit.button(o.s("s"), icon: icon, primary: o.b("pr"), risky: o.b("rk"), height: CGFloat(o.d("h", 34)), action: tap)
        case "icb":
            let a = o.s("a")
            return Kit.iconButton(o.s("ic"), risky: o.b("rk"), on: o.b("on")) { [weak self] in self?.host?.act(a, nil) }
        case "sw":
            let texts = Kit.col(1, [Kit.text(o.s("s"), 13, wrap: true)] + (o.has("sub") ? [Kit.text(o.s("sub"), 11, op: 0.5, wrap: true)] : []))
            texts.flex = true
            let sw = SwitchView(checkbox: false); sw.set(o.b("on"))
            let row = TapRow(Kit.row(10, [texts, Fixed(sw, 36, 20)]))
            row.margin = UIEdgeInsets(top: 6, left: 0, bottom: 6, right: 0)
            if !o.b("lk") { let a = o.s("a"); row.onTap = { [weak self] in sw.set(!sw.on, animated: true); self?.host?.act(a, nil) } }
            return row
        case "seg":
            let f = FlowView(); f.gap = 4
            let cur = o.s("v"); let multi = Set(o.a("multi").compactMap { "\($0)" })
            let a = o.s("a")
            for p in o.a("o").compactMap({ $0 as? [Any] }) {
                guard p.count >= 2 else { continue }
                let id = "\(p[0])", label = "\(p[1])"
                let on = id == cur || multi.contains(id)
                let b = TapBox(); b.style(bg: on ? Th.c("AccSoft") : Th.bg, edge: on ? Th.acc : Th.out, radius: 7)
                b.fixedH = 30; b.stretch = false; b.pad = UIEdgeInsets(top: 0, left: 11, bottom: 0, right: 11); b.alpha = on ? 1 : 0.8
                let l = Kit.text(label, 12, color: on ? Th.acc : Th.font); l.natural = true
                b.addSubview(l)
                b.onTap = { [weak self] in self?.host?.act(a, id) }
                f.addSubview(b)
            }
            return f
        case "num":
            let field = Kit.field(fmt(o.d("v")), hint: "")
            field.keyboardType = .decimalPad; field.textAlignment = .center
            let leaf = Leaf(field); leaf.fixedW = CGFloat(o.d("w", 80)); leaf.minH = 34; leaf.stretch = false
            let a = o.s("a"), lo = o.d("min"), hi = o.d("max"); var last = o.d("v")
            var work: DispatchWorkItem?
            field.addAction(UIAction { [weak self] _ in
                guard let v = Double(field.text ?? ""), v >= lo, v <= hi, v != last else { return }
                work?.cancel(); let w = DispatchWorkItem { last = v; self?.host?.act(a, v) }; work = w
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.6, execute: w)
            }, for: .editingChanged)
            field.addAction(UIAction { _ in field.resignFirstResponder() }, for: .editingDidEndOnExit)
            return leaf
        case "inp":
            let a = o.s("a")
            var work: DispatchWorkItem?
            if o.b("ml") {
                let tv = UITextView(); tv.text = o.s("v"); tv.font = Th.mono(13); tv.textColor = Th.font; tv.tintColor = Th.acc
                tv.backgroundColor = Th.main; tv.layer.cornerRadius = 8; tv.layer.borderWidth = 1; tv.layer.borderColor = Th.out.cgColor
                tv.autocorrectionType = .no; tv.autocapitalizationType = .none
                let box = TextViewBox(tv) { [weak self] text in
                    work?.cancel(); let w = DispatchWorkItem { self?.host?.act(a, ["v": text, "enter": false]) }; work = w
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: w)
                }
                let leaf = Leaf(box); leaf.minH = 90
                return leaf
            }
            let field = Kit.field(o.s("v"), hint: o.s("h"), password: o.b("pw"))
            field.addAction(UIAction { [weak self] _ in
                work?.cancel(); let w = DispatchWorkItem { self?.host?.act(a, ["v": field.text ?? "", "enter": false]) }; work = w
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: w)
            }, for: .editingChanged)
            field.addAction(UIAction { [weak self] _ in work?.cancel(); field.resignFirstResponder(); self?.host?.act(a, ["v": field.text ?? "", "enter": true]) }, for: .editingDidEndOnExit)
            field.addAction(UIAction { _ in field.layer.borderColor = Th.acc.cgColor }, for: .editingDidBegin)
            field.addAction(UIAction { _ in field.layer.borderColor = Th.out.cgColor }, for: .editingDidEnd)
            let leaf = Leaf(field); leaf.minH = 38
            return leaf
        case "sl":
            let labels = o.has("lb") ? o.a("lb").map { "\($0)" } : nil
            let s = BarSlider(min: o.d("min"), max: o.d("max"), step: o.d("st", 1), value: o.d("v"), labels: labels)
            let value = Kit.label(s.label(), 12, op: 0.8); value.textAlignment = .right
            s.onChange = { _ in value.text = s.label() }
            let a = o.s("a")
            s.done = { [weak self] v in self?.host?.act(a, v) }
            let holder = SliderNV(s)
            return Kit.col(2, [Leaf(value), holder])
        case "av", "img":
            let size = CGFloat(o.d("z", 40))
            let iv = UIImageView(); iv.contentMode = .scaleAspectFill; iv.clipsToBounds = true
            iv.layer.cornerRadius = CGFloat(o.d("r")); iv.backgroundColor = Th.bg
            if t == "av" { Images.avatar(iv, o.l("u")) } else { Images.url(iv, o.s("u")) }
            return Fixed(iv, size, size)
        case "line":
            let v = NV(); v.backgroundColor = Th.out; v.fixedH = 1
            return v
        case "sp":
            let v = NV(); v.fixedH = 0; v.flex = true
            return v
        case "chip":
            return Kit.chip(o.s("s"), fg: Th.c(o.s("c", "Font")), bg: Th.c(o.s("bg", "Main")), edge: Th.c(o.s("ed", "Out")))
        case "menu":
            let b = TapBox(); b.style(bg: Th.main, edge: Th.out, radius: 8)
            b.fixedH = 38; b.pad = UIEdgeInsets(top: 0, left: 12, bottom: 0, right: 10)
            var parts: [NV] = []
            if !o.s("ic").isEmpty { parts.append(Kit.icon(o.s("ic"), 15, Th.acc)) }
            let l = Kit.text(o.s("s"), 13); l.flex = true; parts.append(l)
            parts.append(Kit.icon("chevron-down", 15, Th.font))
            b.addSubview(Kit.row(8, parts))
            let opts = o.a("o").map { "\($0)" }; let cur = Set(o.a("v").map { "\($0)" }); let a = o.s("a"), title = o.s("s")
            b.onTap = { [weak self] in self?.host?.pick(title, opts, cur) { i in self?.host?.act(a, opts[i]) } }
            return b
        case "prog":
            let p = ProgView(); p.v = o.d("v")
            let f = Fixed(p, 0, 6); f.fixedW = nil; f.stretch = true
            return f
        case "live":
            let r = RatioView(); r.ratio = CGFloat(o.d("ar", 16.0 / 9.0))
            r.backgroundColor = Th.bg; r.layer.cornerRadius = 8; r.layer.borderWidth = 1; r.layer.borderColor = Th.out.cgColor; r.clipsToBounds = true
            let pid = o.l("pid")
            let lv = LiveView(pid: pid); r.addSubview(lv)
            let tap = TapBox(); tap.onTap = { [weak self] in self?.host?.openLive(pid) }; tap.backgroundColor = .clear
            r.addSubview(tap)
            return r
        case "theme":
            let b = TapBox(); b.style(bg: Th.main, edge: o.b("on") ? Th.acc : Th.out, radius: 12)
            b.fixedW = 150; b.stretch = false; b.pad = UIEdgeInsets(top: 8, left: 8, bottom: 8, right: 8)
            let sw = ThemeSwatch(id: o.s("id"), cols: o.a("cols").map { "\($0)" })
            let swNV = Fixed(sw, 0, 54); swNV.fixedW = nil; swNV.stretch = true
            b.addSubview(Kit.col(8, [swNV, Kit.text(o.s("s"), 13, bold: true)]))
            b.onTap = act(o)
            return b
        case "swatch":
            let b = TapBox(); b.style(bg: Th.main, edge: Th.out, radius: 10); b.stretch = false
            b.pad = UIEdgeInsets(top: 6, left: 6, bottom: 6, right: 10)
            let hex = o.s("hex")
            let sq = UIView(); sq.backgroundColor = UIColor(hex: hex); sq.layer.cornerRadius = 6; sq.layer.borderWidth = 1; sq.layer.borderColor = Th.out.cgColor
            let l = Kit.text(o.s("s"), 13); l.natural = true
            b.addSubview(Kit.row(8, [Fixed(sq, 26, 26), l]))
            let a = o.s("a"), title = o.s("s")
            b.onTap = { [weak self] in self?.host?.prompt(title + " colour", hex, "#7d55ff") { v in self?.host?.act(a, v) } }
            return b
        default:
            return NV()
        }
    }

    private func fmt(_ v: Double) -> String { v == v.rounded() ? String(Int64(v)) : String(v) }
}

/// a slider as a part: full width, 30 tall
final class SliderNV: NV {
    let s: BarSlider
    init(_ s: BarSlider) { self.s = s; super.init(frame: .zero); fixedH = 30; addSubview(s) }
    required init?(coder: NSCoder) { fatalError() }
    override func layoutSubviews() { s.frame = bounds }
}

/// a multi-line text box that reports what's typed
final class TextViewBox: UIView, UITextViewDelegate {
    let tv: UITextView; let changed: (String) -> Void
    init(_ tv: UITextView, _ changed: @escaping (String) -> Void) { self.tv = tv; self.changed = changed; super.init(frame: .zero); tv.delegate = self; addSubview(tv) }
    required init?(coder: NSCoder) { fatalError() }
    override func layoutSubviews() { tv.frame = bounds }
    override func sizeThatFits(_ size: CGSize) -> CGSize { tv.sizeThatFits(size) }
    override var isFirstResponder: Bool { tv.isFirstResponder }
    func textViewDidChange(_ t: UITextView) { changed(t.text) }
}

/// a theme's little picture, like the PC's theme cards
final class ThemeSwatch: UIView {
    let id: String; let cols: [String]
    init(id: String, cols: [String]) { self.id = id; self.cols = cols; super.init(frame: .zero); layer.cornerRadius = 8; clipsToBounds = true; contentMode = .redraw }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        guard let c = UIGraphicsGetCurrentContext() else { return }
        let w = bounds.width, h = bounds.height
        switch id {
        case "sirmeme":
            UIColor.black.setFill(); c.fill(bounds)
            if let img = UIImage(named: "sirmeme") { let bw: CGFloat = 80, bh = bw * img.size.height / img.size.width; img.draw(in: CGRect(x: (w - bw) / 2, y: (h - bh) / 2, width: bw, height: bh)) }
        case "synth":
            UIColor(hex: "#0a0618").setFill(); c.fill(bounds)
            let vals: [CGFloat] = [30, 55, 80, 62, 92, 70, 45, 70, 92, 62, 80, 55, 30]
            let bw: CGFloat = 5, gap: CGFloat = 3, total = CGFloat(vals.count) * bw + CGFloat(vals.count - 1) * gap
            var x = (w - total) / 2
            let space = CGColorSpaceCreateDeviceRGB()
            for v in vals {
                let bh = h * 0.92 * v / 100
                c.saveGState(); c.addPath(UIBezierPath(roundedRect: CGRect(x: x, y: h - bh, width: bw, height: bh), cornerRadius: 2).cgPath); c.clip()
                if let g = CGGradient(colorsSpace: space, colors: [UIColor(hex: "#5b2bff").cgColor, UIColor(hex: "#ff3fd8").cgColor] as CFArray, locations: [0, 1]) { c.drawLinearGradient(g, start: CGPoint(x: 0, y: h), end: CGPoint(x: 0, y: h - bh), options: []) }
                c.restoreGState(); x += bw + gap
            }
        case "christmas":
            let space = CGColorSpaceCreateDeviceRGB()
            if let g = CGGradient(colorsSpace: space, colors: [UIColor(hex: "#2a1418").cgColor, UIColor(hex: "#0d2318").cgColor, UIColor(hex: "#061009").cgColor] as CFArray, locations: [0, 0.5, 1]) { c.drawLinearGradient(g, start: .zero, end: CGPoint(x: 0, y: h), options: []) }
            var rng = SeededRandom(7)
            for _ in 0..<26 { let r = (1 + rng.next() * 2) / 2; UIColor.white.withAlphaComponent(CGFloat(90 + Int(rng.next() * 150)) / 255).setFill(); c.fillEllipse(in: CGRect(x: rng.next() * w - r, y: h * 0.18 + rng.next() * h * 0.8 - r, width: r * 2, height: r * 2)) }
            let bulbs = ["#ff3b52", "#ffd166", "#3ddc84", "#5aa9ff", "#ff8a3d", "#ff3b52", "#ffd166"]
            var x = (w - 20 * CGFloat(bulbs.count - 1)) / 2
            for b in bulbs { UIColor(hex: b).setFill(); c.fillEllipse(in: CGRect(x: x - 3, y: 4, width: 6, height: 8)); x += 20 }
        default:
            for i in 0..<4 { UIColor(hex: i < cols.count ? cols[i] : "#000000").opaque.setFill(); c.fill(CGRect(x: w * CGFloat(i) / 4, y: 0, width: w / 4 + 1, height: h)) }
        }
    }
}

struct SeededRandom {
    var state: UInt64
    init(_ seed: UInt64) { state = seed &* 6364136223846793005 &+ 1 }
    mutating func next() -> CGFloat { state = state &* 6364136223846793005 &+ 1442695040888963407; return CGFloat(Double(state >> 11) / Double(1 << 53)) }
}
