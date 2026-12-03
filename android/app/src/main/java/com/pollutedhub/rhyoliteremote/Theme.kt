package com.pollutedhub.rhyoliteremote

import android.content.Context
import android.graphics.Color
import android.graphics.Typeface
import androidx.core.content.res.ResourcesCompat
import org.json.JSONObject

/** The PC app's colours ("Bg", "Main", "Acc", "Out", "Font", "Risky"...), sent over by the PC, plus its font. */
object Th {
    var id = "rhyolite"
    var bg = Color.parseColor("#0d0a12")
    var main = Color.parseColor("#1b1426")
    var acc = Color.parseColor("#8f5bff")
    var out = Color.parseColor("#2e2440")
    var font = Color.WHITE
    var fx = ""
    val risky = Color.parseColor("#ff5a5a")

    lateinit var mono: Typeface
    lateinit var monoBold: Typeface
    var density = 1f

    fun init(ctx: Context) {
        density = ctx.resources.displayMetrics.density
        mono = ResourcesCompat.getFont(ctx, R.font.roboto_mono) ?: Typeface.MONOSPACE
        monoBold = ResourcesCompat.getFont(ctx, R.font.roboto_mono_bold) ?: Typeface.create(Typeface.MONOSPACE, Typeface.BOLD)
        val saved = ctx.getSharedPreferences("remote", Context.MODE_PRIVATE).getString("theme", null)
        if (saved != null) try { apply(JSONObject(saved)) } catch (_: Exception) { }
    }

    /** from the shell message; true when it changed */
    fun apply(t: JSONObject): Boolean {
        val before = listOf(bg, main, acc, out, font, fx)
        id = t.optString("id", id)
        bg = parse(t.optString("bg"), bg); main = parse(t.optString("main"), main); acc = parse(t.optString("acc"), acc)
        out = parse(t.optString("out"), out); font = parse(t.optString("font"), font); fx = t.optString("fx", "")
        return before != listOf(bg, main, acc, out, font, fx)
    }

    fun parse(s: String?, def: Int): Int {
        if (s.isNullOrEmpty()) return def
        return try { Color.parseColor(if (s.startsWith("#")) s else "#$s") } catch (_: Exception) { def }
    }

    fun withAlpha(c: Int, a: Double): Int = Color.argb((Color.alpha(c) * a.coerceIn(0.0, 1.0)).toInt(), Color.red(c), Color.green(c), Color.blue(c))
    fun opaque(c: Int): Int = Color.rgb(Color.red(c), Color.green(c), Color.blue(c))

    /** a theme key or "#hex" */
    fun c(key: String?): Int = when (key) {
        null, "", "Font" -> font
        "Bg" -> bg
        "BgSolid" -> opaque(bg)
        "Main" -> main
        "MainHalf" -> Color.argb(Color.alpha(main) / 2, Color.red(main), Color.green(main), Color.blue(main))
        "Acc" -> acc
        "AccSoft" -> Color.argb(36, Color.red(acc), Color.green(acc), Color.blue(acc))
        "Out" -> out
        "Risky" -> risky
        "FontDim" -> withAlpha(font, 150 / 255.0)
        else -> parse(key, font)
    }

    fun dp(v: Double): Int = (v * density).toInt()
    fun dp(v: Int): Int = (v * density).toInt()
    fun dpf(v: Double): Float = (v * density).toFloat()
}
