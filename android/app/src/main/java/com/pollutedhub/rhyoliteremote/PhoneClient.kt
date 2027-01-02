package com.pollutedhub.rhyoliteremote

import android.app.ActivityManager
import android.content.Context
import android.content.Intent
import android.os.Build
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.KeyStore
import java.util.concurrent.TimeUnit
import java.util.zip.ZipInputStream
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Roblox's WebClient running on this phone (rhyoblox for Android).
 *
 * The client (librhyoblox.so + libSDL3.so + libwebgpu_dawn.so and the asset list) is not in the APK:
 * it is ~100 MB and changes with every Roblox update, so it is downloaded from rhyoblox's
 * `android-latest` release into the app's files, like Rhyolite on the PC installs it. Each running
 * client is one of [SLOTS] WebClient activities, each in its own process (SDL keeps static state,
 * so one game per process), which is what lets several accounts play at once.
 */
object PhoneClient {
    const val REPO = "PollutedHub/rhyoblox"
    const val ZIP_URL = "https://github.com/$REPO/releases/download/android-latest/rhyoblox-android-arm64.zip"
    const val ID_URL = "https://github.com/$REPO/releases/download/android-latest/build-id.txt"
    const val SLOTS = 4

    private val http = OkHttpClient.Builder().connectTimeout(15, TimeUnit.SECONDS).readTimeout(60, TimeUnit.SECONDS).build()

    /** arm64 phones on Android 10+: what the native build targets */
    fun supported(): Boolean = Build.VERSION.SDK_INT >= 29 && Build.SUPPORTED_64_BIT_ABIS.contains("arm64-v8a")

    fun dir(ctx: Context) = File(ctx.filesDir, "webclient")
    fun libDir(ctx: Context) = File(dir(ctx), "lib")
    fun installed(ctx: Context) = File(libDir(ctx), "librhyoblox.so").isFile && File(libDir(ctx), "libSDL3.so").isFile && File(libDir(ctx), "libwebgpu_dawn.so").isFile
    fun buildId(ctx: Context): String = try { File(dir(ctx), "build-id.txt").readText().trim() } catch (_: Exception) { "" }
    fun sizeMb(ctx: Context): Long = (dir(ctx).walkTopDown().filter { it.isFile }.sumOf { it.length() }) / (1024 * 1024)

    /* ======================= install / update ======================= */

    /** blocking: the build id on GitHub, or null when it can't be reached */
    fun latestId(): String? = try {
        http.newCall(Request.Builder().url("$ID_URL?t=${System.currentTimeMillis()}").build()).execute().use { r ->
            if (r.isSuccessful) r.body?.string()?.trim()?.takeIf { it.length >= 7 } else null
        }
    } catch (_: Exception) { null }

    /** blocking; progress 0..100 (download), then 101 while unpacking */
    fun install(ctx: Context, progress: (Int) -> Unit) {
        val zip = File(ctx.cacheDir, "rhyoblox-android-arm64.zip")
        http.newCall(Request.Builder().url(ZIP_URL).build()).execute().use { r ->
            if (!r.isSuccessful) throw Exception(if (r.code == 404) "No Android build published yet" else "Download failed (${r.code})")
            val body = r.body ?: throw Exception("Download failed")
            val total = body.contentLength()
            body.byteStream().use { input ->
                zip.outputStream().use { out ->
                    val buf = ByteArray(256 * 1024); var done = 0L; var last = -1
                    while (true) {
                        val n = input.read(buf); if (n < 0) break
                        out.write(buf, 0, n); done += n
                        val p = if (total > 0) (done * 100 / total).toInt() else -1
                        if (p != last) { last = p; progress(p) }
                    }
                }
            }
        }
        progress(101)
        // unpack beside the old one, then swap: a client that is running keeps the files it has open
        val tmp = File(ctx.filesDir, "webclient.new"); tmp.deleteRecursively(); tmp.mkdirs()
        ZipInputStream(zip.inputStream().buffered()).use { z ->
            while (true) {
                val e = z.nextEntry ?: break
                // the zip holds one folder (rhyoblox-android-arm64/); its contents are the client
                val rel = e.name.substringAfter('/', "")
                if (rel.isEmpty() || rel.contains("..")) continue
                val f = File(tmp, rel)
                if (e.isDirectory) { f.mkdirs(); continue }
                f.parentFile?.mkdirs()
                f.outputStream().use { z.copyTo(it) }
            }
        }
        zip.delete()
        if (!File(tmp, "lib/librhyoblox.so").isFile) { tmp.deleteRecursively(); throw Exception("The download has no librhyoblox.so") }
        val old = File(ctx.filesDir, "webclient.old"); old.deleteRecursively()
        dir(ctx).let { if (it.exists()) it.renameTo(old) }
        if (!tmp.renameTo(dir(ctx))) throw Exception("Couldn't install")
        old.deleteRecursively()
    }

    fun uninstall(ctx: Context) { dir(ctx).deleteRecursively(); File(ctx.filesDir, "wc").deleteRecursively(); sharedDir(ctx).deleteRecursively() }

    /** game files named after a hash of their contents: one copy for every account, kept through updates */
    private fun sharedDir(ctx: Context) = File(ctx.filesDir, "wc-shared")
    private const val SHARED_MAX = 2L shl 30

    /** over 2 GB: the oldest go (they are downloaded again if a game needs them) */
    private fun trimShared(ctx: Context) {
        val all = sharedDir(ctx).walkTopDown().filter { it.isFile }.toList()
        var size = all.sumOf { it.length() }
        if (size <= SHARED_MAX) return
        for (f in all.sortedBy { it.lastModified() }) {
            if (size <= SHARED_MAX * 8 / 10) break
            val n = f.length(); if (f.delete()) size -= n
        }
    }

    /* ======================= accounts (cookies sealed with the Android Keystore) ======================= */

    data class Account(val userId: Long, val name: String, val display: String, val cookie: String)

    private fun prefs(ctx: Context) = ctx.getSharedPreferences("webclient", Context.MODE_PRIVATE)

    fun accounts(ctx: Context): List<Account> = try {
        val a = JSONArray(prefs(ctx).getString("accounts", "[]"))
        (0 until a.length()).mapNotNull { i ->
            val o = a.optJSONObject(i) ?: return@mapNotNull null
            val cookie = Vault.open(o.optString("cookie")) ?: return@mapNotNull null
            Account(o.optLong("userId"), o.optString("name"), o.optString("display"), cookie)
        }
    } catch (_: Exception) { emptyList() }

    private fun saveAccounts(ctx: Context, list: List<Account>) {
        val a = JSONArray()
        for (x in list) a.put(JSONObject().put("userId", x.userId).put("name", x.name).put("display", x.display).put("cookie", Vault.seal(x.cookie)))
        prefs(ctx).edit().putString("accounts", a.toString()).apply()
    }

    fun removeAccount(ctx: Context, userId: Long) = saveAccounts(ctx, accounts(ctx).filter { it.userId != userId })

    /** blocking: checks the cookie with Roblox and saves the account it belongs to */
    fun addCookie(ctx: Context, raw: String): Account {
        var cookie = raw.trim().removePrefix(".ROBLOSECURITY=").trim().trim('"')
        val semi = cookie.indexOf(';'); if (semi > 0) cookie = cookie.substring(0, semi)
        if (cookie.length < 100) throw Exception("That doesn't look like a .ROBLOSECURITY cookie")
        val req = Request.Builder().url("https://users.roblox.com/v1/users/authenticated").header("Cookie", ".ROBLOSECURITY=$cookie").build()
        val acc = http.newCall(req).execute().use { r ->
            if (r.code == 401) throw Exception("Roblox says this cookie is signed out")
            if (!r.isSuccessful) throw Exception("Roblox said ${r.code}")
            val o = JSONObject(r.body!!.string())
            Account(o.optLong("id"), o.optString("name"), o.optString("displayName"), cookie)
        }
        if (acc.userId <= 0) throw Exception("Roblox didn't say which account this is")
        saveAccounts(ctx, accounts(ctx).filter { it.userId != acc.userId } + acc)
        return acc
    }

    /* ======================= options ======================= */

    data class Options(val memorySaver: Int, val renderScale: Double, val fpsCap: Int, val background: Boolean)

    fun options(ctx: Context) = prefs(ctx).let {
        Options(it.getInt("memorySaver", 1), it.getFloat("renderScale", 1f).toDouble(), it.getInt("fpsCap", 0), it.getBoolean("background", false))
    }
    fun setOption(ctx: Context, key: String, v: Any) = prefs(ctx).edit().apply {
        when (v) { is Int -> putInt(key, v); is Double -> putFloat(key, v.toFloat()); is Boolean -> putBoolean(key, v); is String -> putString(key, v) }
    }.apply()

    fun recentPlaces(ctx: Context): List<String> = prefs(ctx).getString("places", "")!!.split(',').filter { it.isNotBlank() }
    private fun rememberPlace(ctx: Context, place: String) {
        val l = (listOf(place) + recentPlaces(ctx).filter { it != place }).take(6)
        prefs(ctx).edit().putString("places", l.joinToString(",")).apply()
    }

    /* ======================= running clients ======================= */

    fun slotClass(n: Int): Class<*> = when (n) { 1 -> WebClient1::class.java; 2 -> WebClient2::class.java; 3 -> WebClient3::class.java; else -> WebClient4::class.java }
    fun work(ctx: Context) = File(ctx.filesDir, "wc").apply { mkdirs() }
    fun statusFile(ctx: Context, n: Int) = File(work(ctx), "slot$n.json")
    fun logFile(ctx: Context, n: Int) = File(work(ctx), "slot$n.log")

    data class Running(val slot: Int, val pid: Int, val account: String, val userId: Long, val place: String, val status: JSONObject?)

    /** the slots whose process is alive (their activity is a game) */
    fun running(ctx: Context): List<Running> {
        val am = ctx.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val procs = am.runningAppProcesses ?: emptyList()
        val out = ArrayList<Running>()
        for (n in 1..SLOTS) {
            val p = procs.firstOrNull { it.processName == "${ctx.packageName}:wc$n" } ?: continue
            val meta = try { JSONObject(prefs(ctx).getString("slot$n", "{}")!!) } catch (_: Exception) { JSONObject() }
            val st = try { JSONObject(statusFile(ctx, n).readText()) } catch (_: Exception) { null }
            out.add(Running(n, p.pid, meta.optString("account"), meta.optLong("userId"), meta.optString("place"), st))
        }
        return out
    }

    fun stop(r: Running) = android.os.Process.killProcess(r.pid)

    /** brings a running client's window to the front */
    fun open(ctx: Context, slot: Int) {
        ctx.startActivity(Intent(ctx, slotClass(slot)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT))
    }

    /** starts [acc] in the first free slot; returns the slot, or throws with a reason */
    fun launch(ctx: Context, acc: Account, place: String, job: String): Int {
        if (!installed(ctx)) throw Exception("Install the WebClient first")
        if (!place.all { it.isDigit() } || place.isEmpty()) throw Exception("Enter a place ID (the number in the game's link)")
        val busy = running(ctx).map { it.slot }.toSet()
        val n = (1..SLOTS).firstOrNull { it !in busy } ?: throw Exception("$SLOTS games are already running")
        if (busy.isEmpty()) Thread { try { trimShared(ctx.applicationContext) } catch (_: Exception) {} }.start()
        val o = options(ctx)
        val profile = File(work(ctx), "u${acc.userId}").apply { mkdirs() }
        statusFile(ctx, n).delete()
        val am = ctx.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val mem = ActivityManager.MemoryInfo().also { am.getMemoryInfo(it) }
        val env = HashMap<String, String>()
        env["ROBLOX_ROBLOSECURITY"] = acc.cookie
        env["WC_PLACE"] = place
        if (job.isNotBlank()) env["WC_JOB_ID"] = job.trim()
        env["WEBLOX_TITLE"] = acc.name
        env["WEBLOX_WORKDIR"] = profile.absolutePath
        env["WC_OPFS"] = File(profile, "opfs").absolutePath
        env["WEBLOX_SHARED_CACHE"] = sharedDir(ctx).absolutePath
        // the engine's own files: one copy for every account, replaced with the client
        env["WC_CONTENT"] = File(dir(ctx), "data/content").absolutePath
        env["WC_META"] = File(dir(ctx), "data/meta.json").absolutePath
        env["WEBLOX_LOG_FILE"] = logFile(ctx, n).absolutePath
        env["WEBLOX_STATUS_FILE"] = statusFile(ctx, n).absolutePath
        env["SSL_CERT_FILE"] = caFile(ctx).absolutePath
        env["TMPDIR"] = ctx.cacheDir.absolutePath
        env["HOME"] = profile.absolutePath
        env["WEBLOX_ANDROID_DENSITY"] = ctx.resources.displayMetrics.density.toString()
        env["WEBLOX_ANDROID_MODEL"] = Build.MODEL ?: ""
        env["WEBLOX_ANDROID_RELEASE"] = Build.VERSION.RELEASE ?: ""
        env["WEBLOX_ANDROID_MEMORY_MB"] = (mem.totalMem / (1024 * 1024)).toString()
        env["WEBLOX_LOW_MEMORY"] = o.memorySaver.toString()
        env["WEBLOX_RENDER_SCALE"] = String.format(java.util.Locale.ROOT, "%.2f", o.renderScale)
        if (o.fpsCap > 0) env["WEBLOX_FPS_CAP"] = o.fpsCap.toString()
        env["WEBLOX_ANDROID_BACKGROUND"] = if (o.background) "1" else "0"
        prefs(ctx).edit().putString("slot$n", JSONObject().put("account", acc.name).put("userId", acc.userId).put("place", place).put("at", System.currentTimeMillis()).toString()).apply()
        logFile(ctx, n).delete() // (so a game that dies before its log starts doesn't show the last one's)
        rememberPlace(ctx, place)
        // the settings (with the cookie) go to the game's process in a sealed file it reads once and
        // deletes, not in the Intent: Android keeps a task's Intent in Recents
        envFile(ctx, n).writeText(Vault.seal(JSONObject(env as Map<*, *>).toString()))
        ctx.startActivity(Intent(ctx, slotClass(n)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            .putExtra("slot", n).putExtra("title", acc.name))
        return n
    }

    /** Android's own trusted certificate authorities as one PEM file: what the game checks its connections
     *  against. Only the system's, not ones added on the device, which could read the sign-in */
    private fun caFile(ctx: Context): File {
        val f = File(work(ctx), "cacert.pem")
        val ks = KeyStore.getInstance("AndroidCAStore").apply { load(null) }
        val sb = StringBuilder(); var n = 0
        for (a in ks.aliases()) {
            if (!a.startsWith("system:")) continue
            val c = try { ks.getCertificate(a)?.encoded } catch (_: Exception) { null } ?: continue
            sb.append("-----BEGIN CERTIFICATE-----\n").append(Base64.encodeToString(c, Base64.NO_WRAP).chunked(64).joinToString("\n")).append("\n-----END CERTIFICATE-----\n"); n++
        }
        if (n == 0) throw Exception("Android's list of trusted certificates is empty, so the game couldn't connect safely")
        val tmp = File(work(ctx), "cacert.tmp"); tmp.writeText(sb.toString()); tmp.renameTo(f)
        return f
    }

    fun envFile(ctx: Context, n: Int) = File(work(ctx), "slot$n.env")

    /** in the game's process: the launch settings, once */
    fun takeEnv(ctx: Context, n: Int): Map<String, String>? {
        val f = envFile(ctx, n)
        val text = try { f.readText() } catch (_: Exception) { return null }
        f.delete()
        val o = JSONObject(Vault.open(text) ?: return null)
        return o.keys().asSequence().associateWith { o.optString(it) }
    }

    /** "joined" / "in-game" ... from the status file, in words */
    fun stateText(st: JSONObject?): String = when (st?.optString("state")) {
        null, "" -> "Starting"
        "starting" -> "Starting"
        "loading" -> "Loading"
        "joined" -> "Joining"
        "in-game" -> "In game"
        "left" -> "Left the game"
        "join-failed" -> "Couldn't join"
        "gpu-lost" -> "Graphics stopped"
        else -> st.optString("state")
    }

    /** the last game in a slot that isn't running any more, and when it was launched */
    data class Ended(val slot: Int, val account: String, val at: Long)
    fun lastEnded(ctx: Context): Ended? {
        val busy = running(ctx).map { it.slot }.toSet()
        return (1..SLOTS).filter { it !in busy }.mapNotNull { n ->
            val m = try { JSONObject(prefs(ctx).getString("slot$n", "") ?: "") } catch (_: Exception) { return@mapNotNull null }
            if (m.optLong("at") > 0) Ended(n, m.optString("account"), m.optLong("at")) else null
        }.maxByOrNull { it.at }
    }

    /** what ended a slot's last game, for a bug report: the device, Android's own record of why the process
     *  died (with the crash's stack on Android 12+), and the game's log. Sign-in values are taken out */
    fun report(ctx: Context, n: Int): String {
        val sb = StringBuilder()
        sb.append("Rhyolite ").append(try { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName } catch (_: Exception) { "?" })
            .append(" · client ").append(buildId(ctx).take(7)).append('\n')
        sb.append(Build.MANUFACTURER).append(' ').append(Build.MODEL).append(" · Android ").append(Build.VERSION.RELEASE)
            .append(" · ").append(Build.SUPPORTED_ABIS.joinToString(",")).append(" · running as ").append(System.getProperty("os.arch")).append('\n')
        val vk = ctx.packageManager.systemAvailableFeatures.firstOrNull { it.name == android.content.pm.PackageManager.FEATURE_VULKAN_HARDWARE_VERSION }?.version
        sb.append("Vulkan ").append(if (vk == null) "not available" else "${vk shr 22}.${(vk shr 12) and 0x3ff}")
        val am = ctx.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val mem = ActivityManager.MemoryInfo().also { am.getMemoryInfo(it) }
        sb.append(" · RAM ").append(mem.availMem shr 20).append(" of ").append(mem.totalMem shr 20).append(" MB free\n\n")
        if (running(ctx).any { it.slot == n }) sb.append("Still running\n")
        else if (Build.VERSION.SDK_INT >= 30) try {
            val e = am.getHistoricalProcessExitReasons(ctx.packageName, 0, 0).firstOrNull { it.processName == "${ctx.packageName}:wc$n" }
            if (e == null) sb.append("Android has no record of it closing\n")
            else {
                sb.append("Closed: ").append(exitText(e)).append('\n')
                e.description?.let { sb.append(it).append('\n') }
                // a native crash's trace is a binary (protobuf) tombstone: its text is the signal, the message and the functions
                if (e.reason == android.app.ApplicationExitInfo.REASON_CRASH_NATIVE || e.reason == android.app.ApplicationExitInfo.REASON_ANR)
                    e.traceInputStream?.use { sb.append("\nCrash details:\n").append(readable(it.readBytes())).append('\n') }
            }
        } catch (x: Exception) { sb.append("(couldn't read Android's record: ").append(x.message).append(")\n") }
        sb.append("\nLog:\n").append(tail(logFile(ctx, n), 500))
        return clean(sb.toString())
    }

    @androidx.annotation.RequiresApi(30)
    private fun exitText(e: android.app.ApplicationExitInfo): String = when (e.reason) {
        android.app.ApplicationExitInfo.REASON_CRASH_NATIVE -> "the game crashed (signal ${e.status})"
        android.app.ApplicationExitInfo.REASON_CRASH -> "the app crashed"
        android.app.ApplicationExitInfo.REASON_ANR -> "it stopped responding"
        android.app.ApplicationExitInfo.REASON_LOW_MEMORY -> "Android ran out of memory"
        android.app.ApplicationExitInfo.REASON_SIGNALED -> if (e.status == 9) "it was killed (often out of memory)" else "signal ${e.status}"
        android.app.ApplicationExitInfo.REASON_EXIT_SELF -> "the game quit by itself (code ${e.status})"
        android.app.ApplicationExitInfo.REASON_USER_REQUESTED -> "closed by you"
        else -> "reason ${e.reason}, status ${e.status}"
    }

    private fun readable(b: ByteArray): String {
        val out = ArrayList<String>(); val cur = StringBuilder()
        for (x in b) { val c = x.toInt() and 0xff; if (c in 32..126) cur.append(c.toChar()) else { if (cur.length >= 5) out.add(cur.toString()); cur.setLength(0) } }
        if (cur.length >= 5) out.add(cur.toString())
        return out.take(60).joinToString("\n").take(3500)
    }

    private fun clean(s: String): String = s
        .replace(Regex("_\\|WARNING[^\\s\"';]*(\\|_[^\\s\"';]*)?"), "[cookie]")
        .replace(Regex("(?i)(ROBLOSECURITY|ticket|token|authorization)([=:\"\\s]+)[^\\s&\"';,]{12,}"), "$1$2[hidden]")
        .replace(Regex("[A-Za-z0-9+/_=-]{80,}"), "[hidden]")

    fun tail(f: File, lines: Int): String = try {
        val all = f.readLines(); all.takeLast(lines).joinToString("\n")
    } catch (_: Exception) { "(no log yet)" }
}

/** AES-GCM with a key that never leaves the Android Keystore: saved cookies are useless off this phone */
object Vault {
    private const val ALIAS = "rhyolite-webclient-accounts"
    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val g = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        g.init(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
        return g.generateKey()
    }
    fun seal(s: String): String {
        val c = Cipher.getInstance("AES/GCM/NoPadding"); c.init(Cipher.ENCRYPT_MODE, key())
        return Base64.encodeToString(c.iv, Base64.NO_WRAP) + ":" + Base64.encodeToString(c.doFinal(s.toByteArray()), Base64.NO_WRAP)
    }
    fun open(s: String): String? = try {
        val (iv, ct) = s.split(':', limit = 2)
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, Base64.decode(iv, Base64.NO_WRAP)))
        String(c.doFinal(Base64.decode(ct, Base64.NO_WRAP)))
    } catch (_: Exception) { null }
}
