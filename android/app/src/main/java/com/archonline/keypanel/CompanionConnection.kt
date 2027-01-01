package com.archonline.keypanel

import okhttp3.*
import org.json.JSONObject
import java.security.MessageDigest
import java.security.cert.X509Certificate
import java.util.Base64
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

class CompanionConnection {
    @Volatile private var client: OkHttpClient? = null
    @Volatile private var socket: WebSocket? = null
    @Volatile var connected: Boolean = false
        private set
    @Volatile var lastMessage: String = ""
        private set

    fun connect(host: String, pin: String, certificatePin: String, onStatus: (String) -> Unit) {
        disconnect()
        val address = host.trim().removePrefix("http://").removePrefix("https://").trimEnd('/').substringBefore(':').trim('[', ']')
        val expectedPin = certificatePin.trim()
        if (address.isBlank() || !expectedPin.startsWith("sha256/")) {
            onStatus("Enter the PC address and TLS SHA-256 fingerprint shown by Windows.")
            return
        }
        val trustManager = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                throw java.security.cert.CertificateException("Client certificates are not accepted")
            }
            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                val certificate = chain?.firstOrNull()
                    ?: throw java.security.cert.CertificateException("Windows certificate missing")
                val actual = "sha256/" + Base64.getEncoder().encodeToString(
                    MessageDigest.getInstance("SHA-256").digest(certificate.publicKey.encoded)
                )
                if (!MessageDigest.isEqual(actual.toByteArray(Charsets.US_ASCII), expectedPin.toByteArray(Charsets.US_ASCII))) {
                    throw java.security.cert.CertificateException("TLS certificate fingerprint mismatch. Pairing stopped.")
                }
            }
        }
        try {
            val ssl = SSLContext.getInstance("TLS")
            ssl.init(null, arrayOf(trustManager), java.security.SecureRandom())
            val secureClient = OkHttpClient.Builder()
                .sslSocketFactory(ssl.socketFactory, trustManager)
                .pingInterval(20, TimeUnit.SECONDS)
                .build()
            client = secureClient
            val request = Request.Builder().url("wss://$address:8765/keypanel/").build()
            socket = secureClient.newWebSocket(request, object : WebSocketListener() {
                override fun onOpen(webSocket: WebSocket, response: Response) {
                    webSocket.send(JSONObject().put("type", "auth").put("pin", pin).toString())
                }
                override fun onMessage(webSocket: WebSocket, text: String) {
                    lastMessage = text
                    val type = runCatching { JSONObject(text).optString("type") }.getOrDefault("")
                    connected = type == "auth.ok" || (connected && type != "auth.error")
                    onStatus(if (type == "auth.ok") "Securely paired with Windows" else if (type == "auth.error") "Pairing PIN rejected" else text)
                }
                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                    connected = false
                    onStatus("Secure connection failed: ${t.message ?: "network error"}")
                }
                override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                    connected = false
                    onStatus("Disconnected")
                }
            })
        } catch (e: Exception) {
            connected = false
            onStatus("Secure connection setup failed: ${e.message}")
        }
    }

    fun send(value: JSONObject): Boolean = socket?.send(value.toString()) ?: false
    fun disconnect() {
        connected = false
        socket?.close(1000, "User disconnected")
        socket = null
        client?.dispatcher?.executorService?.shutdown()
        client = null
    }
}
