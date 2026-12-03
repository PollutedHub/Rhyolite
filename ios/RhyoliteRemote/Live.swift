import UIKit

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

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        let all = event?.allTouches ?? touches
        if all.count >= 2 {
            hold?.cancel()
            if pressed { send("up", nx(downAt), ny(downAt), 0, ""); pressed = false }
            twoFinger = true; lastY2 = all.map { $0.location(in: self).y }.reduce(0, +) / CGFloat(all.count)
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
        let all = event?.allTouches ?? touches
        if twoFinger && all.count >= 2 {
            let y = all.map { $0.location(in: self).y }.reduce(0, +) / CGFloat(all.count)
            let dy = y - lastY2
            if abs(dy) > 12, let t = all.first { let p = t.location(in: self); send("wheel", nx(p), ny(p), Double(-dy * 4), ""); lastY2 = y }
            return
        }
        guard pressed, let t = touches.first else { return }
        let p = t.location(in: self)
        if hypot(p.x - downAt.x, p.y - downAt.y) > 8 { hold?.cancel() }
        let now = CACurrentMediaTime()
        if now - lastMove > 0.033 { lastMove = now; send("move", nx(p), ny(p), 0, "") }
    }
    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        hold?.cancel()
        if pressed, let t = touches.first { let p = t.location(in: self); send("up", nx(p), ny(p), 0, ""); pressed = false }
        if (event?.allTouches?.filter { $0.phase != .ended && $0.phase != .cancelled }.count ?? 0) == 0 { twoFinger = false }
    }
    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) { touchesEnded(touches, with: event) }
}

/// the big view with its bar of keys: close, keyboard, Esc / Tab / Space / Enter / ⌫ / "/"
enum LiveScreen {
    static func build(pid: Int64, name: String, send: @escaping (String, Double, Double, Double, String) -> Void, close: @escaping () -> Void, type: @escaping () -> Void) -> UIView {
        let root = LiveRoot(); root.backgroundColor = .black
        let view = LiveFullView(pid: pid, send: send)
        Frames.shared.fullView = view
        let top = Kit.row(6, [Kit.iconButton("x", action: close), { let t = Kit.text(name, 13, bold: true); t.flex = true; return t }(), Kit.iconButton("keyboard", action: type)])
        var keys: [NV] = []
        for (label, key) in [("Esc", "Escape"), ("Tab", "Tab"), ("Space", "Space"), ("Enter", "Return"), ("⌫", "Backspace"), ("/", "Slash")] {
            let b = TapBox(); b.style(bg: Th.main, edge: Th.out, radius: 6); b.stretch = false; b.fixedH = 32; b.pad = UIEdgeInsets(top: 0, left: 10, bottom: 0, right: 10)
            let l = Kit.text(label, 12); l.natural = true; b.addSubview(l)
            b.onTap = { send("key", 0, 0, 0, key) }
            keys.append(b)
        }
        let keyRow = FlowView(); keyRow.gap = 6; keys.forEach { keyRow.addSubview($0) }
        let hint = Kit.text("Tap to click · drag to drag · hold to right-click · two fingers to scroll", 11, op: 0.5, wrap: true)
        root.top = top; root.view = view; root.bottom = Kit.col(6, [hint, keyRow])
        root.addSubview(view); root.addSubview(top); root.addSubview(root.bottom!)
        return root
    }
}

final class LiveRoot: UIView {
    var top: NV?, view: UIView?, bottom: NV?
    override func layoutSubviews() {
        let safe = safeAreaInsets
        let w = bounds.width - 16 - safe.left - safe.right
        let th = top?.measure(w).height ?? 0
        top?.frame = CGRect(x: 8 + safe.left, y: safe.top + 6, width: w, height: th)
        let bh = bottom?.measure(w).height ?? 0
        bottom?.frame = CGRect(x: 8 + safe.left, y: bounds.height - safe.bottom - 8 - bh, width: w, height: bh)
        view?.frame = CGRect(x: safe.left, y: safe.top + th + 12, width: bounds.width - safe.left - safe.right, height: bounds.height - safe.top - th - 12 - bh - 16 - safe.bottom)
        top?.setNeedsLayout(); bottom?.setNeedsLayout()
        func all(_ v: UIView) { v.setNeedsLayout(); v.layoutIfNeeded(); v.subviews.forEach(all) }
        if let t = top { all(t) }; if let b = bottom { all(b) }
    }
}
