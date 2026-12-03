package com.pollutedhub.rhyoliteremote

import android.content.Context
import androidx.core.content.pm.PackageInfoCompat
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import java.io.File
import java.util.concurrent.TimeUnit

/**
 * Updates come from the "android" release on GitHub, which .github/workflows/android.yml rebuilds on
 * every change to android/: it holds RhyoliteRemote.apk and update.json ({versionCode, versionName,
 * notes, apk}). Every build is signed with the same key, so each one installs over the last.
 */
object Updater {
    const val UPDATE_JSON = "https://github.com/PollutedHub/Rhyolite/releases/download/android/update.json"
    const val RELEASE_PAGE = "https://github.com/PollutedHub/Rhyolite/releases/tag/android"

    data class Update(val code: Long, val name: String, val notes: String, val apk: String)

    private val http = OkHttpClient.Builder().connectTimeout(10, TimeUnit.SECONDS).readTimeout(30, TimeUnit.SECONDS).build()

    private fun info(ctx: Context) = ctx.packageManager.getPackageInfo(ctx.packageName, 0)
    fun currentCode(ctx: Context): Long = PackageInfoCompat.getLongVersionCode(info(ctx))
    fun currentName(ctx: Context): String = info(ctx).versionName ?: "dev"

    /** blocking; null when this is already the newest (or GitHub couldn't be reached — check [lastError]) */
    var lastError: String? = null
    fun check(ctx: Context): Update? {
        lastError = null
        return try {
            http.newCall(Request.Builder().url(UPDATE_JSON + "?t=" + System.currentTimeMillis()).build()).execute().use { r ->
                if (!r.isSuccessful) { lastError = "GitHub said ${r.code}"; return null }
                val o = JSONObject(r.body!!.string())
                val u = Update(o.optLong("versionCode"), o.optString("versionName"), o.optString("notes"), o.optString("apk"))
                if (u.code > currentCode(ctx) && u.apk.startsWith("https://")) u else null
            }
        } catch (e: Exception) { lastError = "Couldn't reach GitHub"; null }
    }

    /** blocking; progress is 0..100, or -1 when the size isn't known */
    fun download(ctx: Context, u: Update, progress: (Int) -> Unit): File {
        val dir = File(ctx.cacheDir, "updates").apply { mkdirs() }
        dir.listFiles()?.forEach { it.delete() }
        val out = File(dir, "RhyoliteRemote-${u.code}.apk")
        http.newCall(Request.Builder().url(u.apk).build()).execute().use { r ->
            if (!r.isSuccessful) throw Exception("Download failed (${r.code})")
            val body = r.body ?: throw Exception("Download failed")
            val total = body.contentLength()
            body.byteStream().use { input ->
                out.outputStream().use { output ->
                    val buf = ByteArray(64 * 1024)
                    var done = 0L; var last = -2
                    while (true) {
                        val n = input.read(buf); if (n < 0) break
                        output.write(buf, 0, n); done += n
                        val p = if (total > 0) (done * 100 / total).toInt() else -1
                        if (p != last) { last = p; progress(p) }
                    }
                }
            }
        }
        return out
    }
}
