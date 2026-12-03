package dev.ekrankalem

import android.annotation.SuppressLint
import android.content.Context
import android.util.AtomicFile
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.File
import java.io.FileNotFoundException
import java.util.concurrent.Executors
import android.os.Handler
import android.os.Looper
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Picture
import android.view.MotionEvent
import android.view.View
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * Offline notebook. The normal notebook is persisted; frozen-frame ink is a separate view.
 *
 * Coordinates are NORMALIZED (0..1 of view size), so resize / rotation keeps content.
 */
internal class NoteCanvas(context: Context, private val transparentPaper: Boolean = false) : View(context) {

    companion object {
        private const val PEN_BASE_DP = 3f
        private const val ERASE_RADIUS_DP = 28f
        private const val MAX_STROKES = 200
        private const val MAX_POINTS_PER_STROKE = 800
        private const val MAX_UNDO = 50
        private const val STORAGE_MAGIC = 0x454b4e31 // EKN1
        private val storageWorker = Executors.newSingleThreadExecutor()
    }

    private data class InkPoint(val x: Float, val y: Float, val p: Float)

    /** Regular class on purpose: identity equality, so undo() removes the exact stroke. */
    private class Stroke(val points: ArrayList<InkPoint>, val avgPressure: Float)
    private class ActiveStroke(val pointerId: Int, val erases: Boolean, val points: ArrayList<InkPoint>)

    private sealed class Edit {
        class Add(val stroke: Stroke, val evicted: Stroke?) : Edit()
        class Erase(val removed: ArrayList<Pair<Int, Stroke>>) : Edit()
        class Clear(val removed: ArrayList<Stroke>) : Edit()
    }

    /** false = black pen, true = stroke-eraser (hit-erase on finger lift). */
    var eraser: Boolean = false
    var shapeAssist: Boolean = false

    /** Fired on committed ink changes only (add / erase / undo / clear), not per move. */
    var onChanged: (() -> Unit)? = null
    var onStorageError: (() -> Unit)? = null

    val hasInk: Boolean
        get() = ink.isNotEmpty()
    val canUndo: Boolean
        get() = history.isNotEmpty()

    private val ink = ArrayList<Stroke>()
    private val history = ArrayDeque<Edit>()

    private var current: ActiveStroke? = null
    private var committedInk: Picture? = null
    private var loading = false
    private var storageReady = false
    private val storage = AtomicFile(File(context.filesDir, "notebook-v1.ink"))
    private val ui = Handler(Looper.getMainLooper())
    private var deferredSave: Runnable? = null

    fun loadSavedInk() {
        if (loading || storageReady) return
        loading = true
        storageWorker.execute {
            var failed = false
            val restored = try { readSavedInk() } catch (_: FileNotFoundException) {
                emptyList()
            } catch (_: Exception) {
                failed = true
                emptyList()
            }
            ui.post {
                loading = false
                storageReady = true
                if (failed) onStorageError?.invoke()
                ink.addAll(restored)
                committedInk = null
                invalidate()
                onChanged?.invoke()
            }
        }
    }

    fun saveInk() {
        if (!storageReady) return
        deferredSave?.let(ui::removeCallbacks)
        val save = Runnable { flushInk() }
        deferredSave = save
        ui.postDelayed(save, 280)
    }

    private fun inkChanged() {
        committedInk = null
        saveInk()
        onChanged?.invoke()
    }

    fun flushInk() {
        val scheduled = deferredSave ?: return
        ui.removeCallbacks(scheduled)
        deferredSave = null
        val snapshot = ink.toList()
        storageWorker.execute {
            try {
                val stream = storage.startWrite()
                try {
                    val output = DataOutputStream(stream)
                    output.writeInt(STORAGE_MAGIC)
                    output.writeInt(snapshot.size)
                    for (stroke in snapshot) {
                        output.writeInt(stroke.points.size)
                        output.writeFloat(stroke.avgPressure)
                        for (point in stroke.points) {
                            output.writeFloat(point.x)
                            output.writeFloat(point.y)
                            output.writeFloat(point.p)
                        }
                    }
                    output.flush()
                    storage.finishWrite(stream)
                } catch (error: Exception) {
                    storage.failWrite(stream)
                    throw error
                }
            } catch (_: Exception) { ui.post { onStorageError?.invoke() } }
        }
    }

    private fun readSavedInk(): List<Stroke> = DataInputStream(storage.openRead()).use { input ->
        require(input.readInt() == STORAGE_MAGIC)
        val count = input.readInt()
        require(count in 0..MAX_STROKES)
        fun unit(): Float = input.readFloat().also { require(it in 0f..1f) }
        val strokes = List(count) {
            val size = input.readInt()
            require(size in 2..MAX_POINTS_PER_STROKE)
            val pressure = unit()
            Stroke(ArrayList(List(size) { InkPoint(unit(), unit(), unit()) }), pressure)
        }
        require(input.read() == -1)
        strokes
    }

    fun exportBitmap(): android.graphics.Bitmap? {
        if (!hasInk || width < 1 || height < 1) return null
        val scale = minOf(1f, 2048f / maxOf(width, height))
        val bitmap = android.graphics.Bitmap.createBitmap((width * scale).toInt().coerceAtLeast(1),
            (height * scale).toInt().coerceAtLeast(1), android.graphics.Bitmap.Config.ARGB_8888)
        val output = Canvas(bitmap)
        output.scale(scale, scale)
        val draft = current
        try {
            current = null
            draw(output)
        } finally { current = draft }
        return bitmap
    }

    private val drawPath = Path()
    private val penPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        color = Color.rgb(22, 21, 19) // near-black ink on off-white paper
    }
    private val eraserPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        color = Color.argb(110, 120, 125, 120) // translucent preview only; erases on lift
    }

    private var penBasePx = PEN_BASE_DP * resources.displayMetrics.density
    private var eraseRadiusPx = ERASE_RADIUS_DP * resources.displayMetrics.density
    private val paperColor = Color.rgb(250, 246, 236) // off-white paper

    init {
        isFocusable = true
        isFocusableInTouchMode = true
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        committedInk = null
        val d = resources.displayMetrics.density
        penBasePx = PEN_BASE_DP * d
        eraseRadiusPx = ERASE_RADIUS_DP * d
    }

    /** Removes the last committed change. True if anything was undone. */
    fun undo(): Boolean {
        val edit = history.removeLastOrNull() ?: return false
        when (edit) {
            is Edit.Add -> {
                ink.remove(edit.stroke)
                // Restore the order an older erase recorded before this add displaced the first stroke.
                edit.evicted?.let { ink.add(0, it) }
            }
            is Edit.Erase -> {
                // Re-insert ascending so original order is restored.
                for ((index, stroke) in edit.removed) {
                    ink.add(index, stroke)
                }
            }
            is Edit.Clear -> ink.addAll(edit.removed)
        }
        invalidate()
        inkChanged()
        return true
    }

    /** Drops all committed ink (undoable). Leaves an in-progress stroke untouched. */
    fun clearInk() {
        if (ink.isEmpty()) return
        val removed = ArrayList(ink)
        ink.clear()
        pushHistory(Edit.Clear(removed))
        invalidate()
        inkChanged()
    }

    @SuppressLint("ClickableViewAccessibility") // drawing surface: no click action to perform
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (loading) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (current != null) return true
                parent?.requestDisallowInterceptTouchEvent(true)
                current = ActiveStroke(
                    event.getPointerId(0),
                    eraser || event.requestsPenEraser(0),
                    ArrayList<InkPoint>().also { addPoint(it, event, 0) },
                )
                invalidate()
                return true
            }
            MotionEvent.ACTION_MOVE -> {
                val stroke = current ?: return true
                val pts = stroke.points
                val idx = event.findPointerIndex(stroke.pointerId)
                if (idx == -1) return true
                for (h in 0 until event.historySize) {
                    addHistoricalPoint(pts, event, idx, h)
                    if (pts.size >= MAX_POINTS_PER_STROKE) break
                }
                if (pts.size < MAX_POINTS_PER_STROKE) addPoint(pts, event, idx)
                invalidate()
                return true
            }
            MotionEvent.ACTION_POINTER_UP -> {
                val stroke = current ?: return true
                val idx = event.actionIndex
                if (event.getPointerId(idx) == stroke.pointerId) {
                    addPoint(stroke.points, event, idx)
                    commitStroke(stroke)
                }
                return true
            }
            MotionEvent.ACTION_UP -> {
                val stroke = current ?: return true
                val idx = event.findPointerIndex(stroke.pointerId)
                if (idx != -1) addPoint(stroke.points, event, idx)
                commitStroke(stroke)
                return true
            }
            MotionEvent.ACTION_CANCEL -> {
                // System cancelled the gesture: discard, NEVER apply erasing.
                current = null
                invalidate()
                return true
            }
        }
        return super.onTouchEvent(event)
    }

    private fun addPoint(out: ArrayList<InkPoint>, e: MotionEvent, index: Int) {
        toNormalized(e.getX(index), e.getY(index), e.getPressure(index))?.let {
            if (out.size < MAX_POINTS_PER_STROKE) out.add(it)
        }
    }

    private fun addHistoricalPoint(
        out: ArrayList<InkPoint>,
        e: MotionEvent,
        index: Int,
        hist: Int,
    ) {
        toNormalized(
            e.getHistoricalX(index, hist),
            e.getHistoricalY(index, hist),
            e.getHistoricalPressure(index, hist),
        )?.let {
            if (out.size < MAX_POINTS_PER_STROKE) out.add(it)
        }
    }

    private fun toNormalized(xPx: Float, yPx: Float, pressure: Float): InkPoint? {
        val w = width
        val h = height
        if (w <= 0 || h <= 0) return null
        return InkPoint(
            (xPx / w).coerceIn(0f, 1f),
            (yPx / h).coerceIn(0f, 1f),
            pressure.coerceIn(0f, 1f),
        )
    }

    private fun commitStroke(active: ActiveStroke) {
        val pts = active.points
        current = null
        if (pts.isEmpty()) {
            invalidate()
            return
        }
        if (pts.size == 1) pts.add(pts[0]) // single tap -> round-cap dot
        if (active.erases) {
            val removed = eraseHit(pts)
            if (removed.isNotEmpty()) {
                pushHistory(Edit.Erase(removed))
                inkChanged()
            }
        } else {
            val points = if (shapeAssist) correctedShape(pts) else pts
            var sum = 0f
            for (pt in pts) sum += pt.p
            val stroke = Stroke(points, sum / pts.size)
            val evicted = if (ink.size == MAX_STROKES) ink.removeAt(0) else null
            ink.add(stroke)
            pushHistory(Edit.Add(stroke, evicted))
            inkChanged()
        }
        invalidate()
    }

    private fun correctedShape(points: ArrayList<InkPoint>): ArrayList<InkPoint> {
        if (points.size < 8) return points
        val w = width.toFloat()
        val h = height.toFloat()
        val first = points.first()
        val last = points.last()
        val dx = (last.x - first.x) * w
        val dy = (last.y - first.y) * h
        val distance = hypot(dx, dy)
        val minimumSpan = 72f * resources.displayMetrics.density
        val meanPressure = (points.sumOf { it.p.toDouble() } / points.size).toFloat()
        if (distance > minimumSpan) {
            val deviation = points.maxOf { p -> abs(dx * (p.y - first.y) * h - dy * (p.x - first.x) * w) / distance }
            val traveled = points.zipWithNext().sumOf { (a, b) -> hypot((b.x - a.x) * w, (b.y - a.y) * h).toDouble() }
            if (deviation / distance < 0.045f && traveled < distance * 1.17f)
                return arrayListOf(first.copy(p = meanPressure), last.copy(p = meanPressure))
        }
        val left = points.minOf { it.x }
        val right = points.maxOf { it.x }
        val top = points.minOf { it.y }
        val bottom = points.maxOf { it.y }
        val majorSpan = maxOf((right - left) * w, (bottom - top) * h)
        if (points.size < 18 || minOf((right - left) * w, (bottom - top) * h) < minimumSpan ||
            distance > majorSpan * 0.16f) return points
        val cx = (left + right) / 2
        val cy = (top + bottom) / 2
        val rx = (right - left) / 2
        val ry = (bottom - top) / 2
        val error = points.sumOf { p ->
            val x = (p.x - cx) / rx
            val y = (p.y - cy) / ry
            abs(sqrt(x * x + y * y) - 1f).toDouble()
        } / points.size
        if (error > 0.105) return points
        return ArrayList(List(49) { index ->
            val angle = index * (2 * Math.PI / 48)
            InkPoint(cx + rx * cos(angle).toFloat(), cy + ry * sin(angle).toFloat(), meanPressure)
        })
    }

    /** Removes ink strokes touched by the eraser path. Returns (original index, stroke). */
    private fun eraseHit(eraserPts: List<InkPoint>): ArrayList<Pair<Int, Stroke>> {
        val removed = ArrayList<Pair<Int, Stroke>>()
        val w = width.toFloat()
        val h = height.toFloat()
        if (w <= 0f || h <= 0f || eraserPts.isEmpty()) return removed
        val r2 = eraseRadiusPx * eraseRadiusPx
        val ew = FloatArray(eraserPts.size) { eraserPts[it].x * w }
        val eh = FloatArray(eraserPts.size) { eraserPts[it].y * h }
        for (i in ink.indices) {
            var hit = false
            val points = ink[i].points
            for (segment in 1 until points.size) {
                val start = points[segment - 1]
                val end = points[segment]
                val x = start.x * w
                val y = start.y * h
                val dx = (end.x - start.x) * w
                val dy = (end.y - start.y) * h
                val length = dx * dx + dy * dy
                for (k in ew.indices) {
                    val ex = ew[k] - x
                    val ey = eh[k] - y
                    val along = if (length > 0f) ((ex * dx + ey * dy) / length).coerceIn(0f, 1f) else 0f
                    val gapX = ex - along * dx
                    val gapY = ey - along * dy
                    if (gapX * gapX + gapY * gapY <= r2) {
                        hit = true
                        break
                    }
                }
                if (hit) break
            }
            if (hit) removed.add(i to ink[i])
        }
        // Remove descending so earlier indices stay valid.
        for ((index, _) in removed.sortedByDescending { it.first }) ink.removeAt(index)
        return removed
    }

    private fun pushHistory(edit: Edit) {
        history.addLast(edit)
        while (history.size > MAX_UNDO) history.removeFirst()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (!transparentPaper) canvas.drawColor(paperColor)
        val w = width
        val h = height
        if (w <= 0 || h <= 0) return
        // Rebuild committed geometry only after an edit; a pen move paints only the draft.
        val page = committedInk ?: Picture().also { picture ->
            val recording = picture.beginRecording(w, h)
            for (stroke in ink) drawPressureInk(recording, stroke.points, w.toFloat(), h.toFloat())
            picture.endRecording()
            committedInk = picture
        }
        canvas.drawPicture(page)
        current?.let { stroke ->
            val pts = stroke.points
            if (stroke.erases) {
                eraserPaint.strokeWidth = eraseRadiusPx
                drawSmoothed(canvas, pts, eraserPaint, w.toFloat(), h.toFloat())
            } else {
                drawPressureInk(canvas, pts, w.toFloat(), h.toFloat())
            }
        }
    }

    /** Soft through firm pressure: 0.58x..1.55x of the base width. */
    private fun strokeWidthFor(pressure: Float): Float =
        penBasePx * (0.58f + 0.97f * sqrt(pressure.coerceIn(0f, 1f)))

    private fun drawPressureInk(canvas: Canvas, points: List<InkPoint>, w: Float, h: Float) {
        if (points.isEmpty()) return
        val first = points.first()
        var px = first.x * w
        var py = first.y * h
        var pressure = first.p
        if (points.size == 1 || points.size == 2 && points[0] == points[1]) {
            penPaint.strokeWidth = strokeWidthFor(pressure)
            canvas.drawPoint(px, py, penPaint)
            return
        }
        for (index in 1 until points.size) {
            val before = points[index - 1]
            val next = points[index]
            val mx = (before.x + next.x) * w / 2
            val my = (before.y + next.y) * h / 2
            pressure += (before.p - pressure) * 0.36f
            penPaint.strokeWidth = strokeWidthFor(pressure)
            drawPath.reset()
            drawPath.moveTo(px, py)
            drawPath.quadTo(before.x * w, before.y * h, mx, my)
            canvas.drawPath(drawPath, penPaint)
            px = mx
            py = my
        }
        val end = points.last()
        canvas.drawLine(px, py, end.x * w, end.y * h, penPaint)
    }

    /** Midpoint-quadratic smoothing: joined segments, no sharp polyline corners. */
    private fun drawSmoothed(
        canvas: Canvas,
        pts: List<InkPoint>,
        paint: Paint,
        w: Float,
        h: Float,
    ) {
        if (pts.isEmpty()) return
        drawPath.reset()
        if (pts.size == 1) {
            val x = pts[0].x * w
            val y = pts[0].y * h
            drawPath.moveTo(x, y)
            drawPath.lineTo(x + 0.01f, y + 0.01f) // round cap renders the dot
            canvas.drawPath(drawPath, paint)
            return
        }
        drawPath.moveTo(pts[0].x * w, pts[0].y * h)
        for (i in 1 until pts.size) {
            val mx = (pts[i - 1].x + pts[i].x) / 2f * w
            val my = (pts[i - 1].y + pts[i].y) / 2f * h
            drawPath.quadTo(pts[i - 1].x * w, pts[i - 1].y * h, mx, my)
        }
        val last = pts.last()
        drawPath.lineTo(last.x * w, last.y * h)
        canvas.drawPath(drawPath, paint)
    }
}
