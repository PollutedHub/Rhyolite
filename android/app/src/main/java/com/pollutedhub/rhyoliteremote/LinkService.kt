package com.pollutedhub.rhyoliteremote

import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import androidx.core.app.NotificationCompat
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONObject
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

/**
 * While the app is closed: a small connection to the PC that only takes its notifications ({"type":"quiet"}:
 * no pages, no pictures), so "Roblox started", "Roblox recovered" and alerts still come in. Android needs a
 * running service with its own (silent) notification for that. Stopped as soon as the app is opened again.
 */
class LinkService : Service() {
    private val http = OkHttpClient.Builder().connectTimeout(6, TimeUnit.SECONDS).readTimeout(0, TimeUnit.MILLISECONDS).pingInterval(20, TimeUnit.SECONDS).build()
    private val main = Handler(Looper.getMainLooper())
    private var socket: WebSocket? = null
    private var gen = 0
    private var delay = 2000L
    private var pc = ""

    companion object {
        fun start(ctx: Context) {
            val p = ctx.getSharedPreferences("remote", Context.MODE_PRIVATE)
            if (p.getString("host", "").isNullOrEmpty() || p.getString("code", "").isNullOrEmpty() || !p.getBoolean("bgNotes", true) || !Notes.allowed(ctx)) return
            try { ctx.startForegroundService(Intent(ctx, LinkService::class.java)) } catch (_: Exception) { }
        }
        fun stop(ctx: Context) { try { ctx.stopService(Intent(ctx, LinkService::class.java)) } catch (_: Exception) { } }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        Notes.channels(this)
        pc = getSharedPreferences("remote", MODE_PRIVATE).getString("pc", "") ?: ""
        val n = NotificationCompat.Builder(this, Notes.LINK).setSmallIcon(R.drawable.ic_stat)
            .setContentTitle("Rhyolite Remote").setContentText(if (pc.isEmpty()) "Watching for notifications from the PC" else "Watching for notifications from $pc")
            .setOngoing(true).setContentIntent(Notes.open(this)).setPriority(NotificationCompat.PRIORITY_MIN).build()
        if (Build.VERSION.SDK_INT >= 29) startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC) else startForeground(1, n)
        if (socket == null) connect()
        return START_STICKY
    }

    private fun connect() {
        val p = getSharedPreferences("remote", MODE_PRIVATE)
        val host = p.getString("host", "") ?: ""; val code = p.getString("code", "") ?: ""
        if (host.isEmpty() || code.isEmpty()) { stopSelf(); return }
        val g = ++gen
        val req = try { Request.Builder().url("ws://$host/control?code=" + URLEncoder.encode(code, "UTF-8")).build() } catch (_: Exception) { stopSelf(); return }
        socket = http.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { delay = 2000; webSocket.send("{\"type\":\"quiet\"}") }
            override fun onMessage(webSocket: WebSocket, text: String) {
                if (!text.startsWith("{\"type\":\"notify\"")) return
                try { val o = JSONObject(text); Notes.show(this@LinkService, o.optString("title"), o.optString("text")) } catch (_: Exception) { }
            }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = again(g)
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = again(g)
        })
    }

    /** the PC went away (asleep, restarted, Wi-Fi): keep trying, slower and slower */
    private fun again(g: Int) {
        main.post {
            if (g != gen) return@post
            socket = null
            main.postDelayed({ if (g == gen) connect() }, delay)
            delay = (delay * 2).coerceAtMost(60_000)
        }
    }

    override fun onDestroy() {
        gen++; main.removeCallbacksAndMessages(null)
        socket?.close(1000, null); socket = null
        super.onDestroy()
    }
}
