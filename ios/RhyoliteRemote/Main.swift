import UIKit
import UserNotifications

@main
final class AppDelegate: UIResponder, UIApplicationDelegate, UNUserNotificationCenterDelegate {
    func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?) -> Bool {
        Th.setUp(); Icons.setUp()
        UNUserNotificationCenter.current().delegate = self
        return true
    }
    /// shown as a banner even while the app is open
    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification, withCompletionHandler done: @escaping (UNNotificationPresentationOptions) -> Void) {
        done([.banner, .list, .sound])
    }
}

/// the PC's notifications (Roblox started / closed, recovered, alerts) as the phone's own
enum Notes {
    static func ask() { UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in } }
    static func show(_ title: String, _ text: String) {
        let c = UNMutableNotificationContent(); c.title = title; c.body = text; c.sound = .default
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: c, trigger: nil))
    }
}

extension AppDelegate {
    func application(_ application: UIApplication, configurationForConnecting s: UISceneSession, options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        let c = UISceneConfiguration(name: "Default", sessionRole: s.role); c.delegateClass = SceneDelegate.self; return c
    }
}

final class SceneDelegate: UIResponder, UIWindowSceneDelegate {
    var window: UIWindow?
    func scene(_ scene: UIScene, willConnectTo session: UISceneSession, options: UIScene.ConnectionOptions) {
        guard let ws = scene as? UIWindowScene else { return }
        let w = UIWindow(windowScene: ws); w.rootViewController = MainVC(); w.makeKeyAndVisible(); window = w
    }
    func sceneDidEnterBackground(_ scene: UIScene) { (window?.rootViewController as? MainVC)?.goneBackground() }
    func sceneWillEnterForeground(_ scene: UIScene) { (window?.rootViewController as? MainVC)?.cameBack() }
}

/**
 The PC app on an iPhone / iPad: the same sidebar (Instances with each Roblox, Accounts, Installation, every
 OffLoad and the loaded UI's tabs, the music player, Load UI), the same pages, in the PC's theme. The PC builds
 the pages and sends the Roblox windows' pictures; this draws them and sends back what's tapped.
 */
final class MainVC: UIViewController, PageHost, LoadedHost, URLSessionWebSocketDelegate {
    private let defaults = UserDefaults.standard
    private var session: URLSession!
    private var socket: URLSessionWebSocketTask?
    private var generation = 0
    private var live = false, connected = false, reconnecting = false
    private var retryDelay: Double = 1
    private var shell: J?
    private var page = "instances"
    private var lastPage: J?
    private var musicArt: UIImage?, musicArtKey = ""
    private var pinger: Timer?

    private let fx = FxView()
    private let topHolder = UIView()
    private let banner = UILabel()
    private let content = UIView()
    private let scrim = UIView()
    private let side = UIView()
    private let liveLayer = UIView()
    private let overlays = PassView()
    private let toastBox = BoxView()
    private var toastLabel = UILabel()
    private var topBar: NV?
    private var sideCol: NV?
    private var pageScroll: PageScroll?
    private var renderer: PageRenderer!
    private var mirrorViews: [MirrorView] = []
    private var drawerOpen = false
    private var keyboard: CGFloat = 0

    override var preferredStatusBarStyle: UIStatusBarStyle { .lightContent }
    /// a phone stays upright, except the big view of a Roblox, which turns sideways to fill the screen
    override var supportedInterfaceOrientations: UIInterfaceOrientationMask {
        if PhoneClient.gameRunning { return .landscape }
        guard UIDevice.current.userInterfaceIdiom == .phone else { return .all }
        return liveLayer.isHidden ? .portrait : .landscape
    }
    private func turn(_ o: UIInterfaceOrientationMask) {
        if #available(iOS 16.0, *) {
            setNeedsUpdateOfSupportedInterfaceOrientations()
            view.window?.windowScene?.requestGeometryUpdate(.iOS(interfaceOrientations: o)) { _ in }
        } else {
            UIDevice.current.setValue((o == .portrait ? UIInterfaceOrientation.portrait : .landscapeRight).rawValue, forKey: "orientation")
            UIViewController.attemptRotationToDeviceOrientation()
        }
    }

    override func viewDidLoad() {
        super.viewDidLoad()
        session = URLSession(configuration: .default, delegate: self, delegateQueue: .main)
        renderer = PageRenderer(host: self)
        view.backgroundColor = .black
        for v in [fx, topHolder, banner, content, scrim, side, liveLayer, overlays] as [UIView] { view.addSubview(v) }
        view.addSubview(toastBox)
        banner.font = Th.mono(12); banner.textAlignment = .center; banner.isHidden = true; banner.numberOfLines = 0
        scrim.backgroundColor = UIColor.black.withAlphaComponent(0.55); scrim.isHidden = true
        scrim.addGestureRecognizer(UITapGestureRecognizer(target: self, action: #selector(closeDrawer)))
        side.isHidden = true; liveLayer.isHidden = true; liveLayer.backgroundColor = .black
        toastLabel = Kit.label("", 13, wrap: true); toastBox.addSubview(Leaf(toastLabel)); toastBox.alpha = 0; toastBox.isUserInteractionEnabled = false
        toastBox.pad = UIEdgeInsets(top: 8, left: 14, bottom: 8, right: 14)
        colours()

        Frames.shared.onWatch = { [weak self] tiles, full in self?.send(["type": "watch", "tiles": tiles.map { NSNumber(value: $0) }, "full": NSNumber(value: full)]) }
        Frames.shared.onAck = { [weak self] in self?.sendRaw("{\"type\":\"ack\"}") }
        Loaded.shared.onChange = { [weak self] what in self?.loadedChanged(what) }
        Loaded.shared.onHint = { [weak self] s in self?.toast(s) }
        NotificationCenter.default.addObserver(self, selector: #selector(keyboardChanged(_:)), name: UIResponder.keyboardWillChangeFrameNotification, object: nil)
        NotificationCenter.default.addObserver(self, selector: #selector(keyboardHidden), name: UIResponder.keyboardWillHideNotification, object: nil)

        showConnect(savedPair() != nil ? "Connecting…" : "", error: false)
        if savedPair() != nil { connect() }
        checkUpdates(manual: false)
    }

    /// leaving the app: the pictures stop, but the link stays for as long as iOS lets it (a few minutes at most),
    /// so notifications from the PC still come in for a while; then it's closed
    private var bgTask: UIBackgroundTaskIdentifier = .invalid
    func goneBackground() {
        send(["type": "watch", "tiles": [Any](), "full": NSNumber(value: 0)])
        endBg()
        bgTask = UIApplication.shared.beginBackgroundTask(withName: "link") { [weak self] in self?.dropLink(); self?.endBg() }
    }
    private func endBg() { if bgTask != .invalid { UIApplication.shared.endBackgroundTask(bgTask); bgTask = .invalid } }
    private func dropLink() { generation += 1; socket?.cancel(with: .goingAway, reason: nil); socket = nil; live = false; pinger?.invalidate() }
    func cameBack() {
        endBg()
        if live, socket != nil { send(["type": "page", "id": serverPage()]); Frames.shared.resend() }
        else if savedPair() != nil { connect() }
    }

    @objc private func keyboardChanged(_ n: Notification) {
        guard let f = (n.userInfo?[UIResponder.keyboardFrameEndUserInfoKey] as? NSValue)?.cgRectValue else { return }
        keyboard = max(0, view.bounds.height - view.convert(f, from: nil).minY); view.setNeedsLayout()
    }
    @objc private func keyboardHidden() { keyboard = 0; view.setNeedsLayout() }

    /* ======================= layout ======================= */

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        let b = view.bounds, safe = view.safeAreaInsets
        fx.frame = b; scrim.frame = b; liveLayer.frame = b; overlays.frame = b
        var y = safe.top
        if let t = topBar {
            let w = b.width - safe.left - safe.right
            let h = t.measure(w - 20).height + 16
            topHolder.frame = CGRect(x: safe.left, y: y, width: w, height: h)
            t.frame = CGRect(x: 10, y: 8, width: w - 20, height: h - 16)
            y += h
        } else { topHolder.frame = CGRect(x: 0, y: y, width: b.width, height: 0) }
        if !banner.isHidden { let h: CGFloat = 26; banner.frame = CGRect(x: 0, y: y, width: b.width, height: h); y += h }
        content.frame = CGRect(x: safe.left, y: y, width: b.width - safe.left - safe.right, height: b.height - y - max(safe.bottom, keyboard))
        for s in content.subviews { s.frame = content.bounds }
        let sw = min(290, b.width * 0.82)
        side.frame = CGRect(x: drawerOpen ? 0 : -sw, y: 0, width: sw, height: b.height)
        if let c = sideCol { c.frame = CGRect(x: 0, y: safe.top, width: sw - 1, height: b.height - safe.top - safe.bottom); c.setNeedsLayout() }
        for s in liveLayer.subviews { s.frame = liveLayer.bounds }
        for o in overlays.subviews { o.frame = overlays.bounds }
        let tw = min(b.width - 48, toastLabel.sizeThatFits(CGSize(width: b.width - 76, height: 300)).width + 28)
        let th = toastBox.measure(tw).height
        toastBox.frame = CGRect(x: (b.width - tw) / 2, y: b.height - max(safe.bottom, keyboard) - 48 - th, width: tw, height: th)
        relayoutAll(topHolder); relayoutAll(side); relayoutAll(toastBox)
        pageScroll?.relayout()
    }
    private func relayoutAll(_ v: UIView) { v.setNeedsLayout(); v.layoutIfNeeded(); v.subviews.forEach { relayoutAll($0) } }

    private func colours() {
        fx.refresh()
        toastBox.style(bg: Th.main.opaque, edge: Th.out, radius: 10); toastLabel.textColor = Th.font
        banner.backgroundColor = Th.c("AccSoft"); banner.textColor = Th.font
        side.backgroundColor = Th.bg.opaque
        setNeedsStatusBarAppearanceUpdate()
    }

    /* ======================= connection ======================= */

    /* ---------- saved PCs: every PC connected to, to pick again without typing ---------- */
    private func savedPCs() -> [J] { (defaults.array(forKey: "pcs") as? [J]) ?? [] }
    private func rememberPC(_ name: String, _ os: String) {
        guard let (host, code) = savedPair() else { return }
        var list = savedPCs().filter { $0.s("host") != host }
        list.insert(["host": host, "code": code, "name": name, "os": os, "at": Date().timeIntervalSince1970], at: 0)
        defaults.set(Array(list.prefix(12)), forKey: "pcs")
    }
    private func forgetPC(_ host: String) { defaults.set(savedPCs().filter { $0.s("host") != host }, forKey: "pcs") }

    private func savedPair() -> (String, String)? {
        let h = defaults.string(forKey: "host") ?? "", c = defaults.string(forKey: "code") ?? ""
        return h.isEmpty || c.isEmpty ? nil : (h, c)
    }

    private func connect() {
        guard let (host, code) = savedPair() else { return }
        generation += 1; let gen = generation
        socket?.cancel(); live = false
        guard let url = URL(string: "ws://\(host)/control?code=" + (code.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? code)) else { showConnect("That address doesn't look right (e.g. 192.168.1.20:5823)", error: true); return }
        let task = session.webSocketTask(with: url)
        task.maximumMessageSize = 64 << 20
        socket = task; task.resume()
        receive(task, gen)
        pinger?.invalidate()
        pinger = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { [weak self, weak task] _ in task?.sendPing { e in if e != nil { DispatchQueue.main.async { if self?.generation == gen { self?.lost(task) } } } } }
    }

    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didOpenWithProtocol protocol: String?) {
        guard webSocketTask === socket else { return }
        live = true; reconnecting = false; retryDelay = 1; banner.isHidden = true; view.setNeedsLayout()
        Notes.ask()
        send(["type": "page", "id": serverPage()])
        Frames.shared.resend()
    }
    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didCloseWith closeCode: URLSessionWebSocketTask.CloseCode, reason: Data?) {
        if webSocketTask === socket { lost(webSocketTask) }
    }

    private func receive(_ task: URLSessionWebSocketTask, _ gen: Int) {
        task.receive { [weak self] result in
            guard let self else { return }
            switch result {
            case .success(let m):
                let text: String
                switch m { case .string(let s): text = s; case .data(let d): text = String(data: d, encoding: .utf8) ?? ""; @unknown default: text = "" }
                if text.hasPrefix("{\"type\":\"frame\"") { self.frameMessage(text, gen) }
                else { DispatchQueue.main.async { if gen == self.generation { self.message(text) } } }
                self.receive(task, gen)
            case .failure:
                DispatchQueue.main.async { if gen == self.generation { self.lost(task) } }
            }
        }
    }

    private func frameMessage(_ text: String, _ gen: Int) {
        guard let o = parseJSON(text) else { return }
        let pid = o.l("pid")
        if o.b("none") { DispatchQueue.main.async { if gen == self.generation { Frames.shared.none(pid, o.s("why")) } } }
        else { Frames.shared.frame(pid, o.s("jpg")) }
    }

    private func lost(_ task: URLSessionWebSocketTask?) {
        guard live || socket != nil else { return }
        let code = (task?.response as? HTTPURLResponse)?.statusCode ?? 0
        live = false; socket = nil; pinger?.invalidate()
        if code == 403 { connected = false; showConnect("Wrong pairing code. Check it on the PC.", error: true); return }
        if !connected { showConnect("Couldn't reach the PC. Is Rhyolite open and on the same Wi-Fi?", error: true); return }
        reconnecting = true
        banner.text = "Reconnecting to the PC…"; banner.isHidden = false; view.setNeedsLayout()
        let gen = generation
        DispatchQueue.main.asyncAfter(deadline: .now() + retryDelay) { [weak self] in if self?.generation == gen { self?.connect() } }
        retryDelay = min(retryDelay * 2, 8)
    }

    private func send(_ o: J) { sendRaw(jsonString(o)) }
    private func sendRaw(_ s: String) {
        guard let t = socket, live else { return }
        t.send(.string(s)) { _ in }
    }

    private func message(_ text: String) {
        guard let o = parseJSON(text) else { return }
        switch o.s("type") {
        case "shell":
            let first = !connected
            connected = true
            var restyle = first
            if let theme = o.o("theme"), Th.apply(theme) { restyle = true; defaults.set(jsonString(theme), forKey: "theme") }
            let old = shell; shell = o
            if first || old?.s("pc") != o.s("pc") || old?.s("os") != o.s("os") { rememberPC(o.s("pc"), o.s("os")) }
            if restyle { colours(); renderer.reset(); buildChrome(); showPage() }
            else {
                if jsonString(old?["instances"] ?? []) != jsonString(o["instances"] ?? []) || old?.b("game") != o.b("game") || jsonString(old?["music"] ?? NSNull()) != jsonString(o["music"] ?? NSNull()) { buildSide() }
                buildTop()
            }
        case "page":
            if o.s("id") == serverPage() && !isLocal { lastPage = o.o("ui"); drawServerPage() }
        case "hub":
            if let m = o.o("m") { Loaded.shared.handle(m) }
        case "art":
            musicArtKey = o.s("key"); musicArt = Data(base64Encoded: o.s("b64")).flatMap { UIImage(data: $0) }; buildSide()
        case "ask":
            let id = o.i("id"), opts = o.a("opts").map { "\($0)" }
            choose(o.s("title"), o.s("sub"), opts, [], { [weak self] i in self?.send(["type": "ask", "id": id, "i": i]) }, { [weak self] in self?.send(["type": "ask", "id": id, "i": -1]) })
        case "toast": toast(o.s("text"))
        case "notify": Notes.show(o.s("title"), o.s("text"))
        case "lv": fx.levels(o.a("v").compactMap { ($0 as? NSNumber)?.intValue })
        case "copy": UIPasteboard.general.string = o.s("text"); toast("Copied")
        case "open": if let u = URL(string: o.s("url")) { UIApplication.shared.open(u) }
        default: break
        }
    }

    /* ======================= pages ======================= */

    private var isLocal: Bool { page.hasPrefix("offload:") || page.hasPrefix("tab:") }
    private func serverPage() -> String { isLocal ? "local" : page }

    private func go(_ p: String) {
        if page != p { page = p; lastPage = nil }
        drawer(false)
        send(["type": "page", "id": serverPage()])
        showPage(); buildTop(); buildSide()
    }

    private func showPage() { if connected { if isLocal { drawLocalPage() } else { drawServerPage() } } }

    private func scrollHost() -> PageScroll {
        if let s = pageScroll, s.superview === content { return s }
        content.subviews.forEach { $0.removeFromSuperview() }
        let s = PageScroll(); s.keyboardDismissMode = .interactive; s.showsVerticalScrollIndicator = false; s.alwaysBounceVertical = true
        content.addSubview(s); s.frame = content.bounds
        pageScroll = s
        return s
    }

    private func drawServerPage() {
        let scroll = scrollHost()
        guard let ui = lastPage else {
            if !(scroll.content is ColView) || scroll.content?.accessibilityIdentifier != "loading" {
                renderer.reset(); let c = Kit.col(0, [Kit.text("Loading…", 13, op: 0.5)]); c.accessibilityIdentifier = "loading"; scroll.content = c
            }
            return
        }
        let v = renderer.render(ui)
        if scroll.content !== v { scroll.content = v }
        scroll.relayout()
    }

    private func drawLocalPage() {
        pageScroll = nil; content.subviews.forEach { $0.removeFromSuperview() }; mirrorViews = []; renderer.reset()
        if page.hasPrefix("offload:") {
            let id = String(page.dropFirst("offload:".count))
            let holder = OffloadHolder()
            let mv = MirrorView(entry: id, fill: true, host: self); mirrorViews.append(mv)
            holder.mirror = mv
            holder.note = Kit.label("Live view · sliders and dragging need its OffLoad tab open in Roblox (or popped out) · two fingers to scroll", 11, op: 0.5, wrap: true)
            holder.note?.textAlignment = .center
            holder.addSubview(mv); holder.addSubview(holder.note!)
            content.addSubview(holder); holder.frame = content.bounds
            if Loaded.shared.mirrors[id] == nil { toast("Loading live view...") }
        } else {
            let tab = String(page.dropFirst("tab:".count))
            let s = PageScroll(); s.keyboardDismissMode = .interactive; s.showsVerticalScrollIndicator = false; s.alwaysBounceVertical = true
            var ms: [MirrorView] = []
            s.content = LayoutPage.build(tab: tab, host: self, mirrors: &ms)
            mirrorViews = ms
            content.addSubview(s); s.frame = content.bounds; pageScroll = s; s.relayout()
        }
    }

    private func loadedChanged(_ what: String) {
        if what.hasPrefix("mirror:") {
            let id = String(what.dropFirst("mirror:".count))
            mirrorViews.filter { $0.entry == id }.forEach { $0.changed() }
            return
        }
        buildSide(); buildTop()
        if what == "layout" && page.hasPrefix("tab:") { drawLocalPage() }
        if what == "libs" && page.hasPrefix("offload:") { let id = String(page.dropFirst("offload:".count)); if !Loaded.shared.libs.contains(where: { Loaded.idString($0["id"]) == id }) { go("instances") } }
    }

    /* ======================= top bar and sidebar ======================= */

    private func buildChrome() { buildTop(); buildSide() }

    private var pageTitle: String {
        switch page {
        case "instances": return "Instances"
        case "accounts": return "Accounts"
        case "accountSettings": return "Account settings"
        case "install": return "Installation"
        case "options": return "Settings"
        case "load": return "Load UI"
        default:
            if page.hasPrefix("limits:") { return "Limits" }
            if page.hasPrefix("offload:") { let id = String(page.dropFirst(8)); return Loaded.shared.libs.first { Loaded.idString($0["id"]) == id }.map(offloadName) ?? "OffLoad" }
            if page.hasPrefix("tab:") { return clean(String(page.dropFirst(4))) }
            return "Rhyolite"
        }
    }

    private func buildTop() {
        topBar?.removeFromSuperview(); topBar = nil
        guard connected else { view.setNeedsLayout(); return }
        var parts: [NV] = [Kit.pill(Kit.icon("menu", 16, Th.font)) { [weak self] in self?.drawer(true) }]
        let title = Kit.text(pageTitle, 16, bold: true); title.flex = true; title.margin = UIEdgeInsets(top: 0, left: 4, bottom: 0, right: 0)
        parts.append(title)
        let L = Loaded.shared
        if L.game && (L.layout != nil || L.libs.contains { $0.s("kind") == "mirror" }) {
            let sw = SwitchView(); sw.set(L.shown)
            let label = Kit.text("In game", 12); label.natural = true
            parts.append(Kit.pill(Kit.row(6, [label, Fixed(sw, 36, 20)])) { [weak self] in L.shown.toggle(); sw.set(L.shown, animated: true); self?.ui(["type": "showInGame", "shown": L.shown]) })
        }
        parts.append(Kit.pill(Kit.icon("settings", 16, Th.font)) { [weak self] in self?.go("options") })
        let dot = UIView(); dot.backgroundColor = L.game ? UIColor(hex: "#3ad46a") : UIColor(hex: "#e05050"); dot.layer.cornerRadius = 4
        parts.append(Kit.pill(Fixed(dot, 8, 8)) { [weak self] in
            self?.toast(L.game ? "Roblox connected" + (L.player.isEmpty ? "" : " · @" + L.player) : "Waiting for Roblox: run the bridge in your executor")
        })
        let r = Kit.row(8, parts)
        topBar = r; topHolder.addSubview(r)
        topHolder.backgroundColor = .clear
        topHolder.layer.sublayers?.filter { $0.name == "line" }.forEach { $0.removeFromSuperlayer() }
        view.setNeedsLayout()
    }

    private func offloadName(_ l: J) -> String {
        let title = l.s("title")
        var name = clean(title.components(separatedBy: " · ").count > 1 ? title.components(separatedBy: " · ").dropFirst().joined(separator: " · ") : title)
        if let u = name.firstIndex(of: "_"), name.distance(from: name.startIndex, to: u) >= 2 { name = String(name[..<u]) }
        return name
    }

    private func sideTab(_ icon: String, _ text: String, _ on: Bool, _ tap: @escaping () -> Void) -> NV {
        let b = TapBox(); b.style(bg: on ? Th.main : .clear, edge: nil, radius: 12, border: 0)
        b.fixedH = 42; b.pad = UIEdgeInsets(top: 0, left: 12, bottom: 0, right: 12); b.alpha = on ? 1 : 0.6
        let t = Kit.text(text, 13); t.flex = true
        b.addSubview(Kit.row(10, [Kit.icon(icon, 16, Th.acc), t]))
        b.onTap = tap
        return b
    }

    private func buildSide() {
        sideCol?.removeFromSuperview(); sideCol = nil
        side.subviews.forEach { $0.removeFromSuperview() }
        guard connected else { return }
        side.backgroundColor = Th.bg.opaque
        let edge = UIView(); edge.backgroundColor = Th.out; edge.frame = CGRect(x: side.bounds.width - 1, y: 0, width: 1, height: side.bounds.height); edge.autoresizingMask = [.flexibleLeftMargin, .flexibleHeight]
        side.addSubview(edge)
        let col = SideColumn()
        let logo = UIImageView(image: UIImage(named: "logo"))
        let name = Kit.text("Rhyolite", 16); name.flex = true
        let head = Kit.row(10, [Fixed(logo, 26, 26), name]); head.margin = UIEdgeInsets(top: 12, left: 18, bottom: 12, right: 12)
        let line = NV(); line.backgroundColor = Th.out; line.fixedH = 1
        let tabs = ColView(); tabs.gap = 2; tabs.margin = UIEdgeInsets(top: 6, left: 6, bottom: 6, right: 6)
        let inst = (shell?["instances"] as? [Any])?.compactMap { $0 as? J } ?? []
        tabs.addSubview(sideTab("layout-grid", "Instances", page == "instances" || page.hasPrefix("limits:")) { [weak self] in self?.go("instances") })
        if !inst.isEmpty {
            let list = ColView(); list.gap = 3; list.margin = UIEdgeInsets(top: 2, left: 14, bottom: 6, right: 4)
            for p in inst {
                let r = TapBox(); r.style(bg: Th.bg, edge: Th.out, radius: 8); r.fixedH = 36; r.pad = UIEdgeInsets(top: 0, left: 8, bottom: 0, right: 8)
                let av = UIImageView(); av.layer.cornerRadius = 10; av.clipsToBounds = true; av.contentMode = .scaleAspectFill; Images.avatar(av, p.l("userId"))
                let t = Kit.text(p.s("name"), 12, op: 0.8); t.flex = true
                r.addSubview(Kit.row(8, [Fixed(av, 20, 20), t]))
                let pid = p.l("pid"), nm = p.s("name")
                r.onTap = { [weak self] in self?.go("instances"); self?.openLiveNamed(pid, nm) }
                list.addSubview(r)
            }
            tabs.addSubview(list)
        }
        tabs.addSubview(sideTab("users", "Accounts", page == "accounts" || page == "accountSettings") { [weak self] in self?.go("accounts") })
        tabs.addSubview(sideTab("download", "Installation", page == "install") { [weak self] in self?.go("install") })
        tabs.addSubview(sideTab("smartphone", "Play on this phone", false) { [weak self] in self?.drawer(false); self?.openPhone() })
        let L = Loaded.shared
        for l in L.libs where l.s("kind") == "mirror" {
            let id = Loaded.idString(l["id"])
            tabs.addSubview(sideTab("app-window", offloadName(l), page == "offload:" + id) { [weak self] in
                if L.selected != id { L.selected = id; self?.ui(["type": "select", "id": l["id"] ?? id]) }
                self?.go("offload:" + id)
            })
        }
        let sel = L.libs.first { Loaded.idString($0["id"]) == L.selected }
        if let layout = L.layout, sel?.s("kind") != "mirror" {
            let uis = L.libs.filter { $0.s("kind") != "mirror" }
            if uis.count >= 2 {
                tabs.addSubview(sideTab("layers", "UI: " + clean(sel?.s("title") ?? layout.s("title")), false) { [weak self] in
                    self?.pick("Show which UI", uis.map { clean($0.s("title")) }, [clean(sel?.s("title") ?? "")]) { i in self?.ui(["type": "select", "id": uis[i]["id"] ?? ""]) }
                })
            }
            for t in layout.a("tabs").compactMap({ $0 as? J }) {
                let n = t.s("name")
                tabs.addSubview(sideTab(t.s("icon").isEmpty ? "circle-small" : t.s("icon"), clean(n), page == "tab:" + n) { [weak self] in self?.go("tab:" + n) })
            }
        }
        let scroll = PageScroll(); scroll.inset = .zero; scroll.showsVerticalScrollIndicator = false; scroll.content = tabs
        col.head = Kit.col(0, [head, line]); col.scroll = scroll
        var bottom: [NV] = []
        if let m = shell?.o("music") { bottom.append(musicCard(m)) }
        bottom.append(Kit.button("Load UI", icon: "plus") { [weak self] in self?.go("load") })
        let foot = Kit.text("PC v\(shell?.s("app") ?? "") · phone app \(Updater.name)", 11, op: 0.6); foot.natural = true; foot.centered = true
        let footTap = TapBox(); footTap.stretch = false; footTap.centered = true; footTap.addSubview(foot); footTap.onTap = { [weak self] in self?.appSheet() }
        bottom.append(footTap)
        let b = Kit.col(6, bottom); b.margin = UIEdgeInsets(top: 6, left: 6, bottom: 8, right: 6)
        col.bottom = b
        col.addSubview(col.head!); col.addSubview(scroll); col.addSubview(b)
        side.addSubview(col); sideCol = col
        view.setNeedsLayout()
    }

    private func musicCard(_ m: J) -> NV {
        let card = BoxView(); card.style(bg: Th.main, edge: Th.out, radius: 12); card.pad = UIEdgeInsets(top: 10, left: 10, bottom: 10, right: 10)
        let art = UIImageView(); art.layer.cornerRadius = 8; art.clipsToBounds = true; art.contentMode = .scaleAspectFill; art.backgroundColor = Th.bg
        art.image = m.s("art") == musicArtKey ? musicArt : nil
        let info = Kit.col(2, [Kit.text(m.s("title"), 12, bold: true), Kit.text([m.s("artist"), m.s("app")].filter { !$0.isEmpty }.joined(separator: " · "), 11, op: 0.6)]); info.flex = true
        let top = Kit.row(10, [Fixed(art, 42, 42), info])
        func small(_ icon: String, _ on: Bool = false, _ tap: @escaping () -> Void) -> NV {
            let b = TapBox(); b.fixedW = 30; b.fixedH = 30; b.stretch = false
            let ic = Kit.icon(icon, 16, on ? UIColor(hex: "#3ad46a") : Th.font); ic.centered = true; b.addSubview(ic); b.onTap = tap; return b
        }
        var controls: [NV] = []
        let shuffle = m.i("shuffle", -1), rep = m.i("repeat", -1)
        if shuffle >= 0 { controls.append(small("shuffle", shuffle == 1) { [weak self] in self?.music("shuffle", shuffle == 1 ? 0 : 1) }) }
        controls.append(small("skip-back") { [weak self] in self?.music("prev", 0) })
        let play = TapBox(); play.style(bg: Th.acc, edge: nil, radius: 17, border: 0); play.fixedW = 34; play.fixedH = 34; play.stretch = false
        let pi = Kit.icon(m.b("playing") ? "pause" : "play", 16, Th.font); pi.centered = true; play.addSubview(pi)
        play.onTap = { [weak self] in self?.music("toggle", 0) }
        controls.append(play)
        controls.append(small("skip-forward") { [weak self] in self?.music("next", 0) })
        if rep >= 0 { controls.append(small(rep == 1 ? "repeat-1" : "repeat", rep != 0) { [weak self] in self?.music("repeat", rep == 0 ? 2 : rep == 2 ? 1 : 0) }) }
        let crow = Kit.row(8, controls); crow.stretch = false; crow.centered = true
        var parts: [NV] = [top, crow]
        let dur = m.d("dur", -1), pos = m.d("pos", -1)
        if dur > 0 && pos >= 0 {
            let s = BarSlider(min: 0, max: dur, step: 1, value: pos, labels: nil); s.done = { [weak self] v in self?.music("seek", v) }
            parts.append(SliderNV(s))
            func t(_ s: Double) -> String { String(format: "%d:%02d", Int(s / 60), Int(s.truncatingRemainder(dividingBy: 60))) }
            let a = Kit.text(t(pos), 10, op: 0.55); a.flex = true
            let b = Kit.text("-" + t(dur - pos), 10, op: 0.55); b.natural = true
            parts.append(Kit.row(6, [a, b]))
        }
        card.addSubview(Kit.col(8, parts))
        return card
    }
    private func music(_ what: String, _ v: Double) { send(["type": "music", "what": what, "v": v]) }

    @objc private func closeDrawer() { drawer(false) }
    private func drawer(_ open: Bool) {
        if !connected && open { return }
        drawerOpen = open
        if open { buildSide(); side.isHidden = false; scrim.isHidden = false; scrim.alpha = 0 }
        view.setNeedsLayout()
        UIView.animate(withDuration: 0.18, animations: { self.scrim.alpha = open ? 1 : 0; self.view.layoutIfNeeded() }) { _ in if !self.drawerOpen { self.side.isHidden = true; self.scrim.isHidden = true } }
    }

    /* ======================= pairing screen ======================= */

    private func showConnect(_ status: String, error: Bool) {
        connected = false; drawerOpen = false; side.isHidden = true; scrim.isHidden = true
        topBar?.removeFromSuperview(); topBar = nil; sideCol?.removeFromSuperview(); sideCol = nil
        banner.isHidden = true; pageScroll = nil; renderer.reset()
        content.subviews.forEach { $0.removeFromSuperview() }
        let logo = UIImageView(image: UIImage(named: "logo"))
        let hostF = Kit.field(defaults.string(forKey: "host") ?? "", hint: "192.168.1.20:5823"); hostF.keyboardType = .URL
        let codeF = Kit.field(defaults.string(forKey: "code") ?? "", hint: "ABC123"); codeF.autocapitalizationType = .allCharacters
        let st = Kit.label(status, 13, op: error ? 1 : 0.7, color: error ? Th.risky : Th.font, wrap: true); st.isHidden = status.isEmpty
        func lab(_ s: String) -> Leaf { let l = Kit.label(s, 11, op: 0.5, bold: true); l.attributedText = NSAttributedString(string: s, attributes: [.kern: 0.9, .font: Th.mono(11, bold: true), .foregroundColor: Th.font.a(0.5)]); return Leaf(l) }
        let go: () -> Void = { [weak self] in
            guard let self else { return }
            var host = (hostF.text ?? "").trimmingCharacters(in: .whitespaces), code = (codeF.text ?? "").trimmingCharacters(in: .whitespaces)
            let parts = host.split(whereSeparator: { $0 == " " || $0 == "\t" }).map(String.init)
            if parts.count >= 2 { host = parts[0]; code = parts[1] }
            host = host.replacingOccurrences(of: "ws://", with: "").replacingOccurrences(of: "http://", with: "").trimmingCharacters(in: CharacterSet(charactersIn: "/"))
            code = code.uppercased()
            if host.isEmpty || code.isEmpty { st.text = "Enter the PC address and pairing code"; st.textColor = Th.risky; st.isHidden = false }
            else {
                self.defaults.set(host, forKey: "host"); self.defaults.set(code, forKey: "code")
                self.view.endEditing(true)
                st.text = "Connecting…"; st.textColor = Th.font.a(0.7); st.isHidden = false
                self.connect()
            }
            if let s = self.pageScroll { s.relayout() }
        }
        codeF.addAction(UIAction { _ in go() }, for: .editingDidEndOnExit)
        hostF.addAction(UIAction { _ in codeF.becomeFirstResponder() }, for: .editingDidEndOnExit)
        let hostL = Leaf(hostF); hostL.minH = 40
        let codeL = Leaf(codeF); codeL.minH = 40
        let headRow = Kit.row(8, [Kit.icon("monitor-smartphone", 16, Th.acc), { let t = Kit.text("Connect to your PC", 15); t.flex = true; return t }()])
        headRow.margin = UIEdgeInsets(top: 12, left: 14, bottom: 12, right: 14)
        let lineV = NV(); lineV.backgroundColor = Th.out; lineV.fixedH = 1
        let body = Kit.col(8, [lab("PC ADDRESS"), hostL, { let l = lab("PAIRING CODE"); l.margin = UIEdgeInsets(top: 8, left: 0, bottom: 0, right: 0); return l }(), codeL,
                               { let b = Kit.button("Connect", icon: "link", primary: true, height: 40, action: go); b.margin = UIEdgeInsets(top: 10, left: 0, bottom: 0, right: 0); return b }(), Leaf(st)])
        body.margin = UIEdgeInsets(top: 14, left: 14, bottom: 14, right: 14)
        let card = BoxView(); card.style(bg: Th.main, edge: Th.out, radius: 12); card.addSubview(Kit.col(0, [headRow, lineV, body]))
        // the PCs connected to before: one tap to connect again
        var saved: [NV] = []
        let pcs = savedPCs()
        if !pcs.isEmpty {
            var rows: [NV] = []
            for (n, pc) in pcs.enumerated() {
                let os = pc.s("os"), host = pc.s("host")
                let icon = os == "mac" ? "apple" : os == "linux" ? "server" : "monitor"
                let kind = os == "mac" ? "Mac" : os == "linux" ? "Linux" : os == "windows" ? "Windows PC" : "PC"
                let texts = Kit.col(1, [Kit.text(pc.s("name").isEmpty ? host : pc.s("name"), 14, bold: true), Kit.text("\(kind) · \(host)", 11, op: 0.55)]); texts.flex = true
                let rm = Kit.iconButton("x") { [weak self] in self?.forgetPC(host); self?.showConnect("", error: false) }
                let row = TapBox(); row.style(bg: Th.bg, edge: Th.out, radius: 10); row.pad = UIEdgeInsets(top: 8, left: 10, bottom: 8, right: 8)
                row.addSubview(Kit.row(10, [Kit.icon(icon, 20, Th.acc), texts, rm]))
                row.onTap = { [weak self] in
                    guard let self else { return }
                    self.defaults.set(host, forKey: "host"); self.defaults.set(pc.s("code"), forKey: "code")
                    hostF.text = host; codeF.text = pc.s("code")
                    st.text = "Connecting to \(pc.s("name").isEmpty ? host : pc.s("name"))…"; st.textColor = Th.font.a(0.7); st.isHidden = false
                    self.connect()
                }
                if n > 0 { row.margin = UIEdgeInsets(top: 6, left: 0, bottom: 0, right: 0) }
                rows.append(row)
            }
            let head = Kit.row(8, [Kit.icon("history", 16, Th.acc), { let t = Kit.text("Saved PCs", 15); t.flex = true; return t }()])
            let box = BoxView(); box.style(bg: Th.main, edge: Th.out, radius: 12); box.pad = UIEdgeInsets(top: 12, left: 12, bottom: 12, right: 12)
            box.addSubview(Kit.col(10, [head, Kit.col(0, rows)]))
            saved.append(box)
        }
        var tips: [NV] = []
        for tip in ["On the PC: Rhyolite > Settings > Options > Device linking > Rhyolite Remote.", "Its Copy button copies both: paste it into the address box.", "Both need to be on the same Wi-Fi."] {
            let t = Kit.text(tip, 13, op: 0.8, wrap: true); t.flex = true
            let dot = Kit.text("•", 13, op: 0.6); dot.natural = true
            tips.append(Kit.row(8, [dot, t]))
        }
        let ver = Kit.text("Rhyolite Remote \(Updater.name) · check for updates", 11, op: 0.5); ver.natural = true
        let verTap = TapBox(); verTap.stretch = false; verTap.centered = true; verTap.addSubview(ver); verTap.onTap = { [weak self] in self?.checkUpdates(manual: true) }
        let hero = Kit.col(4, [{ let f = Fixed(logo, 64, 64); f.centered = true; return f }(), { let t = Kit.text("Rhyolite", 22, bold: true); t.natural = true; t.centered = true; return t }(),
                               { let t = Kit.text("Rhyolite on your phone", 13, op: 0.6); t.natural = true; t.centered = true; return t }()])
        hero.margin = UIEdgeInsets(top: 30, left: 0, bottom: 14, right: 0)
        // Roblox on the phone itself (the WebClient), no PC needed
        let playTexts = Kit.col(2, [Kit.text("Play on this phone", 15), Kit.text("Roblox's WebClient on this iPhone itself: no PC needed", 12, op: 0.6, wrap: true)]); playTexts.flex = true
        let play = TapBox(); play.style(bg: Th.main, edge: Th.out, radius: 12); play.pad = UIEdgeInsets(top: 12, left: 14, bottom: 12, right: 10)
        play.addSubview(Kit.row(10, [Kit.icon("smartphone", 18, Th.acc), playTexts, Kit.icon("chevron-right", 16, Th.font)]))
        play.onTap = { [weak self] in self?.openPhone() }
        let col = Kit.col(10, [hero] + saved + [card, play] + tips + [verTap])
        let s = PageScroll(); s.keyboardDismissMode = .interactive; s.content = col; s.inset = UIEdgeInsets(top: 10, left: 16, bottom: 30, right: 16)
        content.addSubview(s); s.frame = content.bounds; pageScroll = s
        view.setNeedsLayout()
    }

    func openPhone() {
        let vc = PhoneVC(); vc.modalPresentationStyle = .fullScreen
        present(vc, animated: true)
    }

    /* ======================= live Roblox view ======================= */

    private func openLiveNamed(_ pid: Int64, _ name: String) {
        liveLayer.subviews.forEach { $0.removeFromSuperview() }
        let v = LiveScreen.build(pid: pid, name: name, send: { [weak self] ev, x, y, dy, s in
            self?.send(["type": "input", "pid": NSNumber(value: pid), "ev": ev, "x": x, "y": y, "dy": dy, "s": s])
        }, close: { [weak self] in self?.closeLive() }, type: { [weak self] in
            self?.prompt("Type into Roblox", "", "Text to type") { t in if !t.isEmpty { self?.send(["type": "input", "pid": NSNumber(value: pid), "ev": "text", "s": t]) } }
        })
        liveLayer.addSubview(v); v.frame = liveLayer.bounds
        liveLayer.isHidden = false
        Frames.shared.full = pid
        if UIDevice.current.userInterfaceIdiom == .phone { turn(.landscape) }
    }
    private func closeLive() {
        liveLayer.isHidden = true; liveLayer.subviews.forEach { $0.removeFromSuperview() }; Frames.shared.fullView = nil; Frames.shared.full = 0
        if UIDevice.current.userInterfaceIdiom == .phone { turn(.portrait) }
    }

    /* ======================= PageHost / LoadedHost ======================= */

    func act(_ id: String, _ v: Any?) { send(["type": "act", "id": id, "v": v ?? NSNull()]) }
    func pick(_ title: String, _ opts: [String], _ checked: Set<String>, _ done: @escaping (Int) -> Void) { choose(title, "", opts, checked, done, nil) }
    func openLive(_ pid: Int64) {
        let name = ((shell?["instances"] as? [Any])?.compactMap { $0 as? J }.first { $0.l("pid") == pid })?.s("name") ?? "Roblox"
        openLiveNamed(pid, name)
    }
    func ui(_ m: J) { send(["type": "ui", "m": m]) }

    private var toastWork: DispatchWorkItem?
    func toast(_ s: String) {
        guard !s.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        toastLabel.text = s; view.setNeedsLayout(); view.layoutIfNeeded()
        view.bringSubviewToFront(toastBox)
        toastBox.transform = CGAffineTransform(translationX: 0, y: 10)
        UIView.animate(withDuration: 0.18) { self.toastBox.alpha = 1; self.toastBox.transform = .identity }
        toastWork?.cancel()
        let w = DispatchWorkItem { UIView.animate(withDuration: 0.2) { self.toastBox.alpha = 0 } }
        toastWork = w; DispatchQueue.main.asyncAfter(deadline: .now() + 2.6, execute: w)
    }

    /* ======================= the app's own pop-ups ======================= */

    @discardableResult
    private func modal(_ title: String, _ sub: String, _ body: NV?, _ buttons: [(String, () -> Void)], cancel: (() -> Void)? = nil) -> ModalView {
        let m = ModalView()
        var parts: [NV] = [Kit.text(title, 16, bold: true, wrap: true)]
        if !sub.isEmpty { parts.append(Kit.text(sub, 12, op: 0.6, wrap: true)) }
        if let b = body { b.margin = UIEdgeInsets(top: 6, left: 0, bottom: 0, right: 0); parts.append(b) }
        if !buttons.isEmpty {
            var bs: [NV] = []
            for (n, (label, f)) in buttons.enumerated() { bs.append(Kit.button(label, primary: n == buttons.count - 1) { [weak m] in m?.removeFromSuperview(); f() }) }
            let r = Kit.row(8, bs); r.stretch = false
            let holder = Kit.row(0, [{ let s = NV(); s.flex = true; s.fixedH = 0; return s }(), r]); holder.margin = UIEdgeInsets(top: 8, left: 0, bottom: 0, right: 0)
            parts.append(holder)
        }
        let box = BoxView(); box.style(bg: Th.bg.opaque, edge: Th.out, radius: 16); box.pad = UIEdgeInsets(top: 16, left: 16, bottom: 16, right: 16)
        box.addSubview(Kit.col(8, parts))
        m.box = box; m.onOutside = { [weak m] in m?.removeFromSuperview(); cancel?() }
        m.addSubview(box)
        overlays.addSubview(m); m.frame = overlays.bounds
        m.setNeedsLayout(); m.layoutIfNeeded()
        box.alpha = 0; box.transform = CGAffineTransform(translationX: 0, y: 8)
        UIView.animate(withDuration: 0.16) { box.alpha = 1; box.transform = .identity }
        return m
    }

    private func choose(_ title: String, _ sub: String, _ opts: [String], _ checked: Set<String>, _ done: @escaping (Int) -> Void, _ cancel: (() -> Void)?) {
        let list = ColView(); list.gap = 6
        var m: ModalView?
        for (i, s) in opts.enumerated() {
            let on = checked.contains(s)
            let b = TapBox(); b.style(bg: Th.main, edge: on ? Th.acc : Th.out, radius: 10); b.pad = UIEdgeInsets(top: 11, left: 12, bottom: 11, right: 12)
            b.addSubview(Kit.text(s, 13, op: on ? 1 : 0.85, color: on ? Th.acc : Th.font, wrap: true))
            b.onTap = { m?.removeFromSuperview(); done(i) }
            list.addSubview(b)
        }
        let scroll = PageScroll(); scroll.inset = .zero; scroll.content = list
        let holder = ScrollNV(scroll, maxH: UIScreen.main.bounds.height * 0.55)
        m = modal(title, sub, holder, [("Cancel", { cancel?() })], cancel: cancel)
    }

    func prompt(_ title: String, _ value: String, _ hint: String, _ done: @escaping (String) -> Void) {
        let f = Kit.field(value, hint: hint)
        let leaf = Leaf(f); leaf.minH = 40
        var m: ModalView?
        f.addAction(UIAction { _ in m?.removeFromSuperview(); done(f.text ?? "") }, for: .editingDidEndOnExit)
        m = modal(title, "", leaf, [("Cancel", { [weak f] in _ = f?.resignFirstResponder() }), ("OK", { [weak f] in _ = f?.resignFirstResponder(); done(f?.text ?? "") })])
        DispatchQueue.main.async { f.becomeFirstResponder() }
    }

    /// the phone app itself: its version, updates, which PC
    private func appSheet() {
        drawer(false)
        modal("Rhyolite Remote \(Updater.name)", "Connected to \(shell?.s("pc") ?? "the PC") · Rhyolite \(shell?.s("app") ?? "")", nil, [
            ("Change PC", { [weak self] in
                guard let self else { return }
                self.generation += 1; self.socket?.cancel(with: .goingAway, reason: nil); self.socket = nil; self.live = false
                self.defaults.removeObject(forKey: "code"); Frames.shared.clear(); self.showConnect("", error: false)
            }),
            ("Check for updates", { [weak self] in self?.checkUpdates(manual: true) }),
        ])
    }

    private func checkUpdates(manual: Bool) {
        if manual { toast("Checking for updates…") }
        Updater.check { [weak self] u, err in
            guard let self else { return }
            if let u {
                self.modal("Update available", "Rhyolite Remote \(u.name) (you have \(Updater.name))" + (u.notes.isEmpty ? "" : "\n\n" + u.notes) + "\n\nUpdate hands it to AltStore / SideStore, which installs it. Installed with Sideloadly? Download the IPA and sideload it like before.", nil,
                           [("Later", {}),
                            ("Update", { Updater.install(u) }),
                            ("Download IPA", { if let url = URL(string: u.ipa.isEmpty ? Updater.releasePage : u.ipa) { UIApplication.shared.open(url) } })])
            } else if manual { self.toast(err ?? "You're on the newest version") }
        }
    }
}

/// passes touches through where nothing is on it
final class PassView: UIView {
    override func hitTest(_ p: CGPoint, with e: UIEvent?) -> UIView? { let v = super.hitTest(p, with: e); return v === self ? nil : v }
}

/// a pop-up: the box in the middle over a dimmed screen
final class ModalView: UIView {
    var box: BoxView?
    var onOutside: (() -> Void)?
    override init(frame: CGRect) { super.init(frame: frame); backgroundColor = UIColor.black.withAlphaComponent(0.6) }
    required init?(coder: NSCoder) { fatalError() }
    override func layoutSubviews() {
        guard let b = box else { return }
        let safe = safeAreaInsets
        let w = min(bounds.width - 40, 460)
        let h = min(b.measure(w).height, bounds.height - safe.top - safe.bottom - 40)
        b.frame = CGRect(x: (bounds.width - w) / 2, y: (bounds.height - h) / 2, width: w, height: h)
        func all(_ v: UIView) { v.setNeedsLayout(); v.layoutIfNeeded(); v.subviews.forEach(all) }
        all(b)
    }
    override func touchesEnded(_ t: Set<UITouch>, with e: UIEvent?) { if let p = t.first?.location(in: self), let b = box, !b.frame.contains(p) { onOutside?() } }
}

/// a scroll view as a part, at most maxH tall
final class ScrollNV: NV {
    let s: PageScroll; let maxH: CGFloat
    init(_ s: PageScroll, maxH: CGFloat) { self.s = s; self.maxH = maxH; super.init(frame: .zero); addSubview(s) }
    required init?(coder: NSCoder) { fatalError() }
    override func measure(_ w: CGFloat) -> CGSize { CGSize(width: w, height: min(maxH, s.content?.measure(w).height ?? 0)) }
    override func layoutSubviews() { s.frame = bounds; s.relayout() }
}

/// the sidebar: its title, the tabs (scrolling), then the music player and Load UI at the bottom
final class SideColumn: NV {
    var head: NV?, scroll: PageScroll?, bottom: NV?
    override func layoutSubviews() {
        let w = bounds.width
        let hh = head?.measure(w).height ?? 0
        head?.frame = CGRect(x: 0, y: 0, width: w, height: hh)
        let bw = w - (bottom?.margin.left ?? 0) - (bottom?.margin.right ?? 0)
        let bh = bottom?.measure(bw).height ?? 0
        bottom?.frame = CGRect(x: bottom?.margin.left ?? 0, y: bounds.height - bh - (bottom?.margin.bottom ?? 0), width: bw, height: bh)
        scroll?.frame = CGRect(x: 0, y: hh, width: w, height: max(0, bounds.height - hh - bh - (bottom?.margin.top ?? 0) - (bottom?.margin.bottom ?? 0)))
        scroll?.relayout()
    }
}

/// an OffLoad's live view filling the page, with its note under it
final class OffloadHolder: UIView {
    var mirror: MirrorView?; var note: UILabel?
    override func layoutSubviews() {
        let nh = (note?.sizeThatFits(CGSize(width: bounds.width - 20, height: 200)).height ?? 0) + 10
        mirror?.frame = CGRect(x: 0, y: 0, width: bounds.width, height: bounds.height - nh)
        note?.frame = CGRect(x: 10, y: bounds.height - nh, width: bounds.width - 20, height: nh - 6)
        mirror?.setNeedsDisplay()
    }
}
