package dev.ekrankalem

import android.graphics.RectF
import android.view.MotionEvent
import java.util.concurrent.TimeUnit
import kotlin.math.roundToInt
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

internal class TouchLink(
    private val pairing: Pairing,
    private val onReady: () -> Unit,
    private val onStop: () -> Unit,
) : WebSocketListener(), AutoCloseable {
    private val client = pairing.secureClient().newBuilder().pingInterval(12, TimeUnit.SECONDS).build()
    private var socket: WebSocket? = null
    @Volatile private var closed = false

    fun start() {
        socket = client.newWebSocket(pairing.touchRequest(), this)
    }

    override fun onOpen(webSocket: WebSocket, response: Response) {
        if (!closed) onReady()
    }

    override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
        webSocket.close(1000, null)
    }

    override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
        if (!closed) onStop()
    }

    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
        response?.close()
        if (!closed) onStop()
    }

    fun sendSnapshot(event: MotionEvent, area: RectF) {
        val active = socket ?: return
        val lifted = when (event.actionMasked) {
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP -> event.actionIndex
            else -> -1
        }
        val contacts = event.pointerCount - if (lifted >= 0) 1 else 0
        val motion = event.actionMasked == MotionEvent.ACTION_MOVE
        if (contacts > TouchWire.CONTACT_LIMIT || (0 until event.pointerCount).any {
                it != lifted && (event.getToolType(it) != MotionEvent.TOOL_TYPE_FINGER ||
                    event.getPointerId(it) !in 0..31)
            }) {
            cancelContacts()
            return
        }
        if (active.queueSize() >= MaximumQueuedBytes) {
            close()
            onStop()
            return
        }
        if (motion && active.queueSize() >= MotionBacklogBytes) return

        val snapshot = ArrayList<TouchWire.Contact>(contacts)
        for (index in 0 until event.pointerCount) {
            if (index == lifted) continue
            snapshot.add(TouchWire.Contact(event.getPointerId(index) + 1,
                normalize(event.getX(index) - area.left, area.width()),
                normalize(event.getY(index) - area.top, area.height())))
        }
        active.send(TouchWire.encode(snapshot))
    }

    fun cancelContacts() {
        socket?.send(TouchWire.cancel())
    }

    override fun close() {
        if (closed) return
        closed = true
        val active = socket
        socket = null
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
        const val MotionBacklogBytes = 48L // Four complete two-contact snapshots.
        const val MaximumQueuedBytes = 768L

        fun normalize(value: Float, span: Float) = ((value / span).coerceIn(0f, 1f) * 65535).roundToInt()
    }
}
