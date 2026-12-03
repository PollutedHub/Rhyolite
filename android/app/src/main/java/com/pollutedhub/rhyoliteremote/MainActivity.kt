package com.pollutedhub.rhyoliteremote

import android.os.Bundle
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.ListView
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okhttp3.Response
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.*
import java.util.concurrent.TimeUnit

/**
 * One screen: enter this PC's LAN address + the 6-character pairing code (Rhyolite's own
 * Settings > Options > Device linking page shows both, under "Rhyolite Remote (Android)"),
 * then watch accounts/instances live and tap Launch to tell the PC to start one. No Roblox
 * runs on the phone at all — this just talks to Rhyolite's own "/control" socket on the PC.
 */
class MainActivity : AppCompatActivity() {
    private lateinit var prefs: android.content.SharedPreferences
    private lateinit var client: OkHttpClient
    private var socket: WebSocket? = null
    private var accounts: List<JSONObject> = emptyList()
    private lateinit var adapter: AccountAdapter

    private lateinit var statusText: TextView
    private lateinit var instancesText: TextView
    private lateinit var hostInput: EditText
    private lateinit var codeInput: EditText
    private lateinit var accountList: ListView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        prefs = getSharedPreferences("rhyolite_remote", MODE_PRIVATE)
        client = OkHttpClient.Builder()
            .pingInterval(15, TimeUnit.SECONDS)
            .retryOnConnectionFailure(true)
            .build()

        statusText = findViewById(R.id.statusText)
        instancesText = findViewById(R.id.instancesText)
        hostInput = findViewById(R.id.hostInput)
        codeInput = findViewById(R.id.codeInput)
        accountList = findViewById(R.id.accountList)

        hostInput.setText(prefs.getString("host", ""))
        codeInput.setText(prefs.getString("code", ""))

        adapter = AccountAdapter { userId -> launch(userId) }
        accountList.adapter = adapter

        findViewById<Button>(R.id.connectBtn).setOnClickListener { connect() }

        if (hostInput.text.isNotBlank() && codeInput.text.isNotBlank()) connect()
    }

    private fun connect() {
        val host = hostInput.text.toString().trim()
        val code = codeInput.text.toString().trim().uppercase()
        if (host.isEmpty() || code.isEmpty()) {
            Toast.makeText(this, "Enter the PC's address and the pairing code", Toast.LENGTH_SHORT).show()
            return
        }
        prefs.edit().putString("host", host).putString("code", code).apply()
        socket?.cancel()
        statusText.text = "Connecting…"
        val url = "ws://$host/control?code=$code"
        val req = Request.Builder().url(url).build()
        socket = client.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(ws: WebSocket, response: Response) {
                runOnUiThread { statusText.text = "Connected to $host" }
            }
            override fun onMessage(ws: WebSocket, text: String) {
                runOnUiThread { handleState(text) }
            }
            override fun onFailure(ws: WebSocket, t: Throwable, response: Response?) {
                runOnUiThread { statusText.text = "Disconnected: ${t.message ?: "couldn't reach that address"}" }
            }
            override fun onClosed(ws: WebSocket, code: Int, reason: String) {
                runOnUiThread { statusText.text = "Disconnected" }
            }
        })
    }

    private fun handleState(text: String) {
        val m = try { JSONObject(text) } catch (e: Exception) { return }
        if (m.optString("type") != "state") return

        val accArr: JSONArray = m.optJSONArray("accounts") ?: JSONArray()
        val list = ArrayList<JSONObject>()
        for (i in 0 until accArr.length()) list.add(accArr.getJSONObject(i))
        accounts = list
        adapter.setItems(list)

        val insArr: JSONArray = m.optJSONArray("instances") ?: JSONArray()
        if (insArr.length() == 0) {
            instancesText.text = "Nothing running right now"
        } else {
            val lines = StringBuilder()
            for (i in 0 until insArr.length()) {
                val ins = insArr.getJSONObject(i)
                val name = ins.optString("name").ifBlank { "Roblox" }
                lines.append("• $name — ${ins.optInt("ramMb")} MB, ${ins.optDouble("cpu")}% CPU\n")
            }
            instancesText.text = lines.toString().trim()
        }
    }

    private fun launch(userId: Long) {
        val sent = socket?.send(JSONObject().put("type", "launch").put("userId", userId).toString()) ?: false
        Toast.makeText(this, if (sent) "Telling the PC to launch it…" else "Not connected", Toast.LENGTH_SHORT).show()
    }

    override fun onDestroy() {
        super.onDestroy()
        socket?.cancel()
    }
}

private class AccountAdapter(private val onLaunch: (Long) -> Unit) : android.widget.BaseAdapter() {
    private var items: List<JSONObject> = emptyList()
    fun setItems(items: List<JSONObject>) { this.items = items; notifyDataSetChanged() }
    override fun getCount() = items.size
    override fun getItem(position: Int) = items[position]
    override fun getItemId(position: Int) = items[position].optLong("userId")

    override fun getView(position: Int, convertView: android.view.View?, parent: android.view.ViewGroup): android.view.View {
        val view = convertView ?: android.view.LayoutInflater.from(parent.context)
            .inflate(R.layout.item_account, parent, false)
        val item = items[position]
        val userId = item.optLong("userId")
        val name = view.findViewById<TextView>(R.id.nameText)
        val sub = view.findViewById<TextView>(R.id.subText)
        val btn = view.findViewById<Button>(R.id.launchBtn)
        name.text = item.optString("name").ifBlank { userId.toString() }
        val lastUsed = item.optLong("lastUsed")
        val lastUsedStr = if (lastUsed > 0)
            "last used " + SimpleDateFormat("d MMM, HH:mm", Locale.getDefault()).format(Date(lastUsed))
        else "never launched"
        sub.text = if (item.optBoolean("expired")) "$lastUsedStr · login expired, sign in again on the PC" else lastUsedStr
        btn.isEnabled = !item.optBoolean("expired")
        btn.setOnClickListener { onLaunch(userId) }
        return view
    }
}
