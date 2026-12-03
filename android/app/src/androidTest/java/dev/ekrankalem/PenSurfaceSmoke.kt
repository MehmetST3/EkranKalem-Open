package dev.ekrankalem

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import android.widget.FrameLayout

internal object PenSurfaceSmoke {
    fun checkPadDetachment(context: Context) {
        val surface = PenSurface(context).apply {
            layout(0, 0, 640, 400)
            attach(PenSink { _, _, _, _, _ -> }, 1920, 1080, padOnly = true)
        }
        val frame = Bitmap.createBitmap(640, 400, Bitmap.Config.ARGB_8888)
        try {
            val canvas = Canvas(frame)
            surface.draw(canvas)
            check(frame.getPixel(320, 200) != 0) { "Pen pad was not drawn before detaching" }
            surface.detach()
            frame.eraseColor(0)
            surface.draw(canvas)
            check(frame.getPixel(320, 200) == 0) { "Pen detachment left the pad inset over the live image" }
        } finally { frame.recycle() }
    }

    fun checkPalmFirst(context: Context) {
        val packets = mutableListOf<Triple<PenPhase, Int, Boolean>>()
        val surface = PenSurface(context).apply {
            attach(PenSink { phase, _, _, pressure, erases -> packets.add(Triple(phase, pressure, erases)) },
                800, 600, padOnly = false)
        }
        val group = FrameLayout(context).apply {
            addView(surface, FrameLayout.LayoutParams(800, 600))
            measure(
                android.view.View.MeasureSpec.makeMeasureSpec(800, android.view.View.MeasureSpec.EXACTLY),
                android.view.View.MeasureSpec.makeMeasureSpec(600, android.view.View.MeasureSpec.EXACTLY),
            )
            layout(0, 0, 800, 600)
        }
        val now = SystemClock.uptimeMillis()
        val palm = MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_FINGER }
        val spen = MotionEvent.PointerProperties().apply { id = 1; toolType = MotionEvent.TOOL_TYPE_STYLUS }
        fun send(action: Int, withPen: Boolean, x: Float = 320f, pressure: Float = 0.5f, buttons: Int = 0) {
            val fingers = if (withPen) arrayOf(palm, spen) else arrayOf(palm)
            val points = Array(fingers.size) { index ->
                MotionEvent.PointerCoords().apply {
                    this.x = if (index == 0) 260f else x
                    y = 300f
                    this.pressure = if (index == 0) 1f else pressure
                }
            }
            val event = MotionEvent.obtain(now, SystemClock.uptimeMillis(), action, points.size, fingers, points,
                0, buttons, 1f, 1f, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
            try { group.dispatchTouchEvent(event) } finally { event.recycle() }
        }
        send(MotionEvent.ACTION_DOWN, false)
        send(MotionEvent.ACTION_POINTER_DOWN or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT), true,
            buttons = MotionEvent.BUTTON_STYLUS_PRIMARY)
        send(MotionEvent.ACTION_MOVE, true, 400f, 0.75f)
        send(MotionEvent.ACTION_POINTER_UP or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT), true, 400f)
        send(MotionEvent.ACTION_UP, false)
        val expected = listOf(Triple(PenPhase.DOWN, 512, true), Triple(PenPhase.MOVE, 768, true),
            Triple(PenPhase.UP, 0, true))
        check(packets == expected) {
            "Pen joined a palm-first gesture but its complete pressure stroke was lost: $packets"
        }
    }
}
