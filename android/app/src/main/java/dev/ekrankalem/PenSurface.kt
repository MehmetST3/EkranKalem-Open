package dev.ekrankalem

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.os.Build
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import kotlin.math.roundToInt

internal class PenSurface(context: Context) : View(context) {
    private sealed interface Range {
        data object Idle : Range
        data class Hovering(val lastSeenAt: Long) : Range
        data class Contact(val pointerId: Int, val erases: Boolean) : Range
    }

    private val active = RectF()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private var link: PenSink? = null
    private var touch: TouchLink? = null
    private var surfaceRatio = 0f
    private var range: Range = Range.Idle
    private var fingerGesture = false

    fun attach(connection: PenSink, width: Int, height: Int, padOnly: Boolean) {
        link = connection
        surfaceRatio = if (padOnly) width.toFloat() / height else 0f
        updateArea()
    }

    fun detach() {
        link = null
        range = Range.Idle
        surfaceRatio = 0f
        updateArea()
    }

    fun setTouch(connection: TouchLink?) {
        cancelFingers()
        touch = connection
    }

    fun cancelInput() {
        cancelFingers()
        if (range != Range.Idle) leave()
    }

    fun centerCursor(): Boolean {
        val sender = link ?: return false
        if (range is Range.Contact) return false
        sender.send(PenPhase.HOVER, 32768, 32768, 0, false)
        return true
    }

    override fun onSizeChanged(width: Int, height: Int, oldWidth: Int, oldHeight: Int) = updateArea()

    private fun updateArea() {
        val inset = if (surfaceRatio > 0f) 18 * resources.displayMetrics.density else 0f
        val availableWidth = (width - inset * 2).coerceAtLeast(0f)
        val availableHeight = (height - inset * 2).coerceAtLeast(0f)
        val areaWidth = if (surfaceRatio > 0f) minOf(availableWidth, availableHeight * surfaceRatio) else availableWidth
        val areaHeight = if (surfaceRatio > 0f) areaWidth / surfaceRatio else availableHeight
        active.set((width - areaWidth) / 2, (height - areaHeight) / 2,
            (width + areaWidth) / 2, (height + areaHeight) / 2)
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        if (surfaceRatio <= 0f || active.isEmpty) return
        val radius = 12 * resources.displayMetrics.density
        paint.style = Paint.Style.FILL
        paint.color = 0xff1d232d.toInt()
        canvas.drawRoundRect(active, radius, radius, paint)
        paint.style = Paint.Style.STROKE
        paint.color = 0xff515f75.toInt()
        paint.strokeWidth = resources.displayMetrics.density
        canvas.drawRoundRect(active, radius, radius, paint)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if ((link == null && touch == null) || active.isEmpty) return false
        if (event.actionMasked == MotionEvent.ACTION_DOWN && !event.isPen(0)) {
            if (event.getToolType(0) != MotionEvent.TOOL_TYPE_FINGER || !active.contains(event.x, event.y))
                return false
            val penNearby = when (val currentRange = range) {
                Range.Idle -> false
                is Range.Contact -> true
                is Range.Hovering -> SystemClock.uptimeMillis() - currentRange.lastSeenAt <= PalmGuardMillis
            }
            if (touch == null || penNearby) {
                // Don't send the palm. Still own this gesture: Android may deliver the pen
                // as POINTER_DOWN only after the first finger is on the screen.
                return link != null
            }
            fingerGesture = true
        }
        if (event.actionMasked == MotionEvent.ACTION_POINTER_DOWN && event.isPen(event.actionIndex)) {
            cancelFingers()
            val index = event.actionIndex
            if (link != null && range !is Range.Contact && active.contains(event.getX(index), event.getY(index)))
                beginPen(event, index)
            return true
        }
        if (fingerGesture) {
            val palmCanceled = Build.VERSION.SDK_INT >= 33 && (event.flags and MotionEvent.FLAG_CANCELED) != 0
            if (event.actionMasked == MotionEvent.ACTION_CANCEL || palmCanceled ||
                event.pointerCount > TouchWire.CONTACT_LIMIT) {
                cancelFingers()
            } else {
                touch?.sendSnapshot(event, active)
                if (event.actionMasked == MotionEvent.ACTION_UP) fingerGesture = false
            }
            return true
        }
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (link == null || !event.isPen(0) || !active.contains(event.x, event.y)) return false
                beginPen(event, 0)
            }
            MotionEvent.ACTION_MOVE -> {
                val contact = range as? Range.Contact
                if (contact != null) {
                    val index = event.findPointerIndex(contact.pointerId)
                    if (index >= 0) send(PenPhase.MOVE, event, index)
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP -> {
                val index = event.actionIndex
                val contact = range as? Range.Contact
                if (contact != null && event.getPointerId(index) == contact.pointerId) {
                    send(PenPhase.UP, event, index)
                    range = Range.Hovering(SystemClock.uptimeMillis())
                }
            }
            MotionEvent.ACTION_CANCEL -> {
                leave()
            }
        }
        return true
    }

    override fun onHoverEvent(event: MotionEvent): Boolean {
        if ((link == null && touch == null) || active.isEmpty || !event.isPen(0)) return false
        if (range is Range.Contact) return true
        if (event.actionMasked == MotionEvent.ACTION_HOVER_EXIT || !active.contains(event.x, event.y)) {
            if (range is Range.Hovering) leave()
        } else {
            cancelFingers()
            range = Range.Hovering(SystemClock.uptimeMillis())
            send(PenPhase.HOVER, event, 0)
        }

        return true
    }

    private fun beginPen(event: MotionEvent, index: Int) {
        // Forward live pen samples instead of waiting for Android's next animation frame.
        requestUnbufferedDispatch(event)
        range = Range.Contact(event.getPointerId(index), event.requestsPenEraser(index))
        send(PenPhase.DOWN, event, index)
    }

    private fun cancelFingers() {
        if (!fingerGesture) return
        touch?.cancelContacts()
        fingerGesture = false
    }

    private fun leave() {
        link?.send(PenPhase.LEAVE, 0, 0, 0, false)
        range = Range.Idle
    }

    private fun send(phase: PenPhase, event: MotionEvent, index: Int) {
        val x = ((event.getX(index) - active.left) / active.width()).coerceIn(0f, 1f)
        val y = ((event.getY(index) - active.top) / active.height()).coerceIn(0f, 1f)
        val force = if (phase == PenPhase.DOWN || phase == PenPhase.MOVE) event.getPressure(index) else 0f
        val contact = phase == PenPhase.DOWN || phase == PenPhase.MOVE
        val pressure = (force.coerceIn(0f, 1f) * 1024).roundToInt().coerceAtLeast(if (contact) 1 else 0)
        val erases = (range as? Range.Contact)?.erases ?: event.requestsPenEraser(index)
        link?.send(phase, (x * 65535).roundToInt(), (y * 65535).roundToInt(), pressure, erases)
    }

    private fun MotionEvent.isPen(index: Int): Boolean = when (getToolType(index)) {
        MotionEvent.TOOL_TYPE_STYLUS, MotionEvent.TOOL_TYPE_ERASER -> true
        else -> false
    }

    private companion object {
        const val PalmGuardMillis = 350L
    }
}
