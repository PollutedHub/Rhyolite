package com.pollutedhub.rhyoliteremote

import android.content.res.ColorStateList
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.TextView
import androidx.core.content.ContextCompat
import androidx.recyclerview.widget.DiffUtil
import androidx.recyclerview.widget.ListAdapter
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.button.MaterialButton
import com.google.android.material.card.MaterialCardView
import com.google.android.material.progressindicator.LinearProgressIndicator

/* ---------------- accounts grid ---------------- */

data class AccountRow(val acc: Account, val runningPid: Long, val starting: Boolean, val selected: Boolean, val selecting: Boolean)

class AccountAdapter(
    private val onAction: (AccountRow) -> Unit,
    private val onTap: (AccountRow) -> Unit,
    private val onLongPress: (AccountRow) -> Unit,
) : ListAdapter<AccountRow, AccountAdapter.VH>(object : DiffUtil.ItemCallback<AccountRow>() {
    override fun areItemsTheSame(a: AccountRow, b: AccountRow) = a.acc.userId == b.acc.userId
    override fun areContentsTheSame(a: AccountRow, b: AccountRow) = a == b
}) {
    class VH(v: View) : RecyclerView.ViewHolder(v) {
        val card: MaterialCardView = v.findViewById(R.id.card)
        val avatar: ImageView = v.findViewById(R.id.avatar)
        val runDot: View = v.findViewById(R.id.runDot)
        val check: ImageView = v.findViewById(R.id.checkMark)
        val name: TextView = v.findViewById(R.id.name)
        val username: TextView = v.findViewById(R.id.username)
        val badge: TextView = v.findViewById(R.id.badge)
        val action: MaterialButton = v.findViewById(R.id.action)
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) =
        VH(LayoutInflater.from(parent.context).inflate(R.layout.item_account, parent, false))

    override fun onBindViewHolder(h: VH, pos: Int) {
        val row = getItem(pos)
        val a = row.acc
        val ctx = h.itemView.context
        fun c(id: Int) = ContextCompat.getColor(ctx, id)

        Images.avatar(h.avatar, a.userId)
        h.name.text = a.name
        h.username.text = if (a.username.isNotEmpty() && a.username != a.name) "@${a.username}" else "ID ${a.userId}"
        h.runDot.visibility = if (row.runningPid > 0) View.VISIBLE else View.GONE
        h.check.visibility = if (row.selected) View.VISIBLE else View.GONE
        h.card.strokeColor = c(if (row.selected) R.color.acc else R.color.outline)
        h.card.strokeWidth = (ctx.resources.displayMetrics.density * if (row.selected) 2 else 1).toInt()

        when {
            row.starting -> badge(h.badge, "Starting…", R.drawable.bg_badge_acc, c(R.color.acc))
            row.runningPid > 0 -> badge(h.badge, "Running", R.drawable.bg_badge_green, c(R.color.green))
            a.expired -> badge(h.badge, "Login expired", R.drawable.bg_badge_red, c(R.color.red))
            else -> { h.badge.background = null; h.badge.setTextColor(c(R.color.faint)); h.badge.text = Fmt.ago(a.lastUsed) }
        }

        val b = h.action
        b.isEnabled = true
        when {
            row.starting -> {
                style(b, "Starting…", R.drawable.ic_play, c(R.color.acc_soft), c(R.color.dim), 0); b.isEnabled = false
            }
            row.runningPid > 0 -> style(b, "Close", R.drawable.ic_power, c(R.color.red_soft), c(R.color.red), 0x66FF5A5A)
            a.expired -> {
                style(b, "Sign in on PC", 0, c(R.color.card2), c(R.color.faint), 0); b.isEnabled = false
            }
            else -> style(b, "Launch", R.drawable.ic_play, c(R.color.acc), c(R.color.text), 0)
        }
        b.setOnClickListener { if (row.selecting) onTap(row) else onAction(row) }
        h.card.setOnClickListener { onTap(row) }
        h.card.setOnLongClickListener { onLongPress(row); true }
    }

    private fun badge(t: TextView, text: String, bg: Int, fg: Int) {
        t.text = text; t.setBackgroundResource(bg); t.setTextColor(fg)
    }

    private fun style(b: MaterialButton, text: String, icon: Int, bg: Int, fg: Int, stroke: Int) {
        b.text = text
        if (icon != 0) b.setIconResource(icon) else b.icon = null
        b.backgroundTintList = ColorStateList.valueOf(bg)
        b.setTextColor(fg)
        b.iconTint = ColorStateList.valueOf(fg)
        b.strokeWidth = if (stroke != 0) (b.resources.displayMetrics.density).toInt() else 0
        b.strokeColor = ColorStateList.valueOf(stroke)
    }
}

/* ---------------- launched list ---------------- */

data class InstanceRow(val ins: Instance, val ramMax: Double, val cpuMax: Double, val gpuMax: Double)

class InstanceAdapter(private val onKill: (Instance) -> Unit) :
    ListAdapter<InstanceRow, InstanceAdapter.VH>(object : DiffUtil.ItemCallback<InstanceRow>() {
        override fun areItemsTheSame(a: InstanceRow, b: InstanceRow) = a.ins.pid == b.ins.pid
        override fun areContentsTheSame(a: InstanceRow, b: InstanceRow) = a == b
        // a usage tick only changes numbers: rebind in place, no fade/flash
        override fun getChangePayload(a: InstanceRow, b: InstanceRow): Any = true
    }) {

    class Meter(root: View) {
        val label: TextView = root.findViewById(R.id.meterLabel)
        val value: TextView = root.findViewById(R.id.meterValue)
        val bar: LinearProgressIndicator = root.findViewById(R.id.meterBar)
    }

    class VH(v: View) : RecyclerView.ViewHolder(v) {
        val avatar: ImageView = v.findViewById(R.id.avatar)
        val name: TextView = v.findViewById(R.id.name)
        val game: TextView = v.findViewById(R.id.game)
        val gameIcon: ImageView = v.findViewById(R.id.gameIcon)
        val kill: ImageButton = v.findViewById(R.id.kill)
        val meta: TextView = v.findViewById(R.id.meta)
        val ram = Meter(v.findViewById(R.id.ram))
        val cpu = Meter(v.findViewById(R.id.cpu))
        val gpu = Meter(v.findViewById(R.id.gpu))
        var boundPid = -1L
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): VH {
        val h = VH(LayoutInflater.from(parent.context).inflate(R.layout.item_instance, parent, false))
        h.ram.label.text = "RAM"; h.cpu.label.text = "CPU"; h.gpu.label.text = "GPU"
        return h
    }

    override fun onBindViewHolder(h: VH, pos: Int) {
        val row = getItem(pos)
        val i = row.ins
        val fresh = h.boundPid != i.pid
        h.boundPid = i.pid
        Images.avatar(h.avatar, i.userId)
        h.name.text = i.name.ifEmpty { "Roblox" }
        h.game.text = when {
            i.game.isNotEmpty() -> i.game
            i.placeId > 0 -> "Place ${i.placeId}"
            else -> "Main menu"
        }
        h.gameIcon.visibility = if (i.placeId > 0 && Images.gameIcon(h.gameIcon, i.placeId, i.gameIcon)) View.VISIBLE else View.GONE
        h.meta.text = "PID ${i.pid}  ·  up ${Fmt.uptime(i.started)}"
        meter(h.ram, Fmt.ram(i.ramMb), i.ramMb / row.ramMax, !fresh)
        meter(h.cpu, Fmt.pct(i.cpu), i.cpu / row.cpuMax, !fresh)
        meter(h.gpu, Fmt.pct(i.gpu), i.gpu / row.gpuMax, !fresh)
        h.kill.setOnClickListener { onKill(i) }
    }

    private fun meter(m: Meter, text: String, frac: Double, animate: Boolean) {
        m.value.text = text
        m.bar.setProgressCompat((frac.coerceIn(0.0, 1.0) * 1000).toInt(), animate)
    }
}
