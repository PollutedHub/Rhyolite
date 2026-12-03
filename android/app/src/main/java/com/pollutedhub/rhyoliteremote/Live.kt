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
    // two fingers: moved up / down straight away = scroll; held still a moment = the right button held down where
    // they are (Roblox's camera turns while it's held), following them until they're lifted
    private var twoMode = 0; private var startY2 = 0f
    private var camHold: Runnable? = null
    private fun midX(e: MotionEvent) = (e.getX(0) + e.getX(1)) / 2
    private fun midY(e: MotionEvent) = (e.getY(0) + e.getY(1)) / 2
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
                if (!twoFinger && e.pointerCount >= 2) {
                    twoFinger = true; twoMode = 0; lastY2 = midY(e); startY2 = lastY2
                    val mx = midX(e); val my = midY(e)
                    camHold = Runnable { if (twoFinger && twoMode == 0) { twoMode = 2; send("move", nx(mx), ny(my), 0.0, ""); send("rdown", nx(mx), ny(my), 0.0, "") } }
                    handler.postDelayed(camHold!!, 250)
                }
            }
            MotionEvent.ACTION_POINTER_UP -> {
                camHold?.let { handler.removeCallbacks(it) }
                if (twoMode == 2) send("rup", nx(midX(e)), ny(midY(e)), 0.0, "")
                twoMode = 3 // done: the last finger lifting does nothing more
            }
            MotionEvent.ACTION_MOVE -> {
                if (abs(e.x - downX) > Th.dpf(8.0) || abs(e.y - downY) > Th.dpf(8.0)) longPress?.let { handler.removeCallbacks(it) }
                val now = System.currentTimeMillis()
                if (twoFinger && e.pointerCount >= 2) {
                    val y = midY(e)
                    if (twoMode == 0 && abs(y - startY2) > Th.dpf(14.0)) { twoMode = 1; camHold?.let { handler.removeCallbacks(it) } }
                    if (twoMode == 1) { val dy = y - lastY2; if (abs(dy) > Th.dpf(12.0)) { send("wheel", nx(midX(e)), ny(y), (-dy / Th.density * 4).toDouble(), ""); lastY2 = y } }
                    else if (twoMode == 2 && now - lastMove > 33) { lastMove = now; send("move", nx(midX(e)), ny(y), 0.0, "") }
                } else if (pressed && now - lastMove > 33) { lastMove = now; send("move", nx(e.x), ny(e.y), 0.0, "") }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                longPress?.let { handler.removeCallbacks(it) }; camHold?.let { handler.removeCallbacks(it) }
                if (pressed) { send("up", nx(e.x), ny(e.y), 0.0, ""); pressed = false }
                if (twoMode == 2) send("rup", nx(e.x), ny(e.y), 0.0, "")
                twoFinger = false; twoMode = 0
            }
        }
        return true
    }
}

/**
 * the big view: the picture as big as the screen allows (sideways on a phone), with its controls over it: close,
 * the keys, typing, and (on by default) a joystick for walking (W A S D) and a jump button (Space), like Roblox on a phone
 */
object LiveScreen {
    fun build(ctx: Context, pid: Long, name: String, send: (String, Double, Double, Double, String) -> Unit, close: () -> Unit, typeText: () -> Unit): View {
        val prefs = ctx.getSharedPreferences("remote", Context.MODE_PRIVATE)
        val root = FrameLayout(ctx); root.setBackgroundColor(Color.BLACK)
        val view = LiveFullView(ctx, pid, send)
        Frames.fullView = view
        root.addView(view, FrameLayout.LayoutParams(-1, -1))

        val stick = Joystick(ctx) { k, down -> send(if (down) "keydown" else "keyup", 0.0, 0.0, 0.0, k) }
        val jump = JumpButton(ctx) { down -> send(if (down) "keydown" else "keyup", 0.0, 0.0, 0.0, "Space") }
        root.addView(stick, FrameLayout.LayoutParams(Th.dp(140), Th.dp(140), Gravity.BOTTOM or Gravity.START).apply { leftMargin = Th.dp(28); bottomMargin = Th.dp(28) })
        root.addView(jump, FrameLayout.LayoutParams(Th.dp(78), Th.dp(78), Gravity.BOTTOM or Gravity.END).apply { rightMargin = Th.dp(40); bottomMargin = Th.dp(58) })

        fun gap() = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { rightMargin = Th.dp(6) }
        val keys = LinearLayout(ctx); keys.orientation = LinearLayout.HORIZONTAL
        for ((label, key) in listOf("Esc" to "Escape", "Tab" to "Tab", "Space" to "Space", "Enter" to "Return", "⌫" to "Backspace", "/" to "Slash")) {
            val b = Kit.chip(ctx, label, Th.font, Th.main, Th.out); b.setPadding(Th.dp(10), Th.dp(7), Th.dp(10), Th.dp(7))
            Kit.pressable(b) { send("key", 0.0, 0.0, 0.0, key) }
            keys.addView(b, gap())
        }
        val keyScroll = android.widget.HorizontalScrollView(ctx); keyScroll.isHorizontalScrollBarEnabled = false; keyScroll.addView(keys)
        root.addView(keyScroll, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL).apply { bottomMargin = Th.dp(10) })

        var pad = prefs.getBoolean("livePad", true); var keysOn = prefs.getBoolean("liveKeys", false)
        fun apply() {
            stick.visibility = if (pad) View.VISIBLE else View.GONE; jump.visibility = stick.visibility
            keyScroll.visibility = if (keysOn) View.VISIBLE else View.GONE
            // with the keys showing, the joystick and jump sit above them
            val lift = if (keysOn) Th.dp(48) else 0
            (stick.layoutParams as FrameLayout.LayoutParams).bottomMargin = Th.dp(28) + lift; (jump.layoutParams as FrameLayout.LayoutParams).bottomMargin = Th.dp(58) + lift
            stick.requestLayout(); jump.requestLayout()
        }
        val bar = LinearLayout(ctx); bar.orientation = LinearLayout.HORIZONTAL; bar.gravity = Gravity.CENTER_VERTICAL
        bar.setPadding(Th.dp(8), Th.dp(6), Th.dp(8), Th.dp(6))
        bar.addView(Kit.iconButton(ctx, "x") { stick.release(); jump.release(); close() }, gap())
        bar.addView(Kit.text(ctx, name, 13.0, bold = true).also { it.setShadowLayer(4f, 0f, 1f, Color.BLACK) }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        lateinit var padBtn: View; lateinit var keysBtn: View
        fun mark(v: View, on: Boolean) { v.background = Kit.bgOf(Th.bg, if (on) Th.acc else Th.out, 8.0); v.alpha = if (on) 1f else .8f }
        padBtn = Kit.iconButton(ctx, "gamepad-2", on = pad) { pad = !pad; prefs.edit().putBoolean("livePad", pad).apply(); if (!pad) { stick.release(); jump.release() }; mark(padBtn, pad); apply() }
        keysBtn = Kit.iconButton(ctx, "keyboard-music", on = keysOn) { keysOn = !keysOn; prefs.edit().putBoolean("liveKeys", keysOn).apply(); mark(keysBtn, keysOn); apply() }
        bar.addView(padBtn, gap()); bar.addView(keysBtn, gap())
        bar.addView(Kit.iconButton(ctx, "keyboard") { typeText() }, gap())
        root.addView(bar, FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP))
        apply()
        return root
    }
}

/** a Roblox-style thumbstick: drag from its middle to walk; held keys W A S D follow the direction */
class Joystick(ctx: Context, private val onKey: (String, Boolean) -> Unit) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private var held = setOf<String>()
    private var kx = 0f; private var ky = 0f; private var active = false
    override fun onDraw(c: Canvas) {
        val cx = width / 2f; val cy = height / 2f; val r = min(width, height) / 2f - Th.dpf(2.0)
        p.style = Paint.Style.FILL; p.color = Color.argb(72, 0, 0, 0); c.drawCircle(cx, cy, r, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = Th.dpf(2.0); p.color = Color.argb(115, 255, 255, 255); c.drawCircle(cx, cy, r, p)
        p.style = Paint.Style.FILL; p.color = Color.argb(if (active) 150 else 90, 255, 255, 255); c.drawCircle(cx + kx * r * .55f, cy + ky * r * .55f, r * .42f, p)
    }
    private fun update(x0: Float, y0: Float) {
        val r = min(width, height) / 2f
        var x = (x0 - width / 2f) / r; var y = (y0 - height / 2f) / r
        val m = Math.hypot(x.toDouble(), y.toDouble()).toFloat(); if (m > 1) { x /= m; y /= m }
        kx = x; ky = y; invalidate()
        val want = HashSet<String>()
        if (Math.hypot(x.toDouble(), y.toDouble()) > .25) { if (y < -.38f) want.add("W"); if (y > .38f) want.add("S"); if (x < -.38f) want.add("A"); if (x > .38f) want.add("D") }
        for (k in held - want) onKey(k, false)
        for (k in want - held) onKey(k, true)
        held = want
    }
    fun release() { for (k in held) onKey(k, false); held = emptySet(); kx = 0f; ky = 0f; active = false; invalidate() }
    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> { active = true; parent?.requestDisallowInterceptTouchEvent(true); update(e.x, e.y) }
            MotionEvent.ACTION_MOVE -> update(e.x, e.y)
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> release()
        }
        return true
    }
}

/** held while pressed: Space down, then up */
class JumpButton(ctx: Context, private val onPress: (Boolean) -> Unit) : FrameLayout(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private var down = false
    init {
        setWillNotDraw(false)
        addView(Icons.view(ctx, "arrow-big-up", 30.0, Color.argb(220, 255, 255, 255)), LayoutParams(Th.dp(30), Th.dp(30), Gravity.CENTER))
    }
    override fun onDraw(c: Canvas) {
        val r = min(width, height) / 2f - Th.dpf(2.0)
        p.style = Paint.Style.FILL; p.color = Color.argb(if (down) 115 else 72, 0, 0, 0); c.drawCircle(width / 2f, height / 2f, r, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = Th.dpf(2.0); p.color = Color.argb(128, 255, 255, 255); c.drawCircle(width / 2f, height / 2f, r, p)
    }
    private fun set(d: Boolean) { if (d == down) return; down = d; onPress(d); invalidate() }
    fun release() = set(false)
    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> set(true)
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> set(false)
        }
        return true
    }
}

/**
 * A game controller connected to the phone (Bluetooth / USB) while a Roblox is big: left stick or d-pad walks
 * (W A S D), right stick turns the camera (← →) and zooms (I / O), A / Cross jumps (Space), B / Circle is E,
 * the bumpers / triggers hold Shift.
 */
class Pad(private val key: (String, Boolean) -> Unit) {
    private val held = HashSet<String>()
    private fun set(k: String, on: Boolean) { if (on && held.add(k)) key(k, true) else if (!on && held.remove(k)) key(k, false) }
    fun release() { for (k in held.toList()) set(k, false) }

    fun motion(e: MotionEvent): Boolean {
        if (e.source and android.view.InputDevice.SOURCE_JOYSTICK != android.view.InputDevice.SOURCE_JOYSTICK && e.source and android.view.InputDevice.SOURCE_GAMEPAD != android.view.InputDevice.SOURCE_GAMEPAD) return false
        val lx = e.getAxisValue(MotionEvent.AXIS_X) + e.getAxisValue(MotionEvent.AXIS_HAT_X)
        val ly = e.getAxisValue(MotionEvent.AXIS_Y) + e.getAxisValue(MotionEvent.AXIS_HAT_Y)
        val rx = e.getAxisValue(MotionEvent.AXIS_Z).let { if (it != 0f) it else e.getAxisValue(MotionEvent.AXIS_RX) }
        val ry = e.getAxisValue(MotionEvent.AXIS_RZ).let { if (it != 0f) it else e.getAxisValue(MotionEvent.AXIS_RY) }
        val t = .4f
        set("W", ly < -t); set("S", ly > t); set("A", lx < -t); set("D", lx > t)
        set("Left", rx < -t); set("Right", rx > t); set("I", ry < -.6f); set("O", ry > .6f)
        set("Shift", e.getAxisValue(MotionEvent.AXIS_LTRIGGER) > .5f || e.getAxisValue(MotionEvent.AXIS_RTRIGGER) > .5f)
        return true
    }
    fun button(code: Int, down: Boolean): Boolean {
        val k = when (code) {
            android.view.KeyEvent.KEYCODE_BUTTON_A -> "Space"
            android.view.KeyEvent.KEYCODE_BUTTON_B -> "E"
            android.view.KeyEvent.KEYCODE_BUTTON_L1, android.view.KeyEvent.KEYCODE_BUTTON_R1 -> "Shift"
            android.view.KeyEvent.KEYCODE_DPAD_UP -> "W"; android.view.KeyEvent.KEYCODE_DPAD_DOWN -> "S"
            android.view.KeyEvent.KEYCODE_DPAD_LEFT -> "A"; android.view.KeyEvent.KEYCODE_DPAD_RIGHT -> "D"
            else -> return false
        }
        set(k, down); return true
    }
}
