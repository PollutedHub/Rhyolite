import UIKit

/// The theme's background (Fx on the PC): Christmas (snow, fairy lights, a drift), SirMeme (the picture big and
/// faint, small ones floating up), Synthesiser (bars over a grid), or just the background colour.
final class FxView: UIView {
    private var link: CADisplayLink?
    private var t: Double = 0, last: CFTimeInterval = 0
    private struct Flake { var x: CGFloat, y: CGFloat, r: CGFloat, speed: CGFloat, sway: CGFloat, phase: CGFloat, alpha: CGFloat }
    private var flakes: [Flake] = []
    private struct Float1 { let left: CGFloat, width: CGFloat, dur: Double, delay: Double }
    private let floats: [Float1] = (0..<12).map { _ in Float1(left: .random(in: 0...0.96), width: .random(in: 30...66), dur: .random(in: 10...19), delay: .random(in: 0...18)) }
    private var level = [Double](repeating: 0, count: 16)
    private var target = [Double](repeating: 0, count: 16)
    private var targetAt: CFTimeInterval = 0
    /// the PC's sound as 16 bar heights (0-255): the bars follow it like on the PC
    func levels(_ v: [Int]) { for i in 0..<min(16, v.count) { target[i] = Double(v[i]) / 255 }; targetAt = CACurrentMediaTime() }
    private lazy var meme = UIImage(named: "sirmeme")

    override init(frame: CGRect) { super.init(frame: frame); isUserInteractionEnabled = false; contentMode = .redraw; backgroundColor = .black }
    required init?(coder: NSCoder) { fatalError() }

    func refresh() { flakes = []; setNeedsDisplay(); sync() }
    private var animated: Bool { ["christmas", "sirmeme", "synth"].contains(Th.fx) }
    private func sync() {
        if animated && window != nil {
            if link == nil { let l = CADisplayLink(target: Stepper { [weak self] in self?.tick(); return self == nil }, selector: #selector(Stepper.step(_:))); l.preferredFramesPerSecond = 30; l.add(to: .main, forMode: .common); link = l; last = 0 }
        } else { link?.invalidate(); link = nil }
    }
    override func didMoveToWindow() { super.didMoveToWindow(); sync() }

    private func tick() {
        let now = CACurrentMediaTime(); let dt = last == 0 ? 0 : min(0.06, now - last); last = now; t += dt
        let w = bounds.width, h = bounds.height
        if w < 10 { return }
        if Th.fx == "christmas" {
            let want = min(max(Int(w * h / 9000), 50), 200)
            while flakes.count < want { flakes.append(newFlake(true)) }
            for i in flakes.indices {
                flakes[i].y += flakes[i].speed * CGFloat(dt); flakes[i].phase += CGFloat(dt) * (0.6 + flakes[i].r * 0.05)
                if flakes[i].y > h + 6 { flakes[i] = newFlake(false) }
            }
        }
        if Th.fx == "synth" {
            let live = now - targetAt < 0.4 && target.contains { $0 > 0.02 }
            for i in level.indices {
                let idle = 0.05 + 0.035 * (sin(t * 1.3 + Double(i) * 0.42) + 1) + 0.02 * sin(t * 2.7 - Double(i) * 0.9)
                let want = live ? max(target[i], 0.015) : idle
                // rise fast, fall smoothly (as on the PC)
                level[i] += (want - level[i]) * min(1, dt * (want > level[i] ? 22 : 7))
            }
        }
        setNeedsDisplay()
    }
    private func newFlake(_ anywhere: Bool) -> Flake {
        let d = CGFloat.random(in: 0...1)
        return Flake(x: .random(in: 0...max(1, bounds.width)), y: anywhere ? .random(in: 0...max(1, bounds.height)) : -10 - .random(in: 0...40),
                     r: 0.8 + d * d * 2.6, speed: 14 + d * 46, sway: 6 + d * 18, phase: .random(in: 0...6.28), alpha: 0.35 + d * 0.6)
    }

    override func draw(_ rect: CGRect) {
        guard let c = UIGraphicsGetCurrentContext() else { return }
        let w = bounds.width, h = bounds.height, space = CGColorSpaceCreateDeviceRGB()
        switch Th.fx {
        case "christmas":
            if let g = CGGradient(colorsSpace: space, colors: ["#2a1418", "#0d2318", "#061009", "#030805"].map { UIColor(hex: $0).cgColor } as CFArray, locations: [0, 0.38, 0.75, 1]) {
                c.drawRadialGradient(g, startCenter: CGPoint(x: w / 2, y: -0.15 * h), startRadius: 0, endCenter: CGPoint(x: w / 2, y: -0.15 * h), endRadius: max(w, h) * 1.15, options: [.drawsAfterEndLocation])
            }
            for f in flakes { c.setFillColor(UIColor.white.withAlphaComponent(f.alpha).cgColor); c.fillEllipse(in: CGRect(x: f.x + sin(f.phase) * f.sway - f.r, y: f.y - f.r, width: f.r * 2, height: f.r * 2)) }
            let drift = UIBezierPath(); drift.move(to: CGPoint(x: 0, y: h))
            var x: CGFloat = 0; while x <= w + 20 { drift.addLine(to: CGPoint(x: x, y: h - 10 - 6 * sin(x / 90) - 4 * sin(x / 37 + 1))); x += 20 }
            drift.addLine(to: CGPoint(x: w, y: h)); drift.close()
            UIColor.white.withAlphaComponent(0.18).setFill(); drift.fill()
            lights(c, w)
        case "sirmeme":
            UIColor.black.setFill(); c.fill(bounds)
            guard let b = meme else { return }
            let bw = min(w * 0.7, 420), bh = bw * b.size.height / b.size.width
            b.draw(in: CGRect(x: (w - bw) / 2, y: (h - bh) / 2, width: bw, height: bh), blendMode: .normal, alpha: 0.16)
            for f in floats {
                let p = CGFloat(((t + f.delay).truncatingRemainder(dividingBy: f.dur)) / f.dur)
                var tx: CGFloat, ty: CGFloat, rot: CGFloat
                if p < 0.5 { let k = p / 0.5; tx = 22 * k; ty = -0.55 * h * k; rot = -8 + 16 * k } else { let k = (p - 0.5) / 0.5; tx = 22 - 34 * k; ty = -0.55 * h - 0.6 * h * k; rot = 8 - 14 * k }
                let op = p < 0.12 ? 0.55 * p / 0.12 : p < 0.88 ? 0.55 - 0.15 * (p - 0.12) / 0.76 : 0.4 * (1 - (p - 0.88) / 0.12)
                let fw = f.width, fh = fw * b.size.height / b.size.width
                c.saveGState(); c.translateBy(x: f.left * w + tx + fw / 2, y: h + 70 - fh + ty + fh / 2); c.rotate(by: rot * .pi / 180)
                b.draw(in: CGRect(x: -fw / 2, y: -fh / 2, width: fw, height: fh), blendMode: .normal, alpha: max(0, op)); c.restoreGState()
            }
        case "synth":
            if let g = CGGradient(colorsSpace: space, colors: ["#2a0f52", "#120828", "#05030c"].map { UIColor(hex: $0).cgColor } as CFArray, locations: [0, 0.45, 1]) {
                c.drawRadialGradient(g, startCenter: CGPoint(x: w / 2, y: 1.1 * h), startRadius: 0, endCenter: CGPoint(x: w / 2, y: 1.1 * h), endRadius: max(w, h) * 1.2, options: [.drawsAfterEndLocation])
            }
            let hz = h * 0.6
            c.setStrokeColor(UIColor(red: 120 / 255, green: 200 / 255, blue: 1, alpha: 0.08).cgColor); c.setLineWidth(1)
            let scroll = CGFloat((t * 0.35).truncatingRemainder(dividingBy: 1))
            for k in 0..<14 { let z = (CGFloat(k) + scroll) / 14, y = hz + (h - hz) * z * z; c.move(to: CGPoint(x: 0, y: y)); c.addLine(to: CGPoint(x: w, y: y)) }
            for k in -12...12 { c.move(to: CGPoint(x: w / 2 + CGFloat(k) * w * 0.012, y: hz)); c.addLine(to: CGPoint(x: w / 2 + CGFloat(k) * w * 0.16, y: h)) }
            c.strokePath()
            let n = level.count, count = n * 2, slot = w / CGFloat(count), bw = max(2, slot * 0.72), maxH = h * 0.4
            if let g = CGGradient(colorsSpace: space, colors: ["#2fe6ff", "#8a5bff", "#e04bff", "#ff5fb4"].map { UIColor(hex: $0).cgColor } as CFArray, locations: [0, 0.45, 0.8, 1]) {
                for j in 0..<count {
                    let i = j < n ? n - 1 - j : j - n
                    let bh = max(3, CGFloat(level[i]) * maxH), x = CGFloat(j) * slot + (slot - bw) / 2
                    c.saveGState(); c.addPath(UIBezierPath(roundedRect: CGRect(x: x, y: h - bh, width: bw, height: bh + bw), cornerRadius: bw / 2).cgPath); c.clip()
                    c.drawLinearGradient(g, start: CGPoint(x: 0, y: h), end: CGPoint(x: 0, y: h - maxH), options: [.drawsAfterEndLocation]); c.restoreGState()
                }
            }
        default:
            Th.bg.opaque.setFill(); c.fill(bounds)
        }
    }

    private func lights(_ c: CGContext, _ w: CGFloat) {
        let bulbs = ["#ff3b52", "#ffd166", "#3ddc84", "#5aa9ff", "#ff8a3d"].map { UIColor(hex: $0) }
        let span = min(max(w / 3, 120), 260), sag: CGFloat = 20, top: CGFloat = -2
        var idx = 0, x0 = -span / 2
        while x0 < w + span {
            c.setStrokeColor(UIColor(red: 30 / 255, green: 45 / 255, blue: 35 / 255, alpha: 0.6).cgColor); c.setLineWidth(1.4)
            for k in 0...16 { let u = CGFloat(k) / 16, p = CGPoint(x: x0 + u * span, y: top + sag * 4 * u * (1 - u)); if k == 0 { c.move(to: p) } else { c.addLine(to: p) } }
            c.strokePath()
            for k in 1...5 {
                let u = CGFloat(k) / 6, x = x0 + u * span, y = top + sag * 4 * u * (1 - u)
                let col = bulbs[idx % bulbs.count]; idx += 1
                let tw = CGFloat(0.55 + 0.45 * sin(t * (1.3 + Double(idx % 3) * 0.4) + Double(idx) * 1.7))
                c.setFillColor(col.withAlphaComponent(0.25 * tw).cgColor); c.fillEllipse(in: CGRect(x: x - 14, y: y - 7, width: 28, height: 28))
                c.setFillColor(col.withAlphaComponent((150 + 105 * tw) / 255).cgColor); c.fillEllipse(in: CGRect(x: x - 3.5, y: y + 2, width: 7, height: 10))
            }
            x0 += span
        }
    }
}
