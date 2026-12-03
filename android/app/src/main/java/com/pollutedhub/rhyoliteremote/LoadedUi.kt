package com.pollutedhub.rhyoliteremote

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.PorterDuff
import android.graphics.PorterDuffColorFilter
import android.graphics.PorterDuffXfermode
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.os.Handler
import android.os.Looper
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

/** A mirrored UI (one that isn't Rhyolite): its parts with where they are, colours, text and images. */
class MirrorModel {
    var w = 0.0; var h = 0.0; var title = ""
    val nodes = HashMap<Int, JSONObject>()
    var order: List<Int> = emptyList()
    var index: Map<Int, Int> = emptyMap()
}

/** What the PC app's own window knows about the UI loaded in Roblox (the "hub" messages), kept for the phone. */
object Loaded {
    var game = false; var player = ""
    var libs = JSONArray(); var selected = ""
    var layout: JSONObject? = null
    val values = HashMap<String, Any?>()
    var shown = true
    var runText = ""
    val mirrors = HashMap<String, MirrorModel>()
    private val watchers = HashMap<String, MutableList<(Any?) -> Unit>>()
    /** "libs" / "layout" (redraw the sidebar and the page) or "mirror:<id>" */
    var onChange: ((String) -> Unit)? = null
    var onHint: ((String) -> Unit)? = null

    fun watch(k: String, f: (Any?) -> Unit) { watchers.getOrPut(k) { mutableListOf() }.add(f) }
    fun clearWatchers() = watchers.clear()
    fun value(k: String): Any? = values[k]

    fun handle(m: JSONObject) {
        when (m.optString("type")) {
            "game" -> { game = m.optBoolean("connected"); if (!game) { layout = null; libs = JSONArray(); mirrors.clear() }; onChange?.invoke("libs") }
            "hello" -> { player = m.optString("player"); onChange?.invoke("libs") }
            "libs" -> { libs = m.optJSONArray("libs") ?: JSONArray(); selected = m.opt("selected")?.toString() ?: ""; if (libs.length() == 0) layout = null; onChange?.invoke("libs") }
            "layout" -> {
                layout = m.optJSONObject("layout"); values.clear()
                m.optJSONObject("values")?.let { v -> v.keys().forEach { values[it] = v.opt(it) } }
                shown = m.optBoolean("shown", true)
                onChange?.invoke("layout")
            }
            "values" -> m.optJSONObject("values")?.let { v -> v.keys().forEach { k -> val x = v.opt(k); values[k] = x; watchers[k]?.toList()?.forEach { it(x) } } }
            "shown" -> { shown = m.optBoolean("shown"); onChange?.invoke("libs") }
            "mirror" -> { val id = applyMirror(m); onChange?.invoke("mirror:$id") }
            "hint", "error" -> onHint?.invoke(m.optString("text"))
            "run" -> { runText = m.optString("text") }
        }
    }

    /** the whole UI (older bridges), or only what changed */
    private fun applyMirror(m: JSONObject): String {
        val id = m.opt("id")?.toString() ?: ""
        val prev = mirrors[id]
        var mm = prev
        val whole = m.optJSONObject("mirror")
        if (whole != null) {
            mm = MirrorModel().apply { w = whole.optDouble("w"); h = whole.optDouble("h"); title = whole.optString("title") }
            val ns = whole.optJSONArray("nodes") ?: JSONArray(); val order = ArrayList<Int>()
            for (i in 0 until ns.length()) { val n = ns.optJSONObject(i) ?: continue; val k = n.optInt("i"); mm.nodes[k] = n; order.add(k) }
            mm.order = order
        } else {
            if (m.optBoolean("full") || mm == null) mm = MirrorModel().apply { w = prev?.w ?: 0.0; h = prev?.h ?: 0.0; title = prev?.title ?: ""; order = prev?.order ?: emptyList() }
            m.optJSONObject("head")?.let { hd -> if (hd.has("w")) mm.w = hd.optDouble("w"); if (hd.has("h")) mm.h = hd.optDouble("h"); if (hd.has("title")) mm.title = hd.optString("title") }
            m.optJSONArray("set")?.let { s -> for (i in 0 until s.length()) { val n = s.optJSONObject(i) ?: continue; mm.nodes[n.optInt("i")] = n } }
            m.optJSONArray("del")?.let { d -> for (i in 0 until d.length()) mm.nodes.remove(d.optDouble(i).toInt()) }
            m.optJSONArray("order")?.let { o -> mm.order = (0 until o.length()).map { o.optDouble(it).toInt() } }
        }
        if (m.has("order") || whole != null || mm.index.isEmpty()) mm.index = mm.order.withIndex().associate { it.value to it.index }
        mirrors[id] = mm
        return id
    }

    fun truthy(v: Any?): Boolean = when (v) {
        null, JSONObject.NULL -> false
        is Boolean -> v
        is Number -> v.toDouble() != 0.0
        is String -> v.isNotEmpty()
        else -> true
    }
    fun strings(v: Any?): List<String> = if (v is JSONArray) (0 until v.length()).map { v.optString(it) } else emptyList()
    fun clean(s: String?) = (s ?: "").replace(Regex("<[^>]*>"), "").replace("&lt;", "<").replace("&gt;", ">").replace("&amp;", "&")
}

/** what a loaded UI page needs from the screen */
interface LoadedHost {
    fun ui(m: JSONObject)
    fun pick(title: String, opts: List<String>, checked: Set<String>, done: (Int) -> Unit)
    fun prompt(title: String, value: String, hint: String, done: (String) -> Unit)
    fun toast(s: String)
}

/** a loaded Rhyolite / Obsidian UI's tab: its groupboxes, every element live (LayoutView on the PC) */
object LayoutPage {
    private val closed = HashSet<String>()

    fun build(ctx: Context, tabName: String, host: LoadedHost): View {
        Loaded.clearWatchers()
        val col = LinearLayout(ctx); col.orientation = LinearLayout.VERTICAL
        val layout = Loaded.layout ?: return Kit.text(ctx, "No UI loaded", 13.0, .5)
        val tabs = layout.optJSONArray("tabs") ?: JSONArray()
        var tab: JSONObject? = null
        for (i in 0 until tabs.length()) if (tabs.optJSONObject(i)?.optString("name") == tabName) tab = tabs.optJSONObject(i)
        val t = tab ?: tabs.optJSONObject(0) ?: return Kit.text(ctx, "Empty", 13.0, .5)
        val boxes = t.optJSONArray("boxes") ?: JSONArray()
        for (i in 0 until boxes.length()) {
            val b = boxes.optJSONObject(i) ?: continue
            col.addView(groupbox(ctx, b, Loaded.clean(b.optString("name")), t.optString("name") + "/" + b.optString("name"), host),
                LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { if (i > 0) topMargin = Th.dp(6) })
        }
        return col
    }

    private fun groupbox(ctx: Context, b: JSONObject, name: String, key: String, host: LoadedHost): View {
        val box = LinearLayout(ctx); box.orientation = LinearLayout.VERTICAL
        box.background = Kit.bgOf(Th.bg, Th.out, 12.0)
        val head = LinearLayout(ctx); head.orientation = LinearLayout.HORIZONTAL; head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(Th.dp(12), 0, Th.dp(12), 0); head.minimumHeight = Th.dp(40)
        head.addView(Kit.text(ctx, name, 15.0), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val arrow = Icons.view(ctx, "chevron-up", 16.0, Th.font)
        head.addView(arrow)
        val line = View(ctx); line.setBackgroundColor(Th.out)
        val body = LinearLayout(ctx); body.orientation = LinearLayout.VERTICAL; body.setPadding(Th.dp(8), Th.dp(8), Th.dp(8), Th.dp(8))
        val embed = b.opt("embed")
        if (embed != null && embed != JSONObject.NULL) {
            val entry = embed.toString()
            body.addView(MirrorView(ctx, entry, false, host), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
            if (!Loaded.mirrors.containsKey(entry)) body.addView(Kit.text(ctx, "Loading live view...", 12.0, .5))
        }
        val els = b.optJSONArray("elements") ?: JSONArray()
        for (i in 0 until els.length()) {
            val e = els.optJSONObject(i) ?: continue
            val v = element(ctx, e, host) ?: continue
            body.addView(v, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { if (body.childCount > 0) topMargin = Th.dp(8) })
        }
        if (els.length() == 0 && embed == null) body.addView(Kit.text(ctx, "Empty", 13.0, .5))
        fun show() { val c = key in closed; body.visibility = if (c) View.GONE else View.VISIBLE; line.visibility = body.visibility; arrow.rotation = if (c) 180f else 0f }
        show()
        head.isClickable = true; head.setOnClickListener { if (!closed.remove(key)) closed.add(key); show() }
        box.addView(head)
        box.addView(line, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, Th.dp(1)))
        box.addView(body)
        return box
    }

    private fun set(host: LoadedHost, k: String, v: Any?) {
        Loaded.values[k] = v
        host.ui(JSONObject().put("type", "set").put("k", k).put("v", v ?: JSONObject.NULL))
    }

    fun element(ctx: Context, e: JSONObject, host: LoadedHost): View? {
        val v: View = when (e.optString("t")) {
            "toggle" -> toggle(ctx, e, host)
            "slider" -> slider(ctx, e, host)
            "input" -> input(ctx, e, host)
            "dropdown" -> dropdown(ctx, e, host)
            "button" -> button(ctx, e, host)
            "label" -> label(ctx, e, host)
            "divider" -> divider(ctx, e)
            else -> Kit.text(ctx, e.optString("kind").let { if (it.isNotEmpty()) "($it)" else "" }, 13.0, .5)
        }
        if (e.optBoolean("disabled")) { v.alpha = .45f; v.isEnabled = false; disableAll(v) }
        return v
    }
    private fun disableAll(v: View) { v.isClickable = false; v.setOnClickListener(null); if (v is ViewGroup) for (i in 0 until v.childCount) disableAll(v.getChildAt(i)) }

    private fun toggle(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val k = e.optString("k"); val check = e.optString("variant") == "checkbox"
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL; row.minimumHeight = Th.dp(28)
        val sw = SwitchView(ctx, check)
        val text = Kit.text(ctx, Loaded.clean(e.optString("text")), 13.0, color = if (e.optBoolean("risky")) Th.risky else Th.font, wrap = true)
        val adds = addons(ctx, e.optJSONArray("addons"), host)
        if (check) { row.addView(sw); row.addView(text, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(8) }); row.addView(adds) }
        else { row.addView(text, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)); row.addView(adds); row.addView(sw, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(8) }) }
        fun show(v: Any?) { val on = Loaded.truthy(v); sw.on = on; text.alpha = if (on) 1f else .6f }
        sw.set(Loaded.truthy(Loaded.value(k))); text.alpha = if (sw.on) 1f else .6f
        Loaded.watch(k, ::show)
        row.isClickable = true
        row.setOnClickListener { val v = !Loaded.truthy(Loaded.value(k)); show(v); set(host, k, v) }
        return row
    }

    private fun addons(ctx: Context, list: JSONArray?, host: LoadedHost): View {
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
        if (list == null) return row
        for (i in 0 until list.length()) {
            val ad = list.optJSONObject(i) ?: continue
            val k = ad.optString("k")
            when (ad.optString("t")) {
                "key", "pad" -> {
                    val t = Kit.chip(ctx, keyName(Loaded.value(k)), Th.font, Th.main, Th.out)
                    Loaded.watch(k) { t.text = keyName(it) }
                    Kit.pressable(t) { host.toast("Change keybinds on the PC (it needs a keyboard)") }
                    row.addView(t, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(6) })
                }
                "color" -> {
                    val sw = View(ctx)
                    fun paint(v: Any?) { sw.background = Kit.bgOf(Th.parse("#" + ((v as? JSONObject)?.optString("hex") ?: "ffffff"), Color.WHITE), Th.out, 4.0) }
                    paint(Loaded.value(k)); Loaded.watch(k, ::paint)
                    Kit.pressable(sw) {
                        val cur = (Loaded.value(k) as? JSONObject)
                        host.prompt(Loaded.clean(ad.optString("title", "Colour")), "#" + (cur?.optString("hex") ?: "ffffff"), "#ff0000") { s ->
                            val hex = s.trim().removePrefix("#")
                            if (hex.length == 6 && hex.all { it.isDigit() || it.lowercaseChar() in 'a'..'f' }) {
                                val v = JSONObject().put("hex", hex.lowercase()).put("a", cur?.optDouble("a", 0.0) ?: 0.0); paint(v); set(host, k, v)
                            } else host.toast("Use a colour like #ff0000")
                        }
                    }
                    row.addView(sw, LinearLayout.LayoutParams(Th.dp(22), Th.dp(22)).apply { leftMargin = Th.dp(6) })
                }
            }
        }
        return row
    }
    private fun keyName(v: Any?): String {
        val k = (v as? JSONObject)?.optString("key") ?: ""
        return if (k.isEmpty()) "None" else mapOf("Return" to "Enter", "LeftShift" to "LShift", "RightShift" to "RShift", "LeftControl" to "LCtrl", "RightControl" to "RCtrl", "LeftAlt" to "LAlt", "RightAlt" to "RAlt")[k] ?: k
    }

    private fun slider(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val k = e.optString("k"); val min = e.optDouble("min"); val max = e.optDouble("max"); val round = e.optInt("rounding").coerceIn(0, 6)
        val suffix = Loaded.clean(e.optString("suffix")); val step = Math.pow(10.0, -round.toDouble())
        val col = LinearLayout(ctx); col.orientation = LinearLayout.VERTICAL
        val top = LinearLayout(ctx); top.orientation = LinearLayout.HORIZONTAL
        top.addView(Kit.text(ctx, Loaded.clean(e.optString("text")), 13.0, .8), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val value = Kit.text(ctx, "", 13.0, .8); top.addView(value)
        fun fmt(v: Double) = String.format(java.util.Locale.US, "%.${round}f", v)
        fun cur() = (Loaded.value(k) as? Number)?.toDouble() ?: min
        var lastSent = 0L
        val bar = BarSlider(ctx, min, max, step, cur(), null) { v -> set(host, k, v) }
        bar.onChange = { v -> value.text = fmt(v) + "/" + fmt(max) + suffix; val now = System.currentTimeMillis(); if (now - lastSent > 60) { lastSent = now; set(host, k, v) } }
        value.text = fmt(cur()) + "/" + fmt(max) + suffix
        Loaded.watch(k) { v -> if (!bar.dragging) { val d = (v as? Number)?.toDouble() ?: min; bar.value = d; bar.invalidate(); value.text = fmt(d) + "/" + fmt(max) + suffix } }
        col.addView(top); col.addView(bar)
        return col
    }

    private fun input(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val k = e.optString("k")
        val box = Kit.input(ctx, (Loaded.value(k) as? String) ?: "", Loaded.clean(e.optString("placeholder")))
        fun commit() { val cur = (Loaded.value(k) as? String) ?: ""; if (box.text.toString() != cur) set(host, k, box.text.toString()) }
        box.setOnEditorActionListener { _, _, _ -> commit(); box.clearFocus(); true }
        box.setOnFocusChangeListener { v, has -> v.background = Kit.bgOf(Th.main, if (has) Th.acc else Th.out, 8.0); if (!has) commit() }
        Loaded.watch(k) { v -> if (!box.hasFocus()) box.setText((v as? String) ?: "") }
        val text = Loaded.clean(e.optString("text"))
        if (text.isEmpty()) return box
        return LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL; addView(Kit.text(ctx, text, 13.0, .8)); addView(box, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(5) }) }
    }

    private fun dropdown(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val k = e.optString("k"); val multi = e.optBoolean("multi"); val values = Loaded.strings(e.opt("values"))
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
        row.background = Kit.bgOf(Th.main, Th.out, 8.0); row.setPadding(Th.dp(10), 0, Th.dp(8), 0); row.minimumHeight = Th.dp(34)
        val span = Kit.text(ctx, "", 13.0)
        row.addView(span, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)); row.addView(Icons.view(ctx, "chevron-down", 16.0, Th.font))
        fun show(v: Any?) { span.text = if (multi) Loaded.strings(v).let { if (it.isEmpty()) "---" else it.joinToString(", ") } else (v as? String) ?: "---" }
        show(Loaded.value(k)); Loaded.watch(k, ::show)
        fun open() {
            val cur = Loaded.value(k)
            val sel = if (multi) Loaded.strings(cur).toSet() else setOfNotNull(cur as? String)
            host.pick(Loaded.clean(e.optString("text", "Pick")), values, sel) { i ->
                val name = values[i]
                val v: Any? = if (multi) { val s = LinkedHashSet(Loaded.strings(Loaded.value(k))); if (!s.add(name)) s.remove(name); JSONArray(values.filter { it in s }) }
                else if ((Loaded.value(k) as? String) == name && e.optBoolean("allowNull")) null else name
                show(v); set(host, k, v)
                if (multi) open()
            }
        }
        Kit.pressable(row) { open() }
        val text = Loaded.clean(e.optString("text"))
        if (text.isEmpty()) return row
        return LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL; addView(Kit.text(ctx, text, 13.0, .8)); addView(row, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = Th.dp(5) }) }
    }

    private fun button(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val k = e.optString("k")
        fun press(sub: Boolean) { val m = JSONObject().put("type", "press").put("k", k); if (sub) m.put("sub", true); host.ui(m) }
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL
        row.addView(Kit.button(ctx, Loaded.clean(e.optString("text")), risky = e.optBoolean("risky")) { press(false) }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        e.optJSONObject("sub")?.let { sub -> row.addView(Kit.button(ctx, Loaded.clean(sub.optString("text")), risky = sub.optBoolean("risky")) { press(true) }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = Th.dp(8) }) }
        return row
    }

    private fun label(ctx: Context, e: JSONObject, host: LoadedHost): View {
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL
        row.addView(Kit.text(ctx, Loaded.clean(e.optString("text")), 13.0, .8, wrap = e.optBoolean("wrap")), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(addons(ctx, e.optJSONArray("addons"), host))
        return row
    }

    private fun divider(ctx: Context, e: JSONObject): View {
        val text = Loaded.clean(e.optString("text"))
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
        fun line() = View(ctx).apply { setBackgroundColor(Th.out) }
        row.addView(line(), LinearLayout.LayoutParams(0, Th.dp(1), 1f))
        if (text.isNotEmpty()) {
            row.addView(Kit.text(ctx, text, 12.0, .6).also { it.setPadding(Th.dp(8), 0, Th.dp(8), 0) })
            row.addView(line(), LinearLayout.LayoutParams(0, Th.dp(1), 1f))
        }
        return row
    }
}

/**
 * Draws one mirrored UI (an OffLoad) from its parts, and sends taps, drags, scrolling and typing back to it
 * (MirrorView on the PC). fill: as big as the space allows; otherwise as wide as its box.
 */
@SuppressLint("ViewConstructor")
class MirrorView(ctx: Context, val entry: String, private val fill: Boolean, private val host: LoadedHost) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val tp = TextPaint(Paint.ANTI_ALIAS_FLAG)
    private var scale = 1f; private var ox = 0f
    private val main = Handler(Looper.getMainLooper())
    private var queued = false

    init { tp.typeface = Typeface.DEFAULT }

    fun changed() { if (queued) return; queued = true; main.postOnAnimation { queued = false; requestLayout(); invalidate() } }
    private fun model() = Loaded.mirrors[entry]

    override fun onMeasure(ws: Int, hs: Int) {
        val w = MeasureSpec.getSize(ws)
        val m = model()
        if (fill || m == null || m.w <= 0) { setMeasuredDimension(w, if (fill) MeasureSpec.getSize(hs) else Th.dp(40)); return }
        val s = (w / m.w).toFloat().coerceIn(.2f, 1.5f)
        setMeasuredDimension(w, (m.h * s).toInt())
    }

    private fun rgba(hex: String?, transparency: Double): Int {
        val v = (hex ?: "ffffff").removePrefix("#").toLongOrNull(16) ?: 0xffffff
        return Color.argb(((1 - transparency).coerceIn(0.0, 1.0) * 255).toInt(), ((v shr 16) and 255).toInt(), ((v shr 8) and 255).toInt(), (v and 255).toInt())
    }
    private fun mul(a: String, b: String): String {
        val x = a.removePrefix("#").toLongOrNull(16) ?: 0xffffff; val y = b.removePrefix("#").toLongOrNull(16) ?: 0xffffff
        fun ch(s: Int) = (((x shr s) and 255) * ((y shr s) and 255) / 255)
        return String.format("%02x%02x%02x", ch(16), ch(8), ch(0))
    }
    private fun trackLike(o: JSONObject, ownImage: Boolean): Boolean {
        val h = o.optDouble("h"); val w = o.optDouble("w")
        val round = if (o.has("sh")) o.optDouble("sr") >= h * .4 else ownImage || o.optDouble("r") >= h * .4
        return h <= 40 && w >= h * 1.4 && w <= h * 3.2 && round
    }
    private fun pillish(n: JSONObject, m: MirrorModel): Boolean {
        if (trackLike(n, true)) return true
        val x = n.optDouble("x"); val y = n.optDouble("y"); val w = n.optDouble("w"); val h = n.optDouble("h")
        if (abs(w - h) > 4 || w > 40) return false
        for (o in m.nodes.values) if (o !== n && trackLike(o, false) && o.optDouble("h") <= h * 2.2 && o.optDouble("x") <= x + 1 && o.optDouble("y") <= y + 1 &&
            o.optDouble("x") + o.optDouble("w") >= x + w - 1 && o.optDouble("y") + o.optDouble("h") >= y + h - 1) return true
        return false
    }
    private fun dir(rot: Double, r: RectF): FloatArray {
        val a = Math.toRadians(rot); val c = cos(a) / 2; val s = sin(a) / 2
        return floatArrayOf((r.left + r.width() * (.5 - c)).toFloat(), (r.top + r.height() * (.5 - s)).toFloat(), (r.left + r.width() * (.5 + c)).toFloat(), (r.top + r.height() * (.5 + s)).toFloat())
    }

    override fun onDraw(c: Canvas) {
        val m = model() ?: return
        if (m.w <= 0 || m.h <= 0) return
        scale = if (fill) min((width - Th.dpf(16.0)) / m.w.toFloat(), (height - Th.dpf(16.0)) / m.h.toFloat()).coerceIn(.2f, 2f) else (width / m.w).toFloat().coerceIn(.2f, 1.5f)
        ox = ((width - m.w * scale) / 2).toFloat()
        c.save(); c.translate(ox, 0f); c.scale(scale, scale)
        c.clipRect(0f, 0f, m.w.toFloat(), m.h.toFloat())
        val ids = m.nodes.keys.sortedBy { m.index[it] ?: 0 }
        for (id in ids) { val n = m.nodes[id] ?: continue; try { node(c, n, m) } catch (_: Exception) { } }
        c.restore()
    }

    private fun node(c: Canvas, n: JSONObject, m: MirrorModel) {
        val x = n.optDouble("x").toFloat(); val y = n.optDouble("y").toFloat(); val w = max(0.0, n.optDouble("w")).toFloat(); val h = max(0.0, n.optDouble("h")).toFloat()
        val r = RectF(x, y, x + w, y + h)
        c.save()
        n.optJSONArray("c")?.let { cl -> if (cl.length() >= 4) c.clipRect(cl.optDouble(0).toFloat(), cl.optDouble(1).toFloat(), (cl.optDouble(0) + max(0.0, cl.optDouble(2))).toFloat(), (cl.optDouble(1) + max(0.0, cl.optDouble(3))).toFloat()) }
        val ro = n.optDouble("ro", 0.0); if (ro != 0.0) c.rotate(ro.toFloat(), r.centerX(), r.centerY())
        val g = n.optJSONArray("g")
        val fades = g?.optJSONArray(2)
        val layer = if (fades != null) c.saveLayer(r, null) else -1
        val rad = n.optDouble("r", 0.0).toFloat()
        val bg = n.optString("bg", ""); val bt = n.optDouble("bt", 0.0)
        if (bg.isNotEmpty()) {
            p.reset(); p.isAntiAlias = true; p.style = Paint.Style.FILL
            val stops = g?.optJSONArray(1)
            if (stops != null && stops.length() > 1) {
                val d = dir(g.optDouble(0, 0.0), r)
                val cols = IntArray(stops.length()); val pos = FloatArray(stops.length())
                for (i in 0 until stops.length()) { val st = stops.optJSONArray(i); cols[i] = rgba(mul(st.optString(1), bg), bt); pos[i] = st.optDouble(0).toFloat() }
                p.shader = LinearGradient(d[0], d[1], d[2], d[3], cols, pos, Shader.TileMode.CLAMP)
            } else p.color = rgba(bg, bt)
            c.drawRoundRect(r, rad, rad, p); p.shader = null
        }
        n.optJSONArray("s")?.let { s -> if (s.length() >= 3) {
            p.reset(); p.isAntiAlias = true; p.style = Paint.Style.STROKE; val th = s.optDouble(1).toFloat(); p.strokeWidth = th; p.color = rgba(s.optString(0), s.optDouble(2))
            val ins = RectF(r.left + th / 2, r.top + th / 2, r.right - th / 2, r.bottom - th / 2); c.drawRoundRect(ins, max(0f, rad - th / 2), max(0f, rad - th / 2), p)
        } }
        val ic = n.optString("ic", "ffffff"); val it = n.optDouble("it", 0.0)
        if (n.has("sh")) {
            p.reset(); p.isAntiAlias = true; p.color = rgba(ic, it); val sr = n.optDouble("sr").toFloat(); c.drawRoundRect(r, sr, sr, p)
        } else if (n.optString("im").isNotEmpty() && !n.has("sp")) {
            val bmp = Images.asset(n.optString("im")) { changed() }
            if (bmp != null) drawImage(c, bmp, r, n.optString("sc"), if (ic.lowercase() != "ffffff") rgba(ic, it) else null, it)
            else if (pillish(n, m)) { p.reset(); p.isAntiAlias = true; p.color = rgba(ic, it); val pr = min(w, h) / 2; c.drawRoundRect(r, pr, pr, p) }
        }
        val text = if (n.has("t")) n.optString("t") else if (n.optBoolean("box") && n.has("ph")) n.optString("ph") else null
        if (text != null && n.has("tc")) drawText(c, Loaded.clean(text), n, r)
        if (fades != null && layer >= 0) {
            val d = dir(g.optDouble(0, 0.0), r); val off = g.optDouble(3, 0.0)
            val cols = IntArray(fades.length()); val pos = FloatArray(fades.length())
            for (i in 0 until fades.length()) { val st = fades.optJSONArray(i); cols[i] = Color.argb(((1 - st.optDouble(1)) * 255).toInt().coerceIn(0, 255), 0, 0, 0); pos[i] = (st.optDouble(0) + off).toFloat().coerceIn(0f, 1f) }
            p.reset(); p.shader = LinearGradient(d[0], d[1], d[2], d[3], cols, pos, Shader.TileMode.CLAMP); p.xfermode = PorterDuffXfermode(PorterDuff.Mode.DST_IN)
            c.drawRect(r, p); p.xfermode = null; p.shader = null
            c.restoreToCount(layer)
        }
        c.restore()
    }

    private fun drawImage(c: Canvas, b: Bitmap, r: RectF, sc: String, tint: Int?, transparency: Double) {
        p.reset(); p.isAntiAlias = true; p.isFilterBitmap = true
        if (tint != null) p.colorFilter = PorterDuffColorFilter(tint, PorterDuff.Mode.SRC_IN) else p.alpha = ((1 - transparency) * 255).toInt().coerceIn(0, 255)
        val dst = when (sc) {
            "Fit" -> { val k = min(r.width() / b.width, r.height() / b.height); val w = b.width * k; val h = b.height * k; RectF(r.centerX() - w / 2, r.centerY() - h / 2, r.centerX() + w / 2, r.centerY() + h / 2) }
            "Crop" -> { val k = max(r.width() / b.width, r.height() / b.height); val w = b.width * k; val h = b.height * k; c.save(); c.clipRect(r); RectF(r.centerX() - w / 2, r.centerY() - h / 2, r.centerX() + w / 2, r.centerY() + h / 2) }
            else -> r
        }
        c.drawBitmap(b, null, dst, p)
        if (sc == "Crop") c.restore()
        p.colorFilter = null
    }

    private fun drawText(c: Canvas, s: String, n: JSONObject, r: RectF) {
        val ts = n.optDouble("ts", 14.0).toFloat()
        tp.textSize = ts
        tp.color = rgba(n.optString("tc"), if (n.has("t")) n.optDouble("tt", 0.0) else .5)
        val pd = n.optJSONArray("pd")
        val box = RectF(r.left + (pd?.optDouble(0)?.toFloat() ?: 1f), r.top + (pd?.optDouble(1)?.toFloat() ?: 0f), r.right - (pd?.optDouble(2)?.toFloat() ?: 1f), r.bottom - (pd?.optDouble(3)?.toFloat() ?: 0f))
        if (box.width() <= 1) return
        val ax = n.optString("ax"); val ay = n.optString("ay")
        val wrap = n.optBoolean("wr") && r.height() > ts * 1.7f
        val align = when (ax) { "Left" -> Layout.Alignment.ALIGN_NORMAL; "Right" -> Layout.Alignment.ALIGN_OPPOSITE; else -> Layout.Alignment.ALIGN_CENTER }
        if (wrap) {
            val l = StaticLayout.Builder.obtain(s, 0, s.length, tp, box.width().toInt()).setAlignment(align).setLineSpacing(0f, 1.1f).setIncludePad(false)
                .apply { if (n.optBoolean("tr")) { setEllipsize(TextUtils.TruncateAt.END); setMaxLines(max(1, (box.height() / (ts * 1.1f)).toInt())) } }.build()
            val top = when (ay) { "Top" -> box.top; "Bottom" -> box.bottom - l.height; else -> box.centerY() - l.height / 2f }
            c.save(); c.translate(box.left, top); l.draw(c); c.restore()
            return
        }
        var line = s.replace("\n", " ")
        var w = tp.measureText(line)
        if (w > box.width()) {
            if (n.optBoolean("tr")) { line = TextUtils.ellipsize(line, tp, box.width(), TextUtils.TruncateAt.END).toString(); w = tp.measureText(line) }
            else { tp.textSize = ts * box.width() / w; w = tp.measureText(line) }  // shrunk to fit, like the PC's Viewbox
        }
        val fm = tp.fontMetrics
        val x = when (ax) { "Left" -> box.left; "Right" -> box.right - w; else -> box.centerX() - w / 2 }
        val th = fm.descent - fm.ascent
        val y = when (ay) { "Top" -> box.top - fm.ascent; "Bottom" -> box.bottom - fm.descent; else -> box.centerY() - th / 2 - fm.ascent }
        c.drawText(line, x, y, tp)
    }

    /* ---------- input ---------- */
    private var down: FloatArray? = null; private var downId: Int? = null; private var downBox = false
    private var lastMove = 0L; private var twoFinger = false; private var lastY2 = 0f

    private fun stage(x: Float, y: Float) = floatArrayOf(((x - ox) / scale), (y / scale))
    private fun boxAt(x: Float, y: Float): Int? {
        val m = model() ?: return null
        for (k in m.order.indices.reversed()) {
            val n = m.nodes[m.order[k]] ?: continue
            if (!(n.optBoolean("bn") || n.optBoolean("box"))) continue
            var nx = n.optDouble("x"); var ny = n.optDouble("y"); var nw = n.optDouble("w"); var nh = n.optDouble("h")
            n.optJSONArray("c")?.let { cl -> if (cl.length() == 4) { nx = cl.optDouble(0); ny = cl.optDouble(1); nw = cl.optDouble(2); nh = cl.optDouble(3) } }
            if (x >= nx && y >= ny && x <= nx + nw && y <= ny + nh) return m.order[k]
        }
        return null
    }
    private fun hitAt(x: Float, y: Float): Int? {
        val m = model() ?: return null
        for (k in m.order.indices.reversed()) {
            val n = m.nodes[m.order[k]] ?: continue
            if (n.optString("bg").isEmpty() && !n.has("sh") && n.optString("im").isEmpty()) continue
            val nx = n.optDouble("x"); val ny = n.optDouble("y")
            if (x >= nx && y >= ny && x <= nx + n.optDouble("w") && y <= ny + n.optDouble("h")) return m.order[k]
        }
        return null
    }
    private fun msg(ev: String): JSONObject {
        val e: Any = entry.toLongOrNull() ?: entry
        return JSONObject().put("type", "mirrorInput").put("e", e).put("ev", ev)
    }
    private fun r1(v: Float) = Math.round(v * 10) / 10.0

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (model() == null) return false
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                val (x, y) = stage(e.x, e.y).let { it[0] to it[1] }
                val id = boxAt(x, y) ?: hitAt(x, y)
                down = floatArrayOf(x, y); downId = id; downBox = id != null && model()?.nodes?.get(id)?.optBoolean("box") == true; twoFinger = false
                host.ui(msg("down").put("x", r1(x)).put("y", r1(y)).put("id", id ?: JSONObject.NULL))
            }
            MotionEvent.ACTION_POINTER_DOWN -> { twoFinger = true; lastY2 = (e.getY(0) + e.getY(1)) / 2 }
            MotionEvent.ACTION_MOVE -> {
                if (twoFinger && e.pointerCount >= 2) {
                    val y = (e.getY(0) + e.getY(1)) / 2; val dy = (y - lastY2) / scale
                    if (abs(dy) > 6) { host.ui(msg("wheel").put("id", downId ?: JSONObject.NULL).put("dy", r1(-dy * 1.5f))); lastY2 = y }
                } else if (down != null && System.currentTimeMillis() - lastMove > 30) {
                    lastMove = System.currentTimeMillis()
                    val (x, y) = stage(e.x, e.y).let { it[0] to it[1] }
                    host.ui(msg("move").put("x", r1(x)).put("y", r1(y)).put("id", downId ?: JSONObject.NULL))
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                val d = down ?: return true
                val (x, y) = stage(e.x, e.y).let { it[0] to it[1] }
                val click = !twoFinger && sqrt(((x - d[0]) * (x - d[0]) + (y - d[1]) * (y - d[1])).toDouble()) < 6 && e.actionMasked == MotionEvent.ACTION_UP
                host.ui(msg("up").put("x", r1(x)).put("y", r1(y)).put("id", downId ?: JSONObject.NULL).put("click", click))
                val id = downId
                if (click && downBox && id != null) {
                    val n = model()?.nodes?.get(id)
                    host.prompt("Type", n?.optString("t") ?: "", n?.optString("ph") ?: "") { v -> host.ui(msg("text").put("id", id).put("value", v)) }
                }
                down = null; twoFinger = false
            }
        }
        return true
    }
}
