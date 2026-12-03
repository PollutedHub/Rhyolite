package com.pollutedhub.rhyoliteremote

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.LayoutInflater
import android.view.View
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.FileProvider
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.bottomnavigation.BottomNavigationView
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.floatingactionbutton.ExtendedFloatingActionButton
import com.google.android.material.progressindicator.LinearProgressIndicator
import com.google.android.material.snackbar.Snackbar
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
 * Pair once with this PC's LAN address + pairing code (Rhyolite → Options → Device linking →
 * "Rhyolite Remote (Android)"), then: Accounts (launch one, several or all, into a chosen game with a
 * chosen Roblox version) and Launched (what's running, its RAM/CPU/GPU, close it). Everything goes
 * through Rhyolite's "/control" socket on the PC (desktop/Core/Remote.cs); no Roblox runs here.
 */
class MainActivity : AppCompatActivity() {
    private val http = OkHttpClient.Builder()
        .connectTimeout(6, TimeUnit.SECONDS)
        .readTimeout(0, TimeUnit.MILLISECONDS)
        .pingInterval(10, TimeUnit.SECONDS)
        .build()
    private val main = Handler(Looper.getMainLooper())
    private val prefs by lazy { getSharedPreferences("remote", MODE_PRIVATE) }

    private var socket: WebSocket? = null
    private var generation = 0           // callbacks from an older socket are ignored
    private var live = false             // a socket is open right now
    private var reconnecting = false
    private var retryDelay = 1000L
    private var state: PcState? = null
    private var locked = false

    private var page = 0
    private var group = ""
    private val selected = LinkedHashSet<Long>()
    private var shownGroups: List<String>? = null
    private var updateChecked = false
    private var pendingInstall: File? = null

    // what the phone launches into; null = whatever the PC's Accounts tab has picked
    private var placeChoice: Long?
        get() = if (prefs.contains("place")) prefs.getLong("place", 0) else null
        set(v) { prefs.edit().apply { if (v == null) remove("place") else putLong("place", v) }.apply() }
    private var versionChoice: String?
        get() = prefs.getString("version", null)
        set(v) { prefs.edit().putString("version", v).apply() }

    private lateinit var root: View
    private lateinit var connectView: View
    private lateinit var mainView: View
    private lateinit var hostInput: EditText
    private lateinit var codeInput: EditText
    private lateinit var connectBtn: MaterialButton
    private lateinit var connectStatus: TextView
    private lateinit var pageTitle: TextView
    private lateinit var statusDot: View
    private lateinit var statusText: TextView
    private lateinit var accountsPage: View
    private lateinit var launchedPage: View
    private lateinit var lockView: View
    private lateinit var gameText: TextView
    private lateinit var versionPick: View
    private lateinit var versionText: TextView
    private lateinit var groupScroll: View
    private lateinit var groupChips: ChipGroup
    private lateinit var accountsEmpty: View
    private lateinit var launchedEmpty: View
    private lateinit var fab: ExtendedFloatingActionButton
    private lateinit var nav: BottomNavigationView
    private lateinit var statRunning: View
    private lateinit var statRam: View
    private lateinit var statCpu: View
    private lateinit var accAdapter: AccountAdapter
    private lateinit var insAdapter: InstanceAdapter

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        root = findViewById(R.id.root)
        connectView = findViewById(R.id.connectView)
        mainView = findViewById(R.id.mainView)
        hostInput = findViewById(R.id.hostInput)
        codeInput = findViewById(R.id.codeInput)
        connectBtn = findViewById(R.id.connectBtn)
        connectStatus = findViewById(R.id.connectStatus)
        pageTitle = findViewById(R.id.pageTitle)
        statusDot = findViewById(R.id.statusDot)
        statusText = findViewById(R.id.statusText)
        accountsPage = findViewById(R.id.accountsPage)
        launchedPage = findViewById(R.id.launchedPage)
        lockView = findViewById(R.id.lockView)
        gameText = findViewById(R.id.gameText)
        versionPick = findViewById(R.id.versionPick)
        versionText = findViewById(R.id.versionText)
        groupScroll = findViewById(R.id.groupScroll)
        groupChips = findViewById(R.id.groupChips)
        accountsEmpty = findViewById(R.id.accountsEmpty)
        launchedEmpty = findViewById(R.id.launchedEmpty)
        fab = findViewById(R.id.launchFab)
        nav = findViewById(R.id.bottomNav)
        statRunning = findViewById(R.id.statRunning)
        statRam = findViewById(R.id.statRam)
        statCpu = findViewById(R.id.statCpu)
        statRunning.findViewById<TextView>(R.id.statLabel).text = "RUNNING"
        statRam.findViewById<TextView>(R.id.statLabel).text = "RAM"
        statCpu.findViewById<TextView>(R.id.statLabel).text = "CPU"

        findViewById<TextView>(R.id.appVersion).text = "Rhyolite Remote ${Updater.currentName(this)}"
        hostInput.setText(prefs.getString("host", ""))
        codeInput.setText(prefs.getString("code", ""))
        connectBtn.setOnClickListener { connectFromForm() }
        codeInput.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_DONE || id == EditorInfo.IME_ACTION_GO) { connectFromForm(); true } else false }

        // accounts
        accAdapter = AccountAdapter(onAction = ::accountAction, onTap = ::accountTap, onLongPress = ::accountLongPress)
        findViewById<RecyclerView>(R.id.accountsList).apply {
            val cols = (resources.displayMetrics.widthPixels / resources.displayMetrics.density / 170).toInt().coerceIn(2, 5)
            layoutManager = GridLayoutManager(this@MainActivity, cols)
            adapter = accAdapter
            itemAnimator?.changeDuration = 120
        }
        insAdapter = InstanceAdapter(::confirmKill)
        findViewById<RecyclerView>(R.id.instancesList).apply {
            layoutManager = LinearLayoutManager(this@MainActivity)
            adapter = insAdapter
        }
        findViewById<View>(R.id.gamePick).setOnClickListener { pickGame() }
        versionPick.setOnClickListener { pickVersion() }
        fab.setOnClickListener { fabClick() }
        findViewById<ImageButton>(R.id.settingsBtn).setOnClickListener { showSettings() }
        nav.setOnItemSelectedListener { item ->
            page = if (item.itemId == R.id.nav_launched) 1 else 0
            render(); true
        }
        val pin = findViewById<EditText>(R.id.pinInput)
        findViewById<MaterialButton>(R.id.unlockBtn).setOnClickListener {
            send(JSONObject().put("type", "unlock").put("pin", pin.text.toString())); pin.setText("")
            hideKeyboard(pin)
        }

        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                when {
                    selected.isNotEmpty() -> { selected.clear(); render() }
                    page == 1 && mainView.visibility == View.VISIBLE -> nav.selectedItemId = R.id.nav_accounts
                    else -> { isEnabled = false; onBackPressedDispatcher.onBackPressed() }
                }
            }
        })

        if (savedPair() != null) { showConnect(); setConnectStatus("Connecting…", false) }
        else showConnect()
    }

    override fun onStart() {
        super.onStart()
        if (savedPair() != null) connect()
        if (!updateChecked) { updateChecked = true; checkUpdates(manual = false) }
    }

    override fun onStop() {
        super.onStop()
        // nothing to watch while the app isn't on screen; reconnects the moment it's back
        main.removeCallbacksAndMessages(null)
        generation++
        socket?.close(1000, null); socket = null; live = false
    }

    override fun onResume() {
        super.onResume()
        val f = pendingInstall
        if (f != null && canInstall()) { pendingInstall = null; install(f) }
    }

    /* =================== connection =================== */

    private fun savedPair(): Pair<String, String>? {
        val h = prefs.getString("host", "") ?: ""; val c = prefs.getString("code", "") ?: ""
        return if (h.isNotEmpty() && c.isNotEmpty()) h to c else null
    }

    private fun connectFromForm() {
        var host = hostInput.text.toString().trim()
        var code = codeInput.text.toString().trim()
        // the PC's Copy button gives "address:port CODE" in one go
        val parts = host.split(Regex("\\s+"))
        if (parts.size >= 2) { host = parts[0]; if (code.isEmpty() || parts[1].length >= 4) code = parts[1] }
        host = host.removePrefix("ws://").removePrefix("http://").trimEnd('/')
        code = code.uppercase()
        hostInput.setText(host); codeInput.setText(code)
        if (host.isEmpty() || code.isEmpty()) { setConnectStatus("Enter the PC address and pairing code", true); return }
        prefs.edit().putString("host", host).putString("code", code).apply()
        hideKeyboard(codeInput)
        state = null
        setConnectStatus("Connecting…", false)
        connect()
    }

    private fun connect() {
        val (host, code) = savedPair() ?: return
        val gen = ++generation
        socket?.cancel()
        live = false
        val req = try {
            Request.Builder().url("ws://$host/control?code=" + URLEncoder.encode(code, "UTF-8")).build()
        } catch (e: IllegalArgumentException) {
            setConnectStatus("That address doesn't look right (e.g. 192.168.1.20:5823)", true); showConnect(); return
        }
        socket = http.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) = ui(gen) {
                live = true; reconnecting = false; retryDelay = 1000; renderStatus()
            }
            override fun onMessage(webSocket: WebSocket, text: String) = ui(gen) { onMessage(text) }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = ui(gen) { lost(0) }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = ui(gen) { lost(response?.code ?: 0) }
        })
    }

    private fun ui(gen: Int, f: () -> Unit) { main.post { if (gen == generation) f() } }

    private fun lost(httpCode: Int) {
        live = false
        socket = null
        if (httpCode == 403) {
            state = null; showConnect()
            setConnectStatus("Wrong pairing code. Check it on the PC.", true)
            return
        }
        if (mainView.visibility != View.VISIBLE) {
            setConnectStatus("Couldn't reach the PC. Is Rhyolite open and on the same Wi-Fi?", true)
            return
        }
        // was connected: keep showing the last state and quietly retry
        reconnecting = true; renderStatus()
        val gen = generation
        main.postDelayed({ if (gen == generation) connect() }, retryDelay)
        retryDelay = (retryDelay * 2).coerceAtMost(8000)
    }

    private fun send(o: JSONObject): Boolean {
        val s = socket
        if (s == null || !live) { snack("Not connected to the PC"); return false }
        return s.send(o.toString())
    }

    private fun onMessage(text: String) {
        val o = try { JSONObject(text) } catch (_: Exception) { return }
        when (o.optString("type")) {
            "state" -> { state = PcState.parse(o); locked = false; showMain(); render() }
            "locked" -> { locked = true; showMain(); render() }
            "toast" -> snack(o.optString("text"))
        }
    }

    /* =================== screens =================== */

    private fun showConnect() {
        connectView.visibility = View.VISIBLE
        mainView.visibility = View.GONE
    }

    private fun showMain() {
        if (mainView.visibility == View.VISIBLE) return
        connectStatus.visibility = View.GONE
        connectView.visibility = View.GONE
        mainView.visibility = View.VISIBLE
        mainView.alpha = 0f
        mainView.animate().alpha(1f).setDuration(180).start()
    }

    private fun setConnectStatus(text: String, error: Boolean) {
        connectStatus.visibility = View.VISIBLE
        connectStatus.text = text
        connectStatus.setTextColor(getColor(if (error) R.color.red else R.color.dim))
        connectBtn.isEnabled = text != "Connecting…"
    }

    private fun renderStatus() {
        val s = state
        when {
            live -> { statusDot.setBackgroundResource(R.drawable.dot_green); statusText.text = if (s != null) "Connected · ${s.pc}" else "Connected" }
            reconnecting -> { statusDot.setBackgroundResource(R.drawable.dot_wait); statusText.text = "Reconnecting…" }
            else -> { statusDot.setBackgroundResource(R.drawable.dot_red); statusText.text = "Not connected" }
        }
    }

    private fun render() {
        renderStatus()
        pageTitle.text = if (page == 0) "Accounts" else "Launched"
        lockView.visibility = if (locked) View.VISIBLE else View.GONE
        accountsPage.visibility = if (!locked && page == 0) View.VISIBLE else View.GONE
        launchedPage.visibility = if (!locked && page == 1) View.VISIBLE else View.GONE
        val s = state ?: return
        if (locked) return

        // bottom nav badge: how many are running
        val badge = nav.getOrCreateBadge(R.id.nav_launched)
        badge.backgroundColor = getColor(R.color.acc)
        badge.badgeTextColor = getColor(R.color.text)
        badge.isVisible = s.instances.isNotEmpty()
        badge.number = s.instances.size

        renderAccounts(s)
        renderLaunched(s)
    }

    /* =================== accounts =================== */

    private fun renderAccounts(s: PcState) {
        // groups
        if (group.isNotEmpty() && group !in s.groups) group = ""
        if (shownGroups != s.groups) {
            shownGroups = s.groups
            groupChips.setOnCheckedStateChangeListener(null)
            groupChips.removeAllViews()
            for (g in listOf("") + s.groups) {
                val chip = layoutInflater.inflate(R.layout.chip_group, groupChips, false) as Chip
                chip.text = g.ifEmpty { "All" }
                chip.tag = g
                chip.id = View.generateViewId()
                groupChips.addView(chip)
                if (g == group) chip.isChecked = true
            }
            groupChips.setOnCheckedStateChangeListener { cg, ids ->
                val chip = ids.firstOrNull()?.let { cg.findViewById<Chip>(it) } ?: return@setOnCheckedStateChangeListener
                group = chip.tag as String; render()
            }
        }
        groupScroll.visibility = if (s.groups.isEmpty()) View.GONE else View.VISIBLE

        // game + version
        gameText.text = gameLabel(s)
        val vc = versionChoice
        if (vc != null && s.versions.none { it.key == vc }) versionChoice = null
        versionPick.visibility = if (s.versions.size >= 2) View.VISIBLE else View.GONE
        val v = s.versions.firstOrNull { it.key == versionChoice }
        versionText.text = when { v == null -> "Latest"; v.latest -> "Latest"; else -> "Old · " + shortVer(v.key) }

        // cards
        val running = s.instances.filter { it.userId > 0 }.associate { it.userId to it.pid }
        val ids = s.accounts.map { it.userId }.toSet()
        selected.retainAll(ids)
        val shown = s.accounts.filter { group.isEmpty() || it.group == group }
        val selecting = selected.isNotEmpty()
        accAdapter.submitList(shown.map {
            AccountRow(it, running[it.userId] ?: 0, it.userId in s.starting, it.userId in selected, selecting)
        })
        accountsEmpty.visibility = if (shown.isEmpty()) View.VISIBLE else View.GONE

        // floating button: launch the picked ones, or everything shown that isn't running yet
        val idle = launchable(shown, s)
        when {
            selecting -> { fab.text = "Launch ${selected.size}"; fab.show() }
            idle.size >= 2 -> { fab.text = if (group.isEmpty()) "Launch all (${idle.size})" else "Launch $group (${idle.size})"; fab.show() }
            else -> fab.hide()
        }
    }

    private fun launchable(list: List<Account>, s: PcState): List<Account> {
        val running = s.instances.map { it.userId }.toSet()
        return list.filter { !it.expired && it.userId !in running && it.userId !in s.starting }
    }

    private fun accountAction(row: AccountRow) {
        when {
            row.runningPid > 0 -> state?.instances?.firstOrNull { it.pid == row.runningPid }?.let { confirmKill(it) }
            !row.acc.expired && !row.starting -> launch(listOf(row.acc.userId))
        }
    }

    private fun accountTap(row: AccountRow) {
        if (selected.isEmpty()) return
        if (!selected.remove(row.acc.userId)) {
            if (row.acc.expired) { snack("${row.acc.name}'s login expired. Sign in again on the PC"); return }
            selected.add(row.acc.userId)
        }
        render()
    }

    private fun accountLongPress(row: AccountRow) {
        if (row.acc.expired) { snack("${row.acc.name}'s login expired. Sign in again on the PC"); return }
        if (!selected.remove(row.acc.userId)) selected.add(row.acc.userId)
        if (selected.size == 1) snack("Tap more accounts to launch them together")
        render()
    }

    private fun fabClick() {
        val s = state ?: return
        if (selected.isNotEmpty()) {
            launch(selected.toList()); selected.clear(); render(); return
        }
        val todo = launchable(s.accounts.filter { group.isEmpty() || it.group == group }, s)
        if (todo.isEmpty()) return
        MaterialAlertDialogBuilder(this)
            .setTitle("Launch ${todo.size} accounts?")
            .setMessage("Into ${gameLabel(s)}, one after another.")
            .setPositiveButton("Launch") { _, _ -> launch(todo.map { it.userId }) }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun launch(ids: List<Long>) {
        val o = JSONObject().put("type", "launch").put("userIds", JSONArray(ids))
        placeChoice?.let { o.put("place", it) }
        versionChoice?.let { o.put("version", it) }
        send(o)
    }

    /* =================== game / version pickers =================== */

    private fun gameLabel(s: PcState): String {
        val p = placeChoice ?: return s.targetLabel.ifEmpty { "Main menu" }
        if (p == 0L) return "Main menu"
        return s.games.firstOrNull { it.place == p }?.name ?: "Place $p"
    }

    private fun pickGame() {
        val s = state ?: return
        val labels = ArrayList<String>(); val values = ArrayList<Long?>()
        labels += "Same as the PC (${s.targetLabel.ifEmpty { "Main menu" }})"; values += null
        labels += "Main menu (no game)"; values += 0L
        for (g in s.games) { labels += g.name; values += g.place }
        val cur = placeChoice
        if (cur != null && cur != 0L && s.games.none { it.place == cur }) { labels += "Place $cur"; values += cur }
        labels += "Other place ID…"; values += -1L
        val checked = values.indexOf(cur).coerceAtLeast(0)
        MaterialAlertDialogBuilder(this)
            .setTitle("Launch into")
            .setSingleChoiceItems(labels.toTypedArray(), checked) { d, which ->
                d.dismiss()
                if (values[which] == -1L) askPlace() else { placeChoice = values[which]; render() }
            }
            .show()
    }

    private fun askPlace() {
        val view = layoutInflater.inflate(R.layout.dialog_input, null)
        val input = view.findViewById<EditText>(R.id.input)
        MaterialAlertDialogBuilder(this)
            .setTitle("Place ID")
            .setView(view)
            .setPositiveButton("Use") { _, _ ->
                val t = input.text.toString()
                // a bare number, or a roblox.com/games/<id>/... link
                val id = Regex("games/(\\d+)").find(t)?.groupValues?.get(1)?.toLongOrNull()
                    ?: Regex("\\d{3,}").find(t)?.value?.toLongOrNull()
                if (id == null) snack("That isn't a place ID or game link") else { placeChoice = id; render() }
            }
            .setNegativeButton("Cancel", null)
            .show()
        input.requestFocus()
    }

    private fun shortVer(k: String) = if (k.length > 14) k.take(14) + "…" else k

    private fun pickVersion() {
        val s = state ?: return
        if (s.versions.size < 2) return
        val labels = s.versions.map { (if (it.latest) "Latest · " else "Old · ") + it.label + "\n" + it.key }
        val keys = s.versions.map { it.key }
        val cur = versionChoice ?: s.versions.firstOrNull { it.latest }?.key
        MaterialAlertDialogBuilder(this)
            .setTitle("Which Roblox")
            .setSingleChoiceItems(labels.toTypedArray(), keys.indexOf(cur).coerceAtLeast(0)) { d, which ->
                d.dismiss()
                versionChoice = if (s.versions[which].latest) null else keys[which]
                render()
            }
            .show()
    }

    /* =================== launched =================== */

    private fun renderLaunched(s: PcState) {
        val list = s.instances.sortedBy { it.started }
        val ramMax = maxOf(2048.0, list.maxOfOrNull { it.ramMb.toDouble() } ?: 0.0)
        val cpuMax = maxOf(10.0, list.maxOfOrNull { it.cpu } ?: 0.0)
        val gpuMax = maxOf(10.0, list.maxOfOrNull { it.gpu } ?: 0.0)
        insAdapter.submitList(list.map { InstanceRow(it, ramMax, cpuMax, gpuMax) })
        launchedEmpty.visibility = if (list.isEmpty()) View.VISIBLE else View.GONE
        statRunning.findViewById<TextView>(R.id.statValue).text = list.size.toString()
        statRam.findViewById<TextView>(R.id.statValue).text = Fmt.ram(list.sumOf { it.ramMb })
        statCpu.findViewById<TextView>(R.id.statValue).text = Fmt.pct(list.sumOf { it.cpu })
    }

    private fun confirmKill(i: Instance) {
        MaterialAlertDialogBuilder(this)
            .setTitle("Close ${i.name.ifEmpty { "this Roblox" }}?")
            .setMessage("Roblox (PID ${i.pid}) will be closed on the PC.")
            .setPositiveButton("Close") { _, _ -> send(JSONObject().put("type", "kill").put("pid", i.pid)) }
            .setNegativeButton("Cancel", null)
            .show()
    }

    /* =================== settings =================== */

    private fun showSettings() {
        val sheet = BottomSheetDialog(this)
        val v = LayoutInflater.from(this).inflate(R.layout.sheet_settings, null)
        val s = state
        v.findViewById<TextView>(R.id.sheetPc).text = s?.pc?.ifEmpty { null } ?: (savedPair()?.first ?: "—")
        v.findViewById<TextView>(R.id.sheetPcInfo).text =
            (savedPair()?.first ?: "") + (if (s != null && s.app.isNotEmpty()) "  ·  Rhyolite ${s.app}" else "")
        v.findViewById<TextView>(R.id.sheetApp).text = "Rhyolite Remote ${Updater.currentName(this)}"
        v.findViewById<MaterialButton>(R.id.sheetUpdate).setOnClickListener { sheet.dismiss(); checkUpdates(manual = true) }
        v.findViewById<MaterialButton>(R.id.sheetDisconnect).setOnClickListener {
            sheet.dismiss()
            generation++; socket?.close(1000, null); socket = null; live = false; reconnecting = false
            main.removeCallbacksAndMessages(null)
            prefs.edit().remove("code").apply()
            state = null; shownGroups = null; selected.clear()
            codeInput.setText("")
            connectStatus.visibility = View.GONE
            connectBtn.isEnabled = true
            showConnect()
        }
        sheet.setContentView(v)
        sheet.show()
    }

    /* =================== updates =================== */

    private fun checkUpdates(manual: Boolean) {
        if (manual) snack("Checking for updates…")
        Thread {
            val u = Updater.check(this)
            main.post {
                if (isFinishing) return@post
                when {
                    u != null -> MaterialAlertDialogBuilder(this)
                        .setTitle("Update available")
                        .setMessage("Rhyolite Remote ${u.name}" + (if (u.notes.isNotBlank()) "\n\n${u.notes}" else ""))
                        .setPositiveButton("Update") { _, _ -> downloadUpdate(u) }
                        .setNegativeButton("Later", null)
                        .show()
                    manual && Updater.lastError != null -> snack(Updater.lastError!!)
                    manual -> snack("You're on the newest version")
                }
            }
        }.start()
    }

    private fun downloadUpdate(u: Updater.Update) {
        val v = layoutInflater.inflate(R.layout.dialog_progress, null)
        val bar = v.findViewById<LinearProgressIndicator>(R.id.progressBar)
        val txt = v.findViewById<TextView>(R.id.progressText)
        txt.text = "Starting download…"
        val dlg: AlertDialog = MaterialAlertDialogBuilder(this).setTitle("Downloading ${u.name}").setView(v).setCancelable(false).show()
        Thread {
            try {
                val f = Updater.download(this, u) { p ->
                    main.post {
                        if (p >= 0) { if (bar.isIndeterminate) { bar.visibility = View.INVISIBLE; bar.isIndeterminate = false; bar.visibility = View.VISIBLE }
                            bar.setProgressCompat(p, true); txt.text = "$p%" }
                    }
                }
                main.post { dlg.dismiss(); install(f) }
            } catch (e: Exception) {
                main.post { dlg.dismiss(); snack(e.message ?: "Download failed") }
            }
        }.start()
    }

    private fun canInstall() = Build.VERSION.SDK_INT < 26 || packageManager.canRequestPackageInstalls()

    private fun install(f: File) {
        if (!canInstall()) {
            // Android asks once: allow this app to install updates
            pendingInstall = f
            MaterialAlertDialogBuilder(this)
                .setTitle("One-time permission")
                .setMessage("Android needs you to allow Rhyolite Remote to install its own updates. Turn on \"Allow from this source\", then come back.")
                .setPositiveButton("Open settings") { _, _ ->
                    startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName")))
                }
                .setNegativeButton("Cancel") { _, _ -> pendingInstall = null }
                .show()
            return
        }
        val uri = FileProvider.getUriForFile(this, "$packageName.files", f)
        startActivity(Intent(Intent.ACTION_VIEW)
            .setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    /* =================== bits =================== */

    private fun snack(text: String) {
        if (text.isBlank()) return
        val sb = Snackbar.make(root, text, Snackbar.LENGTH_SHORT)
        if (mainView.visibility == View.VISIBLE) sb.anchorView = if (page == 0 && fab.isShown) fab else nav
        sb.setBackgroundTint(getColor(R.color.card2))
        sb.setTextColor(getColor(R.color.text))
        sb.show()
    }

    private fun hideKeyboard(v: View) {
        (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).hideSoftInputFromWindow(v.windowToken, 0)
        v.clearFocus()
    }
}
