import UIKit
import CoreText

/// The PC app's colours ("Bg", "Main", "Acc", "Out", "Font", "Risky"...), sent over by the PC, plus its font.
enum Th {
    static var id = "rhyolite"
    static var bg = UIColor(hex: "#0d0a12")
    static var main = UIColor(hex: "#1b1426")
    static var acc = UIColor(hex: "#8f5bff")
    static var out = UIColor(hex: "#2e2440")
    static var font = UIColor.white
    static var fx = ""
    static let risky = UIColor(hex: "#ff5a5a")
    static var monoName = "Menlo-Regular"
    static var monoBoldName = "Menlo-Bold"

    static func setUp() {
        for (file, bold) in [("RobotoMono-Regular", false), ("RobotoMono-Bold", true)] {
            guard let url = Bundle.main.url(forResource: file, withExtension: "ttf"),
                  let provider = CGDataProvider(url: url as CFURL), let cg = CGFont(provider) else { continue }
            var err: Unmanaged<CFError>?
            CTFontManagerRegisterGraphicsFont(cg, &err)
            if let name = cg.postScriptName as String? { if bold { monoBoldName = name } else { monoName = name } }
        }
        if let saved = UserDefaults.standard.string(forKey: "theme"), let d = saved.data(using: .utf8),
           let t = try? JSONSerialization.jsonObject(with: d) as? [String: Any] { _ = apply(t) }
    }

    static func mono(_ size: CGFloat, bold: Bool = false) -> UIFont {
        UIFont(name: bold ? monoBoldName : monoName, size: size) ?? .monospacedSystemFont(ofSize: size, weight: bold ? .bold : .regular)
    }

    /// from the shell message; true when it changed
    static func apply(_ t: [String: Any]) -> Bool {
        let before = [bg, main, acc, out, font].map { $0.hexString } + [fx]
        id = t["id"] as? String ?? id
        bg = UIColor(hex: t["bg"] as? String, def: bg); main = UIColor(hex: t["main"] as? String, def: main)
        acc = UIColor(hex: t["acc"] as? String, def: acc); out = UIColor(hex: t["out"] as? String, def: out)
        font = UIColor(hex: t["font"] as? String, def: font); fx = t["fx"] as? String ?? ""
        return before != [bg, main, acc, out, font].map { $0.hexString } + [fx]
    }

    /// a theme key or "#hex"
    static func c(_ key: String?) -> UIColor {
        switch key ?? "" {
        case "", "Font": return font
        case "Bg": return bg
        case "BgSolid": return bg.opaque
        case "Main": return main
        case "MainHalf": return main.withAlphaComponent(main.alpha / 2)
        case "Acc": return acc
        case "AccSoft": return acc.withAlphaComponent(36 / 255)
        case "Out": return out
        case "Risky": return risky
        case "FontDim": return font.withAlphaComponent(150 / 255)
        default: return UIColor(hex: key, def: font)
        }
    }
}

extension UIColor {
    convenience init(hex: String?, def: UIColor = .white) {
        var s = (hex ?? "").trimmingCharacters(in: .whitespaces)
        if s.hasPrefix("#") { s.removeFirst() }
        var v: UInt64 = 0
        guard !s.isEmpty, Scanner(string: s).scanHexInt64(&v) else { self.init(cgColor: def.cgColor); return }
        if s.count == 8 { self.init(red: CGFloat((v >> 16) & 255) / 255, green: CGFloat((v >> 8) & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: CGFloat((v >> 24) & 255) / 255) }
        else { self.init(red: CGFloat((v >> 16) & 255) / 255, green: CGFloat((v >> 8) & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: 1) }
    }
    var rgba: (CGFloat, CGFloat, CGFloat, CGFloat) { var r: CGFloat = 0, g: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0; getRed(&r, green: &g, blue: &b, alpha: &a); return (r, g, b, a) }
    var alpha: CGFloat { rgba.3 }
    var opaque: UIColor { let c = rgba; return UIColor(red: c.0, green: c.1, blue: c.2, alpha: 1) }
    var hexString: String { let c = rgba; return String(format: "%02x%02x%02x%02x", Int(c.3 * 255), Int(c.0 * 255), Int(c.1 * 255), Int(c.2 * 255)) }
    func a(_ op: CGFloat) -> UIColor { withAlphaComponent(alpha * min(max(op, 0), 1)) }
}

/// JSON helpers (the messages are loose JSON)
typealias J = [String: Any]
extension Dictionary where Key == String, Value == Any {
    func s(_ k: String, _ def: String = "") -> String {
        guard let v = self[k], !(v is NSNull) else { return def }
        if let x = v as? String { return x }
        if let n = v as? NSNumber { let d = n.doubleValue; return d == d.rounded() && abs(d) < 1e15 ? String(Int64(d)) : String(d) }
        return "\(v)"
    }
    func d(_ k: String, _ def: Double = 0) -> Double { if let n = self[k] as? NSNumber { return n.doubleValue }; if let s = self[k] as? String, let x = Double(s) { return x }; return def }
    func i(_ k: String, _ def: Int = 0) -> Int { Int(d(k, Double(def))) }
    func l(_ k: String) -> Int64 { Int64(d(k)) }
    func b(_ k: String, _ def: Bool = false) -> Bool { if let n = self[k] as? NSNumber { return n.boolValue }; return def }
    func o(_ k: String) -> J? { self[k] as? J }
    func a(_ k: String) -> [Any] { self[k] as? [Any] ?? [] }
    func has(_ k: String) -> Bool { if let v = self[k] { return !(v is NSNull) }; return false }
}
func jsonString(_ o: Any) -> String { (try? JSONSerialization.data(withJSONObject: o)).flatMap { String(data: $0, encoding: .utf8) } ?? "{}" }
func parseJSON(_ s: String) -> J? { s.data(using: .utf8).flatMap { try? JSONSerialization.jsonObject(with: $0) as? J } }
func clean(_ s: String?) -> String {
    (s ?? "").replacingOccurrences(of: "<[^>]*>", with: "", options: .regularExpression).replacingOccurrences(of: "&lt;", with: "<").replacingOccurrences(of: "&gt;", with: ">").replacingOccurrences(of: "&amp;", with: "&")
}
func truthy(_ v: Any?) -> Bool {
    switch v {
    case nil, is NSNull: return false
    case let n as NSNumber: return n.doubleValue != 0
    case let s as String: return !s.isEmpty
    default: return true
    }
}
