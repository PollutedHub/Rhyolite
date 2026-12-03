package com.pollutedhub.rhyoliteremote

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.drawable.GradientDrawable
import android.text.InputType
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import kotlin.math.max
import kotlin.math.min

/** The PC app's building blocks (its U helpers) as Android views: boxes, text, buttons, switches, segs... */
object Kit {
    fun bgOf(fill: Int, edge: Int?, radiusDp: Double, borderDp: Double = 1.0): GradientDrawable = GradientDrawable().apply {
        setColor(fill); cornerRadius = Th.dpf(radiusDp)
        if (edge != null && borderDp > 0) setStroke(max(1, Th.dp(borderDp)), edge)
    }

    fun lp(w: Int = ViewGroup.LayoutParams.WRAP_CONTENT, h: Int = ViewGroup.LayoutParams.WRAP_CONTENT) = LinearLayout.LayoutParams(w, h)

    fun text(ctx: Context, s: String, size: Double = 13.0, op: Double = 1.0, bold: Boolean = false, color: Int = Th.font, wrap: Boolean = false): TextView {
        val t = TextView(ctx)
        t.text = s
        t.setTextSize(TypedValue.COMPLEX_UNIT_DIP, size.toFloat())
        t.typeface = if (bold) Th.monoBold else Th.mono
        t.setTextColor(Th.withAlpha(color, op))
        t.includeFontPadding = false
        t.setLineSpacing(0f, 1.1f)
        if (!wrap) { t.maxLines = 1; t.ellipsize = TextUtils.TruncateAt.END }
        return t
    }

    /** presses shrink a touch, like the app's buttons */
    fun pressable(v: View, click: () -> Unit) {
        v.isClickable = true
        v.setOnTouchListener { view, e ->
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> view.animate().scaleX(.97f).scaleY(.97f).setDuration(70).start()
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> view.animate().scaleX(1f).scaleY(1f).setDuration(90).start()
            }
            false
        }
        v.setOnClickListener { click() }
    }

    /** the web version's .btn */
    fun button(ctx: Context, label: String, icon: String? = null, primary: Boolean = false, risky: Boolean = false, heightDp: Double = 34.0, click: (() -> Unit)?): FrameLayout {
        val f = FrameLayout(ctx)
        f.background = bgOf(if (primary) Th.acc else Th.main, if (primary) Th.acc else Th.out, 8.0)
        f.minimumHeight = Th.dp(heightDp)
        f.setPadding(Th.dp(12), 0, Th.dp(12), 0)
        val row = LinearLayout(ctx); row.orientation = LinearLayout.HORIZONTAL; row.gravity = Gravity.CENTER
        if (icon != null) {
            val ic = Icons.view(ctx, icon, 14.0, if (primary) Th.font else Th.acc)
            (ic.layoutParams as ViewGroup.MarginLayoutParams).rightMargin = Th.dp(7)
            row.addView(ic)
        }
        row.addView(text(ctx, label, 13.0, color = if (risky) Th.risky else Th.font))
        f.addView(row, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, Th.dp(heightDp), Gravity.CENTER))
        if (click != null) pressable(f, click) else f.alpha = .5f
        return f
    }

    /** a small square icon button (IconBtn) */
    fun iconButton(ctx: Context, icon: String, risky: Boolean = false, on: Boolean = false, click: () -> Unit): FrameLayout {
        val f = FrameLayout(ctx)
        f.background = bgOf(Th.bg, if (on) Th.acc else Th.out, 8.0)
        f.alpha = if (on) 1f else .8f
        f.addView(Icons.view(ctx, icon, 16.0, if (risky) Th.risky else if (on) Th.acc else Th.font).also { it.layoutParams = FrameLayout.LayoutParams(Th.dp(16), Th.dp(16), Gravity.CENTER) })
        f.layoutParams = ViewGroup.MarginLayoutParams(Th.dp(34), Th.dp(34))
        f.minimumWidth = Th.dp(34); f.minimumHeight = Th.dp(34)
        pressable(f, click)
        return f
    }

    /** a top-bar pill (.pill) */
    fun pill(ctx: Context, content: View, click: (() -> Unit)?): FrameLayout {
        val f = FrameLayout(ctx)
        f.background = bgOf(Th.main, Th.out, 999.0)
        f.minimumHeight = Th.dp(34); f.minimumWidth = Th.dp(34)
        f.setPadding(Th.dp(10), 0, Th.dp(10), 0)
        val cw = content.layoutParams?.width?.takeIf { it > 0 } ?: ViewGroup.LayoutParams.WRAP_CONTENT
        val ch = content.layoutParams?.height?.takeIf { it > 0 } ?: ViewGroup.LayoutParams.WRAP_CONTENT
        f.addView(content, FrameLayout.LayoutParams(cw, ch, Gravity.CENTER))
        if (click != null) pressable(f, click)
        return f
    }

    fun chip(ctx: Context, s: String, fg: Int, bg: Int, edge: Int): TextView {
        val t = text(ctx, s, 11.0, color = fg)
        t.background = bgOf(bg, edge, 6.0)
        t.setPadding(Th.dp(8), Th.dp(3), Th.dp(8), Th.dp(3))
        return t
    }

    fun input(ctx: Context, value: String, hint: String, password: Boolean = false, multi: Boolean = false, mono: Boolean = true): EditText {
        val e = EditText(ctx)
        e.setText(value)
        e.hint = hint
        e.typeface = Th.mono
        e.setTextSize(TypedValue.COMPLEX_UNIT_DIP, 13f)
        e.setTextColor(Th.font); e.setHintTextColor(Th.withAlpha(Th.font, .43))
        e.background = bgOf(Th.main, Th.out, 8.0)
        e.setPadding(Th.dp(12), Th.dp(8), Th.dp(12), Th.dp(8))
        e.minHeight = Th.dp(38)
        if (multi) { e.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS; e.minLines = 3; e.gravity = Gravity.TOP or Gravity.START }
        else {
            e.isSingleLine = true
            e.inputType = if (password) InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD else InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            e.imeOptions = EditorInfo.IME_ACTION_DONE
        }
        e.setOnFocusChangeListener { v, has -> v.background = bgOf(Th.main, if (has) Th.acc else Th.out, 8.0) }
        return e
    }
}

/** the app's toggle switch (.sw) or checkbox (.cb) */
class SwitchView(ctx: Context, private val checkbox: Boolean = false) : View(ctx) {
    var on = false
        set(v) { if (field != v) { field = v; animateTo(if (v) 1f else 0f) } }
    private var t = 0f
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private var anim: ValueAnimator? = null
    fun set(v: Boolean) { on = v; anim?.cancel(); t = if (v) 1f else 0f; invalidate() }
    private fun animateTo(target: Float) {
        anim?.cancel()
        anim = ValueAnimator.ofFloat(t, target).setDuration(150).apply { addUpdateListener { t = it.animatedValue as Float; invalidate() }; start() }
    }
    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(Th.dp(if (checkbox) 20 else 36), Th.dp(20))
    override fun onDraw(c: Canvas) {
        val w = width.toFloat(); val h = height.toFloat()
        val r = RectF(1f, 1f, w - 1, h - 1)
        val rad = if (checkbox) Th.dpf(4.0) else h / 2
        p.style = Paint.Style.FILL; p.color = blend(Th.main, Th.acc, t)
        c.drawRoundRect(r, rad, rad, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = Th.dpf(1.0); p.color = Th.out
        c.drawRoundRect(r, rad, rad, p)
        if (checkbox) {
            if (t > .01f) {
                p.color = Th.withAlpha(android.graphics.Color.WHITE, t.toDouble()); p.strokeWidth = Th.dpf(2.0); p.strokeCap = Paint.Cap.ROUND
                c.drawLine(w * .28f, h * .52f, w * .44f, h * .68f, p); c.drawLine(w * .44f, h * .68f, w * .74f, h * .34f, p)
            }
        } else {
            val knob = h * .34f
            val x = Th.dpf(3.0) + knob + t * (w - Th.dpf(6.0) - knob * 2)
            p.style = Paint.Style.FILL; p.color = Th.withAlpha(Th.font, .5 + .5 * t)
            c.drawCircle(x, h / 2, knob, p)
        }
    }
    private fun blend(a: Int, b: Int, f: Float): Int {
        val ia = android.graphics.Color.alpha(a); val ib = android.graphics.Color.alpha(b)
        return android.graphics.Color.argb((ia + (ib - ia) * f).toInt(),
            (android.graphics.Color.red(a) + (android.graphics.Color.red(b) - android.graphics.Color.red(a)) * f).toInt(),
            (android.graphics.Color.green(a) + (android.graphics.Color.green(b) - android.graphics.Color.green(a)) * f).toInt(),
            (android.graphics.Color.blue(a) + (android.graphics.Color.blue(b) - android.graphics.Color.blue(a)) * f).toInt())
    }
}

/** children left to right, onto the next line when full (WrapPanel) */
class FlowLayout(ctx: Context, private val gap: Int) : ViewGroup(ctx) {
    override fun onMeasure(ws: Int, hs: Int) {
        val maxW = MeasureSpec.getSize(ws) - paddingLeft - paddingRight
        var x = 0; var y = 0; var rowH = 0; var widest = 0
        for (i in 0 until childCount) {
            val ch = getChildAt(i); if (ch.visibility == GONE) continue
            measureChild(ch, MeasureSpec.makeMeasureSpec(maxW, MeasureSpec.AT_MOST), MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED))
            if (x > 0 && x + ch.measuredWidth > maxW) { x = 0; y += rowH + gap; rowH = 0 }
            x += ch.measuredWidth + gap; rowH = max(rowH, ch.measuredHeight); widest = max(widest, x - gap)
        }
        val w = if (MeasureSpec.getMode(ws) == MeasureSpec.EXACTLY) MeasureSpec.getSize(ws) else min(widest + paddingLeft + paddingRight, MeasureSpec.getSize(ws))
        setMeasuredDimension(w, y + rowH + paddingTop + paddingBottom)
    }
    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val maxW = r - l - paddingLeft - paddingRight
        var x = 0; var y = 0; var rowH = 0
        for (i in 0 until childCount) {
            val ch = getChildAt(i); if (ch.visibility == GONE) continue
            if (x > 0 && x + ch.measuredWidth > maxW) { x = 0; y += rowH + gap; rowH = 0 }
            ch.layout(paddingLeft + x, paddingTop + y, paddingLeft + x + ch.measuredWidth, paddingTop + y + ch.measuredHeight)
            x += ch.measuredWidth + gap; rowH = max(rowH, ch.measuredHeight)
        }
    }
}

/** cards in as many columns as fit, each at least min wide; each card goes under the shortest column (CardGrid) */
class CardGrid(ctx: Context, private val minW: Int, private val gap: Int, private val n: Int = 0) : ViewGroup(ctx) {
    private val rects = ArrayList<IntArray>()
    private fun cols(w: Int) = if (n > 0) n else max(1, (w + gap) / (minW + gap))
    override fun onMeasure(ws: Int, hs: Int) {
        val w = MeasureSpec.getSize(ws)
        val cols = cols(w); val cw = (w - gap * (cols - 1)) / cols
        val colY = IntArray(cols); rects.clear()
        for (i in 0 until childCount) {
            val ch = getChildAt(i)
            ch.measure(MeasureSpec.makeMeasureSpec(cw, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED))
            var col = 0; for (k in 1 until cols) if (colY[k] < colY[col]) col = k
            rects.add(intArrayOf(col * (cw + gap), colY[col], cw, ch.measuredHeight))
            colY[col] += ch.measuredHeight + gap
        }
        setMeasuredDimension(w, max(0, (colY.maxOrNull() ?: 0) - if (childCount > 0) gap else 0))
    }
    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        for (i in 0 until childCount) { val rc = rects.getOrNull(i) ?: continue; getChildAt(i).layout(rc[0], rc[1], rc[0] + rc[2], rc[1] + rc[3]) }
    }
}

/** keeps a width:height ratio (the Roblox picture) */
class RatioFrame(ctx: Context, var ratio: Double) : FrameLayout(ctx) {
    override fun onMeasure(ws: Int, hs: Int) {
        val w = MeasureSpec.getSize(ws)
        super.onMeasure(MeasureSpec.makeMeasureSpec(w, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec((w / ratio).toInt(), MeasureSpec.EXACTLY))
    }
}

/** the app's slider: a rounded bar filling with the accent colour, its value on the right */
class BarSlider(ctx: Context, var min: Double, var max: Double, var step: Double, var value: Double, val labels: List<String>?, val done: (Double) -> Unit) : View(ctx) {
    var dragging = false
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    var onChange: ((Double) -> Unit)? = null
    override fun onMeasure(ws: Int, hs: Int) = setMeasuredDimension(MeasureSpec.getSize(ws), Th.dp(30))
    override fun onDraw(c: Canvas) {
        val h = Th.dpf(14.0); val top = (height - h) / 2
        val r = RectF(1f, top, width - 1f, top + h)
        p.style = Paint.Style.FILL; p.color = Th.main; c.drawRoundRect(r, h / 2, h / 2, p)
        val f = if (max > min) ((value - min) / (max - min)).coerceIn(0.0, 1.0) else 0.0
        if (f > 0) { p.color = Th.acc; c.drawRoundRect(RectF(1f, top, 1f + ((width - 2) * f).toFloat(), top + h), h / 2, h / 2, p) }
        p.style = Paint.Style.STROKE; p.strokeWidth = Th.dpf(1.0); p.color = Th.out; c.drawRoundRect(r, h / 2, h / 2, p)
    }
    override fun onTouchEvent(e: MotionEvent): Boolean {
        val f = (e.x / width).toDouble().coerceIn(0.0, 1.0)
        val v = (Math.round((min + f * (max - min)) / step) * step).coerceIn(min, max)
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> { dragging = true; parent?.requestDisallowInterceptTouchEvent(true); set(v) }
            MotionEvent.ACTION_MOVE -> set(v)
            MotionEvent.ACTION_UP -> { set(v); dragging = false; done(value) }
            MotionEvent.ACTION_CANCEL -> { dragging = false }
        }
        return true
    }
    private fun set(v: Double) { if (v != value) { value = v; invalidate(); onChange?.invoke(v) } }
    fun label(): String = labels?.getOrNull(value.toInt()) ?: if (step >= 1) value.toLong().toString() else String.format("%.2f", value)
}
