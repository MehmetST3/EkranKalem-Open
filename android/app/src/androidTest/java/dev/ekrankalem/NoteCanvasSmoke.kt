package dev.ekrankalem

import android.app.Activity
import android.app.Instrumentation
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.os.Bundle
import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent

class NoteCanvasSmoke : Instrumentation() {
    override fun onCreate(arguments: Bundle?) {
        super.onCreate(arguments)
        start()
    }

    override fun onStart() {
        var exitCode = Activity.RESULT_OK
        val report = Bundle()
        runOnMainSync {
            try {
                checkUndoAfterEviction()
                PenSurfaceSmoke.checkPalmFirst(targetContext)
                PenSurfaceSmoke.checkPadDetachment(targetContext)
                TouchWireSmoke.run(context)
                checkBarrelAndPressure()
                checkShapeAssist()
                report.putString("stream", "\nPASS: undo restores evicted ink and original erase order\n" +
                    "PASS: pen pressure stroke survived a palm-first gesture\n" +
                    "PASS: pen pad detachment restores the plain viewport\n" +
                    "PASS: Android touch encoder matches shared wire fixtures\n" +
                    "PASS: notebook pressure varies locally and the pen button erases\n" +
                    "PASS: optional shape correction straightens a line and preserves undo\n")
            } catch (error: Exception) {
                exitCode = Activity.RESULT_CANCELED
                report.putString("stream", "\nFAIL: ${error.message}\n")
            }
        }
        finish(exitCode, report)
    }

    private fun checkUndoAfterEviction() {
        val width = 800
        val height = 480
        val note = NoteCanvas(targetContext).apply { layout(0, 0, width, height) }
        val image = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(image)

        fun hasInkAt(x: Int): Boolean {
            note.draw(canvas)
            return Color.red(image.getPixel(x, 100)) < 100
        }

        try {
            val first = 70
            val second = 180
            val third = 290
            val next = 400
            val overflowing = 510
            val final = 620
            for (x in listOf(first, second, third)) drawLine(note, x, 100)
            repeat(197) { drawLine(note, 730, 360) }
            check(hasInkAt(first) && hasInkAt(second) && hasInkAt(third)) { "Test ink was not drawn" }

            note.eraser = true
            drawLine(note, first, 100)
            note.eraser = false
            check(!hasInkAt(first)) { "Test eraser did not remove the oldest stroke" }

            drawLine(note, next, 100)
            drawLine(note, overflowing, 100)
            check(!hasInkAt(second) && hasInkAt(overflowing)) { "Adding past the cap did not evict the oldest live ink" }

            check(note.undo())
            check(hasInkAt(second) && !hasInkAt(overflowing)) { "Undoing an overflowing add did not restore the evicted ink" }
            check(note.undo())
            check(note.undo())
            check(hasInkAt(first) && !hasInkAt(next)) { "Undoing the erase did not restore the original page" }

            drawLine(note, final, 100)
            check(!hasInkAt(first) && hasInkAt(second) && hasInkAt(final)) { "Undoing the erase restored ink in the wrong order" }
        } finally {
            image.recycle()
        }
    }

    private fun drawLine(note: NoteCanvas, x: Int, center: Int) {
        val now = SystemClock.uptimeMillis()
        for ((action, y) in listOf(MotionEvent.ACTION_DOWN to center - 16, MotionEvent.ACTION_UP to center + 16)) {
            val event = MotionEvent.obtain(now, now, action, x.toFloat(), y.toFloat(), 0)
            try {
                check(note.onTouchEvent(event)) { "Notebook did not accept touch input" }
            } finally {
                event.recycle()
            }
        }
    }

    private fun checkBarrelAndPressure() {
        val note = NoteCanvas(targetContext).apply { layout(0, 0, 800, 480) }
        val canvas = Bitmap.createBitmap(800, 480, Bitmap.Config.ARGB_8888)
        val brush = Canvas(canvas)
        val start = SystemClock.uptimeMillis()
        val pen = MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_STYLUS }
        fun input(action: Int, x: Float, force: Float, buttons: Int = 0) {
            val point = MotionEvent.PointerCoords().apply { this.x = x; y = 240f; pressure = force }
            val event = MotionEvent.obtain(start, SystemClock.uptimeMillis(), action, 1, arrayOf(pen), arrayOf(point),
                0, buttons, 1f, 1f, 0, 0, InputDevice.SOURCE_STYLUS, 0)
            try { check(note.onTouchEvent(event)) } finally { event.recycle() }
        }
        try {
            input(MotionEvent.ACTION_DOWN, 100f, 0.05f)
            for (x in 120..680 step 20) input(MotionEvent.ACTION_MOVE, x.toFloat(), if (x < 400) 0.05f else 0.95f)
            input(MotionEvent.ACTION_UP, 700f, 0f)
            note.draw(brush)
            fun thickness(x: Int) = (224..256).count { y -> Color.red(canvas.getPixel(x, y)) < 150 }
            check(thickness(600) > thickness(200)) { "The stroke lost its separately sampled writing pressure" }

            input(MotionEvent.ACTION_DOWN, 600f, 0.4f, MotionEvent.BUTTON_STYLUS_PRIMARY)
            input(MotionEvent.ACTION_UP, 600f, 0f)
            check(!note.hasInk) { "The pen button did not erase the stroke" }
            check(note.undo() && note.hasInk) { "The pen-button erase could not be undone" }
        } finally { canvas.recycle() }
    }

    private fun checkShapeAssist() {
        val note = NoteCanvas(targetContext).apply { layout(0, 0, 800, 480) }
        val bitmap = Bitmap.createBitmap(800, 480, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val now = SystemClock.uptimeMillis()
        fun wobblyLine() {
            for (index in 0..12) {
                val x = 100f + index * 50
                val y = if (index in 2..10) 258f else 240f
                val action = when (index) { 0 -> MotionEvent.ACTION_DOWN; 12 -> MotionEvent.ACTION_UP; else -> MotionEvent.ACTION_MOVE }
                val event = MotionEvent.obtain(now, now, action, x, y, 0)
                try { check(note.onTouchEvent(event)) } finally { event.recycle() }
            }
        }
        fun darkAt(y: Int): Boolean {
            note.draw(canvas)
            return Color.red(bitmap.getPixel(400, y)) < 100
        }
        try {
            wobblyLine()
            check(darkAt(258) && !darkAt(240)) { "Freehand drawing was unexpectedly straightened" }
            check(note.undo())
            note.shapeAssist = true
            wobblyLine()
            check(darkAt(240) && !darkAt(258)) { "Shape assistance did not correct the straight line" }
            check(note.undo() && !note.hasInk)
        } finally { bitmap.recycle() }
    }
}
