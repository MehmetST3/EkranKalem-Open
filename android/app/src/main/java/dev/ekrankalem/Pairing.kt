package dev.ekrankalem

import java.net.InetAddress
import java.net.Proxy
import java.net.UnknownHostException
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import okhttp3.Dns
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request

internal class Pairing private constructor(
    private val address: InetAddress,
    val port: Int,
    private val token: String,
    private val pin: String,
    val persistent: Boolean,
) {
    val host: String get() = address.hostAddress.orEmpty()

    fun videoRequest(): Request = request("https", "display.h264")
    fun audioRequest(): Request = request("https", "audio.pcm")
    fun penRequest(): Request = request("wss", "pen")
    fun touchRequest(): Request = request("wss", "touch")

    private fun request(scheme: String, path: String): Request = Request.Builder()
        .url("$scheme://${if (persistent) ServerName else host}:$port/$path")
        .header("Authorization", "Bearer $token")
        .build()

    fun secureClient(): OkHttpClient {
        val pinnedLeaf = ByteArray(pin.length / 2) { i -> pin.substring(i * 2, i * 2 + 2).toInt(16).toByte() }
        val trust = LeafPin(pinnedLeaf)
        val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
        return OkHttpClient.Builder()
            .sslSocketFactory(tls.socketFactory, trust)
            // Route to the selected private address without changing certificate hostname verification.
            .dns(object : Dns {
                override fun lookup(hostname: String): List<InetAddress> {
                    if (hostname == ServerName || hostname == host) return listOf(address)
                    throw UnknownHostException(hostname)
                }
            })
            .proxy(Proxy.NO_PROXY)
            // One ordered low-latency response on its own socket; no HTTP/2 stream flow-control queue.
            .protocols(listOf(Protocol.HTTP_1_1))
            .followRedirects(false)
            .followSslRedirects(false)
            .retryOnConnectionFailure(false)
            .connectTimeout(5L, TimeUnit.SECONDS)
            .readTimeout(5L, TimeUnit.SECONDS)
            .build()
    }

    fun atAddress(text: String): Pairing? = localIpv4(text)?.let { Pairing(it, port, token, pin, persistent) }

    fun encoded(): String = "${if (persistent) "EK2" else "EK1"}:$host:$port:$token:$pin"

    companion object {
        private const val ServerName = "ekrankalem.local"
        private val Token = Regex("[0-9a-f]{32}")
        private val Pin = Regex("[0-9a-f]{64}")

        fun parse(text: String): Pairing? {
            if (text.length > 123) return null
            val parts = text.split(':')
            if (parts.size != 5 || parts[0] !in listOf("EK1", "EK2")) return null
            val address = localIpv4(parts[1]) ?: return null
            val port = parts[2].toIntOrNull()?.takeIf { it in 1..65535 && it.toString() == parts[2] } ?: return null
            if (!Token.matches(parts[3]) || !Pin.matches(parts[4])) return null
            return Pairing(address, port, parts[3], parts[4], parts[0] == "EK2")
        }

        private fun localIpv4(text: String): InetAddress? {
            if (text.length !in 7..15) return null
            val parts = text.split('.')
            if (parts.size != 4) return null
            val octets = parts.map { part ->
                part.toIntOrNull()?.takeIf { it in 0..255 && it.toString() == part } ?: return null
            }
            val (first, second) = octets
            val local = first == 127 || first == 10 || (first == 192 && second == 168) ||
                (first == 172 && second in 16..31)
            return if (local) InetAddress.getByAddress(octets.map(Int::toByte).toByteArray()) else null
        }
    }

    private class LeafPin(private val expected: ByteArray) : X509TrustManager {
        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

        override fun checkClientTrusted(chain: Array<X509Certificate>?, authType: String?): Unit =
            throw CertificateException("Client authentication is not supported")

        override fun checkServerTrusted(chain: Array<X509Certificate>?, authType: String?) {
            val leaf = chain?.firstOrNull() ?: throw CertificateException("No server certificate")
            leaf.checkValidity()
            val digest = MessageDigest.getInstance("SHA-256").digest(leaf.encoded)
            if (!MessageDigest.isEqual(digest, expected)) throw CertificateException("PC identity changed")
        }
    }
}
