package com.pollutedhub.rhyoliteremote

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import android.widget.ImageView
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Avatar headshots and game icons, straight from Roblox (the phone's own internet), cached in memory. */
object Images {
    private val http = OkHttpClient.Builder().connectTimeout(8, TimeUnit.SECONDS).readTimeout(12, TimeUnit.SECONDS).build()
    private val main = Handler(Looper.getMainLooper())
    private val pool = Executors.newFixedThreadPool(4)
    private val cache = object : LruCache<String, Bitmap>(12 * 1024 * 1024) {
        override fun sizeOf(key: String, value: Bitmap) = value.byteCount
    }
    private val failed = ConcurrentHashMap<String, Long>()

    fun avatar(view: ImageView, userId: Long) {
        if (userId <= 0) { view.tag = null; view.setImageDrawable(null); return }
        load(view, "u$userId") {
            val body = get("https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds=$userId&size=150x150&format=Png&isCircular=false")
                ?: return@load null
            JSONObject(String(body)).optJSONArray("data")?.optJSONObject(0)?.optString("imageUrl")?.takeIf { it.startsWith("http") }
        }
    }

    fun gameIcon(view: ImageView, placeId: Long, url: String): Boolean {
        if (url.startsWith("http")) { load(view, url) { url }; return true }
        if (placeId <= 0) return false
        load(view, "g$placeId") {
            val body = get("https://thumbnails.roblox.com/v1/places/gameicons?placeIds=$placeId&size=50x50&format=Png&isCircular=false")
                ?: return@load null
            JSONObject(String(body)).optJSONArray("data")?.optJSONObject(0)?.optString("imageUrl")?.takeIf { it.startsWith("http") }
        }
        return true
    }

    private fun load(view: ImageView, key: String, resolve: () -> String?) {
        if (view.tag == key && view.drawable != null) return
        view.tag = key
        val hit = cache.get(key)
        if (hit != null) { view.setImageBitmap(hit); return }
        view.setImageDrawable(null)
        val lastFail = failed[key]
        if (lastFail != null && System.currentTimeMillis() - lastFail < 60_000) return
        pool.execute {
            val bmp = try { resolve()?.let { url -> get(url)?.let { BitmapFactory.decodeByteArray(it, 0, it.size) } } } catch (_: Exception) { null }
            if (bmp == null) { failed[key] = System.currentTimeMillis(); return@execute }
            cache.put(key, bmp)
            main.post { if (view.tag == key) view.setImageBitmap(bmp) }
        }
    }

    private fun get(url: String): ByteArray? =
        http.newCall(Request.Builder().url(url).build()).execute().use { if (it.isSuccessful) it.body?.bytes() else null }
}
