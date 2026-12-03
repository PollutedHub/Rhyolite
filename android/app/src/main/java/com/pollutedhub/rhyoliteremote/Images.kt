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

    /** any image by its web address (executor logos and the like) */
    fun url(view: ImageView, url: String) { if (url.startsWith("http")) load(view, url) { url } else { view.tag = null; view.setImageDrawable(null) } }

    /** a Roblox image asset (what a mirrored UI shows), for drawing on a canvas: null until it's here */
    private val assetWaiting = HashMap<String, MutableList<() -> Unit>>()
    fun asset(id: String, ready: () -> Unit): Bitmap? {
        val key = "a$id"
        cache.get(key)?.let { return it }
        if (id.isEmpty() || id.length > 20 || !id.all { it.isDigit() }) return null
        val lastFail = failed[key]
        if (lastFail != null && System.currentTimeMillis() - lastFail < 60_000) return null
        synchronized(assetWaiting) {
            val waiting = assetWaiting[key]
            if (waiting != null) { waiting.add(ready); return null }
            assetWaiting[key] = mutableListOf(ready)
        }
        pool.execute {
            var bmp: Bitmap? = null
            try {
                var url = ""
                for (i in 0 until 4) {
                    val body = get("https://thumbnails.roblox.com/v1/assets?assetIds=$id&returnPolicy=PlaceHolder&size=420x420&format=Png&isCircular=false") ?: break
                    val d = JSONObject(String(body)).optJSONArray("data")?.optJSONObject(0) ?: break
                    if (d.optString("state") == "Completed") { url = d.optString("imageUrl"); break }
                    Thread.sleep(1000)
                }
                if (url.startsWith("http")) bmp = get(url)?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
            } catch (_: Exception) { }
            if (bmp == null) failed[key] = System.currentTimeMillis() else cache.put(key, bmp)
            val list = synchronized(assetWaiting) { assetWaiting.remove(key) } ?: return@execute
            main.post { list.forEach { it() } }
        }
        return null
    }

    private fun get(url: String): ByteArray? =
        http.newCall(Request.Builder().url(url).build()).execute().use { if (it.isSuccessful) it.body?.bytes() else null }
}
