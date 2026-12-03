import UIKit

/// Avatars, game icons, executor logos and a mirrored UI's images, straight from the web, cached in memory.
enum Images {
    private static let cache = NSCache<NSString, UIImage>()
    private static var failed: [String: Date] = [:]
    private static var waiting: [String: [() -> Void]] = [:]
    private static let session: URLSession = { let c = URLSessionConfiguration.default; c.timeoutIntervalForRequest = 12; return URLSession(configuration: c) }()
    private static let lock = NSLock()

    private static func get(_ url: String, _ done: @escaping (Data?) -> Void) {
        guard let u = URL(string: url) else { done(nil); return }
        session.dataTask(with: u) { d, r, _ in done((r as? HTTPURLResponse)?.statusCode == 200 ? d : nil) }.resume()
    }
    private static func imageUrl(_ api: String, _ done: @escaping (String?) -> Void) {
        get(api) { d in
            let o = d.flatMap { try? JSONSerialization.jsonObject(with: $0) as? J }
            let first = (o?["data"] as? [Any])?.first as? J
            let u = first?.s("imageUrl") ?? ""
            done(u.hasPrefix("http") ? u : nil)
        }
    }

    private static func load(_ iv: UIImageView, key: String, resolve: @escaping (@escaping (String?) -> Void) -> Void) {
        iv.accessibilityIdentifier = key
        if let hit = cache.object(forKey: key as NSString) { iv.image = hit; return }
        iv.image = nil
        lock.lock(); let f = failed[key]; lock.unlock()
        if let f, Date().timeIntervalSince(f) < 60 { return }
        resolve { url in
            guard let url else { mark(key); return }
            get(url) { d in
                guard let d, let img = UIImage(data: d) else { mark(key); return }
                cache.setObject(img, forKey: key as NSString)
                DispatchQueue.main.async { if iv.accessibilityIdentifier == key { iv.image = img } }
            }
        }
    }
    private static func mark(_ key: String) { lock.lock(); failed[key] = Date(); lock.unlock() }

    static func avatar(_ iv: UIImageView, _ userId: Int64) {
        guard userId > 0 else { iv.image = nil; return }
        load(iv, key: "u\(userId)") { done in imageUrl("https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds=\(userId)&size=150x150&format=Png&isCircular=false", done) }
    }
    static func url(_ iv: UIImageView, _ url: String) {
        guard url.hasPrefix("http") else { iv.image = nil; return }
        load(iv, key: url) { done in done(url) }
    }

    /// a Roblox image asset, for drawing: nil until it's here (ready is called then)
    static func asset(_ id: String, ready: @escaping () -> Void) -> UIImage? {
        let key = "a" + id
        if let hit = cache.object(forKey: key as NSString) { return hit }
        guard !id.isEmpty, id.count <= 20, id.allSatisfy({ $0.isNumber }) else { return nil }
        lock.lock()
        if let f = failed[key], Date().timeIntervalSince(f) < 60 { lock.unlock(); return nil }
        if waiting[key] != nil { waiting[key]!.append(ready); lock.unlock(); return nil }
        waiting[key] = [ready]; lock.unlock()
        func finish(_ img: UIImage?) {
            if let img { cache.setObject(img, forKey: key as NSString) } else { mark(key) }
            lock.lock(); let list = waiting.removeValue(forKey: key) ?? []; lock.unlock()
            DispatchQueue.main.async { list.forEach { $0() } }
        }
        func attempt(_ n: Int) {
            get("https://thumbnails.roblox.com/v1/assets?assetIds=\(id)&returnPolicy=PlaceHolder&size=420x420&format=Png&isCircular=false") { d in
                let first = ((d.flatMap { try? JSONSerialization.jsonObject(with: $0) as? J })?["data"] as? [Any])?.first as? J
                guard let first else { finish(nil); return }
                if first.s("state") == "Completed", first.s("imageUrl").hasPrefix("http") { get(first.s("imageUrl")) { d in finish(d.flatMap { UIImage(data: $0) }) } }
                else if n < 3 { DispatchQueue.global().asyncAfter(deadline: .now() + 1) { attempt(n + 1) } }
                else { finish(nil) }
            }
        }
        attempt(0)
        return nil
    }
}

/// Updates come from the "ios" release on GitHub (.github/workflows/ios.yml): update.json says the newest build.
enum Updater {
    static let updateJson = "https://github.com/PollutedHub/Rhyolite/releases/download/ios/update.json"
    static let releasePage = "https://github.com/PollutedHub/Rhyolite/releases/tag/ios"
    static let altSource = "https://github.com/PollutedHub/Rhyolite/releases/download/ios/altstore.json"
    static var current: Int { Int(Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "0") ?? 0 }
    static var name: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "dev" }
    struct Update { let code: Int; let name: String; let notes: String; let ipa: String }
    /// iOS won't let an app install another version of itself, but AltStore and SideStore will when asked:
    /// whichever is on the phone gets the new IPA and installs it over this one (sign-in and all stays)
    static func install(_ u: Update) {
        let ipa = (u.ipa.isEmpty ? "https://github.com/PollutedHub/Rhyolite/releases/download/ios/RhyoliteRemote.ipa" : u.ipa)
        let q = ipa.addingPercentEncoding(withAllowedCharacters: .alphanumerics) ?? ipa
        let tries = ["altstore://install?url=" + q, "sidestore://install?url=" + q, releasePage].compactMap { URL(string: $0) }
        func go(_ i: Int) {
            guard i < tries.count else { return }
            UIApplication.shared.open(tries[i]) { ok in if !ok { go(i + 1) } }
        }
        go(0)
    }
    static func check(_ done: @escaping (Update?, String?) -> Void) {
        guard let u = URL(string: updateJson + "?t=\(Int(Date().timeIntervalSince1970))") else { return }
        URLSession.shared.dataTask(with: u) { d, r, _ in
            DispatchQueue.main.async {
                guard let d, (r as? HTTPURLResponse)?.statusCode == 200, let o = try? JSONSerialization.jsonObject(with: d) as? J else { done(nil, "Couldn't reach GitHub"); return }
                let up = Update(code: o.i("versionCode"), name: o.s("versionName"), notes: o.s("notes"), ipa: o.s("ipa"))
                done(up.code > current ? up : nil, nil)
            }
        }.resume()
    }
}
