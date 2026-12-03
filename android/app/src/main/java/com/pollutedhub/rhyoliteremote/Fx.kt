package com.pollutedhub.rhyoliteremote

import android.content.Context
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.view.Choreographer
import android.view.View
import kotlin.math.PI
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/**
 * The theme's background (Fx on the PC): Christmas (snow, fairy lights, a drift), SirMeme (the picture big and
 * faint, small ones floating up), Synthesiser (spectrum bars over a grid), or just the background colour.
 */
class FxView(ctx: Context) : View(ctx), Choreographer.FrameCallback {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private var running = false
    private var t = 0.0; private var last = 0L
    private val rnd = java.util.Random()
    private val meme by lazy { BitmapFactory.decodeResource(resources, R.drawable.sirmeme) }

    private class Flake(var x: Float, var y: Float, val r: Float, val speed: Float, val sway: Float, var phase: Float, val alpha: Float)
    private val flakes = ArrayList<Flake>()
    private class Float1(val left: Float, val width: Float, val dur: Float, val delay: Float)
    private val floats = (0 until 12).map { Float1(rnd.nextFloat() * .96f, 30f + rnd.nextFloat() * 36f, 10f + rnd.nextFloat() * 9f, rnd.nextFloat() * 18f) }
    private val level = FloatArray(16)
    private val target = FloatArray(16)
    private var targetAt = 0L
    /** the PC's sound as 16 bar heights (0-255): the bars follow it like on the PC */
    fun levels(v: IntArray) { for (i in 0 until min(16, v.size)) target[i] = v[i] / 255f; targetAt = System.currentTimeMillis() }

    fun refresh() { flakes.clear(); invalidate(); sync() }
    private fun animated() = Th.fx == "christmas" || Th.fx == "sirmeme" || Th.fx == "synth"
    private fun sync() {
        val want = animated() && isAttachedToWindow && visibility == VISIBLE
        if (want && !running) { running = true; last = 0; Choreographer.getInstance().postFrameCallback(this) }
        else if (!want && running) { running = false; Choreographer.getInstance().removeFrameCallback(this) }
    }
    override fun onAttachedToWindow() { super.onAttachedToWindow(); sync() }
    override fun onDetachedFromWindow() { super.onDetachedFromWindow(); running = false; Choreographer.getInstance().removeFrameCallback(this) }
    override fun onVisibilityChanged(v: View, visibility: Int) { super.onVisibilityChanged(v, visibility); sync() }

    override fun doFrame(now: Long) {
        if (!running) return
        val dt = if (last == 0L) 0.0 else min(.06, (now - last) / 1e9); last = now; t += dt
        step(dt.toFloat())
        invalidate()
        Choreographer.getInstance().postFrameCallbackDelayed(this, 16)
    }

    private fun newFlake(anywhere: Boolean): Flake {
        val d = rnd.nextFloat()
        val dp = Th.density
        return Flake(rnd.nextFloat() * width, if (anywhere) rnd.nextFloat() * height else -10f - rnd.nextFloat() * 40f,
            (.8f + d * d * 2.6f) * dp, (14f + d * 46f) * dp, (6f + d * 18f) * dp, rnd.nextFloat() * 6.28f, .35f + d * .6f)
    }
    private fun step(dt: Float) {
        if (width < 10) return
        if (Th.fx == "christmas") {
            val want = (width.toFloat() * height / (9000f * Th.density * Th.density)).toInt().coerceIn(50, 200)
            while (flakes.size < want) flakes.add(newFlake(true))
            for (i in flakes.indices) { val f = flakes[i]; f.y += f.speed * dt; f.phase += dt * (.6f + f.r * .05f); if (f.y > height + 6) flakes[i] = newFlake(false) }
        }
        val live = System.currentTimeMillis() - targetAt < 400 && target.any { it > .02f }
        if (Th.fx == "synth") for (i in level.indices) {
            val idle = .05 + .035 * (sin(t * 1.3 + i * .42) + 1) + .02 * sin(t * 2.7 - i * .9)
            val want = if (live) max(target[i].toDouble(), .015) else idle
            // rise fast, fall smoothly (as on the PC)
            level[i] += ((want - level[i]) * min(1.0, dt * if (want > level[i]) 22.0 else 7.0)).toFloat()
        }
    }

    override fun onDraw(c: Canvas) {
        val w = width.toFloat(); val h = height.toFloat()
        when (Th.fx) {
            "christmas" -> {
                p.shader = RadialGradient(w / 2, -.15f * h, max(w, h) * 1.15f, intArrayOf(Color.parseColor("#2a1418"), Color.parseColor("#0d2318"), Color.parseColor("#061009"), Color.parseColor("#030805")), floatArrayOf(0f, .38f, .75f, 1f), Shader.TileMode.CLAMP)
                c.drawRect(0f, 0f, w, h, p); p.shader = null
                for (f in flakes) { p.color = Color.argb((f.alpha * 255).toInt(), 255, 255, 255); c.drawCircle(f.x + sin(f.phase) * f.sway, f.y, f.r, p) }
                val drift = Path(); drift.moveTo(0f, h)
                var x = 0f; while (x <= w + 20) { drift.lineTo(x, h - Th.dpf(10.0) - Th.dpf(6.0) * sin(x / Th.dpf(90.0)) - Th.dpf(4.0) * sin(x / Th.dpf(37.0) + 1)); x += 20 }
                drift.lineTo(w, h); drift.close()
                p.shader = LinearGradient(0f, h - Th.dpf(24.0), 0f, h, Color.argb(60, 255, 255, 255), Color.argb(20, 220, 235, 255), Shader.TileMode.CLAMP)
                c.drawPath(drift, p); p.shader = null
                lights(c, w)
            }
            "sirmeme" -> {
                c.drawColor(Color.BLACK)
                val b = meme ?: return
                val bw = min(w * .7f, Th.dpf(420.0)); val bh = bw * b.height / b.width
                p.alpha = (255 * .16f).toInt(); c.drawBitmap(b, null, RectF((w - bw) / 2, (h - bh) / 2, (w + bw) / 2, (h + bh) / 2), p)
                for (f in floats) {
                    val pr = (((t + f.delay) % f.dur) / f.dur).toFloat()
                    val (tx, ty, rot) = if (pr < .5f) { val k = pr / .5f; Triple(22f * k, -.55f * h * k, -8f + 16f * k) } else { val k = (pr - .5f) / .5f; Triple(22f - 34f * k, -.55f * h - .6f * h * k, 8f - 14f * k) }
                    val op = if (pr < .12f) .55f * pr / .12f else if (pr < .88f) .55f - .15f * (pr - .12f) / .76f else .4f * (1 - (pr - .88f) / .12f)
                    val fw = f.width * Th.density; val fh = fw * b.height / b.width
                    p.alpha = (op * 255).toInt().coerceIn(0, 255)
                    c.save(); c.translate(f.left * w + tx * Th.density + fw / 2, h + 70 * Th.density - fh + ty + fh / 2); c.rotate(rot)
                    c.drawBitmap(b, null, RectF(-fw / 2, -fh / 2, fw / 2, fh / 2), p); c.restore()
                }
                p.alpha = 255
            }
            "synth" -> {
                p.shader = RadialGradient(w / 2, 1.1f * h, max(w, h) * 1.2f, intArrayOf(Color.parseColor("#2a0f52"), Color.parseColor("#120828"), Color.parseColor("#05030c")), floatArrayOf(0f, .45f, 1f), Shader.TileMode.CLAMP)
                c.drawRect(0f, 0f, w, h, p); p.shader = null
                val hz = h * .6f
                p.color = Color.argb(20, 120, 200, 255); p.strokeWidth = 1f
                val scroll = ((t * .35) % 1).toFloat()
                for (k in 0 until 14) { val z = (k + scroll) / 14f; val y = hz + (h - hz) * z * z; c.drawLine(0f, y, w, y, p) }
                for (k in -12..12) c.drawLine(w / 2 + k * w * .012f, hz, w / 2 + k * w * .16f, h, p)
                val n = level.size; val count = n * 2; val slot = w / count; val bw = max(2f, slot * .72f); val maxH = h * .4f
                p.shader = LinearGradient(0f, h, 0f, h - maxH, intArrayOf(Color.parseColor("#2fe6ff"), Color.parseColor("#8a5bff"), Color.parseColor("#e04bff"), Color.parseColor("#ff5fb4")), floatArrayOf(0f, .45f, .8f, 1f), Shader.TileMode.CLAMP)
                for (j in 0 until count) { val i = if (j < n) n - 1 - j else j - n; val bh = max(3f, level[i] * maxH); val x = j * slot + (slot - bw) / 2; c.drawRoundRect(RectF(x, h - bh, x + bw, h + bw), bw / 2, bw / 2, p) }
                p.shader = null
            }
            else -> c.drawColor(Th.opaque(Th.bg))
        }
    }

    private val bulbs = intArrayOf(Color.parseColor("#ff3b52"), Color.parseColor("#ffd166"), Color.parseColor("#3ddc84"), Color.parseColor("#5aa9ff"), Color.parseColor("#ff8a3d"))
    private fun lights(c: Canvas, w: Float) {
        val span = (w / 3).coerceIn(Th.dpf(120.0), Th.dpf(260.0)); val sag = Th.dpf(20.0); val top = -2f
        p.style = Paint.Style.STROKE; p.strokeWidth = Th.dpf(1.4); p.color = Color.argb(150, 30, 45, 35)
        var idx = 0; var x0 = -span / 2
        while (x0 < w + span) {
            val path = Path(); for (k in 0..16) { val u = k / 16f; val x = x0 + u * span; val y = top + sag * 4 * u * (1 - u); if (k == 0) path.moveTo(x, y) else path.lineTo(x, y) }
            c.drawPath(path, p)
            p.style = Paint.Style.FILL
            for (k in 1..5) {
                val u = k / 6f; val x = x0 + u * span; val y = top + sag * 4 * u * (1 - u)
                val col = bulbs[idx % bulbs.size]; idx++
                val tw = (.55 + .45 * sin(t * (1.3 + (idx % 3) * .4) + idx * 1.7)).toFloat()
                p.shader = RadialGradient(x, y + Th.dpf(7.0), Th.dpf(18.0), Color.argb((170 * tw).toInt(), Color.red(col), Color.green(col), Color.blue(col)), Color.argb(0, Color.red(col), Color.green(col), Color.blue(col)), Shader.TileMode.CLAMP)
                c.drawCircle(x, y + Th.dpf(7.0), Th.dpf(18.0), p); p.shader = null
                p.color = Color.argb((150 + 105 * tw).toInt(), Color.red(col), Color.green(col), Color.blue(col))
                c.drawOval(RectF(x - Th.dpf(3.5), y + Th.dpf(2.0), x + Th.dpf(3.5), y + Th.dpf(12.0)), p)
            }
            p.style = Paint.Style.STROKE; p.color = Color.argb(150, 30, 45, 35)
            x0 += span
        }
        p.style = Paint.Style.FILL
    }

    @Suppress("unused") private val unusedPi = PI
}
