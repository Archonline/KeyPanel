package com.archonline.keypanel

import okhttp3.*
import okio.ByteString
import org.json.JSONObject
import java.util.concurrent.TimeUnit

class CompanionConnection {
    private val client = OkHttpClient.Builder().pingInterval(20, TimeUnit.SECONDS).build()
    @Volatile private var socket: WebSocket? = null
    @Volatile var connected: Boolean = false
        private set
    @Volatile var lastMessage: String = ""
        private set

    fun connect(host: String, pin: String, onStatus: (String) -> Unit) {
        disconnect()
        val address = host.trim().removePrefix("http://").removePrefix("https://").trimEnd('/')
        val request = Request.Builder().url("ws://$address:8765/keypanel/").build()
        socket = client.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                webSocket.send(JSONObject().put("type", "auth").put("pin", pin).toString())
            }
            override fun onMessage(webSocket: WebSocket, text: String) {
                lastMessage = text
                val type = runCatching { JSONObject(text).optString("type") }.getOrDefault("")
                connected = type == "auth.ok" || (connected && type != "auth.error")
                onStatus(if (type == "auth.ok") "Connected to Windows" else if (type == "auth.error") "Pairing PIN rejected" else text)
            }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                connected = false
                onStatus("Connection failed: ${t.message ?: "network error"}")
            }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                connected = false
                onStatus("Disconnected")
            }
        })
    }
    fun send(value: JSONObject): Boolean = socket?.send(value.toString()) ?: false
    fun disconnect() { connected = false; socket?.close(1000, "User disconnected"); socket = null }
}
