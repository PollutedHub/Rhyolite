package com.pollutedhub.rhyoliteremote

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.os.Handler
import android.os.Looper
import android.util.Base64
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.LinearLayout
import java.util.concurrent.Executors
import kotlin.math.abs
import kotlin.math.min

/** Roblox windows' pictures as they come in from the PC, and which ones are on screen (so the PC sends those). */
object Frames {
    private val bitmaps = HashMap<Long, Bitmap>()
    private val missing = HashMap<Long, String>()
    private val views = HashSet<LiveView>()
    private val decoder = Executors.newSingleThreadExecutor()
    private val main = Handler(Looper.getMainLooper())
    var full: Long = 0
        set(v) { field = v; changed() }
    var onWatch: ((List<Long>, Long) -> Unit)? = null
    var onAck: (() -> Unit)? = null
    var fullView: LiveFullView? = null
    private var lastSent = ""

    fun get(pid: Long) = bitmaps[pid]
    fun why(pid: Long) = missing[pid]

    fun frame(pid: Long, b64: String) {
        decoder.execute {
            val bytes = try { Base64.decode(b64, Base64.DEFAULT) } catch (_: Exception) { null }
            val bmp = bytes?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
            main.post {
                onAck?.invoke()
                if (bmp != null) {
                    bitmaps[pid] = bmp; missing.remove(pid)
                    views.filter { it.pid == pid }.forEach { it.invalidate() }
                    if (fullView?.pid == pid) fullView?.invalidate()
                }
            }
        }
    }
    fun none(pid: Long, why: String) {
        missing[pid] = why.ifEmpty { "No picture: the window may be minimised or hidden on the PC" }
        views.filter { it.pid == pid }.forEach { it.invalidate() }
        if (fullView?.pid == pid) fullView?.invalidate()
    }

    fun attach(v: LiveView) { views.add(v); changed() }
    fun detach(v: LiveView) { views.remove(v); changed() }
    fun changed() {
        val tiles = views.filter { it.isShown }.map { it.pid }.distinct().sorted()
        val key = tiles.joinToString(",") + "|" + full
        if (key == lastSent) return
        lastSent = key
        onWatch?.invoke(tiles, full)
    }
    fun resend() { lastSent = ""; changed() }
    fun clear() { bitmaps.clear(); missing.clear() }
}

/** one Roblox window's picture, fitted into its box */
class LiveView(ctx: Context, val pid: Long) : View(ctx) {
    private val p = Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG)
    var drawing: Bitmap? = null
    override fun onAttachedToWindow() { super.onAttachedToWindow(); Frames.attach(this) }
    override fun onDetachedFromWindow() { super.onDetachedFromWindow(); Frames.detach(this) }
    override fun onVisibilityChanged(changedView: View, visibility: Int) { super.onVisibilityChanged(changedView, visibility); Frames.changed() }
    override fun onDraw(c: Canvas) {
        val b = Frames.get(pid)
        drawing = b
        if (b == null) {
            p.color = Th.withAlpha(Th.font, .5); p.textSize = Th.dpf(12.0); p.typeface = Th.mono; p.textAlign = Paint.Align.CENTER
            val why = Frames.why(pid) ?: "Loading picture…"
            drawWrapped(c, why, width / 2f, height / 2f, width - Th.dpf(24.0))
            return
        }
        val k = min(width.toFloat() / b.width, height.toFloat() / b.height)
        val w = b.width * k; val h = b.height * k
        c.drawBitmap(b, null, RectF((width - w) / 2, (height - h) / 2, (width + w) / 2, (height + h) / 2), p)
    }
    private fun drawWrapped(c: Canvas, s: String, cx: Float, cy: Float, maxW: Float) {
        val words = s.split(" "); val lines = ArrayList<String>(); var line = ""
        for (w in words) { val t = if (line.isEmpty()) w else "$line $w"; if (p.measureText(t) > maxW && line.isNotEmpty()) { lines.add(line); line = w } else line = t }
        if (line.isNotEmpty()) lines.add(line)
        val lh = p.textSize * 1.3f; var y = cy - (lines.size - 1) * lh / 2 + p.textSize / 3
        for (l in lines) { c.drawText(l, cx, y, p); y += lh }
    }
}

/** one Roblox big, with its taps, drags, scrolling and typing going to it on the PC */
@SuppressLint("ViewConstructor")
class LiveFullView(ctx: Context, val pid: Long, private val send: (String, Double, Double, Double, String) -> Unit) : View(ctx) {
    private val p = Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG)
    private var img = RectF()
    private var downAt = 0L; private var downX = 0f; private var downY = 0f; private var lastMove = 0L
    private var pressed = false; private var twoFinger = false; private var lastY2 = 0f
    private val handler = Handler(Looper.getMainLooper())
    private var longPress: Runnable? = null

    override fun onDraw(c: Canvas) {
        c.drawColor(Color.BLACK)
        val b = Frames.get(pid)
        if (b == null) {
            p.color = Color.argb(140, 255, 255, 255); p.textSize = Th.dpf(13.0); p.typeface = Th.mono; p.textAlign = Paint.Align.CENTER
            c.drawText(Frames.why(pid) ?: "Loading picture…", width / 2f, height / 2f, p); return
        }
        val k = min(width.toFloat() / b.width, height.toFloat() / b.height)
        val w = b.width * k; val h = b.height * k
        img = RectF((width - w) / 2, (height - h) / 2, (width + w) / 2, (height + h) / 2)
        c.drawBitmap(b, null, img, p)
    }

    private fun nx(x: Float) = ((x - img.left) / img.width()).toDouble().coerceIn(0.0, 1.0)
    private fun ny(y: Float) = ((y - img.top) / img.height()).toDouble().coerceIn(0.0, 1.0)

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (img.width() <= 0) return true
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                downAt = System.currentTimeMillis(); downX = e.x; downY = e.y; pressed = false; twoFinger = false
                // press straight away (buttons react on press in most games); a held finger is a right click
                send("down", nx(e.x), ny(e.y), 0.0, ""); pressed = true
                longPress = Runnable { if (pressed && !twoFinger) { send("up", nx(downX), ny(downY), 0.0, ""); pressed = false; send("rdown", nx(downX), ny(downY), 0.0, ""); send("rup", nx(downX), ny(downY), 0.0, "") } }
                handler.postDelayed(longPress!!, 650)
            }
            MotionEvent.ACTION_POINTER_DOWN -> {
                longPress?.let { handler.removeCallbacks(it) }
                if (pressed) { send("up", nx(e.getX(0)), ny(e.getY(0)), 0.0, ""); pressed = false }
                twoFinger = true; lastY2 = (e.getY(0) + e.getY(1)) / 2
            }
            MotionEvent.ACTION_MOVE -> {
                if (abs(e.x - downX) > Th.dpf(8.0) || abs(e.y - downY) > Th.dpf(8.0)) longPress?.let { handler.removeCallbacks(it) }
                val now = System.currentTimeMillis()
                if (twoFinger && e.pointerCount >= 2) {
                    val y = (e.getY(0) + e.getY(1)) / 2; val dy = y - lastY2
                    if (abs(dy) > Th.dpf(12.0)) { send("wheel", nx(e.getX(0)), ny(y), (-dy / Th.density * 4).toDouble(), ""); lastY2 = y }
                } else if (pressed && now - lastMove > 33) { lastMove = now; send("move", nx(e.x), ny(e.y), 0.0, "") }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                longPress?.let { handler.removeCallbacks(it) }
                if (pressed) { send("up", nx(e.x), ny(e.y), 0.0, ""); pressed = false }
                twoFinger = false
            }
        }
        return true
    }
}

/** the big view with its bar of keys: close, keyboard, Esc / Tab / Space / Enter / ⌫ / "/" */
object LiveScreen {
    fun build(ctx: Context, pid: Long, name: String, send: (String, Double, Double, Double, String) -> Unit, close: () -> Unit, typeText: () -> Unit): View {
        val root = LinearLayout(ctx); root.orientation = LinearLayout.VERTICAL; root.setBackgroundColor(Color.BLACK)
        val view = LiveFullView(ctx, pid, send)
        Frames.fullView = view
        val bar = LinearLayout(ctx); bar.orientation = LinearLayout.HORIZONTAL; bar.gravity = Gravity.CENTER_VERTICAL
        bar.setPadding(Th.dp(8), Th.dp(6), Th.dp(8), Th.dp(6)); bar.setBackgroundColor(Th.opaque(Th.bg))
        fun gap() = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { rightMargin = Th.dp(6) }
        bar.addView(Kit.iconButton(ctx, "x") { close() }, gap())
        bar.addView(Kit.text(ctx, name, 13.0, bold = true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        bar.addView(Kit.iconButton(ctx, "keyboard") { typeText() }, gap())
        val keys = LinearLayout(ctx); keys.orientation = LinearLayout.HORIZONTAL
        for ((label, key) in listOf("Esc" to "Escape", "Tab" to "Tab", "Space" to "Space", "Enter" to "Return", "⌫" to "Backspace", "/" to "Slash")) {
            val b = Kit.chip(ctx, label, Th.font, Th.main, Th.out); b.setPadding(Th.dp(10), Th.dp(7), Th.dp(10), Th.dp(7))
            Kit.pressable(b) { send("key", 0.0, 0.0, 0.0, key) }
            keys.addView(b, gap())
        }
        val keyScroll = android.widget.HorizontalScrollView(ctx); keyScroll.isHorizontalScrollBarEnabled = false; keyScroll.addView(keys)
        val bottom = FrameLayout(ctx); bottom.setBackgroundColor(Th.opaque(Th.bg)); bottom.setPadding(Th.dp(8), Th.dp(4), Th.dp(8), Th.dp(8))
        bottom.addView(keyScroll)
        root.addView(bar, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        root.addView(view, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        root.addView(Kit.text(ctx, "Tap to click · drag to drag · hold to right-click · two fingers to scroll", 11.0, .5, wrap = true).also { it.gravity = Gravity.CENTER; it.setPadding(Th.dp(8), Th.dp(4), Th.dp(8), 0); it.setBackgroundColor(Th.opaque(Th.bg)) },
            LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        root.addView(bottom, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        return root
    }
}
