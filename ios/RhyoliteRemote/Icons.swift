import UIKit

/// The same Lucide icons the PC app uses (its icons.json): SVG path data drawn as 24x24 strokes.
enum Icons {
    private static var paths: [String: String] = [:]
    private static var aliases: [String: String] = [:]
    private static var cache: [String: CGPath] = [:]

    static func setUp() {
        func load(_ name: String) -> [String: String] {
            guard let url = Bundle.main.url(forResource: name, withExtension: "json"), let d = try? Data(contentsOf: url),
                  let o = try? JSONSerialization.jsonObject(with: d) as? [String: String] else { return [:] }
            return o
        }
        paths = load("icons"); aliases = load("icon-aliases")
    }

    static func path(_ name: String?) -> CGPath? {
        let n = (name ?? "").trimmingCharacters(in: .whitespaces).lowercased()
        if n.isEmpty { return nil }
        if let p = cache[n] { return p }
        var d = paths[n]
        if d == nil, let real = aliases[n] { d = paths[real] }
        guard let data = d else { return n == "circle-small" ? nil : path("circle-small") }
        let p = SVGPath.parse(data)
        cache[n] = p
        return p
    }
}

/// draws one icon in a colour
final class IconView: UIView {
    var name: String { didSet { setNeedsDisplay() } }
    var color: UIColor { didSet { setNeedsDisplay() } }
    init(_ name: String, _ color: UIColor) { self.name = name; self.color = color; super.init(frame: .zero); isOpaque = false; backgroundColor = .clear; isUserInteractionEnabled = false }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ rect: CGRect) {
        guard let p = Icons.path(name), let c = UIGraphicsGetCurrentContext() else { return }
        let s = min(bounds.width, bounds.height) / 24
        c.translateBy(x: (bounds.width - 24 * s) / 2, y: (bounds.height - 24 * s) / 2)
        c.scaleBy(x: s, y: s)
        c.addPath(p)
        c.setStrokeColor(color.cgColor); c.setLineWidth(2); c.setLineCap(.round); c.setLineJoin(.round)
        c.strokePath()
    }
}

/// SVG path data ("M3 13h6 a2 2 0 0 1-1.93 1.46 Z") to a CGPath, arcs included
enum SVGPath {
    static func parse(_ d: String) -> CGPath {
        let p = CGMutablePath()
        var tokens: [Character] = Array(d)
        var i = 0
        func skip() { while i < tokens.count, tokens[i] == " " || tokens[i] == "," || tokens[i] == "\n" || tokens[i] == "\t" { i += 1 } }
        func isNumStart(_ ch: Character) -> Bool { ch.isNumber || ch == "-" || ch == "+" || ch == "." }
        func num() -> CGFloat? {
            skip()
            guard i < tokens.count, isNumStart(tokens[i]) else { return nil }
            var s = ""; var dot = false; var exp = false
            if tokens[i] == "-" || tokens[i] == "+" { s.append(tokens[i]); i += 1 }
            while i < tokens.count {
                let ch = tokens[i]
                if ch.isNumber { s.append(ch); i += 1 }
                else if ch == "." && !dot && !exp { dot = true; s.append(ch); i += 1 }
                else if (ch == "e" || ch == "E") && !exp { exp = true; s.append(ch); i += 1; if i < tokens.count, tokens[i] == "-" || tokens[i] == "+" { s.append(tokens[i]); i += 1 } }
                else { break }
            }
            return CGFloat(Double(s) ?? 0)
        }
        func flag() -> Bool? { skip(); guard i < tokens.count else { return nil }; let ch = tokens[i]; if ch == "0" || ch == "1" { i += 1; return ch == "1" }; return nil }
        var cur = CGPoint.zero, start = CGPoint.zero, lastCtrl: CGPoint? = nil, lastQ: CGPoint? = nil
        var cmd: Character = "M"
        tokens.append(" ")
        while true {
            skip()
            if i >= tokens.count - 1 { break }
            if tokens[i].isLetter && tokens[i] != "e" && tokens[i] != "E" { cmd = tokens[i]; i += 1 }
            let rel = cmd.isLowercase
            let base = rel ? cur : .zero
            switch cmd.uppercased() {
            case "M":
                guard let x = num(), let y = num() else { i += 1; continue }
                cur = CGPoint(x: base.x + x, y: base.y + y); start = cur; p.move(to: cur)
                cmd = rel ? "l" : "L"; lastCtrl = nil; lastQ = nil
            case "L":
                guard let x = num(), let y = num() else { i += 1; continue }
                cur = CGPoint(x: base.x + x, y: base.y + y); p.addLine(to: cur); lastCtrl = nil; lastQ = nil
            case "H":
                guard let x = num() else { i += 1; continue }
                cur = CGPoint(x: (rel ? cur.x : 0) + x, y: cur.y); p.addLine(to: cur); lastCtrl = nil; lastQ = nil
            case "V":
                guard let y = num() else { i += 1; continue }
                cur = CGPoint(x: cur.x, y: (rel ? cur.y : 0) + y); p.addLine(to: cur); lastCtrl = nil; lastQ = nil
            case "C":
                guard let x1 = num(), let y1 = num(), let x2 = num(), let y2 = num(), let x = num(), let y = num() else { i += 1; continue }
                let c2 = CGPoint(x: base.x + x2, y: base.y + y2)
                p.addCurve(to: CGPoint(x: base.x + x, y: base.y + y), control1: CGPoint(x: base.x + x1, y: base.y + y1), control2: c2)
                cur = CGPoint(x: base.x + x, y: base.y + y); lastCtrl = c2; lastQ = nil
            case "S":
                guard let x2 = num(), let y2 = num(), let x = num(), let y = num() else { i += 1; continue }
                let c1 = lastCtrl.map { CGPoint(x: 2 * cur.x - $0.x, y: 2 * cur.y - $0.y) } ?? cur
                let c2 = CGPoint(x: base.x + x2, y: base.y + y2)
                cur = CGPoint(x: base.x + x, y: base.y + y); p.addCurve(to: cur, control1: c1, control2: c2); lastCtrl = c2; lastQ = nil
            case "Q":
                guard let x1 = num(), let y1 = num(), let x = num(), let y = num() else { i += 1; continue }
                let c = CGPoint(x: base.x + x1, y: base.y + y1)
                cur = CGPoint(x: base.x + x, y: base.y + y); p.addQuadCurve(to: cur, control: c); lastQ = c; lastCtrl = nil
            case "T":
                guard let x = num(), let y = num() else { i += 1; continue }
                let c = lastQ.map { CGPoint(x: 2 * cur.x - $0.x, y: 2 * cur.y - $0.y) } ?? cur
                cur = CGPoint(x: base.x + x, y: base.y + y); p.addQuadCurve(to: cur, control: c); lastQ = c; lastCtrl = nil
            case "A":
                guard let rx = num(), let ry = num(), let rot = num(), let large = flag(), let sweep = flag(), let x = num(), let y = num() else { i += 1; continue }
                let end = CGPoint(x: base.x + x, y: base.y + y)
                arc(p, from: cur, to: end, rx: abs(rx), ry: abs(ry), angle: rot, large: large, sweep: sweep)
                cur = end; lastCtrl = nil; lastQ = nil
            case "Z":
                p.closeSubpath(); cur = start; lastCtrl = nil; lastQ = nil
                skip()
                if i < tokens.count - 1, isNumStart(tokens[i]) { cmd = "L" }
            default:
                i += 1
            }
        }
        return p
    }

    /// an SVG arc as cubic curves (endpoint to centre parameterisation)
    static func arc(_ p: CGMutablePath, from: CGPoint, to: CGPoint, rx rx0: CGFloat, ry ry0: CGFloat, angle: CGFloat, large: Bool, sweep: Bool) {
        if from == to { return }
        if rx0 == 0 || ry0 == 0 { p.addLine(to: to); return }
        var rx = rx0, ry = ry0
        let phi = angle * .pi / 180, cp = cos(phi), sp = sin(phi)
        let dx = (from.x - to.x) / 2, dy = (from.y - to.y) / 2
        let x1 = cp * dx + sp * dy, y1 = -sp * dx + cp * dy
        let lam = (x1 * x1) / (rx * rx) + (y1 * y1) / (ry * ry)
        if lam > 1 { rx *= sqrt(lam); ry *= sqrt(lam) }
        let num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1
        let den = rx * rx * y1 * y1 + ry * ry * x1 * x1
        var k = den == 0 ? 0 : sqrt(max(0, num / den))
        if large == sweep { k = -k }
        let cx1 = k * rx * y1 / ry, cy1 = -k * ry * x1 / rx
        let cx = cp * cx1 - sp * cy1 + (from.x + to.x) / 2, cy = sp * cx1 + cp * cy1 + (from.y + to.y) / 2
        func ang(_ ux: CGFloat, _ uy: CGFloat, _ vx: CGFloat, _ vy: CGFloat) -> CGFloat {
            let a = atan2(ux * vy - uy * vx, ux * vx + uy * vy); return a
        }
        let t1 = ang(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry)
        var dt = ang((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry)
        if !sweep && dt > 0 { dt -= 2 * .pi } else if sweep && dt < 0 { dt += 2 * .pi }
        let segs = max(1, Int(ceil(abs(dt) / (.pi / 2))))
        let step = dt / CGFloat(segs)
        let alpha = 4 / 3 * tan(step / 4)
        var t = t1
        func pt(_ t: CGFloat) -> CGPoint { CGPoint(x: cx + rx * cos(t) * cp - ry * sin(t) * sp, y: cy + rx * cos(t) * sp + ry * sin(t) * cp) }
        func der(_ t: CGFloat) -> CGPoint { CGPoint(x: -rx * sin(t) * cp - ry * cos(t) * sp, y: -rx * sin(t) * sp + ry * cos(t) * cp) }
        for _ in 0..<segs {
            let p1 = pt(t), d1 = der(t), t2 = t + step, p2 = pt(t2), d2 = der(t2)
            p.addCurve(to: p2, control1: CGPoint(x: p1.x + alpha * d1.x, y: p1.y + alpha * d1.y), control2: CGPoint(x: p2.x - alpha * d2.x, y: p2.y - alpha * d2.y))
            t = t2
        }
    }
}
