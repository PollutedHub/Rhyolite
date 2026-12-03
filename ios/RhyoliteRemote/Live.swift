import UIKit
import GameController

/// Roblox windows' pictures as they come in from the PC, and which ones are on screen (so the PC sends those).
final class Frames {
    static let shared = Frames()
    private var images: [Int64: UIImage] = [:]
    private var missing: [Int64: String] = [:]
    private let views = NSHashTable<LiveView>.weakObjects()
    private let queue = DispatchQueue(label: "frames")
    var full: Int64 = 0 { didSet { changed() } }
    var onWatch: (([Int64], Int64) -> Void)?
    var onAck: (() -> Void)?
    weak var fullView: LiveFullView?
    private var lastSent = ""

    func image(_ pid: Int64) -> UIImage? { images[pid] }
    func why(_ pid: Int64) -> String? { missing[pid] }

    func frame(_ pid: Int64, _ b64: String) {
        queue.async {
            let img = Data(base64Encoded: b64).flatMap { UIImage(data: $0) }?.preparingForDisplay()
            DispatchQueue.main.async {
                self.onAck?()
                guard let img else { return }
                self.images[pid] = img; self.missing[pid] = nil
                for v in self.views.allObjects where v.pid == pid { v.show(img) }
                if self.fullView?.pid == pid { self.fullView?.show(img) }
            }
        }
    }
    func none(_ pid: Int64, _ why: String) {
        missing[pid] = why.isEmpty ? "No picture: the window may be minimised or hidden on the PC" : why
        for v in views.allObjects where v.pid == pid { v.show(images[pid]) }
        if fullView?.pid == pid { fullView?.show(images[pid]) }
    }
    func attach(_ v: LiveView) { views.add(v); changed() }
    func detach(_ v: LiveView) { views.remove(v); changed() }
    func changed() {
        let tiles = Array(Set(views.allObjects.filter { $0.window != nil }.map { $0.pid })).sorted()
        let key = tiles.map(String.init).joined(separator: ",") + "|\(full)"
        if key == lastSent { return }
        lastSent = key
        onWatch?(tiles, full)
    }
    func resend() { lastSent = ""; changed() }
    func clear() { images = [:]; missing = [:] }
}

/// one Roblox window's picture, fitted into its box
final class LiveView: UIView {
    let pid: Int64
    private let pic = CALayer()
    private var hasPic = false
    init(pid: Int64) {
        self.pid = pid; super.init(frame: .zero); backgroundColor = .clear; contentMode = .redraw; isUserInteractionEnabled = false
        pic.contentsGravity = .resizeAspect; pic.minificationFilter = .linear; pic.magnificationFilter = .linear
        layer.addSublayer(pic)
    }
    required init?(coder: NSCoder) { fatalError() }
    override func didMoveToWindow() {
        super.didMoveToWindow()
        if window != nil { Frames.shared.attach(self); show(Frames.shared.image(pid)) } else { Frames.shared.detach(self) }
    }
    override func layoutSubviews() { super.layoutSubviews(); CATransaction.begin(); CATransaction.setDisableActions(true); pic.frame = bounds; CATransaction.commit() }
    /// a new picture: straight onto the layer (the GPU scales it), no redrawing
    func show(_ img: UIImage?) {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        pic.contents = img?.cgImage
        CATransaction.commit()
        let had = hasPic; hasPic = img != nil
        if had != hasPic || img == nil { setNeedsDisplay() }
    }
    override func draw(_ rect: CGRect) {
        guard Frames.shared.image(pid) == nil else { return }
        do {
            let s = Frames.shared.why(pid) ?? "Loading picture…"
            let p = NSMutableParagraphStyle(); p.alignment = .center
            let a: [NSAttributedString.Key: Any] = [.font: Th.mono(12), .foregroundColor: Th.font.a(0.5), .paragraphStyle: p]
            let r = (s as NSString).boundingRect(with: CGSize(width: bounds.width - 24, height: CGFloat.greatestFiniteMagnitude), options: .usesLineFragmentOrigin, attributes: a, context: nil)
            (s as NSString).draw(in: CGRect(x: 12, y: (bounds.height - r.height) / 2, width: bounds.width - 24, height: r.height + 2), withAttributes: a)
        }
    }
}

func fit(_ size: CGSize, _ box: CGRect) -> CGRect {
    guard size.width > 0, size.height > 0 else { return box }
    let k = min(box.width / size.width, box.height / size.height)
    let w = size.width * k, h = size.height * k
    return CGRect(x: box.midX - w / 2, y: box.midY - h / 2, width: w, height: h)
}

/// one Roblox big, with its taps, drags, scrolling and typing going to it on the PC
final class LiveFullView: UIView {
    let pid: Int64
    let send: (String, Double, Double, Double, String) -> Void
    private var img = CGRect.zero
    private var pressed = false, twoFinger = false
    // two fingers: moved up / down straight away = scroll; held still a moment = the right button held down where
    // they are (Roblox's camera turns while it's held), following them until they're lifted
    private var twoMode = 0, startY2: CGFloat = 0
    private var camHold: DispatchWorkItem?
    private var downAt = CGPoint.zero, lastMove = CACurrentMediaTime(), lastY2: CGFloat = 0
    private var hold: DispatchWorkItem?

    init(pid: Int64, send: @escaping (String, Double, Double, Double, String) -> Void) {
        self.pid = pid; self.send = send
        super.init(frame: .zero); backgroundColor = .black; isMultipleTouchEnabled = true; contentMode = .redraw
        pic.minificationFilter = .linear; pic.magnificationFilter = .linear
        layer.addSublayer(pic)
    }
    required init?(coder: NSCoder) { fatalError() }
    private let pic = CALayer()
    private var picSize = CGSize.zero

    override func layoutSubviews() { super.layoutSubviews(); place() }
    private func place() {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        img = picSize.width > 0 ? fit(picSize, bounds) : .zero; pic.frame = img
        CATransaction.commit()
    }
    /// a new picture: straight onto the layer (the GPU scales it), no redrawing
    func show(_ i: UIImage?) {
        let had = picSize != .zero
        CATransaction.begin(); CATransaction.setDisableActions(true); pic.contents = i?.cgImage; CATransaction.commit()
        let size = i?.size ?? .zero
        if size != picSize { picSize = size; place() }
        if had != (i != nil) || i == nil { setNeedsDisplay() }
    }
    override func didMoveToWindow() { super.didMoveToWindow(); if window != nil { show(Frames.shared.image(pid)) } }

    override func draw(_ rect: CGRect) {
        UIColor.black.setFill(); UIRectFill(bounds)
        guard Frames.shared.image(pid) == nil else { return }
        let p = NSMutableParagraphStyle(); p.alignment = .center
        let s = Frames.shared.why(pid) ?? "Loading picture…"
        (s as NSString).draw(in: CGRect(x: 20, y: bounds.midY - 20, width: bounds.width - 40, height: 60), withAttributes: [.font: Th.mono(13), .foregroundColor: UIColor.white.withAlphaComponent(0.55), .paragraphStyle: p])
    }

    private func nx(_ p: CGPoint) -> Double { Double(min(max((p.x - img.minX) / max(img.width, 1), 0), 1)) }
    private func ny(_ p: CGPoint) -> Double { Double(min(max((p.y - img.minY) / max(img.height, 1), 0), 1)) }

    private func mine(_ event: UIEvent?, _ touches: Set<UITouch>) -> Set<UITouch> { (event?.allTouches ?? touches).filter { $0.view === self } }
    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        let all = mine(event, touches)
        if all.count >= 2 {
            hold?.cancel()
            if pressed { send("up", nx(downAt), ny(downAt), 0, ""); pressed = false }
            if !twoFinger {
                twoFinger = true; twoMode = 0
                let m = mid(all); lastY2 = m.y; startY2 = m.y
                let w = DispatchWorkItem { [weak self] in
                    guard let self, self.twoFinger, self.twoMode == 0 else { return }
                    self.twoMode = 2; self.send("move", self.nx(m), self.ny(m), 0, ""); self.send("rdown", self.nx(m), self.ny(m), 0, "")
                }
                camHold = w; DispatchQueue.main.asyncAfter(deadline: .now() + 0.25, execute: w)
            }
            return
        }
        guard img.width > 0, let t = touches.first else { return }
        let p = t.location(in: self); downAt = p; twoFinger = false
        // pressed straight away (games react on press); a finger held still is a right click
        send("down", nx(p), ny(p), 0, ""); pressed = true
        let w = DispatchWorkItem { [weak self] in
            guard let self, self.pressed, !self.twoFinger else { return }
            self.send("up", self.nx(p), self.ny(p), 0, ""); self.pressed = false
            self.send("rdown", self.nx(p), self.ny(p), 0, ""); self.send("rup", self.nx(p), self.ny(p), 0, "")
        }
        hold = w; DispatchQueue.main.asyncAfter(deadline: .now() + 0.65, execute: w)
    }
    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        let all = mine(event, touches)
        if twoFinger && all.count >= 2 {
            let m = mid(all), y = m.y
            if twoMode == 0 && abs(y - startY2) > 14 { twoMode = 1; camHold?.cancel() }
            if twoMode == 1 { let dy = y - lastY2; if abs(dy) > 12 { send("wheel", nx(m), ny(m), Double(-dy * 4), ""); lastY2 = y } }
            else if twoMode == 2 { let now = CACurrentMediaTime(); if now - lastMove > 0.033 { lastMove = now; send("move", nx(m), ny(m), 0, "") } }
            return
        }
        if twoFinger { return }
        guard pressed, let t = touches.first else { return }
        let p = t.location(in: self)
        if hypot(p.x - downAt.x, p.y - downAt.y) > 8 { hold?.cancel() }
        let now = CACurrentMediaTime()
        if now - lastMove > 0.033 { lastMove = now; send("move", nx(p), ny(p), 0, "") }
    }
    private func mid(_ t: Set<UITouch>) -> CGPoint {
        let ps = t.map { $0.location(in: self) }
        return CGPoint(x: ps.map { $0.x }.reduce(0, +) / CGFloat(max(1, ps.count)), y: ps.map { $0.y }.reduce(0, +) / CGFloat(max(1, ps.count)))
    }
    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        hold?.cancel(); camHold?.cancel()
        if twoMode == 2, let t = touches.first { let p = t.location(in: self); send("rup", nx(p), ny(p), 0, ""); twoMode = 3 }
        if pressed, let t = touches.first { let p = t.location(in: self); send("up", nx(p), ny(p), 0, ""); pressed = false }
        if mine(event, touches).filter({ $0.phase != .ended && $0.phase != .cancelled }).isEmpty { twoFinger = false; twoMode = 0 }
    }
    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) { touchesEnded(touches, with: event) }
}

/// the big view: the picture as big as the screen allows, with the controls over it: close, the keys, typing,
/// and (on by default) a joystick for walking (W A S D) and a jump button (Space), like Roblox on a phone
enum LiveScreen {
    static func build(pid: Int64, name: String, send: @escaping (String, Double, Double, Double, String) -> Void, close: @escaping () -> Void, type: @escaping () -> Void) -> UIView {
        let root = LiveRoot(); root.backgroundColor = .black
        let view = LiveFullView(pid: pid, send: send)
        Frames.shared.fullView = view
        var keys: [NV] = []
        for (label, key) in [("Esc", "Escape"), ("Tab", "Tab"), ("Space", "Space"), ("Enter", "Return"), ("⌫", "Backspace"), ("/", "Slash")] {
            let b = TapBox(); b.style(bg: Th.main.withAlphaComponent(0.85), edge: Th.out, radius: 6); b.stretch = false; b.fixedH = 32; b.pad = UIEdgeInsets(top: 0, left: 10, bottom: 0, right: 10)
            let l = Kit.text(label, 12); l.natural = true; b.addSubview(l)
            b.onTap = { send("key", 0, 0, 0, key) }
            keys.append(b)
        }
        let keyRow = FlowView(); keyRow.gap = 6; keys.forEach { keyRow.addSubview($0) }
        let stick = Joystick { k, down in send(down ? "keydown" : "keyup", 0, 0, 0, k) }
        root.controller = Pad { k, down in send(down ? "keydown" : "keyup", 0, 0, 0, k) }
        let jump = JumpButton { down in send(down ? "keydown" : "keyup", 0, 0, 0, "Space") }
        let d = UserDefaults.standard
        root.pad = d.object(forKey: "livePad") as? Bool ?? true
        root.keysShown = d.bool(forKey: "liveKeys")
        let padBtn = Kit.iconButton("gamepad-2", on: root.pad) {}
        let keysBtn = Kit.iconButton("keyboard-music", on: root.keysShown) {}
        padBtn.onTap = { [weak root, weak padBtn] in
            guard let root else { return }
            root.pad.toggle(); d.set(root.pad, forKey: "livePad"); if !root.pad { stick.release(); jump.release() }
            padBtn?.layer.borderColor = (root.pad ? Th.acc : Th.out).cgColor; padBtn?.alpha = root.pad ? 1 : 0.8; root.setNeedsLayout()
        }
        keysBtn.onTap = { [weak root, weak keysBtn] in
            guard let root else { return }
            root.keysShown.toggle(); d.set(root.keysShown, forKey: "liveKeys")
            keysBtn?.layer.borderColor = (root.keysShown ? Th.acc : Th.out).cgColor; keysBtn?.alpha = root.keysShown ? 1 : 0.8; root.setNeedsLayout()
        }
        let title = Kit.text(name, 13, bold: true); title.flex = true
        let top = Kit.row(6, [Kit.iconButton("x") { [weak root] in stick.release(); jump.release(); root?.controller?.stop(); close() }, title, padBtn, keysBtn, Kit.iconButton("keyboard", action: type)])
        let hint = Kit.text("Tap to click · drag to drag · hold to right-click · two fingers to scroll", 11, op: 0.5, wrap: true)
        root.top = top; root.view = view; root.keys = keyRow; root.hint = hint; root.stick = stick; root.jump = jump
        for v in [view, top, hint, keyRow, stick, jump] as [UIView] { root.addSubview(v) }
        return root
    }
}

/// lays the big view out: in landscape the picture takes the whole screen and the rest floats over it;
/// upright, the bar sits above the picture and the keys below
final class LiveRoot: UIView {
    var top: NV?, view: UIView?, keys: NV?, hint: NV?, stick: Joystick?, jump: JumpButton?
    var controller: Pad?
    override func didMoveToWindow() { super.didMoveToWindow(); if window == nil { controller?.stop() } }
    var pad = true, keysShown = false
    override func layoutSubviews() {
        let safe = safeAreaInsets
        let wide = bounds.width > bounds.height
        let inner = bounds.inset(by: UIEdgeInsets(top: safe.top, left: safe.left, bottom: safe.bottom, right: safe.right))
        let w = inner.width - 16
        let th = top?.measure(w).height ?? 0
        top?.frame = CGRect(x: inner.minX + 8, y: inner.minY + 6, width: w, height: th)
        keys?.isHidden = !keysShown; hint?.isHidden = wide
        let kh = keysShown ? (keys?.measure(w).height ?? 0) : 0
        let hh = wide ? 0 : (hint?.measure(w).height ?? 0)
        if wide {
            // the whole screen for the picture (edge to edge, under the notch), the bar and keys over it
            view?.frame = bounds
            keys?.frame = CGRect(x: inner.minX + 8, y: inner.maxY - 8 - kh, width: w, height: kh)
        } else {
            let y0 = inner.minY + th + 12, bottomH = kh + hh + (kh > 0 && hh > 0 ? 6 : 0)
            view?.frame = CGRect(x: inner.minX, y: y0, width: inner.width, height: max(40, inner.maxY - y0 - bottomH - 16))
            hint?.frame = CGRect(x: inner.minX + 8, y: inner.maxY - 8 - bottomH, width: w, height: hh)
            keys?.frame = CGRect(x: inner.minX + 8, y: inner.maxY - 8 - kh, width: w, height: kh)
        }
        // the joystick and jump button over the bottom corners of the picture
        let s: CGFloat = wide ? 150 : 128, j: CGFloat = wide ? 84 : 72
        let lift: CGFloat = wide ? kh + 12 : (kh + hh + 24)
        stick?.isHidden = !pad; jump?.isHidden = !pad
        stick?.frame = CGRect(x: inner.minX + (wide ? 24 : 12), y: inner.maxY - lift - s, width: s, height: s)
        jump?.frame = CGRect(x: inner.maxX - (wide ? 36 : 20) - j, y: inner.maxY - lift - j - (s - j) / 2, width: j, height: j)
        func all(_ v: UIView) { v.setNeedsLayout(); v.layoutIfNeeded(); v.subviews.forEach(all) }
        for v in [top, keys, hint] as [UIView?] { if let v { all(v) } }
    }
}

/// a Roblox-style thumbstick: drag from its middle to walk; held keys W A S D follow the direction
final class Joystick: UIView {
    private let onKey: (String, Bool) -> Void
    private var held = Set<String>()
    private var knob = CGPoint.zero
    private var finger: UITouch?
    init(_ onKey: @escaping (String, Bool) -> Void) { self.onKey = onKey; super.init(frame: .zero); backgroundColor = .clear; isMultipleTouchEnabled = false; contentMode = .redraw }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        let c = CGPoint(x: bounds.midX, y: bounds.midY), r = min(bounds.width, bounds.height) / 2 - 2
        let ring = UIBezierPath(arcCenter: c, radius: r, startAngle: 0, endAngle: .pi * 2, clockwise: true)
        UIColor.black.withAlphaComponent(0.28).setFill(); ring.fill()
        UIColor.white.withAlphaComponent(0.45).setStroke(); ring.lineWidth = 2; ring.stroke()
        let k = UIBezierPath(arcCenter: CGPoint(x: c.x + knob.x * r * 0.55, y: c.y + knob.y * r * 0.55), radius: r * 0.42, startAngle: 0, endAngle: .pi * 2, clockwise: true)
        UIColor.white.withAlphaComponent(finger == nil ? 0.35 : 0.6).setFill(); k.fill()
    }
    private func update(_ p: CGPoint) {
        let r = min(bounds.width, bounds.height) / 2
        var x = (p.x - bounds.midX) / r, y = (p.y - bounds.midY) / r
        let m = hypot(x, y); if m > 1 { x /= m; y /= m }
        knob = CGPoint(x: x, y: y); setNeedsDisplay()
        var want = Set<String>()
        if hypot(x, y) > 0.25 {
            if y < -0.38 { want.insert("W") }; if y > 0.38 { want.insert("S") }
            if x < -0.38 { want.insert("A") }; if x > 0.38 { want.insert("D") }
        }
        for k in held.subtracting(want) { onKey(k, false) }
        for k in want.subtracting(held) { onKey(k, true) }
        held = want
    }
    func release() { for k in held { onKey(k, false) }; held = []; finger = nil; knob = .zero; setNeedsDisplay() }
    override func touchesBegan(_ t: Set<UITouch>, with e: UIEvent?) { guard finger == nil, let f = t.first else { return }; finger = f; update(f.location(in: self)) }
    override func touchesMoved(_ t: Set<UITouch>, with e: UIEvent?) { if let f = finger, t.contains(f) { update(f.location(in: self)) } }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) { if let f = finger, t.contains(f) { release() } }
    override func touchesCancelled(_ t: Set<UITouch>, with e: UIEvent?) { touchesEnded(t, with: e) }
}

/// held while pressed: Space down, then up
final class JumpButton: UIView {
    private let onPress: (Bool) -> Void
    private var down = false
    private let arrow = IconView("arrow-big-up", UIColor.white.withAlphaComponent(0.85))
    init(_ onPress: @escaping (Bool) -> Void) { self.onPress = onPress; super.init(frame: .zero); backgroundColor = .clear; contentMode = .redraw; addSubview(arrow) }
    override func layoutSubviews() { super.layoutSubviews(); let a = bounds.width * 0.42; arrow.frame = CGRect(x: bounds.midX - a / 2, y: bounds.midY - a / 2, width: a, height: a) }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        let c = UIBezierPath(ovalIn: bounds.insetBy(dx: 2, dy: 2))
        UIColor.black.withAlphaComponent(down ? 0.45 : 0.28).setFill(); c.fill()
        UIColor.white.withAlphaComponent(0.5).setStroke(); c.lineWidth = 2; c.stroke()
    }
    private func set(_ d: Bool) { if d == down { return }; down = d; onPress(d); setNeedsDisplay() }
    func release() { set(false) }
    override func touchesBegan(_ t: Set<UITouch>, with e: UIEvent?) { set(true) }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) { set(false) }
    override func touchesCancelled(_ t: Set<UITouch>, with e: UIEvent?) { set(false) }
}

/// A game controller connected to the phone while a Roblox is big: left stick or d-pad walks (W A S D), right stick
/// turns the camera (← →) and zooms (I / O), A / Cross jumps (Space), B / Circle is E, bumpers / triggers hold Shift.
final class Pad {
    private let key: (String, Bool) -> Void
    private var held = Set<String>()
    private var watching: [NSObjectProtocol] = []
    init(_ key: @escaping (String, Bool) -> Void) {
        self.key = key
        GCController.controllers().forEach(attach)
        watching.append(NotificationCenter.default.addObserver(forName: .GCControllerDidConnect, object: nil, queue: .main) { [weak self] n in (n.object as? GCController).map { self?.attach($0) } })
        watching.append(NotificationCenter.default.addObserver(forName: .GCControllerDidDisconnect, object: nil, queue: .main) { [weak self] _ in self?.release() })
    }
    private func set(_ k: String, _ on: Bool) {
        if on, !held.contains(k) { held.insert(k); key(k, true) } else if !on, held.contains(k) { held.remove(k); key(k, false) }
    }
    private func attach(_ c: GCController) {
        guard let g = c.extendedGamepad else { return }
        g.valueChangedHandler = { [weak self] g, _ in
            guard let self else { return }
            let t: Float = 0.4
            let lx = g.leftThumbstick.xAxis.value + g.dpad.xAxis.value, ly = g.leftThumbstick.yAxis.value + g.dpad.yAxis.value
            self.set("W", ly > t); self.set("S", ly < -t); self.set("A", lx < -t); self.set("D", lx > t)
            self.set("Left", g.rightThumbstick.xAxis.value < -t); self.set("Right", g.rightThumbstick.xAxis.value > t)
            self.set("I", g.rightThumbstick.yAxis.value > 0.6); self.set("O", g.rightThumbstick.yAxis.value < -0.6)
            self.set("Space", g.buttonA.isPressed); self.set("E", g.buttonB.isPressed)
            self.set("Shift", g.leftShoulder.isPressed || g.rightShoulder.isPressed || g.leftTrigger.value > 0.5 || g.rightTrigger.value > 0.5)
        }
    }
    func release() { for k in held { key(k, false) }; held = [] }
    func stop() {
        release()
        GCController.controllers().forEach { $0.extendedGamepad?.valueChangedHandler = nil }
        watching.forEach { NotificationCenter.default.removeObserver($0) }; watching = []
    }
}
