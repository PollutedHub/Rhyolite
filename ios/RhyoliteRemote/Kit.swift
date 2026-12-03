import UIKit

/// The PC app's building blocks (its U helpers) on iOS: boxes, text, buttons, switches, segs, sliders...
enum Kit {
    static func label(_ s: String, _ size: CGFloat = 13, op: CGFloat = 1, bold: Bool = false, color: UIColor = Th.font, wrap: Bool = false) -> UILabel {
        let l = UILabel()
        l.text = s; l.font = Th.mono(size, bold: bold); l.textColor = color.a(op)
        l.numberOfLines = wrap ? 0 : 1; l.lineBreakMode = wrap ? .byWordWrapping : .byTruncatingTail
        return l
    }
    static func text(_ s: String, _ size: CGFloat = 13, op: CGFloat = 1, bold: Bool = false, color: UIColor = Th.font, wrap: Bool = false) -> Leaf {
        Leaf(label(s, size, op: op, bold: bold, color: color, wrap: wrap))
    }
    static func icon(_ name: String, _ size: CGFloat, _ color: UIColor) -> Fixed { Fixed(IconView(name, color), size, size) }

    static func row(_ gap: CGFloat, _ kids: [NV]) -> RowView { let r = RowView(); r.gap = gap; kids.forEach { r.addSubview($0) }; return r }
    static func col(_ gap: CGFloat, _ kids: [NV]) -> ColView { let c = ColView(); c.gap = gap; kids.forEach { c.addSubview($0) }; return c }

    /// the web version's .btn
    static func button(_ label: String, icon: String? = nil, primary: Bool = false, risky: Bool = false, height: CGFloat = 34, action: (() -> Void)?) -> TapBox {
        let b = TapBox()
        b.style(bg: primary ? Th.acc : Th.main, edge: primary ? Th.acc : Th.out, radius: 8)
        b.pad = UIEdgeInsets(top: 0, left: 12, bottom: 0, right: 12)
        var parts: [NV] = []
        if let i = icon { parts.append(Kit.icon(i, 14, primary ? Th.font : Th.acc)) }
        let t = text(label, 13, color: risky ? Th.risky : Th.font); t.natural = true
        parts.append(t)
        let r = row(7, parts); r.stretch = false; r.centered = true
        b.addSubview(r); b.fixedH = height
        if let a = action { b.onTap = a } else { b.alpha = 0.5 }
        return b
    }

    static func iconButton(_ icon: String, risky: Bool = false, on: Bool = false, action: @escaping () -> Void) -> TapBox {
        let b = TapBox()
        b.style(bg: Th.bg, edge: on ? Th.acc : Th.out, radius: 8)
        b.fixedW = 34; b.fixedH = 34; b.stretch = false; b.alpha = on ? 1 : 0.8
        let ic = Kit.icon(icon, 16, risky ? Th.risky : on ? Th.acc : Th.font); ic.centered = true
        b.addSubview(ic); b.onTap = action
        return b
    }

    /// a top-bar pill (.pill)
    static func pill(_ content: NV, action: (() -> Void)?) -> TapBox {
        let b = TapBox()
        b.style(bg: Th.main, edge: Th.out, radius: 17)
        b.fixedH = 34; b.stretch = false; b.pad = UIEdgeInsets(top: 0, left: 10, bottom: 0, right: 10)
        content.centered = true; content.stretch = false
        b.addSubview(content)
        if let a = action { b.onTap = a }
        return b
    }

    static func chip(_ s: String, fg: UIColor, bg: UIColor, edge: UIColor) -> BoxView {
        let b = BoxView(); b.style(bg: bg, edge: edge, radius: 6); b.stretch = false
        b.pad = UIEdgeInsets(top: 3, left: 8, bottom: 3, right: 8)
        let t = text(s, 11, color: fg); t.natural = true
        b.addSubview(t)
        return b
    }

    static func field(_ value: String, hint: String, password: Bool = false) -> UITextField {
        let f = UITextField()
        f.text = value; f.font = Th.mono(13); f.textColor = Th.font; f.tintColor = Th.acc
        f.attributedPlaceholder = NSAttributedString(string: hint, attributes: [.foregroundColor: Th.font.a(0.43), .font: Th.mono(13)])
        f.isSecureTextEntry = password; f.autocorrectionType = .no; f.autocapitalizationType = .none; f.returnKeyType = .done
        f.backgroundColor = Th.main; f.layer.cornerRadius = 8; f.layer.borderWidth = 1; f.layer.borderColor = Th.out.cgColor
        f.leftView = UIView(frame: CGRect(x: 0, y: 0, width: 12, height: 1)); f.leftViewMode = .always
        f.rightView = UIView(frame: CGRect(x: 0, y: 0, width: 12, height: 1)); f.rightViewMode = .always
        return f
    }
}

/// a box you can tap: shrinks a touch while pressed, like the app's buttons
/// a box you can tap. One without an action of its own (a card) is see-through to touches, but what's
/// inside it (its buttons) still gets them
class TapBox: BoxView {
    var onTap: (() -> Void)?
    override init(frame: CGRect) { super.init(frame: frame); isUserInteractionEnabled = true }
    required init?(coder: NSCoder) { fatalError() }
    override func hitTest(_ p: CGPoint, with e: UIEvent?) -> UIView? {
        let v = super.hitTest(p, with: e)
        return v === self && onTap == nil ? nil : v
    }
    override func touchesBegan(_ t: Set<UITouch>, with e: UIEvent?) {
        guard onTap != nil else { super.touchesBegan(t, with: e); return }
        UIView.animate(withDuration: 0.07) { self.transform = CGAffineTransform(scaleX: 0.97, y: 0.97) }
    }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) {
        guard onTap != nil else { super.touchesEnded(t, with: e); return }
        UIView.animate(withDuration: 0.09) { self.transform = .identity }
        if let p = t.first?.location(in: self), bounds.contains(p) { onTap?() }
    }
    override func touchesCancelled(_ t: Set<UITouch>, with e: UIEvent?) {
        guard onTap != nil else { super.touchesCancelled(t, with: e); return }
        UIView.animate(withDuration: 0.09) { self.transform = .identity }
    }
}

/// a row you can tap anywhere on (a switch row, a menu)
final class TapRow: NV {
    var onTap: (() -> Void)?
    let inner: RowView
    init(_ inner: RowView) { self.inner = inner; super.init(frame: .zero); addSubview(inner) }
    required init?(coder: NSCoder) { fatalError() }
    override func measure(_ w: CGFloat) -> CGSize { CGSize(width: w, height: fixedH ?? inner.measure(w).height) }
    override func layoutSubviews() { let h = inner.measure(bounds.width).height; inner.frame = CGRect(x: 0, y: (bounds.height - h) / 2, width: bounds.width, height: h) }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) { if let p = t.first?.location(in: self), bounds.contains(p) { onTap?() } }
}

/// the app's toggle switch (.sw) or checkbox (.cb)
final class SwitchView: UIView {
    let checkbox: Bool
    private(set) var on = false
    private var t: CGFloat = 0
    init(checkbox: Bool = false) { self.checkbox = checkbox; super.init(frame: .zero); backgroundColor = .clear; isUserInteractionEnabled = false; contentMode = .redraw }
    required init?(coder: NSCoder) { fatalError() }
    func set(_ v: Bool, animated: Bool = false) {
        on = v
        if !animated { t = v ? 1 : 0; setNeedsDisplay(); return }
        let from = t, to: CGFloat = v ? 1 : 0, start = CACurrentMediaTime()
        let link = CADisplayLink(target: Stepper { [weak self] in
            guard let self else { return true }
            let f = min(1, CGFloat((CACurrentMediaTime() - start) / 0.15))
            self.t = from + (to - from) * f; self.setNeedsDisplay(); return f >= 1
        }, selector: #selector(Stepper.step(_:)))
        link.add(to: .main, forMode: .common)
    }
    override func draw(_ rect: CGRect) {
        guard let c = UIGraphicsGetCurrentContext() else { return }
        let r = bounds.insetBy(dx: 0.5, dy: 0.5)
        let rad: CGFloat = checkbox ? 4 : r.height / 2
        let p = UIBezierPath(roundedRect: r, cornerRadius: rad)
        blend(Th.main, Th.acc, t).setFill(); p.fill()
        Th.out.setStroke(); p.lineWidth = 1; p.stroke()
        if checkbox {
            if t > 0.01 {
                let k = UIBezierPath(); k.move(to: CGPoint(x: r.width * 0.28, y: r.height * 0.52)); k.addLine(to: CGPoint(x: r.width * 0.44, y: r.height * 0.68)); k.addLine(to: CGPoint(x: r.width * 0.74, y: r.height * 0.34))
                UIColor.white.withAlphaComponent(t).setStroke(); k.lineWidth = 2; k.lineCapStyle = .round; k.stroke()
            }
        } else {
            let knob = r.height * 0.34
            let x = 3 + knob + t * (r.width - 6 - knob * 2)
            Th.font.withAlphaComponent(0.5 + 0.5 * t).setFill()
            c.fillEllipse(in: CGRect(x: x - knob, y: r.midY - knob, width: knob * 2, height: knob * 2))
        }
    }
    private func blend(_ a: UIColor, _ b: UIColor, _ f: CGFloat) -> UIColor {
        let x = a.rgba, y = b.rgba
        return UIColor(red: x.0 + (y.0 - x.0) * f, green: x.1 + (y.1 - x.1) * f, blue: x.2 + (y.2 - x.2) * f, alpha: x.3 + (y.3 - x.3) * f)
    }
}

/// runs a closure every frame until it returns true
final class Stepper: NSObject {
    let f: () -> Bool
    init(_ f: @escaping () -> Bool) { self.f = f }
    @objc func step(_ link: CADisplayLink) { if f() { link.invalidate() } }
}

/// the app's slider: a rounded bar filling with the accent colour
final class BarSlider: UIView {
    var min: Double, max: Double, step: Double, value: Double
    let labels: [String]?
    var dragging = false
    var onChange: ((Double) -> Void)?
    var done: ((Double) -> Void)?
    init(min: Double, max: Double, step: Double, value: Double, labels: [String]?) {
        self.min = min; self.max = max; self.step = Swift.max(step, 0.0001); self.value = value; self.labels = labels
        super.init(frame: .zero); backgroundColor = .clear; contentMode = .redraw
    }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        let h: CGFloat = 14, top = (bounds.height - h) / 2
        let r = CGRect(x: 1, y: top, width: bounds.width - 2, height: h)
        let bg = UIBezierPath(roundedRect: r, cornerRadius: h / 2); Th.main.setFill(); bg.fill()
        let f = max > min ? Swift.min(Swift.max((value - min) / (max - min), 0), 1) : 0
        if f > 0 { Th.acc.setFill(); UIBezierPath(roundedRect: CGRect(x: 1, y: top, width: (bounds.width - 2) * CGFloat(f), height: h), cornerRadius: h / 2).fill() }
        Th.out.setStroke(); bg.lineWidth = 1; bg.stroke()
    }
    private func at(_ t: UITouch) -> Double {
        let f = Double(Swift.min(Swift.max(t.location(in: self).x / Swift.max(bounds.width, 1), 0), 1))
        return Swift.min(Swift.max((((min + f * (max - min)) / step).rounded()) * step, min), max)
    }
    private func set(_ v: Double) { if v != value { value = v; setNeedsDisplay(); onChange?(v) } }
    override func touchesBegan(_ t: Set<UITouch>, with e: UIEvent?) { dragging = true; if let x = t.first { set(at(x)) } }
    override func touchesMoved(_ t: Set<UITouch>, with e: UIEvent?) { if let x = t.first { set(at(x)) } }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) { if let x = t.first { set(at(x)) }; dragging = false; done?(value) }
    override func touchesCancelled(_ t: Set<UITouch>, with e: UIEvent?) { dragging = false }
    func label() -> String { if let l = labels, Int(value) >= 0, Int(value) < l.count { return l[Int(value)] }; return step >= 1 ? String(Int64(value)) : String(format: "%.2f", value) }
}

/// a thin progress bar
final class ProgView: UIView {
    var v: Double = 0 { didSet { setNeedsDisplay() } }
    override init(frame: CGRect) { super.init(frame: frame); backgroundColor = .clear; contentMode = .redraw }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        let r = bounds.height / 2
        Th.main.setFill(); UIBezierPath(roundedRect: bounds, cornerRadius: r).fill()
        Th.acc.setFill(); UIBezierPath(roundedRect: CGRect(x: 0, y: 0, width: bounds.width * CGFloat(Swift.min(Swift.max(v, 0), 1)), height: bounds.height), cornerRadius: r).fill()
    }
}
