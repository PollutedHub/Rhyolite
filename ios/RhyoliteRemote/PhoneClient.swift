import UIKit
import WebKit
import Security

/**
 Roblox's WebClient on the iPhone itself (rhyoblox for iOS).

 The client is `rhyoblox.framework`, embedded in the app by the IPA's build (iOS only runs signed code that
 ships inside the app, so it can't be downloaded later as on Android); its asset list and CA list are in
 the app's `rhyoblox/data`. One game at a time: iOS gives an app one process and the client's state is
 per process, so the app runs the game on its main thread and quits when the game ends.
 */
enum PhoneClient {
    static var frameworkPath: String { Bundle.main.bundlePath + "/Frameworks/rhyoblox.framework/rhyoblox" }
    static var dataDir: String { Bundle.main.bundlePath + "/rhyoblox/data" }
    static var included: Bool { FileManager.default.fileExists(atPath: frameworkPath) }
    static var buildId: String { (try? String(contentsOfFile: Bundle.main.bundlePath + "/rhyoblox/build-id.txt", encoding: .utf8))?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "" }

    static var work: URL {
        let u = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("wc", isDirectory: true)
        try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
        return u
    }
    static var logFile: URL { work.appendingPathComponent("game.log") }

    /* ======================= accounts: the list in UserDefaults, each cookie in the Keychain ======================= */

    struct Account { let userId: Int64; let name: String; let display: String }
    private static let d = UserDefaults.standard
    private static let service = "com.pollutedhub.rhyolite.webclient"

    static var accounts: [Account] {
        (d.array(forKey: "wc.accounts") as? [[String: Any]] ?? []).map {
            Account(userId: ($0["userId"] as? NSNumber)?.int64Value ?? 0, name: $0["name"] as? String ?? "", display: $0["display"] as? String ?? "")
        }.filter { cookie($0.userId) != nil }
    }
    private static func saveList(_ l: [Account]) {
        d.set(l.map { ["userId": NSNumber(value: $0.userId), "name": $0.name, "display": $0.display] }, forKey: "wc.accounts")
    }
    static func cookie(_ userId: Int64) -> String? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: String(userId), kSecReturnData as String: true]
        var out: AnyObject?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let data = out as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }
    private static func setCookie(_ userId: Int64, _ c: String?) {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: String(userId)]
        SecItemDelete(q as CFDictionary)
        guard let c else { return }
        var add = q; add[kSecValueData as String] = Data(c.utf8); add[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        SecItemAdd(add as CFDictionary, nil)
    }
    static func remove(_ userId: Int64) { setCookie(userId, nil); saveList(accounts.filter { $0.userId != userId }) }

    /// checks the cookie with Roblox and saves the account it belongs to
    static func add(cookie raw: String, done: @escaping (Result<Account, Error>) -> Void) {
        var c = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if c.hasPrefix(".ROBLOSECURITY=") { c.removeFirst(".ROBLOSECURITY=".count) }
        if let semi = c.firstIndex(of: ";") { c = String(c[..<semi]) }
        c = c.trimmingCharacters(in: CharacterSet(charactersIn: "\" "))
        func fail(_ s: String) { DispatchQueue.main.async { done(.failure(NSError(domain: "wc", code: 1, userInfo: [NSLocalizedDescriptionKey: s]))) } }
        guard c.count >= 100 else { fail("That doesn't look like a .ROBLOSECURITY cookie"); return }
        var req = URLRequest(url: URL(string: "https://users.roblox.com/v1/users/authenticated")!)
        req.setValue(".ROBLOSECURITY=\(c)", forHTTPHeaderField: "Cookie")
        req.httpShouldHandleCookies = false
        URLSession.shared.dataTask(with: req) { data, resp, _ in
            let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
            if code == 401 { fail("Roblox says this cookie is signed out"); return }
            guard code == 200, let data, let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let id = (o["id"] as? NSNumber)?.int64Value, id > 0 else { fail(code == 0 ? "Couldn't reach Roblox" : "Roblox said \(code)"); return }
            let a = Account(userId: id, name: o["name"] as? String ?? "", display: o["displayName"] as? String ?? "")
            DispatchQueue.main.async {
                setCookie(id, c)
                saveList(accounts.filter { $0.userId != id } + [a])
                done(.success(a))
            }
        }.resume()
    }

    /* ======================= options ======================= */

    static var memorySaver: Int { get { d.object(forKey: "wc.mem") as? Int ?? 1 } set { d.set(newValue, forKey: "wc.mem") } }
    static var renderScale: Double { get { d.object(forKey: "wc.scale") as? Double ?? 1.0 } set { d.set(newValue, forKey: "wc.scale") } }
    static var fpsCap: Int { get { d.object(forKey: "wc.fps") as? Int ?? 0 } set { d.set(newValue, forKey: "wc.fps") } }
    static var place: String { get { d.string(forKey: "wc.place") ?? "" } set { d.set(newValue, forKey: "wc.place") } }
    static var recentPlaces: [String] { d.stringArray(forKey: "wc.places") ?? [] }
    private static func remember(_ p: String) { d.set(Array(([p] + recentPlaces.filter { $0 != p }).prefix(6)), forKey: "wc.places") }

    /* ======================= running a game ======================= */

    private typealias RunFn = @convention(c) (Int32, UnsafeMutablePointer<UnsafeMutablePointer<CChar>?>?) -> Int32

    /// sets the game's settings and runs it on the main thread; the app quits when the game ends
    static func launch(_ a: Account, place: String, job: String) throws {
        guard included else { throw NSError(domain: "wc", code: 2, userInfo: [NSLocalizedDescriptionKey: "This build of the app has no WebClient in it"]) }
        guard !place.isEmpty, place.allSatisfy(\.isNumber) else { throw NSError(domain: "wc", code: 3, userInfo: [NSLocalizedDescriptionKey: "Enter a place ID (the number in the game's link)"]) }
        guard let cookie = cookie(a.userId) else { throw NSError(domain: "wc", code: 4, userInfo: [NSLocalizedDescriptionKey: "Sign in to \(a.name) again"]) }
        guard let h = dlopen(frameworkPath, RTLD_NOW), let sym = dlsym(h, "rhyoblox_ios_run") else {
            let err = String(cString: dlerror())
            throw NSError(domain: "wc", code: 5, userInfo: [NSLocalizedDescriptionKey: "Couldn't load the WebClient: \(err)"])
        }
        let run = unsafeBitCast(sym, to: RunFn.self)
        let profile = work.appendingPathComponent("u\(a.userId)", isDirectory: true)
        try? FileManager.default.createDirectory(at: profile, withIntermediateDirectories: true)
        remember(place)
        var sys = utsname(); uname(&sys)
        let model = withUnsafePointer(to: &sys.machine) { $0.withMemoryRebound(to: CChar.self, capacity: 256) { String(cString: $0) } }
        var env: [String: String] = [
            "ROBLOX_ROBLOSECURITY": cookie, "WC_PLACE": place, "WEBLOX_TITLE": a.name,
            "WEBLOX_WORKDIR": profile.path, "WC_OPFS": profile.appendingPathComponent("opfs").path,
            "WC_META": dataDir + "/meta.json", "SSL_CERT_FILE": dataDir + "/cacert.pem",
            "WEBLOX_LOG_FILE": logFile.path, "WEBLOX_STATUS_FILE": work.appendingPathComponent("status.json").path,
            "TMPDIR": NSTemporaryDirectory(),
            "WEBLOX_ANDROID_DENSITY": String(Double(UIScreen.main.scale)), "WEBLOX_ANDROID_MODEL": model,
            "WEBLOX_ANDROID_RELEASE": UIDevice.current.systemVersion,
            "WEBLOX_ANDROID_MEMORY_MB": String(ProcessInfo.processInfo.physicalMemory / (1024 * 1024)),
            "WEBLOX_LOW_MEMORY": String(memorySaver), "WEBLOX_RENDER_SCALE": String(format: "%.2f", renderScale),
        ]
        if !job.trimmingCharacters(in: .whitespaces).isEmpty { env["WC_JOB_ID"] = job.trimmingCharacters(in: .whitespaces) }
        if fpsCap > 0 { env["WEBLOX_FPS_CAP"] = String(fpsCap) }
        for (k, v) in env { setenv(k, v, 1) }
        UIApplication.shared.isIdleTimerDisabled = true
        // landscape first, like the Roblox app: SDL's window takes the orientation the scene has when the
        // game starts (the first iPhone run came up portrait, 1320x2868)
        var delay = 0.0
        if #available(iOS 16.0, *), let ws = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first,
           !ws.interfaceOrientation.isLandscape {
            ws.requestGeometryUpdate(.iOS(interfaceOrientations: .landscapeRight)) { _ in }
            delay = 0.6
        }
        // after that, on a later turn of the main loop (the tap that started it has finished): SDL makes its
        // own window and runs the game here until it ends
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) {
            // the game's window has to be the only one showing: this app's own window stayed on top of it (or
            // turned the screen back upright), so the game ran unseen behind it
            gameRunning = true
            for case let ws as UIWindowScene in UIApplication.shared.connectedScenes {
                for w in ws.windows { w.isHidden = true }
            }
            var args: [UnsafeMutablePointer<CChar>?] = [strdup("rhyoblox"), nil]
            let code = args.withUnsafeMutableBufferPointer { run(1, $0.baseAddress) }
            exit(code)
        }
    }

    /// set while the game runs: the app's own screens give way to it, sideways
    static var gameRunning = false

    static var logURL: URL { logFile }

    static func lastLog(_ lines: Int) -> String {
        guard let s = try? String(contentsOf: logFile, encoding: .utf8) else { return "(no game has run yet)" }
        return s.split(separator: "\n", omittingEmptySubsequences: false).suffix(lines).joined(separator: "\n")
    }
}

/// signs in on Roblox's own login page; once Roblox sets .ROBLOSECURITY the account is saved and the web view's data wiped
final class SignInVC: UIViewController {
    var done: ((String) -> Void)?
    private let web = WKWebView(frame: .zero, configuration: { let c = WKWebViewConfiguration(); c.websiteDataStore = .nonPersistent(); return c }())
    private var timer: Timer?
    private var finished = false

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = Th.bg.opaque
        let close = UIButton(type: .system); close.setTitle("Cancel", for: .normal); close.tintColor = Th.acc
        close.addAction(UIAction { [weak self] _ in self?.dismiss(animated: true) }, for: .touchUpInside)
        close.translatesAutoresizingMaskIntoConstraints = false; web.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(web); view.addSubview(close)
        NSLayoutConstraint.activate([
            close.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor, constant: 4),
            close.trailingAnchor.constraint(equalTo: view.safeAreaLayoutGuide.trailingAnchor, constant: -12),
            web.topAnchor.constraint(equalTo: close.bottomAnchor, constant: 4),
            web.leadingAnchor.constraint(equalTo: view.leadingAnchor), web.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            web.bottomAnchor.constraint(equalTo: view.bottomAnchor)])
        web.load(URLRequest(url: URL(string: "https://www.roblox.com/login")!))
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.poll() }
    }
    override func viewDidDisappear(_ animated: Bool) { super.viewDidDisappear(animated); timer?.invalidate() }

    private func poll() {
        guard !finished else { return }
        web.configuration.websiteDataStore.httpCookieStore.getAllCookies { [weak self] cookies in
            guard let self, !self.finished, let c = cookies.first(where: { $0.name == ".ROBLOSECURITY" && !$0.value.isEmpty }) else { return }
            self.finished = true; self.timer?.invalidate()
            PhoneClient.add(cookie: c.value) { r in
                let msg: String
                switch r { case .success(let a): msg = "Added \(a.name)"; case .failure(let e): msg = e.localizedDescription }
                self.dismiss(animated: true) { self.done?(msg) }
            }
        }
    }
}
