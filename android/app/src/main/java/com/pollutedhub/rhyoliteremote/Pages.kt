package com.pollutedhub.rhyoliteremote

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import com.google.android.material.imageview.ShapeableImageView
import com.google.android.material.shape.ShapeAppearanceModel
import org.json.JSONArray
import org.json.JSONObject
import java.util.TreeMap

/** What a page needs from the screen around it. */
interface PageHost {
    fun act(id: String, v: Any?)
    fun pick(title: String, opts: List<String>, checked: Set<String>, done: (Int) -> Unit)
    fun prompt(title: String, value: String, hint: String, done: (String) -> Unit)
    fun openLive(pid: Long)
}

/**
 * Draws a page the PC built (UI/RemotePages.cs) as Android views in the app's look. A part that hasn't changed
 * since the last update keeps its view (and so its scroll position, its picture, the text being typed).
 */
class PageRenderer(private val ctx: Context, private val host: PageHost) {
    private var cache = TreeMap<String, Pair<String, View>>()
    private val main = Handler(Looper.getMainLooper())

    fun render(ui: JSONObject): View {
        val next = TreeMap<String, Pair<String, View>>()
        val v = build(ui, "r", next)
        cache = next
        return v
    }

    fun reset() { cache = TreeMap() }

    private fun detach(v: View) { (v.parent as? ViewGroup)?.removeView(v) }

    private fun build(o: JSONObject, path: String, next: TreeMap<String, Pair<String, View>>): View {
        val json = o.toString()
        val old = cache[path]
        val t = o.optString("t")
        // unchanged (or a text box being typed in): the same view, with everything under it
        if (old != null && (old.first == json || (t == "inp" && old.second.tag == "inp" && (old.second as EditText).hasFocus()) || (t == "num" && (old.second as? EditText)?.hasFocus() == true))) {
            detach(old.second)
            next[path] = old
            for ((k, e) in cache.subMap("$path/", "$path/￿")) next[k] = e
            return old.second
        }
        val v = make(o, t, path, next)
        if (o.has("op")) v.alpha = o.optDouble("op").toFloat()
        next[path] = json to v
        return v
    }

    private fun kids(o: JSONObject) = o.optJSONArray("k") ?: JSONArray()
    private fun fixed(t: String) = t in setOf("ic", "av", "img", "icb")

    private fun place(parentKind: String, child: View, o: JSONObject, index: Int, gap: Int) {
        val t = o.optString("t")
        val wd = if (o.has("wd")) Th.dp(o.optDouble("wd")) else null
        val ht = if (o.has("ht")) Th.dp(o.optDouble("ht")) else ViewGroup.LayoutParams.WRAP_CONTENT
        val m = o.optJSONArray("m")
        val lp: ViewGroup.MarginLayoutParams = when (parentKind) {
            "col" -> LinearLayout.LayoutParams(wd ?: if (fixed(t) || t == "chip" || o.optString("al") == "c" && t != "txt") ViewGroup.LayoutParams.WRAP_CONTENT else ViewGroup.LayoutParams.MATCH_PARENT, fixedH(child, o, ht)).apply {
                gravity = if (o.optString("al") == "c" || fixed(t)) Gravity.CENTER_HORIZONTAL else Gravity.START
                if (index > 0) topMargin = gap
            }
            "row" -> LinearLayout.LayoutParams(if (o.optInt("fl") == 1) 0 else wd ?: ViewGroup.LayoutParams.WRAP_CONTENT, fixedH(child, o, ht), if (o.optInt("fl") == 1) 1f else 0f).apply {
                gravity = Gravity.CENTER_VERTICAL
                if (index > 0) leftMargin = gap
            }
            "box" -> FrameLayout.LayoutParams(wd ?: ViewGroup.LayoutParams.MATCH_PARENT, fixedH(child, o, ht))
            else -> ViewGroup.MarginLayoutParams(wd ?: ViewGroup.LayoutParams.WRAP_CONTENT, fixedH(child, o, ht))
        }
        // a part with its own fixed size (icons, pictures, number boxes, theme cards) keeps it
        val existing = child.layoutParams
        if (existing != null && wd == null && existing.width > 0) lp.width = existing.width
        if (existing != null && !o.has("ht") && existing.height > 0) lp.height = existing.height
        if (m != null && m.length() == 4) {
            lp.leftMargin += Th.dp(m.optDouble(0)); lp.topMargin += Th.dp(m.optDouble(1)); lp.rightMargin += Th.dp(m.optDouble(2)); lp.bottomMargin += Th.dp(m.optDouble(3))
        }
        child.layoutParams = lp
    }
    private fun fixedH(child: View, o: JSONObject, ht: Int): Int = if (o.has("ht")) ht else ViewGroup.LayoutParams.WRAP_CONTENT

    private fun act(o: JSONObject): (() -> Unit)? { val a = o.optString("a"); return if (a.isEmpty()) null else ({ host.act(a, null) }) }

    private fun make(o: JSONObject, t: String, path: String, next: TreeMap<String, Pair<String, View>>): View {
        when (t) {
            "col", "row" -> {
                val l = LinearLayout(ctx)
                l.orientation = if (t == "col") LinearLayout.VERTICAL else LinearLayout.HORIZONTAL
                if (t == "row") l.gravity = Gravity.CENTER_VERTICAL
                val gap = Th.dp(o.optDouble("g", 0.0))
                val k = kids(o)
                for (i in 0 until k.length()) { val c = k.optJSONObject(i) ?: continue; val v = build(c, "$path/$i", next); place(t, v, c, l.childCount, gap); l.addView(v) }
                return l
            }
            "wrap" -> {
                val gap = Th.dp(o.optDouble("g", 0.0))
                val f = FlowLayout(ctx, gap)
                val k = kids(o)
                for (i in 0 until k.length()) { val c = k.optJSONObject(i) ?: continue; val v = build(c, "$path/$i", next); place("wrap", v, c, i, gap); f.addView(v) }
                return f
            }
            "grid" -> {
                val g = CardGrid(ctx, Th.dp(o.optDouble("min", 160.0)), Th.dp(o.optDouble("g", 10.0)), o.optInt("n", 0))
                val k = kids(o)
                for (i in 0 until k.length()) { val c = k.optJSONObject(i) ?: continue; val v = build(c, "$path/$i", next); v.layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT); g.addView(v) }
                return g
            }
            "box" -> {
                val f = FrameLayout(ctx)
                f.background = Kit.bgOf(Th.c(o.optString("bg", "Main")), Th.c(o.optString("ed", "Out")), o.optDouble("r", 12.0), o.optDouble("bw", 1.0))
                val p = Th.dp(o.optDouble("p", 0.0)); f.setPadding(p, p, p, p)
                o.optJSONObject("k")?.let { c -> val v = build(c, "$path/k", next); place("box", v, c, 0, 0); f.addView(v) }
                act(o)?.let { Kit.pressable(f, it) }
                return f
            }
            "txt" -> {
                val tv = Kit.text(ctx, o.optString("s"), o.optDouble("z", 13.0), o.optDouble("o", 1.0), o.optBoolean("b"), Th.c(o.optString("c", "Font")), o.optBoolean("w"))
                if (o.has("ls")) tv.letterSpacing = o.optDouble("ls").toFloat()
                if (o.optBoolean("mono")) tv.typeface = Th.mono
                if (o.optString("al") == "c") tv.gravity = Gravity.CENTER_HORIZONTAL
                return tv
            }
            "ic" -> return Icons.view(ctx, o.optString("n"), o.optDouble("z", 16.0), Th.c(o.optString("c", "Acc")))
            "btn" -> {
                val a = o.optString("a")
                val b = Kit.button(ctx, o.optString("s"), o.optString("ic").ifEmpty { null }, o.optBoolean("pr"), o.optBoolean("rk"), o.optDouble("h", 34.0),
                    if (a.isEmpty() || o.optBoolean("dis")) null else ({ host.act(a, null) }))
                return b
            }
            "icb" -> return Kit.iconButton(ctx, o.optString("ic"), o.optBoolean("rk"), o.optBoolean("on")) { host.act(o.optString("a"), null) }
            "sw" -> {
                val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
                row.setPadding(0, Th.dp(6), 0, Th.dp(6))
                val col = LinearLayout(ctx); col.orientation = LinearLayout.VERTICAL
                col.addView(Kit.text(ctx, o.optString("s"), 13.0, wrap = true))
                if (o.has("sub")) col.addView(Kit.text(ctx, o.optString("sub"), 11.0, .5, wrap = true).also { (it.layoutParams as? ViewGroup.MarginLayoutParams)?.topMargin = Th.dp(1) })
                row.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                val sw = SwitchView(ctx); sw.set(o.optBoolean("on"))
                row.addView(sw, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = Th.dp(10) })
                if (!o.optBoolean("lk")) { row.isClickable = true; row.setOnClickListener { sw.on = !sw.on; host.act(o.optString("a"), null) } }
                return row
            }
            "seg" -> {
                val f = FlowLayout(ctx, Th.dp(4))
                val opts = o.optJSONArray("o") ?: JSONArray()
                val cur = o.optString("v")
                val multi = o.optJSONArray("multi")?.let { a -> (0 until a.length()).map { a.optString(it) }.toSet() } ?: emptySet()
                for (i in 0 until opts.length()) {
                    val pair = opts.optJSONArray(i) ?: continue
                    val id = pair.optString(0); val on = id == cur || id in multi
                    val b = Kit.text(ctx, pair.optString(1), 12.0, color = if (on) Th.acc else Th.font)
                    b.gravity = Gravity.CENTER
                    b.background = Kit.bgOf(if (on) Th.c("AccSoft") else Th.bg, if (on) Th.acc else Th.out, 7.0)
                    b.setPadding(Th.dp(11), 0, Th.dp(11), 0); b.minHeight = Th.dp(30); b.alpha = if (on) 1f else .8f
                    b.layoutParams = ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, Th.dp(30))
                    Kit.pressable(b) { host.act(o.optString("a"), id) }
                    f.addView(b)
                }
                return f
            }
            "num" -> {
                val e = Kit.input(ctx, fmtNum(o.optDouble("v")), "")
                e.inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
                e.gravity = Gravity.CENTER
                e.layoutParams = ViewGroup.MarginLayoutParams(Th.dp(o.optDouble("w", 80.0)), ViewGroup.LayoutParams.WRAP_CONTENT)
                val min = o.optDouble("min"); val max = o.optDouble("max"); val a = o.optString("a")
                var last = o.optDouble("v"); var pending: Runnable? = null
                e.addTextChangedListener(object : TextWatcher {
                    override fun beforeTextChanged(s: CharSequence?, st: Int, c: Int, af: Int) {}
                    override fun onTextChanged(s: CharSequence?, st: Int, b: Int, c: Int) {}
                    override fun afterTextChanged(s: Editable?) {
                        val v = s?.toString()?.toDoubleOrNull() ?: return
                        if (v < min || v > max || v == last) return
                        pending?.let { main.removeCallbacks(it) }
                        pending = Runnable { last = v; host.act(a, v) }.also { main.postDelayed(it, 600) }
                    }
                })
                return e
            }
            "inp" -> {
                val e = Kit.input(ctx, o.optString("v"), o.optString("h"), o.optBoolean("pw"), o.optBoolean("ml"))
                e.tag = "inp"
                val a = o.optString("a"); var pending: Runnable? = null
                fun send(enter: Boolean) { host.act(a, JSONObject().put("v", e.text.toString()).put("enter", enter)) }
                e.addTextChangedListener(object : TextWatcher {
                    override fun beforeTextChanged(s: CharSequence?, st: Int, c: Int, af: Int) {}
                    override fun onTextChanged(s: CharSequence?, st: Int, b: Int, c: Int) {}
                    override fun afterTextChanged(s: Editable?) {
                        pending?.let { main.removeCallbacks(it) }
                        pending = Runnable { send(false) }.also { main.postDelayed(it, 300) }
                    }
                })
                if (!o.optBoolean("ml")) e.setOnEditorActionListener { _, id, _ ->
                    if (id == EditorInfo.IME_ACTION_DONE || id == EditorInfo.IME_ACTION_GO) { pending?.let { main.removeCallbacks(it) }; send(true); e.clearFocus(); hideKeyboard(e); true } else false
                }
                return e
            }
            "sl" -> {
                val labels = o.optJSONArray("lb")?.let { a -> (0 until a.length()).map { a.optString(it) } }
                val col = LinearLayout(ctx); col.orientation = LinearLayout.VERTICAL
                val value = Kit.text(ctx, "", 12.0, .8)
                value.gravity = Gravity.END
                val a = o.optString("a")
                val s = BarSlider(ctx, o.optDouble("min"), o.optDouble("max"), o.optDouble("st", 1.0).coerceAtLeast(0.0001), o.optDouble("v"), labels) { v -> host.act(a, v) }
                value.text = s.label()
                s.onChange = { value.text = s.label() }
                col.addView(value, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                col.addView(s, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                return col
            }
            "av", "img" -> {
                val size = Th.dp(o.optDouble("z", 40.0)); val r = Th.dpf(o.optDouble("r", 0.0))
                val iv = ShapeableImageView(ctx)
                iv.shapeAppearanceModel = ShapeAppearanceModel.builder().setAllCornerSizes(r).build()
                iv.scaleType = ImageView.ScaleType.CENTER_CROP
                iv.setBackgroundColor(Th.c("Bg"))
                iv.layoutParams = ViewGroup.MarginLayoutParams(size, size)
                if (t == "av") Images.avatar(iv, o.optLong("u")) else Images.url(iv, o.optString("u"))
                return iv
            }
            "line" -> { val v = View(ctx); v.setBackgroundColor(Th.out); v.minimumHeight = Th.dp(1); v.layoutParams = ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, Th.dp(1)); return LineHolder(ctx).also { it.addView(v, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, Th.dp(1))) } }
            "sp" -> return Filler(ctx)
            "chip" -> return Kit.chip(ctx, o.optString("s"), Th.c(o.optString("c", "Font")), Th.c(o.optString("bg", "Main")), Th.c(o.optString("ed", "Out")))
            "menu" -> {
                val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
                row.background = Kit.bgOf(Th.main, Th.out, 8.0)
                row.setPadding(Th.dp(12), 0, Th.dp(10), 0); row.minimumHeight = Th.dp(38)
                o.optString("ic").takeIf { it.isNotEmpty() }?.let { row.addView(Icons.view(ctx, it, 15.0, Th.acc).also { v -> (v.layoutParams as ViewGroup.MarginLayoutParams).rightMargin = Th.dp(8) }) }
                row.addView(Kit.text(ctx, o.optString("s"), 13.0), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                row.addView(Icons.view(ctx, "chevron-down", 15.0, Th.font))
                val opts = o.optJSONArray("o") ?: JSONArray()
                val list = (0 until opts.length()).map { opts.optString(it) }
                val cur = o.optJSONArray("v")?.let { a -> (0 until a.length()).map { a.optString(it) }.toSet() } ?: emptySet()
                Kit.pressable(row) { host.pick(o.optString("s"), list, cur) { i -> host.act(o.optString("a"), list[i]) } }
                return row
            }
            "prog" -> return ProgBar(ctx, o.optDouble("v"))
            "live" -> {
                val f = RatioFrame(ctx, o.optDouble("ar", 16 / 9.0))
                val pid = o.optLong("pid")
                f.background = Kit.bgOf(Th.bg, Th.out, 8.0)
                f.clipToOutline = true
                val lv = LiveView(ctx, pid)
                f.addView(lv, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
                Kit.pressable(f) { host.openLive(pid) }
                return f
            }
            "theme" -> {
                val col = LinearLayout(ctx); col.orientation = LinearLayout.VERTICAL
                col.background = Kit.bgOf(Th.main, if (o.optBoolean("on")) Th.acc else Th.out, 12.0)
                col.setPadding(Th.dp(8), Th.dp(8), Th.dp(8), Th.dp(8))
                col.addView(ThemeSwatch(ctx, o.optString("id"), o.optJSONArray("cols") ?: JSONArray()), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, Th.dp(54)))
                col.addView(Kit.text(ctx, o.optString("s"), 13.0, bold = true).also { it.setPadding(0, Th.dp(8), 0, 0) })
                col.layoutParams = ViewGroup.MarginLayoutParams(Th.dp(150), ViewGroup.LayoutParams.WRAP_CONTENT)
                Kit.pressable(col) { host.act(o.optString("a"), null) }
                return col
            }
            "swatch" -> {
                val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER_VERTICAL
                row.background = Kit.bgOf(Th.main, Th.out, 10.0); row.setPadding(Th.dp(6), Th.dp(6), Th.dp(10), Th.dp(6))
                val hex = o.optString("hex")
                val sq = View(ctx); sq.background = Kit.bgOf(Th.parse(hex, Color.WHITE), Th.out, 6.0)
                row.addView(sq, LinearLayout.LayoutParams(Th.dp(26), Th.dp(26)).apply { rightMargin = Th.dp(8) })
                row.addView(Kit.text(ctx, o.optString("s"), 13.0))
                Kit.pressable(row) { host.prompt(o.optString("s") + " colour", hex, "#7d55ff") { v -> host.act(o.optString("a"), v) } }
                return row
            }
        }
        return View(ctx)
    }

    private fun fmtNum(v: Double) = if (v == Math.floor(v)) v.toLong().toString() else v.toString()
    private fun hideKeyboard(v: View) {
        (ctx.getSystemService(Context.INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager).hideSoftInputFromWindow(v.windowToken, 0)
    }
}

class LineHolder(ctx: Context) : FrameLayout(ctx)

class ProgBar(ctx: Context, private val v: Double) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    override fun onMeasure(ws: Int, hs: Int) = setMeasuredDimension(MeasureSpec.getSize(ws), Th.dp(6))
    override fun onDraw(c: Canvas) {
        val r = height / 2f
        p.color = Th.main; c.drawRoundRect(RectF(0f, 0f, width.toFloat(), height.toFloat()), r, r, p)
        p.color = Th.acc; c.drawRoundRect(RectF(0f, 0f, (width * v.coerceIn(0.0, 1.0)).toFloat(), height.toFloat()), r, r, p)
    }
}

/** a theme's little picture, like the PC's theme cards */
class ThemeSwatch(ctx: Context, private val id: String, private val cols: JSONArray) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val meme by lazy { android.graphics.BitmapFactory.decodeResource(resources, R.drawable.sirmeme) }
    override fun onDraw(c: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val r = Th.dpf(8.0)
        val clip = android.graphics.Path().apply { addRoundRect(RectF(0f, 0f, w, h), r, r, android.graphics.Path.Direction.CW) }
        c.save(); c.clipPath(clip)
        when (id) {
            "sirmeme" -> {
                c.drawColor(Color.BLACK)
                meme?.let { b -> val bw = Th.dpf(80.0); val bh = bw * b.height / b.width; c.drawBitmap(b, null, RectF((w - bw) / 2, (h - bh) / 2, (w + bw) / 2, (h + bh) / 2), null) }
            }
            "synth" -> {
                c.drawColor(Color.parseColor("#0a0618"))
                val vals = intArrayOf(30, 55, 80, 62, 92, 70, 45, 70, 92, 62, 80, 55, 30)
                val bw = Th.dpf(5.0); val gap = Th.dpf(3.0); val total = vals.size * bw + (vals.size - 1) * gap
                var x = (w - total) / 2
                for (v in vals) {
                    val bh = h * .92f * v / 100f
                    p.shader = LinearGradient(0f, h, 0f, h - bh, Color.parseColor("#5b2bff"), Color.parseColor("#ff3fd8"), Shader.TileMode.CLAMP)
                    c.drawRoundRect(RectF(x, h - bh, x + bw, h), Th.dpf(2.0), Th.dpf(2.0), p); x += bw + gap
                }
                p.shader = null
            }
            "christmas" -> {
                p.shader = LinearGradient(0f, 0f, 0f, h, intArrayOf(Color.parseColor("#2a1418"), Color.parseColor("#0d2318"), Color.parseColor("#061009")), floatArrayOf(0f, .5f, 1f), Shader.TileMode.CLAMP)
                c.drawRect(0f, 0f, w, h, p); p.shader = null
                val rnd = java.util.Random(7)
                for (i in 0 until 26) { val rr = Th.dpf(1.0 + rnd.nextDouble() * 2) / 2; p.color = Color.argb(90 + rnd.nextInt(150), 255, 255, 255); c.drawCircle(rnd.nextFloat() * w, h * .18f + rnd.nextFloat() * h * .8f, rr, p) }
                val bulbs = listOf("#ff3b52", "#ffd166", "#3ddc84", "#5aa9ff", "#ff8a3d", "#ff3b52", "#ffd166")
                val step = Th.dpf(20.0); var x = (w - step * (bulbs.size - 1)) / 2
                for (b in bulbs) { p.color = Color.parseColor(b); c.drawOval(RectF(x - Th.dpf(3.0), Th.dpf(4.0), x + Th.dpf(3.0), Th.dpf(12.0)), p); x += step }
            }
            else -> for (i in 0 until 4) {
                p.color = Th.opaque(Th.parse(cols.optString(i), Color.BLACK))
                c.drawRect(w * i / 4, 0f, w * (i + 1) / 4, h, p)
            }
        }
        c.restore()
    }
}

/** room to fill in a row: takes the width it's given, no height of its own */
class Filler(ctx: android.content.Context) : View(ctx) {
    override fun onMeasure(ws: Int, hs: Int) = setMeasuredDimension(if (MeasureSpec.getMode(ws) == MeasureSpec.EXACTLY) MeasureSpec.getSize(ws) else 0, 0)
}
