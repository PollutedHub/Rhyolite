package com.pollutedhub.rhyoliteremote

import android.content.Context
import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.drawable.Drawable
import android.widget.ImageView
import androidx.core.graphics.PathParser
import org.json.JSONObject

/** The same Lucide icons the PC app uses (its icons.json), drawn as 24x24 strokes. */
object Icons {
    private var paths: JSONObject? = null
    private var aliases: JSONObject? = null
    private val cache = HashMap<String, Path?>()

    fun init(ctx: Context) {
        if (paths != null) return
        try {
            paths = JSONObject(ctx.assets.open("icons.json").bufferedReader().readText())
            aliases = JSONObject(ctx.assets.open("icon-aliases.json").bufferedReader().readText())
        } catch (_: Exception) { paths = JSONObject(); aliases = JSONObject() }
    }

    fun path(name: String?): Path? {
        val n = (name ?: "").trim().lowercase()
        if (n.isEmpty()) return null
        if (cache.containsKey(n)) return cache[n]
        val p = paths ?: return null
        var d = p.optString(n, "")
        if (d.isEmpty()) { val real = aliases?.optString(n, "") ?: ""; if (real.isNotEmpty()) d = p.optString(real, "") }
        val path = try { if (d.isEmpty()) null else PathParser.createPathFromPathData(d) } catch (_: Exception) { null }
        cache[n] = path
        return path
    }

    class Icon(name: String?, var color: Int) : Drawable() {
        private val p: Path? = path(name) ?: path("circle-small")
        private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE; strokeWidth = 2f; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND
        }
        override fun draw(canvas: Canvas) {
            val path = p ?: return
            val b = bounds
            val s = minOf(b.width(), b.height()) / 24f
            paint.color = color
            canvas.save()
            canvas.translate(b.left + (b.width() - 24 * s) / 2, b.top + (b.height() - 24 * s) / 2)
            canvas.scale(s, s)
            canvas.drawPath(path, paint)
            canvas.restore()
        }
        override fun setAlpha(alpha: Int) { paint.alpha = alpha }
        override fun setColorFilter(cf: ColorFilter?) { paint.colorFilter = cf }
        @Deprecated("Deprecated in Java") override fun getOpacity() = PixelFormat.TRANSLUCENT
    }

    fun view(ctx: Context, name: String?, sizeDp: Double, color: Int): ImageView {
        val v = ImageView(ctx)
        v.setImageDrawable(Icon(name, color))
        val px = Th.dp(sizeDp)
        v.layoutParams = android.view.ViewGroup.MarginLayoutParams(px, px)
        v.minimumWidth = px; v.minimumHeight = px
        return v
    }
}
