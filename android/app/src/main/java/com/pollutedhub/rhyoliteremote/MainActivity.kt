package com.pollutedhub.rhyoliteremote

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.ActivityInfo
import android.graphics.BitmapFactory
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.Base64
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.FileProvider
import com.google.android.material.imageview.ShapeableImageView
import com.google.android.material.shape.ShapeAppearanceModel
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

/**
 * The PC app on a phone: the same sidebar (Instances with each Roblox, Accounts, Installation, every OffLoad
 * and the loaded UI's tabs, the music player, Load UI), the same pages, in the PC's theme. The PC builds the
 * pages and sends the Roblox windows' pictures; the phone draws them and sends back what's tapped.
 */
class MainActivity : AppCompatActivity(), PageHost, LoadedHost {
    private val http = OkHttpClient.Builder().connectTimeout(6, TimeUnit.SECONDS).readTimeout(0, TimeUnit.MILLISECONDS).pingInterval(10, TimeUnit.SECONDS).build()
    private val main = Handler(Looper.getMainLooper())
    private val prefs by lazy { getSharedPreferences("remote", MODE_PRIVATE) }

    private var socket: WebSocket? = null
    private var generation = 0
    private var live = false
    private var reconnecting = false
    private var retryDelay = 1000L
    private var connected = false          // got the first message from the PC this time
    private var shell: JSONObject? = null

    /** server pages: instances / accounts / accountSettings / install / options / load / limits:<pid>; local: offload:<id> / tab:<name> */
    private var page = "instances"
    private var lastPage: JSONObject? = null
    private var updateChecked = false
    private var pendingInstall: File? = null
    private var musicArt: android.graphics.Bitmap? = null
    private var musicArtKey = ""

    private lateinit var root: FrameLayout
    private lateinit var fx: FxView
    private lateinit var app: LinearLayout
    private lateinit var topBar: FrameLayout
    private lateinit var banner: TextView
    private lateinit var content: FrameLayout
    private lateinit var scrim: View
    private lateinit var side: FrameLayout
    private lateinit var overlays: FrameLayout
    private lateinit var liveLayer: FrameLayout
    private lateinit var toastView: TextView
    private lateinit var renderer: PageRenderer
    private var pageScroll: ScrollView? = null
    private var mirrorViews = ArrayList<MirrorView>()
    private var drawerOpen = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Th.init(this); Icons.init(this)
        renderer = PageRenderer(this, this)
        root = FrameLayout(this)
        fx = FxView(this)
        app = LinearLayout(this); app.orientation = LinearLayout.VERTICAL
        topBar = FrameLayout(this)
        banner = Kit.text(this, "", 12.0, wrap = true); banner.gravity = Gravity.CENTER; banner.setPadding(Th.dp(8), Th.dp(4), Th.dp(8), Th.dp(4)); banner.visibility = View.GONE
        content = FrameLayout(this)
        app.addView(topBar, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        app.addView(banner, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        app.addView(content, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        scrim = View(this); scrim.setBackgroundColor(Color.argb(140, 0, 0, 0)); scrim.visibility = View.GONE; scrim.setOnClickListener { drawer(false) }
        side = FrameLayout(this); side.visibility = View.INVISIBLE
        overlays = FrameLayout(this)
        liveLayer = FrameLayout(this); liveLayer.visibility = View.GONE
        toastView = Kit.text(this, "", 13.0, wrap = true); toastView.alpha = 0f; toastView.visibility = View.GONE
        root.addView(fx, FrameLayout.LayoutParams(-1, -1))
        root.addView(app, FrameLayout.LayoutParams(-1, -1))
        root.addView(scrim, FrameLayout.LayoutParams(-1, -1))
        root.addView(side, FrameLayout.LayoutParams(Th.dp(268), -1))
        root.addView(liveLayer, FrameLayout.LayoutParams(-1, -1))
        root.addView(overlays, FrameLayout.LayoutParams(-1, -1))
        root.addView(toastView, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL).apply { bottomMargin = Th.dp(48); leftMargin = Th.dp(24); rightMargin = Th.dp(24) })
        setContentView(root)
        colours()

        Frames.onWatch = { tiles, full -> send(JSONObject().put("type", "watch").put("tiles", JSONArray(tiles)).put("full", full)) }
        Frames.onAck = { socket?.send("{\"type\":\"ack\"}") }
        Loaded.onChange = { what -> loadedChanged(what) }
        Loaded.onHint = { toast(it) }

        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                when {
                    overlays.childCount > 0 -> overlays.removeViewAt(overlays.childCount - 1)
                    liveLayer.visibility == View.VISIBLE -> closeLive()
                    drawerOpen -> drawer(false)
                    connected && page != "instances" -> go(if (page.startsWith("limits:")) "instances" else if (page == "accountSettings") "accounts" else "instances")
                    else -> { isEnabled = false; onBackPressedDispatcher.onBackPressed() }
                }
            }
        })
        showConnect(if (savedPair() != null) "Connecting…" else "", false)
    }

    override fun onStart() {
        super.onStart()
        LinkService.stop(this)
        if (savedPair() != null) connect()
        if (!updateChecked) { updateChecked = true; checkUpdates(false) }
    }

    override fun onStop() {
        super.onStop()
        main.removeCallbacksAndMessages(null)
        generation++
        socket?.close(1000, null); socket = null; live = false
        // closed or in the background: keep a small link just for the PC's notifications
        if (!isChangingConfigurations) LinkService.start(this)
    }

    override fun onResume() {
        super.onResume()
        val f = pendingInstall
        if (f != null && canInstall()) { pendingInstall = null; install(f) }
    }

    /* ======================= look ======================= */

    private fun colours() {
        window.statusBarColor = Th.opaque(Th.bg); window.navigationBarColor = Th.opaque(Th.bg)
        fx.refresh()
        toastView.background = Kit.bgOf(Th.opaque(Th.main), Th.out, 10.0); toastView.setTextColor(Th.font)
        toastView.setPadding(Th.dp(14), Th.dp(8), Th.dp(14), Th.dp(8))
        banner.setBackgroundColor(Th.c("AccSoft")); banner.setTextColor(Th.font)
    }

    /* ======================= connection ======================= */

    /* ---------- saved PCs: every PC connected to, to pick again without typing ---------- */
    private fun savedPCs(): List<JSONObject> = try { JSONArray(prefs.getString("pcs", "[]")).let { a -> (0 until a.length()).mapNotNull { a.optJSONObject(it) } } } catch (_: Exception) { emptyList() }
    private fun rememberPC(name: String, os: String) {
        val (host, code) = savedPair() ?: return
        val list = savedPCs().filter { it.optString("host") != host }.toMutableList()
        list.add(0, JSONObject().put("host", host).put("code", code).put("name", name).put("os", os).put("at", System.currentTimeMillis()))
        prefs.edit().putString("pcs", JSONArray(list.take(12)).toString()).apply()
    }
    private fun forgetPC(host: String) = prefs.edit().putString("pcs", JSONArray(savedPCs().filter { it.optString("host") != host }).toString()).apply()

    private fun savedPair(): Pair<String, String>? {
        val h = prefs.getString("host", "") ?: ""; val c = prefs.getString("code", "") ?: ""
        return if (h.isNotEmpty() && c.isNotEmpty()) h to c else null
    }

    private fun connect() {
        val (host, code) = savedPair() ?: return
        val gen = ++generation
        socket?.cancel(); live = false
        val req = try { Request.Builder().url("ws://$host/control?code=" + URLEncoder.encode(code, "UTF-8")).build() }
        catch (e: IllegalArgumentException) { showConnect("That address doesn't look right (e.g. 192.168.1.20:5823)", true); return }
        socket = http.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) = ui(gen) {
                live = true; reconnecting = false; retryDelay = 1000; banner.visibility = View.GONE
                Notes.ask(this@MainActivity)
                send(JSONObject().put("type", "page").put("id", serverPage()))
                Frames.resend()
            }
            override fun onMessage(webSocket: WebSocket, text: String) {
                // pictures are decoded off the screen's thread
                if (text.startsWith("{\"type\":\"frame\"")) { frameMessage(text, gen); return }
                ui(gen) { message(text) }
            }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = ui(gen) { lost(0) }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = ui(gen) { lost(response?.code ?: 0) }
        })
    }
    private fun ui(gen: Int, f: () -> Unit) { main.post { if (gen == generation) f() } }

    private fun frameMessage(text: String, gen: Int) {
        try {
            val o = JSONObject(text); val pid = o.optLong("pid")
            if (o.optBoolean("none")) main.post { if (gen == generation) Frames.none(pid, o.optString("why")) }
            else Frames.frame(pid, o.optString("jpg"))
        } catch (_: Exception) { }
    }

    private fun lost(httpCode: Int) {
        live = false; socket = null
        if (httpCode == 403) { connected = false; showConnect("Wrong pairing code. Check it on the PC.", true); return }
        if (!connected) { showConnect("Couldn't reach the PC. Is Rhyolite open and on the same Wi-Fi?", true); return }
        reconnecting = true
        banner.text = "Reconnecting to the PC…"; banner.visibility = View.VISIBLE
        val gen = generation
        main.postDelayed({ if (gen == generation) connect() }, retryDelay)
        retryDelay = (retryDelay * 2).coerceAtMost(8000)
    }

    private fun send(o: JSONObject): Boolean { val s = socket ?: return false; if (!live) return false; return s.send(o.toString()) }

    private fun message(text: String) {
        val o = try { JSONObject(text) } catch (_: Exception) { return }
        when (o.optString("type")) {
            "shell" -> {
                val first = !connected
                connected = true
                val theme = o.optJSONObject("theme")
                var restyle = first
                if (theme != null && Th.apply(theme)) { restyle = true; prefs.edit().putString("theme", theme.toString()).apply() }
                if (o.optString("pc") != prefs.getString("pc", "")) prefs.edit().putString("pc", o.optString("pc")).apply()
                val oldShell = shell; shell = o
                if (first || oldShell?.optString("pc") != o.optString("pc") || oldShell?.optString("os") != o.optString("os")) rememberPC(o.optString("pc"), o.optString("os"))
                if (restyle) { colours(); renderer.reset(); buildChrome(); showPage() }
                else {
                    if (oldShell?.optJSONArray("instances")?.toString() != o.optJSONArray("instances")?.toString() || oldShell?.optBoolean("game") != o.optBoolean("game")) buildSide()
                    else updateMusic()
                    buildTop()
                }
            }
            "page" -> if (o.optString("id") == serverPage() && !isLocal()) { lastPage = o.optJSONObject("ui"); drawServerPage() }
            "hub" -> o.optJSONObject("m")?.let { Loaded.handle(it) }
            "art" -> {
                musicArtKey = o.optString("key")
                musicArt = try { val b = Base64.decode(o.optString("b64"), Base64.DEFAULT); BitmapFactory.decodeByteArray(b, 0, b.size) } catch (_: Exception) { null }
                updateMusic()
            }
            "ask" -> {
                val id = o.optInt("id"); val opts = o.optJSONArray("opts") ?: JSONArray()
                choose(o.optString("title"), o.optString("sub"), (0 until opts.length()).map { opts.optString(it) }, emptySet(),
                    { i -> send(JSONObject().put("type", "ask").put("id", id).put("i", i)) }, { send(JSONObject().put("type", "ask").put("id", id).put("i", -1)) })
            }
            "toast" -> toast(o.optString("text"))
            "notify" -> Notes.show(this, o.optString("title"), o.optString("text"))
            "lv" -> o.optJSONArray("v")?.let { a -> fx.levels(IntArray(a.length()) { a.optInt(it) }) }
            "copy" -> { (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("Rhyolite", o.optString("text"))); toast("Copied") }
            "open" -> try { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(o.optString("url")))) } catch (_: Exception) { }
        }
    }

    /* ======================= pages ======================= */

    private fun isLocal() = page.startsWith("offload:") || page.startsWith("tab:")
    private fun serverPage() = if (isLocal()) "local" else page

    private fun go(p: String) {
        if (page != p) { page = p; lastPage = null }
        drawer(false)
        send(JSONObject().put("type", "page").put("id", serverPage()))
        showPage(); buildTop(); buildSide()
    }

    private fun showPage() {
        if (!connected) return
        if (isLocal()) drawLocalPage() else drawServerPage()
    }

    private fun scrollHost(): ScrollView {
        val s = pageScroll
        if (s != null && s.parent == content) return s
        content.removeAllViews()
        val n = ScrollView(this); n.isFillViewport = true; n.isVerticalScrollBarEnabled = false
        content.addView(n, FrameLayout.LayoutParams(-1, -1))
        pageScroll = n
        return n
    }

    private fun drawServerPage() {
        val ui = lastPage
        val scroll = scrollHost()
        if (ui == null) {
            if (scroll.childCount == 0 || scroll.getChildAt(0).tag != "loading") {
                scroll.removeAllViews(); renderer.reset()
                scroll.addView(Kit.text(this, "Loading…", 13.0, .5).also { it.tag = "loading"; it.setPadding(Th.dp(16), Th.dp(16), Th.dp(16), Th.dp(16)) })
            }
            return
        }
        val v = renderer.render(ui)
        val holder: FrameLayout
        if (scroll.childCount == 1 && scroll.getChildAt(0).tag == "holder") holder = scroll.getChildAt(0) as FrameLayout
        else { scroll.removeAllViews(); holder = FrameLayout(this); holder.tag = "holder"; holder.setPadding(Th.dp(12), Th.dp(10), Th.dp(12), Th.dp(24)); scroll.addView(holder, FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT)) }
        if (holder.childCount != 1 || holder.getChildAt(0) !== v) { (v.parent as? ViewGroup)?.removeView(v); holder.removeAllViews(); holder.addView(v, FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT)) }
    }

    private fun drawLocalPage() {
        pageScroll = null; content.removeAllViews(); mirrorViews.clear(); renderer.reset()
        if (page.startsWith("offload:")) {
            val id = page.removePrefix("offload:")
            val col = LinearLayout(this); col.orientation = LinearLayout.VERTICAL
            val mv = MirrorView(this, id, true, this); mirrorViews.add(mv)
            col.addView(mv, LinearLayout.LayoutParams(-1, 0, 1f))
            col.addView(Kit.text(this, "Live view · sliders and dragging need its OffLoad tab open in Roblox (or popped out) · two fingers to scroll", 11.0, .5, wrap = true).also { it.gravity = Gravity.CENTER; it.setPadding(Th.dp(10), Th.dp(4), Th.dp(10), Th.dp(10)) })
            if (!Loaded.mirrors.containsKey(id)) col.addView(Kit.text(this, "Loading live view...", 12.0, .5).also { it.gravity = Gravity.CENTER }, 0)
            content.addView(col, FrameLayout.LayoutParams(-1, -1))
        } else {
            val tab = page.removePrefix("tab:")
            val scroll = ScrollView(this); scroll.isVerticalScrollBarEnabled = false
            val holder = FrameLayout(this); holder.setPadding(Th.dp(12), Th.dp(10), Th.dp(12), Th.dp(24))
            val v = LayoutPage.build(this, tab, this)
            holder.addView(v, FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT))
            scroll.addView(holder)
            content.addView(scroll, FrameLayout.LayoutParams(-1, -1))
            collectMirrors(v)
        }
    }
    private fun collectMirrors(v: View) { if (v is MirrorView) mirrorViews.add(v); if (v is ViewGroup) for (i in 0 until v.childCount) collectMirrors(v.getChildAt(i)) }

    private fun loadedChanged(what: String) {
        if (what.startsWith("mirror:")) { val id = what.removePrefix("mirror:"); mirrorViews.filter { it.entry == id }.forEach { it.changed() }; if (page == "offload:$id" && mirrorViews.isEmpty()) drawLocalPage(); return }
        buildSide(); buildTop()
        if (what == "layout" && page.startsWith("tab:")) drawLocalPage()
        if (what == "libs" && page.startsWith("offload:")) { val id = page.removePrefix("offload:"); if (!libList().any { it.optString("id") == id }) go("instances") }
    }

    /* ======================= chrome: top bar and sidebar ======================= */

    private fun buildChrome() { buildTop(); buildSide() }

    private fun pageTitle(): String = when {
        page == "instances" -> "Instances"
        page == "accounts" -> "Accounts"
        page == "accountSettings" -> "Account settings"
        page == "install" -> "Installation"
        page == "options" -> "Settings"
        page == "load" -> "Load UI"
        page.startsWith("limits:") -> "Limits"
        page.startsWith("offload:") -> libList().firstOrNull { it.optString("id") == page.removePrefix("offload:") }?.let { offloadName(it) } ?: "OffLoad"
        page.startsWith("tab:") -> Loaded.clean(page.removePrefix("tab:"))
        else -> "Rhyolite"
    }

    private fun buildTop() {
        topBar.removeAllViews()
        if (!connected) return
        val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(Th.dp(10), Th.dp(8), Th.dp(10), Th.dp(8))
        fun lp() = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(8) }
        row.addView(Kit.pill(this, Icons.view(this, "menu", 16.0, Th.font)) { drawer(true) })
        row.addView(Kit.text(this, pageTitle(), 16.0, bold = true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(10) })
        val hasUi = Loaded.game && (Loaded.layout != null || libList().any { it.optString("kind") == "mirror" })
        if (hasUi) {
            val sw = SwitchView(this); sw.set(Loaded.shown)
            val inner = LinearLayout(this); inner.orientation = LinearLayout.HORIZONTAL; inner.gravity = Gravity.CENTER_VERTICAL
            inner.addView(Kit.text(this, "In game", 12.0)); inner.addView(sw, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(6) })
            row.addView(Kit.pill(this, inner) { Loaded.shown = !Loaded.shown; sw.on = Loaded.shown; ui(JSONObject().put("type", "showInGame").put("shown", Loaded.shown)) }, lp())
        }
        row.addView(Kit.pill(this, Icons.view(this, "settings", 16.0, Th.font)) { go("options") }, lp())
        // Roblox connected (the bridge), like the app's connection pill
        val dot = View(this); dot.background = Kit.bgOf(if (Loaded.game) Color.parseColor("#3ad46a") else Color.parseColor("#e05050"), null, 4.0)
        row.addView(Kit.pill(this, dot.also { it.layoutParams = ViewGroup.LayoutParams(Th.dp(8), Th.dp(8)) }) {
            toast(if (Loaded.game) "Roblox connected" + (Loaded.player.let { if (it.isNotEmpty()) " · @$it" else "" }) else "Waiting for Roblox: run the bridge in your executor")
        }, lp())
        topBar.addView(row)
        val line = View(this); line.setBackgroundColor(Th.out)
        topBar.addView(line, FrameLayout.LayoutParams(-1, Th.dp(1), Gravity.BOTTOM))
    }

    private fun libList(): List<JSONObject> = (0 until Loaded.libs.length()).mapNotNull { Loaded.libs.optJSONObject(it) }
    private fun offloadName(l: JSONObject): String {
        val title = l.optString("title"); val i = title.indexOf(" · ")
        var name = Loaded.clean(if (i >= 0) title.substring(i + 3) else title)
        val u = name.indexOf('_'); if (u >= 2) name = name.substring(0, u)
        return name
    }

    private fun sideTab(icon: String, text: String, on: Boolean, click: () -> Unit): View {
        val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
        row.minimumHeight = Th.dp(42); row.setPadding(Th.dp(12), 0, Th.dp(12), 0)
        if (on) row.background = Kit.bgOf(Th.main, null, 12.0, 0.0)
        row.alpha = if (on) 1f else .6f
        row.addView(Icons.view(this, icon, 16.0, Th.acc))
        row.addView(Kit.text(this, text, 13.0), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(10) })
        Kit.pressable(row, click)
        return row
    }

    private fun buildSide() {
        side.removeAllViews()
        if (!connected) return
        side.background = Kit.bgOf(Th.opaque(Th.bg), null, 0.0, 0.0)
        val col = LinearLayout(this); col.orientation = LinearLayout.VERTICAL
        // title: logo + name
        val head = LinearLayout(this); head.orientation = LinearLayout.HORIZONTAL; head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(Th.dp(18), Th.dp(14), Th.dp(12), Th.dp(14))
        head.addView(ImageView(this).apply { setImageResource(R.drawable.logo) }, LinearLayout.LayoutParams(Th.dp(26), Th.dp(26)))
        head.addView(Kit.text(this, "Rhyolite", 16.0), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(10) })
        col.addView(head)
        col.addView(View(this).apply { setBackgroundColor(Th.out) }, LinearLayout.LayoutParams(-1, Th.dp(1)))

        val tabs = LinearLayout(this); tabs.orientation = LinearLayout.VERTICAL; tabs.setPadding(Th.dp(6), Th.dp(6), Th.dp(6), Th.dp(6))
        fun add(v: View) = tabs.addView(v, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = Th.dp(2) })
        val inst = shell?.optJSONArray("instances") ?: JSONArray()
        add(sideTab("layout-grid", "Instances", page == "instances" || page.startsWith("limits:")) { go("instances") })
        if (inst.length() > 0) {
            val list = LinearLayout(this); list.orientation = LinearLayout.VERTICAL; list.setPadding(Th.dp(14), Th.dp(2), Th.dp(4), Th.dp(6))
            for (i in 0 until inst.length()) {
                val p = inst.optJSONObject(i) ?: continue
                val r = LinearLayout(this); r.orientation = LinearLayout.HORIZONTAL; r.gravity = Gravity.CENTER_VERTICAL
                r.background = Kit.bgOf(Th.bg, Th.out, 8.0); r.setPadding(Th.dp(8), 0, Th.dp(8), 0); r.minimumHeight = Th.dp(36)
                val av = ShapeableImageView(this); av.shapeAppearanceModel = ShapeAppearanceModel.builder().setAllCornerSizes(Th.dpf(10.0)).build(); av.scaleType = ImageView.ScaleType.CENTER_CROP
                Images.avatar(av, p.optLong("userId"))
                r.addView(av, LinearLayout.LayoutParams(Th.dp(20), Th.dp(20)))
                r.addView(Kit.text(this, p.optString("name"), 12.0, .8), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(8) })
                val pid = p.optLong("pid"); val name = p.optString("name")
                Kit.pressable(r) { go("instances"); openLiveNamed(pid, name) }
                list.addView(r, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = Th.dp(3) })
            }
            tabs.addView(list)
        }
        add(sideTab("users", "Accounts", page == "accounts" || page == "accountSettings") { go("accounts") })
        add(sideTab("download", "Installation", page == "install") { go("install") })
        add(sideTab("smartphone", "Play on this phone", false) { drawer(false); startActivity(android.content.Intent(this, PhoneActivity::class.java)) })
        // each OffLoad (a UI loaded from the app) gets its own tab
        val libs = libList()
        for (l in libs.filter { it.optString("kind") == "mirror" }) {
            val id = l.optString("id")
            add(sideTab("app-window", offloadName(l), page == "offload:$id") {
                if (Loaded.selected != id) { Loaded.selected = id; ui(JSONObject().put("type", "select").put("id", l.opt("id"))) }
                go("offload:$id")
            })
        }
        // the loaded Rhyolite UI's own tabs
        val sel = libs.firstOrNull { it.optString("id") == Loaded.selected }
        val layout = Loaded.layout
        if (layout != null && sel?.optString("kind") != "mirror") {
            if (libs.size >= 2) {
                val names = libs.filter { it.optString("kind") != "mirror" }
                if (names.size >= 2) add(sideTab("layers", "UI: " + Loaded.clean(sel?.optString("title") ?: layout.optString("title")), false) {
                    pick("Show which UI", names.map { Loaded.clean(it.optString("title")) }, setOf(Loaded.clean(sel?.optString("title") ?: ""))) { i -> ui(JSONObject().put("type", "select").put("id", names[i].opt("id"))) }
                })
            }
            val ts = layout.optJSONArray("tabs") ?: JSONArray()
            for (i in 0 until ts.length()) {
                val t = ts.optJSONObject(i) ?: continue
                val name = t.optString("name")
                add(sideTab(t.optString("icon").ifEmpty { "circle-small" }, Loaded.clean(name), page == "tab:$name") { go("tab:$name") })
            }
        }
        val scroll = ScrollView(this); scroll.isVerticalScrollBarEnabled = false; scroll.addView(tabs)
        col.addView(scroll, LinearLayout.LayoutParams(-1, 0, 1f))
        // music player, Load UI, footer
        musicBox = LinearLayout(this).also { it.orientation = LinearLayout.VERTICAL }
        col.addView(musicBox, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(6); rightMargin = Th.dp(6) })
        updateMusic()
        col.addView(Kit.button(this, "Load UI", "plus") { go("load") }, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { setMargins(Th.dp(6), Th.dp(6), Th.dp(6), Th.dp(6)) })
        val foot = LinearLayout(this); foot.orientation = LinearLayout.HORIZONTAL; foot.gravity = Gravity.CENTER; foot.setPadding(Th.dp(6), Th.dp(6), Th.dp(6), Th.dp(10))
        val s = shell
        foot.addView(Kit.text(this, "PC v${s?.optString("app") ?: ""} · ", 11.0, .6))
        foot.addView(Kit.text(this, "phone app", 11.0, .6).also { it.paintFlags = it.paintFlags or android.graphics.Paint.UNDERLINE_TEXT_FLAG; Kit.pressable(it) { appSheet() } })
        col.addView(foot)
        side.addView(col, FrameLayout.LayoutParams(-1, -1))
        val edge = View(this); edge.setBackgroundColor(Th.out)
        side.addView(edge, FrameLayout.LayoutParams(Th.dp(1), -1, Gravity.END))
    }

    private var musicBox: LinearLayout? = null
    private fun updateMusic() {
        val box = musicBox ?: return
        box.removeAllViews()
        val m = shell?.optJSONObject("music") ?: return
        val card = LinearLayout(this); card.orientation = LinearLayout.VERTICAL
        card.background = Kit.bgOf(Th.main, Th.out, 12.0); card.setPadding(Th.dp(10), Th.dp(10), Th.dp(10), Th.dp(10))
        val top = LinearLayout(this); top.orientation = LinearLayout.HORIZONTAL; top.gravity = Gravity.CENTER_VERTICAL
        val art = ShapeableImageView(this); art.shapeAppearanceModel = ShapeAppearanceModel.builder().setAllCornerSizes(Th.dpf(8.0)).build(); art.scaleType = ImageView.ScaleType.CENTER_CROP
        art.setBackgroundColor(Th.bg)
        if (musicArt != null && m.optString("art") == musicArtKey) art.setImageBitmap(musicArt) else art.setImageDrawable(Icons.Icon("music", Th.acc))
        top.addView(art, LinearLayout.LayoutParams(Th.dp(42), Th.dp(42)))
        val info = LinearLayout(this); info.orientation = LinearLayout.VERTICAL
        info.addView(Kit.text(this, m.optString("title"), 12.0, bold = true))
        info.addView(Kit.text(this, listOf(m.optString("artist"), m.optString("app")).filter { it.isNotEmpty() }.joinToString(" · "), 11.0, .6))
        top.addView(info, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(10) })
        card.addView(top)
        val controls = LinearLayout(this); controls.orientation = LinearLayout.HORIZONTAL; controls.gravity = Gravity.CENTER
        fun small(icon: String, on: Boolean = false, click: () -> Unit) = FrameLayout(this).apply {
            addView(Icons.view(this@MainActivity, icon, 16.0, if (on) Color.parseColor("#3ad46a") else Th.font).also { it.layoutParams = FrameLayout.LayoutParams(Th.dp(16), Th.dp(16), Gravity.CENTER) })
            Kit.pressable(this, click)
        }
        fun lp(s: Int) = LinearLayout.LayoutParams(Th.dp(s), Th.dp(s)).apply { leftMargin = Th.dp(6); rightMargin = Th.dp(6) }
        val shuffle = m.optInt("shuffle", -1); val repeat = m.optInt("repeat", -1)
        if (shuffle >= 0) controls.addView(small("shuffle", shuffle == 1) { music("shuffle", if (shuffle == 1) 0.0 else 1.0) }, lp(30))
        controls.addView(small("skip-back") { music("prev", 0.0) }, lp(30))
        val play = FrameLayout(this); play.background = Kit.bgOf(Th.acc, null, 17.0, 0.0)
        play.addView(Icons.view(this, if (m.optBoolean("playing")) "pause" else "play", 16.0, Th.font).also { it.layoutParams = FrameLayout.LayoutParams(Th.dp(16), Th.dp(16), Gravity.CENTER) })
        Kit.pressable(play) { music("toggle", 0.0) }
        controls.addView(play, lp(34))
        controls.addView(small("skip-forward") { music("next", 0.0) }, lp(30))
        if (repeat >= 0) controls.addView(small(if (repeat == 1) "repeat-1" else "repeat", repeat != 0) { music("repeat", when (repeat) { 0 -> 2.0; 2 -> 1.0; else -> 0.0 }) }, lp(30))
        card.addView(controls, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(8) })
        val dur = m.optDouble("dur", -1.0); val pos = m.optDouble("pos", -1.0)
        if (dur > 0 && pos >= 0) {
            val bar = BarSlider(this, 0.0, dur, 1.0, pos, null) { v -> music("seek", v) }
            card.addView(bar)
            fun t(s: Double) = "%d:%02d".format((s / 60).toInt(), (s % 60).toInt())
            val times = LinearLayout(this); times.orientation = LinearLayout.HORIZONTAL
            times.addView(Kit.text(this, t(pos), 10.0, .55), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            times.addView(Kit.text(this, "-" + t(dur - pos), 10.0, .55))
            card.addView(times)
        }
        box.addView(card)
    }
    private fun music(what: String, v: Double) { send(JSONObject().put("type", "music").put("what", what).put("v", v)) }

    private fun drawer(open: Boolean) {
        if (!connected && open) return
        drawerOpen = open
        val w = Th.dp(268).toFloat()
        if (open) {
            buildSide()
            side.visibility = View.VISIBLE; side.translationX = -w; side.animate().translationX(0f).setDuration(180).start()
            scrim.visibility = View.VISIBLE; scrim.alpha = 0f; scrim.animate().alpha(1f).setDuration(180).start()
        } else if (side.visibility == View.VISIBLE) {
            side.animate().translationX(-w).setDuration(160).withEndAction { if (!drawerOpen) side.visibility = View.INVISIBLE }.start()
            scrim.animate().alpha(0f).setDuration(160).withEndAction { if (!drawerOpen) scrim.visibility = View.GONE }.start()
        }
    }

    /* ======================= pairing screen ======================= */

    private fun showConnect(status: String, error: Boolean) {
        connected = false; drawer(false); topBar.removeAllViews(); side.removeAllViews(); banner.visibility = View.GONE
        pageScroll = null; content.removeAllViews(); renderer.reset()
        val scroll = ScrollView(this); scroll.isFillViewport = true
        val col = LinearLayout(this); col.orientation = LinearLayout.VERTICAL; col.gravity = Gravity.CENTER_HORIZONTAL
        col.setPadding(Th.dp(16), Th.dp(36), Th.dp(16), Th.dp(20))
        col.addView(ImageView(this).apply { setImageResource(R.drawable.logo) }, LinearLayout.LayoutParams(Th.dp(64), Th.dp(64)))
        col.addView(Kit.text(this, "Rhyolite", 22.0, bold = true).also { it.setPadding(0, Th.dp(6), 0, 0) })
        col.addView(Kit.text(this, "Rhyolite on your phone", 13.0, .6))
        val card = LinearLayout(this); card.orientation = LinearLayout.VERTICAL; card.background = Kit.bgOf(Th.main, Th.out, 12.0)
        val head = LinearLayout(this); head.orientation = LinearLayout.HORIZONTAL; head.gravity = Gravity.CENTER_VERTICAL; head.setPadding(Th.dp(14), 0, Th.dp(14), 0); head.minimumHeight = Th.dp(42)
        head.addView(Icons.view(this, "monitor-smartphone", 16.0, Th.acc)); head.addView(Kit.text(this, "Connect to your PC", 15.0).also { it.setPadding(Th.dp(8), 0, 0, 0) })
        card.addView(head); card.addView(View(this).apply { setBackgroundColor(Th.out) }, LinearLayout.LayoutParams(-1, Th.dp(1)))
        val body = LinearLayout(this); body.orientation = LinearLayout.VERTICAL; body.setPadding(Th.dp(14), Th.dp(14), Th.dp(14), Th.dp(14))
        fun label(s: String) = Kit.text(this, s, 11.0, .5, bold = true).also { it.letterSpacing = .08f }
        val hostIn = Kit.input(this, prefs.getString("host", "") ?: "", "192.168.1.20:5823")
        hostIn.inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_URI
        val codeIn = Kit.input(this, prefs.getString("code", "") ?: "", "ABC123")
        codeIn.inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS
        codeIn.letterSpacing = .2f
        fun gap(v: View, top: Int) = body.addView(v, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(top) })
        gap(label("PC ADDRESS"), 0); gap(hostIn, 6); gap(label("PAIRING CODE"), 14); gap(codeIn, 6)
        val st = Kit.text(this, status, 13.0, if (error) 1.0 else .7, color = if (error) Th.risky else Th.font, wrap = true)
        st.visibility = if (status.isEmpty()) View.GONE else View.VISIBLE
        val go = {
            var host = hostIn.text.toString().trim(); var code = codeIn.text.toString().trim()
            val parts = host.split(Regex("\\s+")); if (parts.size >= 2) { host = parts[0]; code = parts[1] }
            host = host.removePrefix("ws://").removePrefix("http://").trimEnd('/'); code = code.uppercase()
            if (host.isEmpty() || code.isEmpty()) { st.text = "Enter the PC address and pairing code"; st.setTextColor(Th.risky); st.visibility = View.VISIBLE }
            else {
                prefs.edit().putString("host", host).putString("code", code).apply()
                (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).hideSoftInputFromWindow(codeIn.windowToken, 0)
                st.text = "Connecting…"; st.setTextColor(Th.withAlpha(Th.font, .7)); st.visibility = View.VISIBLE
                connect()
            }
        }
        codeIn.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_DONE) { go(); true } else false }
        gap(Kit.button(this, "Connect", "link", primary = true, heightDp = 40.0) { go() }, 18)
        gap(st, 12)
        card.addView(body)
        // the PCs connected to before: one tap to connect again
        val pcs = savedPCs()
        if (pcs.isNotEmpty()) {
            val box = LinearLayout(this); box.orientation = LinearLayout.VERTICAL; box.background = Kit.bgOf(Th.main, Th.out, 12.0); box.setPadding(Th.dp(12), Th.dp(12), Th.dp(12), Th.dp(12))
            val h = LinearLayout(this); h.orientation = LinearLayout.HORIZONTAL; h.gravity = Gravity.CENTER_VERTICAL
            h.addView(Icons.view(this, "history", 16.0, Th.acc)); h.addView(Kit.text(this, "Saved PCs", 15.0).also { it.setPadding(Th.dp(8), 0, 0, 0) })
            box.addView(h)
            for (pc in pcs) {
                val host = pc.optString("host"); val os = pc.optString("os"); val nm = pc.optString("name").ifEmpty { host }
                val kind = when (os) { "mac" -> "Mac"; "linux" -> "Linux"; "windows" -> "Windows PC"; else -> "PC" }
                val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
                row.background = Kit.bgOf(Th.bg, Th.out, 10.0); row.setPadding(Th.dp(10), Th.dp(8), Th.dp(8), Th.dp(8))
                row.addView(Icons.view(this, when (os) { "mac" -> "apple"; "linux" -> "server"; else -> "monitor" }, 20.0, Th.acc), LinearLayout.LayoutParams(Th.dp(20), Th.dp(20)))
                val texts = LinearLayout(this); texts.orientation = LinearLayout.VERTICAL; texts.setPadding(Th.dp(10), 0, Th.dp(8), 0)
                texts.addView(Kit.text(this, nm, 14.0, bold = true)); texts.addView(Kit.text(this, "$kind · $host", 11.0, .55))
                row.addView(texts, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                row.addView(Kit.iconButton(this, "x") { forgetPC(host); showConnect("", false) })
                Kit.pressable(row) {
                    prefs.edit().putString("host", host).putString("code", pc.optString("code")).apply()
                    hostIn.setText(host); codeIn.setText(pc.optString("code"))
                    st.text = "Connecting to $nm…"; st.setTextColor(Th.withAlpha(Th.font, .7)); st.visibility = View.VISIBLE
                    connect()
                }
                box.addView(row, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(8) })
            }
            col.addView(box, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(18) })
        }
        col.addView(card, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(18) })
        // Roblox on the phone itself (the WebClient), no PC needed
        val play = LinearLayout(this); play.orientation = LinearLayout.HORIZONTAL; play.gravity = Gravity.CENTER_VERTICAL
        play.background = Kit.bgOf(Th.main, Th.out, 12.0); play.setPadding(Th.dp(14), Th.dp(12), Th.dp(10), Th.dp(12))
        play.addView(Icons.view(this, "smartphone", 18.0, Th.acc))
        val playTexts = LinearLayout(this); playTexts.orientation = LinearLayout.VERTICAL; playTexts.setPadding(Th.dp(10), 0, Th.dp(6), 0)
        playTexts.addView(Kit.text(this, "Play on this phone", 15.0))
        playTexts.addView(Kit.text(this, "Roblox's WebClient on the phone itself: no PC needed, several accounts at once", 12.0, .6, wrap = true))
        play.addView(playTexts, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        play.addView(Icons.view(this, "chevron-right", 16.0, Th.font))
        Kit.pressable(play) { startActivity(android.content.Intent(this, PhoneActivity::class.java)) }
        col.addView(play, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(12) })
        val tips = LinearLayout(this); tips.orientation = LinearLayout.VERTICAL; tips.setPadding(Th.dp(4), Th.dp(14), Th.dp(4), 0)
        for (tip in listOf("On the PC: Rhyolite > Settings > Options > Device linking > Rhyolite Remote (Android).", "Its Copy button copies both: paste it into the address box.", "Both need to be on the same Wi-Fi."))
            tips.addView(LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; addView(Kit.text(this@MainActivity, "•  ", 13.0, .6)); addView(Kit.text(this@MainActivity, tip, 13.0, .8, wrap = true)) },
                LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = Th.dp(6) })
        col.addView(tips, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT))
        col.addView(View(this), LinearLayout.LayoutParams(1, 0, 1f))
        col.addView(Kit.text(this, "Rhyolite Remote ${Updater.currentName(this)} · check for updates", 11.0, .5).also { Kit.pressable(it) { checkUpdates(true) }; it.setPadding(0, Th.dp(16), 0, 0) })
        scroll.addView(col)
        content.addView(scroll, FrameLayout.LayoutParams(-1, -1))
    }

    /* ======================= live Roblox view ======================= */

    /** a game controller drives the Roblox that's big */
    private var pad: Pad? = null
    override fun dispatchGenericMotionEvent(ev: MotionEvent): Boolean = pad?.motion(ev) == true || super.dispatchGenericMotionEvent(ev)
    override fun dispatchKeyEvent(ev: android.view.KeyEvent): Boolean {
        val p = pad
        if (p != null && (ev.source and android.view.InputDevice.SOURCE_GAMEPAD == android.view.InputDevice.SOURCE_GAMEPAD || ev.source and android.view.InputDevice.SOURCE_JOYSTICK == android.view.InputDevice.SOURCE_JOYSTICK)) {
            if (ev.repeatCount == 0 && p.button(ev.keyCode, ev.action == android.view.KeyEvent.ACTION_DOWN)) return true
            if (ev.repeatCount > 0) return true
        }
        return super.dispatchKeyEvent(ev)
    }

    private fun openLiveNamed(pid: Long, name: String) {
        liveLayer.removeAllViews()
        pad?.release()
        pad = Pad { k, down -> send(JSONObject().put("type", "input").put("pid", pid).put("ev", if (down) "keydown" else "keyup").put("x", 0).put("y", 0).put("dy", 0).put("s", k)) }
        liveLayer.addView(LiveScreen.build(this, pid, name, { ev, x, y, dy, s -> send(JSONObject().put("type", "input").put("pid", pid).put("ev", ev).put("x", x).put("y", y).put("dy", dy).put("s", s)) },
            { closeLive() }, {
                prompt("Type into Roblox", "", "Text to type") { text -> if (text.isNotEmpty()) send(JSONObject().put("type", "input").put("pid", pid).put("ev", "text").put("s", text)) }
            }), FrameLayout.LayoutParams(-1, -1))
        liveLayer.visibility = View.VISIBLE
        Frames.full = pid
        // a phone turns sideways for it (the picture's shape); a tablet goes either way
        requestedOrientation = if (resources.configuration.smallestScreenWidthDp < 600) ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE else ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
    }
    private fun closeLive() {
        pad?.release(); pad = null
        liveLayer.visibility = View.GONE; liveLayer.removeAllViews(); Frames.fullView = null; Frames.full = 0
        requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
    }

    /* ======================= PageHost / LoadedHost ======================= */

    override fun act(id: String, v: Any?) { send(JSONObject().put("type", "act").put("id", id).put("v", v ?: JSONObject.NULL)) }
    override fun pick(title: String, opts: List<String>, checked: Set<String>, done: (Int) -> Unit) = choose(title, "", opts, checked, done, null)
    override fun openLive(pid: Long) {
        val name = shell?.optJSONArray("instances")?.let { a -> (0 until a.length()).mapNotNull { a.optJSONObject(it) }.firstOrNull { it.optLong("pid") == pid }?.optString("name") } ?: "Roblox"
        openLiveNamed(pid, name)
    }
    override fun ui(m: JSONObject) { send(JSONObject().put("type", "ui").put("m", m)) }
    override fun toast(s: String) {
        if (s.isBlank()) return
        toastView.text = s; toastView.visibility = View.VISIBLE
        toastView.animate().cancel(); toastView.alpha = 0f; toastView.translationY = Th.dpf(10.0)
        toastView.animate().alpha(1f).translationY(0f).setDuration(180).start()
        main.removeCallbacks(hideToast); main.postDelayed(hideToast, 2600)
    }
    private val hideToast = Runnable { toastView.animate().alpha(0f).setDuration(200).withEndAction { toastView.visibility = View.GONE }.start() }

    /* ======================= dialogs (the app's own pop-ups) ======================= */

    private fun modal(title: String, sub: String, body: View?, buttons: List<Pair<String, () -> Unit>>, onCancel: (() -> Unit)? = null): FrameLayout {
        val o = FrameLayout(this); o.setBackgroundColor(Color.argb(150, 0, 0, 0))
        val box = LinearLayout(this); box.orientation = LinearLayout.VERTICAL
        box.background = Kit.bgOf(Th.opaque(Th.bg), Th.out, 16.0); box.setPadding(Th.dp(16), Th.dp(16), Th.dp(16), Th.dp(16))
        box.isClickable = true
        box.addView(Kit.text(this, title, 16.0, bold = true, wrap = true))
        if (sub.isNotEmpty()) box.addView(Kit.text(this, sub, 12.0, .6, wrap = true).also { it.setPadding(0, Th.dp(2), 0, 0) })
        if (body != null) box.addView(body, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(12) })
        fun close() { overlays.removeView(o) }
        if (buttons.isNotEmpty()) {
            val row = LinearLayout(this); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.END
            buttons.forEachIndexed { i, (label, f) ->
                row.addView(Kit.button(this, label, primary = i == buttons.size - 1) { close(); f() }, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(8) })
            }
            box.addView(row, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(14) })
        }
        o.setOnClickListener { close(); onCancel?.invoke() }
        o.addView(box, FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER).apply { leftMargin = Th.dp(20); rightMargin = Th.dp(20) })
        overlays.addView(o, FrameLayout.LayoutParams(-1, -1))
        box.alpha = 0f; box.translationY = Th.dpf(8.0); box.animate().alpha(1f).translationY(0f).setDuration(160).start()
        return o
    }

    private fun choose(title: String, sub: String, opts: List<String>, checked: Set<String>, done: (Int) -> Unit, cancel: (() -> Unit)?) {
        val list = LinearLayout(this); list.orientation = LinearLayout.VERTICAL
        var o: FrameLayout? = null
        opts.forEachIndexed { i, s ->
            val on = s in checked
            val t = Kit.text(this, s, 13.0, if (on) 1.0 else .85, color = if (on) Th.acc else Th.font, wrap = true)
            t.background = Kit.bgOf(Th.main, if (on) Th.acc else Th.out, 10.0); t.setPadding(Th.dp(12), Th.dp(11), Th.dp(12), Th.dp(11))
            Kit.pressable(t) { o?.let { overlays.removeView(it) }; done(i) }
            list.addView(t, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { if (i > 0) topMargin = Th.dp(6) })
        }
        val scroll = ScrollView(this); scroll.addView(list)
        scroll.layoutParams = LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT)
        val holder = object : FrameLayout(this) {
            override fun onMeasure(ws: Int, hs: Int) { super.onMeasure(ws, MeasureSpec.makeMeasureSpec((resources.displayMetrics.heightPixels * .6).toInt(), MeasureSpec.AT_MOST)) }
        }
        holder.addView(scroll)
        o = modal(title, sub, holder, listOf("Cancel" to { cancel?.invoke(); Unit }), cancel)
    }

    override fun prompt(title: String, value: String, hint: String, done: (String) -> Unit) {
        val e = Kit.input(this, value, hint)
        var o: FrameLayout? = null
        e.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_DONE) { o?.let { overlays.removeView(it) }; hideKb(e); done(e.text.toString()); true } else false }
        o = modal(title, "", e, listOf("Cancel" to { hideKb(e) }, "OK" to { hideKb(e); done(e.text.toString()) }))
        e.requestFocus(); e.setSelection(e.text.length)
        main.postDelayed({ (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).showSoftInput(e, 0) }, 150)
    }
    private fun hideKb(v: View) { (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).hideSoftInputFromWindow(v.windowToken, 0) }

    /** the phone app itself: its version, updates, which PC */
    private fun appSheet() {
        drawer(false)
        val s = shell
        modal("Rhyolite Remote ${Updater.currentName(this)}", "Connected to ${s?.optString("pc") ?: "the PC"} · Rhyolite ${s?.optString("app") ?: ""}", null,
            listOf("Change PC" to {
                generation++; socket?.close(1000, null); socket = null; live = false
                prefs.edit().remove("code").apply(); Frames.clear(); LinkService.stop(this); showConnect("", false)
            }, (if (prefs.getBoolean("bgNotes", true)) "Notifications when closed: on" else "Notifications when closed: off") to {
                val on = !prefs.getBoolean("bgNotes", true); prefs.edit().putBoolean("bgNotes", on).apply()
                toast(if (on) "The PC's notifications will come in while the app is closed" else "Notifications only while the app is open")
            }, "Check for updates" to { checkUpdates(true) }))
    }

    /* ======================= updates ======================= */

    private fun checkUpdates(manual: Boolean) {
        if (manual) toast("Checking for updates…")
        Thread {
            val u = Updater.check(this)
            main.post {
                if (isFinishing) return@post
                when {
                    u != null -> modal("Update available", "Rhyolite Remote ${u.name}" + if (u.notes.isNotBlank()) "\n\n${u.notes}" else "", null, listOf("Later" to {}, "Update" to { downloadUpdate(u) }))
                    manual && Updater.lastError != null -> toast(Updater.lastError!!)
                    manual -> toast("You're on the newest version")
                }
            }
        }.start()
    }

    private fun downloadUpdate(u: Updater.Update) {
        val col = LinearLayout(this); col.orientation = LinearLayout.VERTICAL
        var pct = 0.0
        val bar = ProgBarLive(this)
        val txt = Kit.text(this, "Starting download…", 13.0, .7)
        col.addView(bar, LinearLayout.LayoutParams(-1, Th.dp(6))); col.addView(txt, LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(10) })
        val dlg = modal("Downloading ${u.name}", "", col, emptyList())
        dlg.setOnClickListener(null)
        Thread {
            try {
                val f = Updater.download(this, u) { p -> main.post { if (p >= 0) { pct = p / 100.0; bar.v = pct; bar.invalidate(); txt.text = "$p%" } } }
                main.post { overlays.removeView(dlg); install(f) }
            } catch (e: Exception) { main.post { overlays.removeView(dlg); toast(e.message ?: "Download failed") } }
        }.start()
    }

    private fun canInstall() = Build.VERSION.SDK_INT < 26 || packageManager.canRequestPackageInstalls()

    private fun install(f: File) {
        if (!canInstall()) {
            pendingInstall = f
            modal("One-time permission", "Android needs you to allow Rhyolite Remote to install its own updates. Turn on \"Allow from this source\", then come back.", null,
                listOf("Cancel" to { pendingInstall = null }, "Open settings" to { startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName"))) }))
            return
        }
        val uri = FileProvider.getUriForFile(this, "$packageName.files", f)
        startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
    }

}

class ProgBarLive(ctx: android.content.Context) : View(ctx) {
    var v = 0.0
    private val p = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG)
    override fun onDraw(c: android.graphics.Canvas) {
        val r = height / 2f
        p.color = Th.main; c.drawRoundRect(android.graphics.RectF(0f, 0f, width.toFloat(), height.toFloat()), r, r, p)
        p.color = Th.acc; c.drawRoundRect(android.graphics.RectF(0f, 0f, (width * v.coerceIn(0.0, 1.0)).toFloat(), height.toFloat()), r, r, p)
    }
}
