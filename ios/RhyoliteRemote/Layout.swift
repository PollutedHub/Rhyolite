import UIKit

/// A tiny layout system like the PC app's (StackPanel, Grid rows, WrapPanel, CardGrid, Border): every part
/// says how big it wants to be for a given width, and containers place their children from that.
class NV: UIView {
    var margin = UIEdgeInsets.zero
    var fixedW: CGFloat? = nil
    var fixedH: CGFloat? = nil
    var flex = false          // in a row: takes the room left
    var stretch = true        // in a column: as wide as the column
    var centered = false      // in a column: in the middle

    override init(frame: CGRect) { super.init(frame: frame); backgroundColor = .clear }
    required init?(coder: NSCoder) { fatalError() }

    /// the size wanted when given at most w wide
    func measure(_ w: CGFloat) -> CGSize { CGSize(width: fixedW ?? w, height: fixedH ?? 0) }
    func outer(_ w: CGFloat) -> CGSize { let s = measure(max(0, w - margin.left - margin.right)); return CGSize(width: s.width + margin.left + margin.right, height: s.height + margin.top + margin.bottom) }
    /// as small as its content (in a row or a wrap), not the room it's given
    func natural(_ w: CGFloat) -> CGSize { measure(w) }
    func outerNatural(_ w: CGFloat) -> CGSize { let s = natural(max(0, w - margin.left - margin.right)); return CGSize(width: s.width + margin.left + margin.right, height: s.height + margin.top + margin.bottom) }
    var kids: [NV] { subviews.compactMap { $0 as? NV }.filter { !$0.isHidden } }
}

final class ColView: NV {
    var gap: CGFloat = 0
    override func measure(_ w: CGFloat) -> CGSize {
        var h: CGFloat = 0, widest: CGFloat = 0
        for (n, k) in kids.enumerated() {
            let s = k.outer(w)
            h += s.height + (n > 0 ? gap : 0)
            widest = max(widest, s.width)
        }
        return CGSize(width: fixedW ?? w, height: fixedH ?? h)
    }
    override func natural(_ w: CGFloat) -> CGSize {
        if let f = fixedW { return measure(f) }
        let widest = kids.map { $0.outerNatural(w).width }.max() ?? 0
        return CGSize(width: min(w, widest), height: measure(min(w, widest)).height)
    }
    override func layoutSubviews() {
        var y: CGFloat = 0; let w = bounds.width
        for (n, k) in kids.enumerated() {
            if n > 0 { y += gap }
            let inner = max(0, w - k.margin.left - k.margin.right)
            let s = k.measure(inner)
            let kw = k.fixedW ?? (k.stretch ? inner : min(s.width, inner))
            let x = k.centered ? (w - kw) / 2 : k.margin.left
            k.frame = CGRect(x: x, y: y + k.margin.top, width: kw, height: s.height)
            y += s.height + k.margin.top + k.margin.bottom
        }
    }
}

final class RowView: NV {
    var gap: CGFloat = 0
    /// the parts' sizes and the gap actually used: when they don't fit, the gaps close up first, then parts
    /// with a set width (icon buttons) shrink, so nothing is pushed outside the row (where it can't be tapped)
    private func layoutSizes(_ w: CGFloat) -> ([CGSize], CGFloat) {
        let ks = kids
        var g = gap
        var used: CGFloat = g * CGFloat(max(0, ks.count - 1))
        var out = [CGSize](repeating: .zero, count: ks.count)
        for (n, k) in ks.enumerated() where !k.flex {
            let s = k.outerNatural(max(0, w - used)); out[n] = CGSize(width: k.fixedW.map { $0 + k.margin.left + k.margin.right } ?? s.width, height: s.height); used += out[n].width
        }
        if used > w + 0.5 && ks.count > 1 {
            let parts = used - g * CGFloat(ks.count - 1)
            g = max(0, min(g, (w - parts) / CGFloat(ks.count - 1)))
            used = parts + g * CGFloat(ks.count - 1)
            if used > w + 0.5 {
                let fixed = ks.indices.filter { !ks[$0].flex && ks[$0].fixedW != nil }
                let total = fixed.reduce(CGFloat(0)) { $0 + out[$1].width }
                if total > 0 { let over = used - w; for n in fixed { out[n].width = max(18, out[n].width - over * out[n].width / total) } }
            }
        }
        let flexes = ks.enumerated().filter { $0.element.flex }
        let each = flexes.isEmpty ? 0 : max(0, (w - used) / CGFloat(flexes.count))
        for (n, k) in flexes { let s = k.outer(each); out[n] = CGSize(width: each, height: s.height) }
        // non-flex children measured at their own width, for their height
        for (n, k) in ks.enumerated() where !k.flex { let iw = max(0, out[n].width - k.margin.left - k.margin.right); out[n].height = k.measure(iw).height + k.margin.top + k.margin.bottom }
        return (out, g)
    }
    override func measure(_ w: CGFloat) -> CGSize {
        let (s, g) = layoutSizes(w)
        let total = s.reduce(0) { $0 + $1.width } + g * CGFloat(max(0, s.count - 1))
        let hasFlex = kids.contains { $0.flex }
        return CGSize(width: fixedW ?? (hasFlex ? w : min(w, total)), height: fixedH ?? (s.map { $0.height }.max() ?? 0))
    }
    override func layoutSubviews() {
        let (s, g) = layoutSizes(bounds.width); var x: CGFloat = 0
        for (n, k) in kids.enumerated() {
            let sz = s[n]
            let h = sz.height - k.margin.top - k.margin.bottom
            k.frame = CGRect(x: x + k.margin.left, y: (bounds.height - h) / 2, width: sz.width - k.margin.left - k.margin.right, height: h)
            x += sz.width + g
        }
    }
}

final class FlowView: NV {
    var gap: CGFloat = 0
    private func place(_ w: CGFloat) -> ([CGRect], CGFloat, CGFloat) {
        var x: CGFloat = 0, y: CGFloat = 0, rowH: CGFloat = 0, widest: CGFloat = 0
        var rects: [CGRect] = []
        for k in kids {
            let s0 = k.outerNatural(w)
            let kw = min(w, k.fixedW.map { $0 + k.margin.left + k.margin.right } ?? s0.width)
            let s = CGSize(width: kw, height: k.measure(max(0, kw - k.margin.left - k.margin.right)).height + k.margin.top + k.margin.bottom)
            if x > 0 && x + kw > w { x = 0; y += rowH + gap; rowH = 0 }
            rects.append(CGRect(x: x + k.margin.left, y: y + k.margin.top, width: kw - k.margin.left - k.margin.right, height: s.height - k.margin.top - k.margin.bottom))
            x += kw + gap; rowH = max(rowH, s.height); widest = max(widest, x - gap)
        }
        return (rects, y + rowH, widest)
    }
    override func measure(_ w: CGFloat) -> CGSize { let r = place(w); return CGSize(width: fixedW ?? min(w, r.2), height: r.1) }
    override func layoutSubviews() { let r = place(bounds.width).0; for (n, k) in kids.enumerated() where n < r.count { k.frame = r[n] } }
}

/// cards in as many columns as fit (each at least min wide), each under the shortest column
final class GridView: NV {
    var minW: CGFloat = 160, gap: CGFloat = 10, n = 0
    private func place(_ w: CGFloat) -> ([CGRect], CGFloat) {
        let cols = n > 0 ? n : max(1, Int((w + gap) / (minW + gap)))
        let cw = (w - gap * CGFloat(cols - 1)) / CGFloat(cols)
        var colY = [CGFloat](repeating: 0, count: cols); var rects: [CGRect] = []
        for k in kids {
            let h = k.measure(cw).height
            var c = 0; for i in 1..<cols where colY[i] < colY[c] { c = i }
            rects.append(CGRect(x: CGFloat(c) * (cw + gap), y: colY[c], width: cw, height: h))
            colY[c] += h + gap
        }
        return (rects, max(0, (colY.max() ?? 0) - (kids.isEmpty ? 0 : gap)))
    }
    override func measure(_ w: CGFloat) -> CGSize { CGSize(width: w, height: place(w).1) }
    override func layoutSubviews() { let r = place(bounds.width).0; for (n, k) in kids.enumerated() where n < r.count { k.frame = r[n] } }
}

/// a rounded box with a border (Border / U.Box), one child inside its padding
class BoxView: NV {
    var pad = UIEdgeInsets.zero
    var child: NV? { kids.first }
    func style(bg: UIColor, edge: UIColor?, radius: CGFloat, border: CGFloat = 1) {
        backgroundColor = bg; layer.cornerRadius = min(radius, 999); layer.borderWidth = edge == nil ? 0 : border; layer.borderColor = edge?.cgColor
    }
    override func measure(_ w: CGFloat) -> CGSize {
        let inner = max(0, (fixedW ?? w) - pad.left - pad.right)
        let s = child?.outer(inner) ?? .zero
        let width = fixedW ?? (stretch ? w : min(w, s.width + pad.left + pad.right))
        return CGSize(width: width, height: fixedH ?? (s.height + pad.top + pad.bottom))
    }
    override func natural(_ w: CGFloat) -> CGSize {
        if let f = fixedW { return measure(f) }
        let inner = max(0, w - pad.left - pad.right)
        let cw = child?.outerNatural(inner).width ?? 0
        let width = min(w, cw + pad.left + pad.right)
        return CGSize(width: width, height: fixedH ?? ((child?.outer(max(0, width - pad.left - pad.right)).height ?? 0) + pad.top + pad.bottom))
    }
    override func layoutSubviews() {
        guard let c = child else { return }
        let inner = bounds.inset(by: pad)
        let s = c.measure(inner.width - c.margin.left - c.margin.right)
        let cw = c.fixedW ?? (c.stretch ? inner.width - c.margin.left - c.margin.right : s.width)
        let x = c.centered ? inner.minX + (inner.width - cw) / 2 : inner.minX + c.margin.left
        c.frame = CGRect(x: x, y: inner.minY + c.margin.top + max(0, (inner.height - s.height - c.margin.top - c.margin.bottom) / 2), width: cw, height: s.height)
    }
}

/// wraps any UIKit view whose height follows its width (labels, text boxes)
final class Leaf: NV {
    let v: UIView
    var minH: CGFloat = 0
    var natural = false   // as wide as its content, not the room it's given
    init(_ v: UIView) { self.v = v; super.init(frame: .zero); addSubview(v) }
    required init?(coder: NSCoder) { fatalError() }
    override func measure(_ w: CGFloat) -> CGSize {
        let fit = v.sizeThatFits(CGSize(width: fixedW ?? w, height: CGFloat.greatestFiniteMagnitude))
        let width = fixedW ?? (natural ? min(w, ceil(fit.width)) : w)
        return CGSize(width: width, height: fixedH ?? max(minH, ceil(fit.height)))
    }
    override func natural(_ w: CGFloat) -> CGSize {
        let fit = v.sizeThatFits(CGSize(width: fixedW ?? w, height: CGFloat.greatestFiniteMagnitude))
        return CGSize(width: fixedW ?? min(w, ceil(fit.width)), height: fixedH ?? max(minH, ceil(fit.height)))
    }
    override func layoutSubviews() { v.frame = bounds }
}

/// a fixed size part (icons, pictures, switches)
final class Fixed: NV {
    init(_ v: UIView, _ w: CGFloat, _ h: CGFloat) { super.init(frame: .zero); fixedW = w; fixedH = h; stretch = false; addSubview(v) }
    required init?(coder: NSCoder) { fatalError() }
    override func layoutSubviews() { subviews.first?.frame = bounds }
}

/// keeps a width:height ratio
final class RatioView: NV {
    var ratio: CGFloat = 16 / 9
    override func measure(_ w: CGFloat) -> CGSize { CGSize(width: w, height: w / ratio) }
    override func layoutSubviews() { for s in subviews { s.frame = bounds } }
}

/// a view that lays a column out in a scroll view, as tall as its content
final class PageScroll: UIScrollView {
    var content: NV? { didSet { oldValue?.removeFromSuperview(); if let c = content { addSubview(c) }; setNeedsLayout() } }
    var inset = UIEdgeInsets(top: 10, left: 12, bottom: 30, right: 12)
    override func layoutSubviews() {
        super.layoutSubviews()
        guard let c = content else { return }
        let w = bounds.width - inset.left - inset.right
        let h = c.measure(w).height
        c.frame = CGRect(x: inset.left, y: inset.top, width: w, height: h)
        contentSize = CGSize(width: bounds.width, height: h + inset.top + inset.bottom)
    }
    func relayout() { setNeedsLayout(); content?.setNeedsLayout(); layoutIfNeeded(); func all(_ v: UIView) { v.setNeedsLayout(); v.layoutIfNeeded(); v.subviews.forEach(all) }; if let c = content { all(c) } }
}
