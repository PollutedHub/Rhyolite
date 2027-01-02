package com.pollutedhub.rhyoliteremote

import android.content.Intent
import android.graphics.Typeface
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import com.google.android.material.imageview.ShapeableImageView
import com.google.android.material.shape.ShapeAppearanceModel

/**
 * "Play on this phone": Roblox's WebClient running on the phone itself, no PC needed. Install the
 * client, sign in accounts, launch one or several (each its own window), see what's running.
 */
class PhoneActivity : AppCompatActivity() {
    private val main = Handler(Looper.getMainLooper())
    private lateinit var body: LinearLayout
    private var busy = ""                   // install progress text, when installing
    private var latest: String? = null      // build id on GitHub, once checked
    private val picked = HashSet<Long>()    // accounts chosen to launch
    private var placeText = ""
    private var jobText = ""
    private var runningBox: LinearLayout? = null

    private val signIn = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        r.data?.getStringExtra("message")?.let { toast(it) }
        draw()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Th.init(this); Icons.init(this)
        window.statusBarColor = Th.opaque(Th.bg); window.navigationBarColor = Th.opaque(Th.bg)
        val root = FrameLayout(this); root.setBackgroundColor(Th.opaque(Th.bg))
        val scroll = ScrollView(this); scroll.isVerticalScrollBarEnabled = false
        body = LinearLayout(this); body.orientation = LinearLayout.VERTICAL; body.setPadding(Th.dp(14), Th.dp(12), Th.dp(14), Th.dp(28))
        scroll.addView(body)
        root.addView(scroll, FrameLayout.LayoutParams(-1, -1))
        setContentView(root)
        placeText = PhoneClient.recentPlaces(this).firstOrNull() ?: ""
        PhoneClient.accounts(this).firstOrNull()?.let { picked.add(it.userId) }
        draw()
    }

    override fun onResume() { super.onResume(); tick(); checkLatest() }

    /** looks for a newer WebClient each time this page is shown */
    private fun checkLatest() {
        if (!PhoneClient.supported() || busy.isNotEmpty()) return
        Thread { val id = PhoneClient.latestId(); main.post { if (id != null && id != latest) { latest = id; if (busy.isEmpty()) draw() } } }.start()
    }
    override fun onPause() { super.onPause(); main.removeCallbacksAndMessages(null) }

    /** the running list refreshes every 2 s while this is on screen */
    private fun tick() { drawRunning(); main.postDelayed(::tick, 2000) }

    /* ======================= layout helpers ======================= */

    private fun card(icon: String, title: String, right: View? = null): LinearLayout {
        val card = LinearLayout(this); card.orientation = LinearLayout.VERTICAL; card.background = Kit.bgOf(Th.main, Th.out, 12.0)
        val head = LinearLayout(this); head.orientation = LinearLayout.HORIZONTAL; head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(Th.dp(14), 0, Th.dp(10), 0); head.minimumHeight = Th.dp(44)
        head.addView(Icons.view(this, icon, 16.0, Th.acc))
        head.addView(Kit.text(this, title, 15.0).also { it.setPadding(Th.dp(8), 0, 0, 0) }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        if (right != null) head.addView(right)
        card.addView(head)
        card.addView(View(this).apply { setBackgroundColor(Th.out) }, LinearLayout.LayoutParams(-1, Th.dp(1)))
        val inner = LinearLayout(this); inner.orientation = LinearLayout.VERTICAL; inner.setPadding(Th.dp(14), Th.dp(12), Th.dp(14), Th.dp(14))
        card.addView(inner)
        body.addView(card, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(14) })
        return inner
    }
    private fun LinearLayout.add(v: View, top: Int = 8) = addView(v, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(top) })
    private fun label(s: String) = Kit.text(this, s, 11.0, .5, bold = true).also { it.letterSpacing = .08f }
    private fun note(s: String) = Kit.text(this, s, 12.0, .65, wrap = true)
    private fun buttons(vararg b: View): LinearLayout {
        val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL
        b.forEachIndexed { i, v -> row.addView(v, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { if (i > 0) leftMargin = Th.dp(8) }) }
        return row
    }
    private fun choice(opts: List<String>, sel: Int, pick: (Int) -> Unit): LinearLayout {
        val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL
        opts.forEachIndexed { i, s ->
            val on = i == sel
            val t = Kit.text(this, s, 13.0, if (on) 1.0 else .7, color = if (on) Th.font else Th.font)
            t.gravity = Gravity.CENTER; t.minHeight = Th.dp(32)
            t.background = Kit.bgOf(if (on) Th.withAlpha(Th.acc, .25) else Th.bg, if (on) Th.acc else Th.out, 8.0)
            Kit.pressable(t) { pick(i) }
            row.addView(t, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { if (i > 0) leftMargin = Th.dp(6) })
        }
        return row
    }
    private fun toast(s: String) = android.widget.Toast.makeText(this, s, android.widget.Toast.LENGTH_SHORT).show()
    private fun avatar(userId: Long, size: Int): ImageView {
        val av = ShapeableImageView(this); av.shapeAppearanceModel = ShapeAppearanceModel.builder().setAllCornerSizes(Th.dpf(size / 2.0)).build()
        av.scaleType = ImageView.ScaleType.CENTER_CROP; Images.avatar(av, userId)
        av.layoutParams = LinearLayout.LayoutParams(Th.dp(size), Th.dp(size))
        return av
    }

    /* ======================= page ======================= */

    private fun draw() {
        body.removeAllViews(); runningBox = null
        val head = LinearLayout(this); head.orientation = LinearLayout.HORIZONTAL; head.gravity = Gravity.CENTER_VERTICAL
        head.addView(Kit.pill(this, Icons.view(this, "arrow-left", 16.0, Th.font)) { finish() })
        head.addView(Kit.text(this, "Play on this phone", 17.0, bold = true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(10) })
        body.addView(head)

        if (!PhoneClient.supported()) {
            val c = card("smartphone", "WebClient")
            c.add(note("This needs a 64-bit (arm64) phone on Android 10 or newer."), 0)
            return
        }
        drawInstall()
        if (!PhoneClient.installed(this)) return
        drawAccounts()
        drawLaunch()
        val r = card("layout-grid", "Running")
        runningBox = r
        drawRunning()
        drawOptions()
    }

    private fun drawInstall() {
        val installed = PhoneClient.installed(this)
        val id = PhoneClient.buildId(this)
        val c = card("download", "WebClient")
        when {
            busy.isNotEmpty() -> c.add(Kit.text(this, busy, 13.0, .85), 0)
            !installed -> c.add(note("Roblox's web client, running natively on this phone: the same client Roblox runs in a browser, with Rhyolite's launcher, multi-instance and options around it. About 100 MB."), 0)
            else -> {
                val upd = latest != null && latest != id
                c.add(Kit.text(this, "Installed · build ${id.take(7)} · ${PhoneClient.sizeMb(this)} MB" + if (upd) " · update available" else if (latest == id) " · up to date" else "", 13.0, .8, wrap = true), 0)
            }
        }
        if (busy.isNotEmpty()) return
        val install = Kit.button(this, if (installed) "Update" else "Install", "download", primary = !installed || (latest != null && latest != id)) { install() }
        if (installed) c.add(buttons(install, Kit.button(this, "Remove", "trash", risky = true) {
            AlertDialog.Builder(this).setTitle("Remove the WebClient?").setMessage("Its cache goes too. Signed-in accounts stay.")
                .setPositiveButton("Remove") { _, _ -> PhoneClient.running(this).forEach { PhoneClient.stop(it) }; PhoneClient.uninstall(this); draw() }
                .setNegativeButton("Cancel", null).show()
        }), 12) else c.add(install, 12)
    }

    private fun install() {
        val open = PhoneClient.running(this)
        if (open.isNotEmpty()) {
            AlertDialog.Builder(this).setTitle("Close the running games?").setMessage("The WebClient can't be updated while a game is open.")
                .setPositiveButton("Close and update") { _, _ -> open.forEach { PhoneClient.stop(it) }; main.postDelayed({ install() }, 1200) }
                .setNegativeButton("Cancel", null).show()
            return
        }
        busy = "Downloading…"; draw()
        Thread {
            val err = try {
                PhoneClient.install(this) { p -> main.post { busy = if (p > 100) "Unpacking…" else if (p >= 0) "Downloading… $p%" else "Downloading…"; draw() } }
                null
            } catch (e: Exception) { e.message ?: "Install failed" }
            main.post { busy = ""; if (err != null) toast(err) else { latest = PhoneClient.buildId(this); toast("WebClient installed") }; draw() }
        }.start()
    }

    private fun drawAccounts() {
        val accs = PhoneClient.accounts(this)
        val c = card("users", "Accounts")
        if (accs.isEmpty()) c.add(note("Sign in with the Roblox accounts you want to play on this phone. They are stored encrypted on this phone only."), 0)
        for (a in accs) {
            val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
            val on = a.userId in picked
            row.background = Kit.bgOf(if (on) Th.withAlpha(Th.acc, .18) else Th.bg, if (on) Th.acc else Th.out, 10.0)
            row.setPadding(Th.dp(10), Th.dp(8), Th.dp(6), Th.dp(8))
            row.addView(avatar(a.userId, 30))
            val texts = LinearLayout(this); texts.orientation = LinearLayout.VERTICAL; texts.setPadding(Th.dp(10), 0, Th.dp(6), 0)
            texts.addView(Kit.text(this, a.display.ifEmpty { a.name }, 14.0, bold = true)); texts.addView(Kit.text(this, "@${a.name}", 11.0, .55))
            row.addView(texts, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            row.addView(SwitchView(this, true).also { it.set(on) })
            row.addView(Kit.iconButton(this, "x") {
                AlertDialog.Builder(this).setTitle("Remove ${a.name}?").setPositiveButton("Remove") { _, _ -> PhoneClient.removeAccount(this, a.userId); picked.remove(a.userId); draw() }
                    .setNegativeButton("Cancel", null).show()
            })
            Kit.pressable(row) { if (!picked.add(a.userId)) picked.remove(a.userId); draw() }
            c.add(row, if (c.childCount == 0) 0 else 6)
        }
        c.add(buttons(
            Kit.button(this, "Sign in", "log-in", primary = accs.isEmpty()) { signIn.launch(Intent(this, SignInActivity::class.java)) },
            Kit.button(this, "Paste cookie", "clipboard") { pasteCookie() }), 12)
    }

    private fun pasteCookie() {
        val input = Kit.input(this, "", ".ROBLOSECURITY")
        input.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
        val box = FrameLayout(this); box.setPadding(Th.dp(20), Th.dp(8), Th.dp(20), 0); box.addView(input)
        AlertDialog.Builder(this).setTitle("Add with a cookie").setView(box)
            .setPositiveButton("Add") { _, _ ->
                val v = input.text.toString()
                Thread {
                    val r = try { "Added " + PhoneClient.addCookie(this, v).name } catch (e: Exception) { e.message ?: "Couldn't add it" }
                    main.post { toast(r); draw() }
                }.start()
            }.setNegativeButton("Cancel", null).show()
    }

    private fun drawLaunch() {
        val accs = PhoneClient.accounts(this).filter { it.userId in picked }
        val c = card("play", "Play")
        c.add(label("GAME (PLACE ID)"), 0)
        val place = Kit.input(this, placeText, "e.g. 920587237")
        place.inputType = InputType.TYPE_CLASS_NUMBER
        place.addTextChangedListener(Watcher { placeText = it })
        c.add(place, 6)
        val recent = PhoneClient.recentPlaces(this).filter { it != placeText }
        if (recent.isNotEmpty()) {
            val flow = FlowLayout(this, Th.dp(6))
            for (p in recent) flow.addView(Kit.chip(this, p, Th.font, Th.bg, Th.out).also { Kit.pressable(it) { placeText = p; draw() } })
            c.add(flow, 6)
        }
        c.add(label("SERVER (OPTIONAL JOB ID)"), 12)
        val job = Kit.input(this, jobText, "join a specific server")
        job.addTextChangedListener(Watcher { jobText = it })
        c.add(job, 6)
        val what = when (accs.size) { 0 -> "Pick an account above"; 1 -> "Launch ${accs[0].name}"; else -> "Launch ${accs.size} accounts" }
        c.add(Kit.button(this, what, "play", primary = true, heightDp = 40.0) {
            if (accs.isEmpty()) { toast("Pick an account above"); return@button }
            if (latest != null && latest != PhoneClient.buildId(this) && !skipUpdate) {
                AlertDialog.Builder(this).setTitle("Update the WebClient first?").setMessage("A newer one is out, and it may fix problems with this one.")
                    .setPositiveButton("Update") { _, _ -> install() }
                    .setNegativeButton("Not now") { _, _ -> skipUpdate = true; toast("Press Launch again to play") }.show()
                return@button
            }
            var started = 0; var err: String? = null
            for (a in accs) try { PhoneClient.launch(this, a, placeText.trim(), jobText); started++ } catch (e: Exception) { err = e.message; break }
            if (err != null) toast(err!!) else if (started > 1) toast("Started $started games: switch between them in Recents")
        }, 14)
        c.add(note("Each game is its own window: switch in Recents, or use split screen to see two at once. Back opens the game menu."), 10)
    }

    private var skipUpdate = false

    private fun drawRunning() {
        val box = runningBox ?: return
        box.removeAllViews()
        val list = PhoneClient.running(this)
        if (list.isEmpty()) box.add(note("Nothing running."), 0)
        PhoneClient.lastEnded(this)?.let { e ->
            box.add(Kit.button(this, "${e.account.ifEmpty { "Slot ${e.slot}" }}: why did it close?", "file-text") { showReport(e.slot) }, if (box.childCount == 0) 0 else 6)
        }
        for (r in list) {
            val st = r.status
            val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
            row.background = Kit.bgOf(Th.bg, Th.out, 10.0); row.setPadding(Th.dp(10), Th.dp(8), Th.dp(6), Th.dp(8))
            row.addView(avatar(r.userId, 30))
            val texts = LinearLayout(this); texts.orientation = LinearLayout.VERTICAL; texts.setPadding(Th.dp(10), 0, Th.dp(6), 0)
            texts.addView(Kit.text(this, r.account.ifEmpty { "Slot ${r.slot}" }, 14.0, bold = true))
            val bits = arrayListOf(PhoneClient.stateText(st))
            if (st != null) {
                if (st.optDouble("fps", 0.0) > 0) bits.add("${st.optDouble("fps").toInt()} fps")
                if (st.optDouble("mem_ws_gb", 0.0) > 0) bits.add(String.format("%.1f GB", st.optDouble("mem_ws_gb")))
                if (st.optLong("uptime_s") > 0) bits.add(dur(st.optLong("uptime_s")))
            }
            texts.addView(Kit.text(this, bits.joinToString(" · "), 11.0, .6))
            row.addView(texts, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            row.addView(Kit.iconButton(this, "file-text") { showLog(r.slot) })
            row.addView(Kit.iconButton(this, "octagon-x", risky = true) { PhoneClient.stop(r); main.postDelayed({ drawRunning() }, 400) })
            Kit.pressable(row) { PhoneClient.open(this, r.slot) }
            box.add(row, if (box.childCount == 0) 0 else 6)
        }
    }

    private fun dur(s: Long) = if (s >= 3600) "${s / 3600}h ${s % 3600 / 60}m" else "${s / 60}m"

    private fun showReport(slot: Int) {
        val text = PhoneClient.report(this, slot)
        val t = TextView(this); t.typeface = Typeface.MONOSPACE; t.textSize = 10f; t.setTextColor(Th.font)
        t.text = text; t.setTextIsSelectable(true)
        val sv = ScrollView(this); sv.setPadding(Th.dp(12), Th.dp(8), Th.dp(12), 0); sv.addView(t)
        AlertDialog.Builder(this).setTitle("Why it closed").setView(sv).setPositiveButton("Close", null)
            .setNeutralButton("Copy") { _, _ ->
                (getSystemService(CLIPBOARD_SERVICE) as android.content.ClipboardManager).setPrimaryClip(android.content.ClipData.newPlainText("Rhyolite report", text))
                android.widget.Toast.makeText(this, "Copied", android.widget.Toast.LENGTH_SHORT).show()
            }.show()
    }

    private fun showLog(slot: Int) {
        val t = TextView(this); t.typeface = Typeface.MONOSPACE; t.textSize = 10f; t.setTextColor(Th.font)
        t.text = PhoneClient.report(this, slot); t.setTextIsSelectable(true)
        val sv = ScrollView(this); sv.setPadding(Th.dp(12), Th.dp(8), Th.dp(12), 0); sv.addView(t)
        sv.post { sv.fullScroll(View.FOCUS_DOWN) }
        AlertDialog.Builder(this).setTitle("Log · slot $slot").setView(sv).setPositiveButton("Close", null).show()
    }

    private fun drawOptions() {
        val o = PhoneClient.options(this)
        val c = card("settings", "Options")
        c.add(label("MEMORY SAVER"), 0)
        c.add(choice(listOf("Off", "Balanced", "Max"), o.memorySaver) { PhoneClient.setOption(this, "memorySaver", it); draw() }, 6)
        c.add(note("Lower texture detail and fewer worker threads: less RAM, so Android is less likely to close a game."), 6)
        c.add(label("RENDER QUALITY"), 14)
        val pct = Kit.text(this, "${(o.renderScale * 100).toInt()}%", 12.0, .7)
        val slider = BarSlider(this, 0.5, 1.5, 0.1, o.renderScale, null) { PhoneClient.setOption(this, "renderScale", it) }
        slider.onChange = { pct.text = "${(it * 100).toInt()}%" }
        val srow = LinearLayout(this); srow.orientation = LinearLayout.HORIZONTAL; srow.gravity = Gravity.CENTER_VERTICAL
        srow.addView(slider, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)); srow.addView(pct, LinearLayout.LayoutParams(Th.dp(48), ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(8) })
        c.add(srow, 6)
        c.add(note("100% is what Chrome draws on a phone. Lower is faster and blurrier."), 4)
        c.add(label("FPS CAP"), 14)
        val caps = listOf(0, 30, 45, 60)
        c.add(choice(listOf("Off", "30", "45", "60"), caps.indexOf(o.fpsCap).coerceAtLeast(0)) { PhoneClient.setOption(this, "fpsCap", caps[it]); draw() }, 6)
        val bg = LinearLayout(this); bg.orientation = LinearLayout.HORIZONTAL; bg.gravity = Gravity.CENTER_VERTICAL
        val texts = LinearLayout(this); texts.orientation = LinearLayout.VERTICAL
        texts.addView(Kit.text(this, "Keep running when switching apps", 14.0))
        texts.addView(note("Games off screen keep playing (shows a notification). Off: a game pauses until you come back."))
        bg.addView(texts, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val sw = SwitchView(this); sw.set(o.background); bg.addView(sw, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(10) })
        Kit.pressable(bg) { PhoneClient.setOption(this, "background", !o.background); draw() }
        c.add(bg, 16)
        c.add(note("Options apply to games you launch next."), 12)
    }
}

/** a TextWatcher that only cares about the new text */
class Watcher(private val f: (String) -> Unit) : android.text.TextWatcher {
    override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
    override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
    override fun afterTextChanged(s: android.text.Editable?) = f(s?.toString() ?: "")
}
