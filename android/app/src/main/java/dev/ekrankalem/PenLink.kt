package dev.ekrankalem

import android.view.MotionEvent
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.Buffer
import okio.ByteString
import java.util.concurrent.TimeUnit

internal enum class PenPhase(val wire: Int) { HOVER(1), DOWN(2), MOVE(3), UP(4), LEAVE(5) }

internal fun MotionEvent.requestsPenEraser(index: Int): Boolean = when (getToolType(index)) {
    MotionEvent.TOOL_TYPE_ERASER -> true
    MotionEvent.TOOL_TYPE_STYLUS ->
        buttonState and (MotionEvent.BUTTON_STYLUS_PRIMARY or MotionEvent.BUTTON_STYLUS_SECONDARY) != 0
    else -> false
}

internal fun interface PenSink {
    fun send(phase: PenPhase, x: Int, y: Int, pressure: Int, erase: Boolean)
}

internal class PenLink(
    private val pairing: Pairing,
    private val onReady: (Int, Int) -> Unit,
    private val onStop: (Int?) -> Unit,
) : WebSocketListener(), PenSink, AutoCloseable {
    private val client = pairing.secureClient().newBuilder().pingInterval(12, TimeUnit.SECONDS).build()
    private var socket: WebSocket? = null
    private var greeted = false
    private var cancelQueued = false
    @Volatile private var closed = false
    @Volatile private var hostEraser = false

    fun start() {
        socket = client.newWebSocket(pairing.penRequest(), this)
    }

    override fun onOpen(webSocket: WebSocket, response: Response) {
        hostEraser = response.header("X-EkranKalem-Pen-Eraser") == "1"
    }

    override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
        if (greeted || bytes.size != 4) {
            webSocket.cancel()
            return
        }

        val dimensions = Buffer().write(bytes)
        val width = dimensions.readShort().toInt() and 0xffff
        val height = dimensions.readShort().toInt() and 0xffff
        if (width == 0 || height == 0) {
            webSocket.cancel()
            return
        }

        greeted = true
        if (!closed) onReady(width, height)
    }

    override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
        webSocket.close(1000, null)
    }

    override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
        if (!closed) onStop(null)
    }

    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
        val status = response?.code
        response?.close()
        if (!closed) {
            if (status != 403) android.util.Log.w("EkranKalem", "Pen stopped: ${status ?: t.javaClass.simpleName}")
            onStop(status)
        }
    }

    override fun send(phase: PenPhase, x: Int, y: Int, pressure: Int, erase: Boolean) {
        if (cancelQueued) return
        val connected = socket ?: return
        val queuedBytes = connected.queueSize()
        if (queuedBytes >= MaximumQueuedPenBytes) {
            cancelQueued = true
            client.dispatcher.executorService.execute { connected.cancel() }
            return
        }
        // OkHttp counts payload bytes. Don't build a trail of stale move/hover samples;
        // leave room for the contact edges, especially UP, so Windows doesn't hold the pen down.
        if (queuedBytes >= MotionBacklogBytes && (phase == PenPhase.MOVE || phase == PenPhase.HOVER)) return

        val mode = phase.wire or (if (erase && hostEraser) EraserBit else 0)
        connected.send(Buffer().writeByte(1).writeByte(mode)
            .writeShort(x).writeShort(y).writeShort(pressure).readByteString())
    }

    override fun close() {
        if (closed) return
        closed = true
        val active = socket
        socket = null
        // Closing a pooled TLS socket can send close_notify; this must not run on Android's UI thread.
        val executor = client.dispatcher.executorService
        executor.execute {
            try {
                active?.cancel()
                client.connectionPool.evictAll()
            } finally {
                executor.shutdown()
            }
        }
    }

    private companion object {
        const val EraserBit = 0x80
        const val PenPacketBytes = 8L
        // Eight samples are roughly 33–67 ms at 120–240 pen samples/sec, before network delay.
        const val MotionBacklogBytes = 8 * PenPacketBytes
        // If even the contact edges fill this cap, reconnect instead of replaying the old stroke.
        const val MaximumQueuedPenBytes = 64 * PenPacketBytes
    }
}
