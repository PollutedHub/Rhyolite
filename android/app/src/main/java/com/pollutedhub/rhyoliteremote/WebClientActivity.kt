package com.pollutedhub.rhyoliteremote

import android.annotation.SuppressLint
import android.app.ActivityManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.system.Os
import android.view.ViewGroup
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import androidx.appcompat.app.AppCompatActivity
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import org.libsdl.app.SDLActivity
import java.io.File

/**
 * One running Roblox: SDL's activity around librhyoblox.so. Each slot is its own class declared
 * with its own process (":wc1".."wc4") and task, so SDL's static state is per game and every game
 * is its own window in Recents / split screen.
 *
 * The launcher passes everything as environment variables ([PhoneClient.launch]); they are set in
 * this process before SDL loads the libraries and runs SDL_main on its thread.
 */
open class WebClientActivity : SDLActivity() {
    private var slot = 0

    override fun onCreate(savedInstanceState: Bundle?) {
        slot = intent.getIntExtra("slot", 0)
        val env = PhoneClient.takeEnv(this, slot)
        if (env == null) {
            // reopened from Recents after the game's process was gone: there is no game to show,
            // and SDL would load and start one, so go to the launcher and end this process
            startActivity(Intent(this, PhoneActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            android.os.Process.killProcess(android.os.Process.myPid())
            return
        }
        for ((k, v) in env) try { Os.setenv(k, v, true) } catch (_: Exception) {}
        val title = intent.getStringExtra("title") ?: "Roblox"
        @Suppress("DEPRECATION")
        setTaskDescription(ActivityManager.TaskDescription("Roblox · $title"))
        super.onCreate(savedInstanceState)
        if (env["WEBLOX_ANDROID_BACKGROUND"] == "1") KeepService.start(this, slot, title)
    }

    override fun getLibraries(): Array<String> = arrayOf("SDL3", "webgpu_dawn", "rhyoblox")

    /** from the downloaded client, not the APK (SDL would look in nativeLibraryDir) */
    override fun loadLibraries() {
        val dir = PhoneClient.libDir(this)
        for (lib in getLibraries()) System.load(File(dir, "lib$lib.so").absolutePath)
    }

    override fun getMainSharedObject(): String = File(PhoneClient.libDir(this), "librhyoblox.so").absolutePath

    override fun onDestroy() {
        super.onDestroy()
        KeepService.stop(this)
        // the host's globals are one game's: never run a second SDL_main in this process
        if (!isChangingConfigurations) android.os.Process.killProcess(android.os.Process.myPid())
    }
}

class WebClient1 : WebClientActivity()
class WebClient2 : WebClientActivity()
class WebClient3 : WebClientActivity()
class WebClient4 : WebClientActivity()

/**
 * "Keep running when switching apps": a foreground service in the game's own process, so Android
 * doesn't kill a game that is off screen. One class per slot, because a service lives in the
 * process the manifest names.
 */
open class KeepService : Service() {
    override fun onBind(intent: Intent?): IBinder? = null
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val slot = intent?.getIntExtra("slot", 0) ?: 0
        val title = intent?.getStringExtra("title") ?: "Roblox"
        val nm = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel(CHANNEL) == null)
            nm.createNotificationChannel(NotificationChannel(CHANNEL, "Roblox running", NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, slot, Intent(this, PhoneClient.slotClass(slot)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n: Notification = NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.drawable.ic_stat)
            .setContentTitle("Roblox is running").setContentText("$title · tap to open").setContentIntent(open).setOngoing(true).build()
        ServiceCompat.startForeground(this, 4000 + slot, n, if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0)
        return START_NOT_STICKY
    }

    companion object {
        const val CHANNEL = "webclient"
        private fun cls(slot: Int): Class<*> = when (slot) { 1 -> Keep1::class.java; 2 -> Keep2::class.java; 3 -> Keep3::class.java; else -> Keep4::class.java }
        fun start(ctx: Context, slot: Int, title: String) {
            try { ctx.startForegroundService(Intent(ctx, cls(slot)).putExtra("slot", slot).putExtra("title", title)) } catch (_: Exception) {}
        }
        fun stop(ctx: Context) { for (s in 1..PhoneClient.SLOTS) try { ctx.stopService(Intent(ctx, cls(s))) } catch (_: Exception) {} }
    }
}

class Keep1 : KeepService()
class Keep2 : KeepService()
class Keep3 : KeepService()
class Keep4 : KeepService()

/**
 * Signs in on Roblox's own login page in a WebView; once Roblox sets .ROBLOSECURITY the account is
 * saved (sealed) and the WebView's cookies are wiped, so the next sign-in starts fresh.
 */
class SignInActivity : AppCompatActivity() {
    private val main = Handler(Looper.getMainLooper())
    private lateinit var web: WebView
    private var done = false

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Th.init(this)
        val cm = CookieManager.getInstance()
        cm.removeAllCookies(null); cm.flush(); WebStorage.getInstance().deleteAllData()
        web = WebView(this)
        web.settings.javaScriptEnabled = true
        web.settings.domStorageEnabled = true
        web.webViewClient = WebViewClient()
        cm.setAcceptThirdPartyCookies(web, true)
        val root = FrameLayout(this)
        root.addView(web, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        setContentView(root)
        title = "Sign in to Roblox"
        web.loadUrl("https://www.roblox.com/login")
        main.postDelayed(::poll, 1000)
    }

    private fun poll() {
        if (done || isFinishing) return
        val all = CookieManager.getInstance().getCookie("https://www.roblox.com") ?: ""
        val c = all.split(';').map { it.trim() }.firstOrNull { it.startsWith(".ROBLOSECURITY=") }?.removePrefix(".ROBLOSECURITY=")
        if (c.isNullOrEmpty()) { main.postDelayed(::poll, 1000); return }
        done = true
        Thread {
            val r = try { Result.success(PhoneClient.addCookie(this, c)) } catch (e: Exception) { Result.failure(e) }
            main.post {
                val cm = CookieManager.getInstance(); cm.removeAllCookies(null); cm.flush(); WebStorage.getInstance().deleteAllData()
                setResult(RESULT_OK, Intent().putExtra("message", r.fold({ "Added ${it.name}" }, { it.message ?: "Couldn't add the account" })))
                finish()
            }
        }.start()
    }

    override fun onDestroy() { main.removeCallbacksAndMessages(null); web.destroy(); super.onDestroy() }
}
