package com.pollutedhub.rhyoliteremote

import android.Manifest
import android.app.Activity
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat

/** The PC's notifications (Roblox started / closed, recovered, alerts) as the phone's own. */
object Notes {
    const val ALERTS = "alerts"
    const val LINK = "link"
    private var n = 1000

    fun channels(ctx: Context) {
        if (Build.VERSION.SDK_INT < 26) return
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(ALERTS, "From the PC", NotificationManager.IMPORTANCE_HIGH).apply { description = "Roblox started or closed, recovered, alerts" })
        nm.createNotificationChannel(NotificationChannel(LINK, "Staying connected", NotificationManager.IMPORTANCE_MIN).apply { description = "Shown while the app keeps watch for the PC's notifications"; setShowBadge(false) })
    }

    fun allowed(ctx: Context) = Build.VERSION.SDK_INT < 33 || ctx.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    fun ask(a: Activity) { if (!allowed(a) && Build.VERSION.SDK_INT >= 33) a.requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 7) }

    fun open(ctx: Context): PendingIntent = PendingIntent.getActivity(ctx, 0,
        Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP), PendingIntent.FLAG_IMMUTABLE)

    fun show(ctx: Context, title: String, text: String) {
        if (!allowed(ctx)) return
        channels(ctx)
        val b = NotificationCompat.Builder(ctx, ALERTS).setSmallIcon(R.drawable.ic_stat).setContentTitle(title).setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text)).setAutoCancel(true).setContentIntent(open(ctx))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
        try { NotificationManagerCompat.from(ctx).notify(n++, b.build()) } catch (_: SecurityException) { }
    }
}
