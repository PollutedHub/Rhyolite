import UIKit

/// "Play on this phone": Roblox's WebClient on the iPhone itself, no PC needed. Accounts, a game, options, Launch.
final class PhoneVC: UIViewController {
    private let scroll = PageScroll()
    private var picked: Int64 = 0
    private var placeText = PhoneClient.place
    private var jobText = ""
    private let toastLabel = Kit.label("", 13, wrap: true)

    override var supportedInterfaceOrientations: UIInterfaceOrientationMask { .all }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = Th.bg.opaque
        scroll.keyboardDismissMode = .interactive
        scroll.inset = UIEdgeInsets(top: 10, left: 16, bottom: 30, right: 16)
        view.addSubview(scroll)
        toastLabel.textAlignment = .center; toastLabel.backgroundColor = Th.main.opaque; toastLabel.layer.cornerRadius = 10
        toastLabel.clipsToBounds = true; toastLabel.alpha = 0
        view.addSubview(toastLabel)
        picked = PhoneClient.accounts.first?.userId ?? 0
        draw()
    }
    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        scroll.frame = view.bounds.inset(by: UIEdgeInsets(top: view.safeAreaInsets.top, left: view.safeAreaInsets.left, bottom: 0, right: view.safeAreaInsets.right))
        let w = min(view.bounds.width - 48, 420)
        let h = toastLabel.sizeThatFits(CGSize(width: w - 20, height: 200)).height + 16
        toastLabel.frame = CGRect(x: (view.bounds.width - w) / 2, y: view.bounds.height - view.safeAreaInsets.bottom - h - 30, width: w, height: h)
    }

    private func toast(_ s: String) {
        toastLabel.text = s; view.setNeedsLayout(); view.layoutIfNeeded(); view.bringSubviewToFront(toastLabel)
        UIView.animate(withDuration: 0.18) { self.toastLabel.alpha = 1 }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.6) { UIView.animate(withDuration: 0.2) { self.toastLabel.alpha = 0 } }
    }

    /* ======================= building blocks ======================= */

    private func card(_ icon: String, _ title: String, _ body: [NV]) -> NV {
        let head = Kit.row(8, [Kit.icon(icon, 16, Th.acc), { let t = Kit.text(title, 15); t.flex = true; return t }()])
        head.margin = UIEdgeInsets(top: 12, left: 14, bottom: 12, right: 14)
        let line = NV(); line.backgroundColor = Th.out; line.fixedH = 1
        let inner = Kit.col(8, body); inner.margin = UIEdgeInsets(top: 12, left: 14, bottom: 14, right: 14)
        let box = BoxView(); box.style(bg: Th.main, edge: Th.out, radius: 12)
        box.addSubview(Kit.col(0, [head, line, inner]))
        return box
    }
    private func lab(_ s: String) -> NV { let l = Kit.label(s, 11, op: 0.5, bold: true); l.attributedText = NSAttributedString(string: s, attributes: [.kern: 0.9, .font: Th.mono(11, bold: true), .foregroundColor: Th.font.a(0.5)]); return Leaf(l) }
    private func note(_ s: String) -> NV { Kit.text(s, 12, op: 0.65, wrap: true) }
    private func choice(_ opts: [String], _ sel: Int, _ pick: @escaping (Int) -> Void) -> NV {
        var parts: [NV] = []
        for (i, s) in opts.enumerated() {
            let on = i == sel
            let b = TapBox(); b.style(bg: on ? Th.acc.a(0.25) : Th.bg, edge: on ? Th.acc : Th.out, radius: 8); b.fixedH = 32; b.flex = true
            let t = Kit.text(s, 13, op: on ? 1 : 0.7); t.natural = true; t.centered = true; t.stretch = false
            b.addSubview(t); b.onTap = { pick(i) }
            parts.append(b)
        }
        return Kit.row(6, parts)
    }

    /* ======================= page ======================= */

    private func draw() {
        let back = Kit.pill(Kit.icon("arrow-left", 16, Th.font)) { [weak self] in self?.dismiss(animated: true) }
        let title = Kit.text("Play on this phone", 17, bold: true); title.flex = true
        var parts: [NV] = [Kit.row(10, [back, title])]

        if !PhoneClient.included {
            parts.append(card("smartphone", "WebClient", [note("This build of the app doesn't have the WebClient in it yet. It's added once rhyoblox's iPhone build is published; update the app then.")]))
            scroll.content = Kit.col(14, parts); scroll.relayout(); return
        }
        let id = PhoneClient.buildId
        parts.append(card("smartphone", "WebClient", [note("Roblox's web client, running on this iPhone (build \(id.prefix(7))). One game at a time (iOS runs an app as one process): the app closes when you leave the game.")]))

        // accounts
        let accs = PhoneClient.accounts
        if !accs.contains(where: { $0.userId == picked }) { picked = accs.first?.userId ?? 0 }
        var rows: [NV] = []
        if accs.isEmpty { rows.append(note("Sign in with the Roblox accounts you want to play on this phone. The cookies stay in this phone's Keychain.")) }
        for a in accs {
            let on = a.userId == picked
            let av = UIImageView(); av.layer.cornerRadius = 15; av.clipsToBounds = true; av.contentMode = .scaleAspectFill; Images.avatar(av, a.userId)
            let texts = Kit.col(1, [Kit.text(a.display.isEmpty ? a.name : a.display, 14, bold: true), Kit.text("@\(a.name)", 11, op: 0.55)]); texts.flex = true
            let rm = Kit.iconButton("x") { [weak self] in
                let al = UIAlertController(title: "Remove \(a.name)?", message: nil, preferredStyle: .alert)
                al.addAction(UIAlertAction(title: "Cancel", style: .cancel))
                al.addAction(UIAlertAction(title: "Remove", style: .destructive) { _ in PhoneClient.remove(a.userId); self?.draw() })
                self?.present(al, animated: true)
            }
            let row = TapBox(); row.style(bg: on ? Th.acc.a(0.18) : Th.bg, edge: on ? Th.acc : Th.out, radius: 10)
            row.pad = UIEdgeInsets(top: 8, left: 10, bottom: 8, right: 8)
            row.addSubview(Kit.row(10, [Fixed(av, 30, 30), texts, rm]))
            row.onTap = { [weak self] in self?.picked = a.userId; self?.draw() }
            rows.append(row)
        }
        let signIn = Kit.button("Sign in", icon: "log-in", primary: accs.isEmpty) { [weak self] in
            let vc = SignInVC(); vc.modalPresentationStyle = .fullScreen
            vc.done = { msg in self?.toast(msg); self?.draw() }
            self?.present(vc, animated: true)
        }
        signIn.flex = true
        let paste = Kit.button("Paste cookie", icon: "clipboard") { [weak self] in self?.pasteCookie() }
        paste.flex = true
        let accRow = Kit.row(8, [signIn, paste]); accRow.margin = UIEdgeInsets(top: 4, left: 0, bottom: 0, right: 0)
        parts.append(card("users", "Accounts", rows + [accRow]))

        // play
        let placeF = Kit.field(placeText, hint: "e.g. 920587237"); placeF.keyboardType = .numberPad
        placeF.addAction(UIAction { [weak self] _ in self?.placeText = placeF.text ?? "" }, for: .editingChanged)
        let placeL = Leaf(placeF); placeL.minH = 40
        let jobF = Kit.field(jobText, hint: "join a specific server")
        jobF.addAction(UIAction { [weak self] _ in self?.jobText = jobF.text ?? "" }, for: .editingChanged)
        let jobL = Leaf(jobF); jobL.minH = 40
        var playParts: [NV] = [lab("GAME (PLACE ID)"), placeL]
        let recent = PhoneClient.recentPlaces.filter { $0 != placeText }
        if !recent.isEmpty {
            var chips: [NV] = []
            for p in recent.prefix(4) {
                let c = TapBox(); c.style(bg: Th.bg, edge: Th.out, radius: 6); c.stretch = false; c.pad = UIEdgeInsets(top: 4, left: 8, bottom: 4, right: 8)
                let t = Kit.text(p, 11); t.natural = true; c.addSubview(t)
                c.onTap = { [weak self] in self?.placeText = p; self?.draw() }
                chips.append(c)
            }
            let r = Kit.row(6, chips); r.stretch = false
            playParts.append(r)
        }
        let acc = accs.first { $0.userId == picked }
        let launch = Kit.button(acc.map { "Launch \($0.name)" } ?? "Pick an account above", icon: "play", primary: true, height: 40) { [weak self] in self?.launch() }
        launch.margin = UIEdgeInsets(top: 6, left: 0, bottom: 0, right: 0)
        playParts += [lab("SERVER (OPTIONAL JOB ID)"), jobL, launch,
                      note("The game reports itself the way Safari on an iPhone does. The app closes when the game ends; the last game's log is below.")]
        parts.append(card("play", "Play", playParts))

        // options
        let scale = Kit.text("\(Int(PhoneClient.renderScale * 100))%", 12, op: 0.7); scale.fixedW = 48
        let slider = BarSlider(min: 0.5, max: 1.5, step: 0.1, value: PhoneClient.renderScale, labels: nil)
        slider.onChange = { v in (scale.v as? UILabel)?.text = "\(Int((v * 100).rounded()))%" }
        slider.done = { v in PhoneClient.renderScale = v }
        let sliderNV = Fixed(slider, 0, 30); sliderNV.fixedW = nil; sliderNV.stretch = true; sliderNV.flex = true
        let caps = [0, 30, 45, 60]
        parts.append(card("settings", "Options", [
            lab("MEMORY SAVER"),
            choice(["Off", "Balanced", "Max"], PhoneClient.memorySaver) { [weak self] i in PhoneClient.memorySaver = i; self?.draw() },
            note("Lower texture detail and fewer worker threads: less RAM, so iOS is less likely to close the game."),
            lab("RENDER QUALITY"), Kit.row(8, [sliderNV, scale]),
            note("100% is what Safari draws on a phone. Lower is faster and blurrier."),
            lab("FPS CAP"),
            choice(["Off", "30", "45", "60"], max(0, caps.firstIndex(of: PhoneClient.fpsCap) ?? 0)) { [weak self] i in PhoneClient.fpsCap = caps[i]; self?.draw() },
        ]))
        let log = Kit.button("Last game's log", icon: "file-text") { [weak self] in self?.showLog() }
        parts.append(log)
        scroll.content = Kit.col(14, parts)
        scroll.relayout()
    }

    private func pasteCookie() {
        let al = UIAlertController(title: "Add with a cookie", message: "Your .ROBLOSECURITY cookie", preferredStyle: .alert)
        al.addTextField { $0.isSecureTextEntry = true; $0.placeholder = ".ROBLOSECURITY" }
        al.addAction(UIAlertAction(title: "Cancel", style: .cancel))
        al.addAction(UIAlertAction(title: "Add", style: .default) { [weak self, weak al] _ in
            PhoneClient.add(cookie: al?.textFields?.first?.text ?? "") { r in
                switch r { case .success(let a): self?.picked = a.userId; self?.toast("Added \(a.name)"); case .failure(let e): self?.toast(e.localizedDescription) }
                self?.draw()
            }
        })
        present(al, animated: true)
    }

    private func launch() {
        view.endEditing(true)
        guard let a = PhoneClient.accounts.first(where: { $0.userId == picked }) else { toast("Pick an account above"); return }
        do { try PhoneClient.launch(a, place: placeText.trimmingCharacters(in: .whitespaces), job: jobText) }
        catch { toast(error.localizedDescription) }
    }

    private func showLog() {
        let vc = UIViewController(); vc.view.backgroundColor = Th.bg.opaque
        let tv = UITextView(); tv.isEditable = false; tv.backgroundColor = .clear; tv.textColor = Th.font
        tv.font = UIFont.monospacedSystemFont(ofSize: 10, weight: .regular); tv.text = PhoneClient.lastLog(3000)
        tv.translatesAutoresizingMaskIntoConstraints = false
        let close = UIButton(type: .system); close.setTitle("Close", for: .normal); close.tintColor = Th.acc
        close.addAction(UIAction { [weak vc] _ in vc?.dismiss(animated: true) }, for: .touchUpInside)
        close.translatesAutoresizingMaskIntoConstraints = false
        // the whole log as a file, for sending on (the view shows the last 3000 lines)
        let share = UIButton(type: .system); share.setTitle("Share full log", for: .normal); share.tintColor = Th.acc
        share.addAction(UIAction { [weak vc] _ in
            guard let vc else { return }
            let s = UIActivityViewController(activityItems: [PhoneClient.logURL], applicationActivities: nil)
            s.popoverPresentationController?.sourceView = share
            vc.present(s, animated: true)
        }, for: .touchUpInside)
        share.translatesAutoresizingMaskIntoConstraints = false
        vc.view.addSubview(tv); vc.view.addSubview(close); vc.view.addSubview(share)
        NSLayoutConstraint.activate([
            share.centerYAnchor.constraint(equalTo: close.centerYAnchor),
            share.leadingAnchor.constraint(equalTo: vc.view.safeAreaLayoutGuide.leadingAnchor, constant: 12),
            close.topAnchor.constraint(equalTo: vc.view.safeAreaLayoutGuide.topAnchor, constant: 6),
            close.trailingAnchor.constraint(equalTo: vc.view.safeAreaLayoutGuide.trailingAnchor, constant: -12),
            tv.topAnchor.constraint(equalTo: close.bottomAnchor, constant: 4),
            tv.leadingAnchor.constraint(equalTo: vc.view.safeAreaLayoutGuide.leadingAnchor, constant: 8),
            tv.trailingAnchor.constraint(equalTo: vc.view.safeAreaLayoutGuide.trailingAnchor, constant: -8),
            tv.bottomAnchor.constraint(equalTo: vc.view.bottomAnchor)])
        present(vc, animated: true) { tv.scrollRangeToVisible(NSRange(location: max(0, tv.text.count - 1), length: 1)) }
    }
}
