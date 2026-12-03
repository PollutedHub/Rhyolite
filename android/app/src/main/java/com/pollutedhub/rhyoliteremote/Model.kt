package com.pollutedhub.rhyoliteremote

import org.json.JSONArray
import org.json.JSONObject

data class Account(
    val userId: Long, val name: String, val username: String, val group: String,
    val lastUsed: Long, val expired: Boolean,
)

data class Instance(
    val pid: Long, val userId: Long, val name: String, val username: String,
    val placeId: Long, val game: String, val gameIcon: String, val started: Long,
    val ramMb: Long, val cpu: Double, val gpu: Double,
)

data class Game(val place: Long, val name: String)
data class RobloxVersion(val key: String, val label: String, val latest: Boolean)

/** one "state" message from the PC (see desktop/Core/Remote.cs) */
data class PcState(
    val pc: String, val app: String,
    val accounts: List<Account>, val groups: List<String>, val games: List<Game>,
    val targetPlace: Long, val targetLabel: String,
    val versions: List<RobloxVersion>, val instances: List<Instance>, val starting: Set<Long>,
) {
    companion object {
        private inline fun <T> JSONArray?.map(f: (JSONObject) -> T): List<T> {
            if (this == null) return emptyList()
            val out = ArrayList<T>(length())
            for (i in 0 until length()) optJSONObject(i)?.let { out.add(f(it)) }
            return out
        }

        fun parse(o: JSONObject): PcState {
            val target = o.optJSONObject("target")
            val groups = o.optJSONArray("groups")
            val starting = o.optJSONArray("starting")
            return PcState(
                pc = o.optString("pc"),
                app = o.optString("app"),
                accounts = o.optJSONArray("accounts").map {
                    Account(it.optLong("userId"), it.optString("name"), it.optString("username"), it.optString("group"),
                        it.optLong("lastUsed"), it.optBoolean("expired"))
                },
                groups = if (groups == null) emptyList() else (0 until groups.length()).map { groups.optString(it) }.filter { it.isNotEmpty() },
                games = o.optJSONArray("games").map { Game(it.optLong("place"), it.optString("name")) },
                targetPlace = target?.optLong("place") ?: 0,
                targetLabel = target?.optString("label") ?: "Main menu",
                versions = o.optJSONArray("versions").map { RobloxVersion(it.optString("key"), it.optString("label"), it.optBoolean("latest")) },
                instances = o.optJSONArray("instances").map {
                    Instance(it.optLong("pid"), it.optLong("userId"), it.optString("name"), it.optString("username"),
                        it.optLong("placeId"), it.optString("game"), it.optString("gameIcon"), it.optLong("started"),
                        it.optLong("ramMb"), it.optDouble("cpu", 0.0), it.optDouble("gpu", 0.0))
                },
                starting = if (starting == null) emptySet() else (0 until starting.length()).map { starting.optLong(it) }.toSet(),
            )
        }
    }
}

object Fmt {
    fun ram(mb: Long): String = if (mb >= 1024) String.format("%.1f GB", mb / 1024.0) else "$mb MB"
    fun pct(v: Double): String = if (v >= 10) "${v.toInt()}%" else String.format("%.1f%%", v)
    fun uptime(startedMs: Long): String {
        if (startedMs <= 0) return "—"
        val s = ((System.currentTimeMillis() - startedMs) / 1000).coerceAtLeast(0)
        return when {
            s < 60 -> "${s}s"
            s < 3600 -> "${s / 60}m"
            s < 86400 -> "${s / 3600}h ${(s % 3600) / 60}m"
            else -> "${s / 86400}d ${(s % 86400) / 3600}h"
        }
    }
    fun ago(ms: Long): String {
        if (ms <= 0) return "Never used"
        val m = (System.currentTimeMillis() - ms) / 60000
        return when {
            m < 1 -> "Used just now"
            m < 60 -> "Used ${m}m ago"
            m < 1440 -> "Used ${m / 60}h ago"
            m < 1440L * 60 -> "Used ${m / 1440}d ago"
            else -> "Used a while ago"
        }
    }
}
