package dev.ekrankalem

import android.animation.ValueAnimator
import android.app.Activity
import android.app.AlertDialog
import android.content.ContentValues
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.graphics.Typeface
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.MediaStore
import android.text.InputType
import android.util.Log
import android.view.Gravity
import android.view.KeyEvent
import android.view.PixelCopy
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.view.WindowManager
import android.view.animation.DecelerateInterpolator
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.HorizontalScrollView
import android.widget.TextView
import android.widget.Toast
import android.window.OnBackInvokedDispatcher
import kotlin.concurrent.thread

class MainActivity : Activity() {
    private sealed interface Mode {
        data object HOME : Mode
        data object VIDEO_CONNECTING : Mode
        data object VIDEO : Mode
        data class Recovering(val attempts: Int) : Mode
        data object PEN_CONNECTING : Mode
        data object PEN : Mode
        data object NOTES : Mode
    }

    private lateinit var stage: FrameLayout
    private lateinit var workspace: FrameLayout
    private lateinit var sessionLayout: LinearLayout
    private lateinit var home: ScrollView
    private lateinit var video: SurfaceView
    private lateinit var penSurface: PenSurface
    private lateinit var notes: LinearLayout
    private lateinit var code: EditText
    private lateinit var codeLabel: TextView
    private lateinit var savedActions: LinearLayout
    private lateinit var savedLabel: TextView
    private lateinit var connect: Button
    private lateinit var openPad: Button
    private lateinit var usbConnect: Button
    private lateinit var leave: Button
    private lateinit var findCursor: Button
    private lateinit var touchControl: Button
    private lateinit var audioControl: Button
    private lateinit var freezeControl: Button
    private lateinit var notebookCanvas: NoteCanvas
    private lateinit var frozenLayer: FrameLayout
    private lateinit var frozenTools: LinearLayout
    private lateinit var frozenRibbon: HorizontalScrollView
    private lateinit var recoveryImage: ImageView
    private lateinit var retryVideo: Button
    private var frozenBitmap: Bitmap? = null
    private var recoveryBitmap: Bitmap? = null
    private var exportBitmap: Bitmap? = null
    private lateinit var notice: TextView
    private lateinit var penNotice: TextView
    private lateinit var progress: ProgressBar
    private lateinit var storage: SavedPc
    private var savedPc: Pairing? = null
    private var pairing: Pairing? = null
    private var receiver: LiveVideo? = null
    private var pen: PenLink? = null
    private var touch: TouchLink? = null
    private var audio: LiveAudio? = null
    private var touchEnabled = true
    private var mode: Mode = Mode.HOME
    private var videoWidth = 0
    private var videoHeight = 0
    private var penRetries = 0
    private var penReadyAt = 0L
    private val timer = Handler(Looper.getMainLooper())
    private val copies = Handler(Looper.getMainLooper())
    private val videoTimeout = Runnable { videoInterrupted(null) }
    private val resumeVideo = Runnable { startVideo() }
    private val penTimeout = Runnable { penInterrupted(null) }
    private val retryPen = Runnable { startPen() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        storage = SavedPc(this)
        savedPc = storage.read()
        window.isNavigationBarContrastEnforced = false
        stage = FrameLayout(this).apply { setBackgroundColor(Background) }
        stage.setOnApplyWindowInsetsListener { view, insets ->
            val safe = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
            view.setPadding(safe.left, safe.top, safe.right, safe.bottom)
            WindowInsets.CONSUMED
        }
        workspace = FrameLayout(this).apply {
            addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> fitVideo() }
        }
        video = SurfaceView(this).apply { visibility = View.GONE }
        video.holder.addCallback(object : SurfaceHolder.Callback {
            override fun surfaceCreated(holder: SurfaceHolder) = startVideo()
            override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit
            override fun surfaceDestroyed(holder: SurfaceHolder) {
                if (mode == Mode.VIDEO || mode == Mode.VIDEO_CONNECTING || mode is Mode.Recovering) {
                    Log.w(Tag, "Video surface destroyed in $mode")
                    showHome()
                }
            }
        })
        workspace.addView(video, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER))
        recoveryImage = ImageView(this).apply {
            visibility = View.GONE
            scaleType = ImageView.ScaleType.FIT_XY
            contentDescription = "Bağlantı kesilmeden önceki kare"
        }
        workspace.addView(recoveryImage, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER))
        penSurface = PenSurface(this).apply { visibility = View.GONE }
        workspace.addView(penSurface, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER))
        frozenLayer = FrameLayout(this).apply { visibility = View.GONE }
        workspace.addView(frozenLayer, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER))
        home = connectionForm()
        stage.addView(home, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        notes = notebook().apply { visibility = View.GONE }
        stage.addView(notes, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        leave = button("Bağlantıyı kes") { showHome() }.apply { visibility = View.GONE }
        findCursor = button("İmleci ortaya al") {
            if (penSurface.centerCursor()) findCursor.performHapticFeedback(android.view.HapticFeedbackConstants.CONFIRM)
        }.apply { visibility = View.GONE }
        touchControl = button("Dokunmatiği kapat") { toggleTouch() }.apply { visibility = View.GONE }
        audioControl = button("Sesi tablette aç") { toggleAudio() }.apply { visibility = View.GONE }
        retryVideo = button("Yeniden dene") {
            if (mode !is Mode.Recovering) return@button
            mode = Mode.Recovering(0)
            retryVideo.visibility = View.GONE
            setPenNotice("Görüntü yeniden bağlanıyor.")
            startVideo()
        }.apply { visibility = View.GONE }
        freezeControl = button("Kareyi dondur") { if (frozenBitmap == null) freezeFrame() else clearFrozenFrame() }
            .apply { visibility = View.GONE }
        penNotice = label("", 14f, Ink).apply {
            visibility = View.GONE
            accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
            setPadding(dp(10), dp(6), dp(10), dp(6))
            setBackgroundColor(Background)
        }
        val tools = LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(8), 0, dp(8), 0)
            addView(leave)
            addView(findCursor)
            addView(touchControl)
            addView(audioControl)
            addView(freezeControl)
            addView(retryVideo)
        }
        val ribbon = HorizontalScrollView(this).apply {
            setBackgroundColor(Panel)
            isHorizontalScrollBarEnabled = false
            addView(tools, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
        }
        frozenTools = LinearLayout(this)
        frozenRibbon = HorizontalScrollView(this).apply {
            setBackgroundColor(Panel)
            visibility = View.GONE
            addView(frozenTools, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
        }
        sessionLayout = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            addView(ribbon, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            addView(frozenRibbon, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            addView(workspace, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            addView(penNotice, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        stage.addView(sessionLayout, 0, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        setContentView(stage)
        if (Build.VERSION.SDK_INT >= 33) {
            onBackInvokedDispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT) {
                if (mode == Mode.HOME) finish() else showHome()
            }
        }
        refreshPairing()
        reveal(home)
    }

    private fun connectionForm(): ScrollView {
        val fields = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(24), dp(24), dp(24), dp(24))
            isFocusableInTouchMode = true
        }
        fields.addView(LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(ImageView(context).apply { setImageResource(R.drawable.ekrankalem_mark) },
                LinearLayout.LayoutParams(dp(40), dp(40)).apply { marginEnd = dp(10) })
            addView(label("EkranKalem", 17f, Ink).apply { setTypeface(null, Typeface.BOLD) })
        })
        fields.addView(heading("Tabletini nasıl kullanacaksın?", 29f), item(8))
        fields.addView(label("Windows’ta yansıtmayı veya ayrı ekranı seç. Not defteri için PC gerekmez.", 16f, Muted), item(10))

        code = EditText(this).apply {
            id = View.generateViewId()
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            setSingleLine(true)
            setSaveEnabled(false)
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
            setTextColor(Ink)
            setHintTextColor(Muted)
            hint = "Windows eşleştirme kodu"
            typeface = Typeface.MONOSPACE
            minHeight = dp(52)
        }
        codeLabel = label("İlk bağlantı kodu", 16f, Ink).apply { labelFor = code.id }
        fields.addView(codeLabel, item(20))
        fields.addView(code, item(4))
        savedLabel = label("PC eşleşti", 16f, Ink)
        fields.addView(savedLabel, item(18))
        savedActions = LinearLayout(this).apply {
            addView(button("Adresi değiştir") { changeAddress() })
            addView(button("PC’yi unut") { forgetPc() })
        }
        fields.addView(savedActions, item(2))

        connect = button("Bağlan", primary = true) { connect(pad = false) }
        fields.addView(connect, item(12))
        openPad = button("Kalem yüzeyi") { connect(pad = true) }
        fields.addView(openPad, item(4))
        usbConnect = button("USB ile bağlan") { connect(pad = false, usb = true) }
        fields.addView(usbConnect, item(4))
        fields.addView(button("Not defteri") { openNotes() }, item(4))
        progress = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply {
            isIndeterminate = true
            indeterminateTintList = ColorStateList.valueOf(Accent)
            visibility = View.GONE
        }
        fields.addView(progress, item(8))
        notice = label("PC ve tablet aynı yerel ağda olmalı.", 15f, Muted).apply {
            accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        }
        fields.addView(notice, item(8))
        return ScrollView(this).apply {
            isFillViewport = true
            val page = FrameLayout(context)
            page.addView(fields, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
            addView(page, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            page.addOnLayoutChangeListener { _, left, _, right, _, oldLeft, _, oldRight, _ ->
                if (right - left != oldRight - oldLeft) {
                    val width = minOf(dp(520), right - left)
                    if (width > 0 && fields.layoutParams.width != width) {
                        fields.layoutParams = FrameLayout.LayoutParams(width, WRAP_CONTENT, Gravity.CENTER)
                    }
                }
            }
            fields.requestFocus()
        }
    }

    private fun notebook(): LinearLayout {
        val canvas = NoteCanvas(this).apply { contentDescription = "Not kâğıdı" }
        notebookCanvas = canvas
        val tools = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(12), dp(4), dp(12), dp(4))
        }
        val modeButton = button("Silgiye geç") { }
        modeButton.setOnClickListener {
            canvas.eraser = !canvas.eraser
            modeButton.text = if (canvas.eraser) "Kaleme dön" else "Silgiye geç"
        }
        val undo = button("Geri al") { canvas.undo() }.apply { isEnabled = false }
        val clear = button("Temizle") { canvas.clearInk() }.apply { isEnabled = false }
        val export = button("PNG kaydet") { canvas.exportBitmap()?.let(::exportImage) }.apply { isEnabled = false }
        canvas.onChanged = {
            undo.isEnabled = canvas.canUndo
            clear.isEnabled = canvas.hasInk
            export.isEnabled = canvas.hasInk
        }
        canvas.onStorageError = { Toast.makeText(this, "Not defteri okunamadı veya kaydedilemedi.", Toast.LENGTH_LONG).show() }
        canvas.loadSavedInk()
        tools.addView(button("Geri") { showHome() })
        tools.addView(heading("Not defteri", 18f), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply {
            marginStart = dp(8)
        })
        tools.addView(modeButton)
        tools.addView(shapeButton(canvas))
        tools.addView(undo)
        tools.addView(clear)
        tools.addView(export)
        return LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(HorizontalScrollView(context).apply {
                isFillViewport = true
                addView(tools, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            addView(canvas, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        }
    }

    private fun shapeButton(canvas: NoteCanvas) = button("Şekil: kapalı") { }.apply {
        setOnClickListener {
            canvas.shapeAssist = !canvas.shapeAssist
            text = if (canvas.shapeAssist) "Şekil: açık" else "Şekil: kapalı"
        }
    }

    private fun openNotes() {
        if (mode != Mode.HOME) showHome()
        hideKeyboard()
        mode = Mode.NOTES
        home.visibility = View.GONE
        notes.visibility = View.VISIBLE
        reveal(notes)
    }

    private fun exportImage(bitmap: Bitmap) {
        exportBitmap?.recycle()
        exportBitmap = bitmap
        val picker = Intent(Intent.ACTION_CREATE_DOCUMENT).apply {
            addCategory(Intent.CATEGORY_OPENABLE)
            type = "image/png"
            putExtra(Intent.EXTRA_TITLE, "EkranKalem-${System.currentTimeMillis()}.png")
        }
        @Suppress("DEPRECATION")
        startActivityForResult(picker, ExportRequest)
    }

    @Deprecated("Native Activity document picker result")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != ExportRequest) return
        val bitmap = exportBitmap ?: return
        exportBitmap = null
        val destination = data?.data
        if (resultCode != RESULT_OK || destination == null) {
            bitmap.recycle()
            return
        }
        thread(name = "EkranKalem PNG", isDaemon = true) {
            val saved = try {
                contentResolver.openOutputStream(destination)?.use { bitmap.compress(Bitmap.CompressFormat.PNG, 100, it) } == true
            } catch (_: Exception) { false }
            finally { bitmap.recycle() }
            runOnUiThread { Toast.makeText(this, if (saved) "PNG kaydedildi." else "PNG kaydedilemedi.", Toast.LENGTH_SHORT).show() }
        }
    }

    private fun freezeFrame() {
        if (mode != Mode.VIDEO) return
        val session = pairing
        freezeControl.isEnabled = false
        copyVideo { frame ->
            freezeControl.isEnabled = true
            if (mode == Mode.VIDEO && pairing === session && frozenBitmap == null) {
                if (frame == null) setPenNotice("Kare alınamadı. Bir daha dene.") else showFrozenFrame(frame)
            } else frame?.recycle()
        }
    }

    private fun copyVideo(copied: (Bitmap?) -> Unit) {
        if (!video.holder.surface.isValid || video.width <= 0 || video.height <= 0) {
            copied(null)
            return
        }
        val frame = Bitmap.createBitmap(video.width, video.height, Bitmap.Config.ARGB_8888)
        try {
            PixelCopy.request(video, frame, { result ->
                if (result == PixelCopy.SUCCESS) copied(frame)
                else {
                    frame.recycle()
                    copied(null)
                }
            }, copies)
        } catch (_: IllegalArgumentException) {
            frame.recycle()
            copied(null)
        }
    }

    private fun showFrozenFrame(frame: Bitmap) {
        frozenBitmap = frame
        penSurface.cancelInput()
        penSurface.visibility = View.INVISIBLE
        frozenLayer.layoutParams = FrameLayout.LayoutParams(video.width, video.height, Gravity.CENTER)
        frozenLayer.addView(ImageView(this).apply {
            scaleType = ImageView.ScaleType.FIT_XY
            setImageBitmap(frame)
            contentDescription = "Dondurulan PC karesi"
        })
        val ink = NoteCanvas(this, transparentPaper = true).apply { contentDescription = "Dondurulan kareye yaz" }
        frozenLayer.addView(ink, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        frozenTools.apply {
            addView(shapeButton(ink))
            addView(button("Geri al") { ink.undo() })
            addView(button("Kareyi kaydet") {
                val image = frame.copy(Bitmap.Config.ARGB_8888, true)
                ink.exportBitmap()?.let { overlay ->
                    Canvas(image).drawBitmap(overlay, null, Rect(0, 0, frame.width, frame.height), null)
                    overlay.recycle()
                }
                saveFrozenImage(image)
            })
        }
        frozenRibbon.visibility = View.VISIBLE
        frozenLayer.visibility = View.VISIBLE
        freezeControl.text = "Canlıya dön"
        reveal(frozenLayer)
    }

    private fun clearFrozenFrame() {
        val frame = frozenBitmap ?: return
        frozenBitmap = null
        frozenLayer.removeAllViews()
        frozenLayer.visibility = View.GONE
        frozenTools.removeAllViews()
        frozenRibbon.visibility = View.GONE
        frame.recycle()
        freezeControl.text = "Kareyi dondur"
        if (mode == Mode.VIDEO && (pen != null || touch != null))
            penSurface.visibility = View.VISIBLE
    }

    private fun saveFrozenImage(bitmap: Bitmap) {
        // The Android file picker backgrounds this activity and releases the live Surface.
        // Saving an explicitly selected frozen frame to the gallery keeps the viewer open.
        thread(name = "EkranKalem frame PNG", isDaemon = true) {
            val images = MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
            val values = ContentValues().apply {
                put(MediaStore.Images.Media.DISPLAY_NAME, "EkranKalem-Kare-${System.currentTimeMillis()}.png")
                put(MediaStore.Images.Media.MIME_TYPE, "image/png")
                put(MediaStore.Images.Media.RELATIVE_PATH, "${Environment.DIRECTORY_PICTURES}/EkranKalem")
                put(MediaStore.Images.Media.IS_PENDING, 1)
            }
            var destination: android.net.Uri? = null
            var saved = false
            try {
                val image = contentResolver.insert(images, values) ?: error("No gallery destination")
                destination = image
                val written = contentResolver.openOutputStream(image)?.use {
                    bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)
                } == true
                if (written) {
                    saved = contentResolver.update(image, ContentValues().apply {
                        put(MediaStore.Images.Media.IS_PENDING, 0)
                    }, null, null) == 1
                }
            } catch (error: Exception) {
                Log.w(Tag, "Frame PNG could not be saved: ${error.javaClass.simpleName}")
            } finally {
                if (!saved) destination?.let { runCatching { contentResolver.delete(it, null, null) } }
                bitmap.recycle()
            }
            val status = if (saved) "Kare Galeri’ye kaydedildi." else "Kare kaydedilemedi."
            runOnUiThread { Toast.makeText(this, status, Toast.LENGTH_SHORT).show() }
        }
    }

    private fun toggleAudio() {
        if (audio != null) {
            closeAudio()
            return
        }
        val pc = pairing ?: return
        lateinit var current: LiveAudio
        current = LiveAudio(pc, ready = { runOnUiThread {
            if (audio === current) {
                audioControl.text = "Tablet sesini kapat"
                Log.i(Tag, "Tablet audio started")
            }
        } }, failed = { status -> runOnUiThread {
            if (audio === current) {
                closeAudio()
                val notice = if (status == 403 || status == 404) "Windows’ta tablet sesi iznini aç."
                    else "Tablet sesi başlatılamadı. PC çıkışını kontrol et."
                Toast.makeText(this, notice, Toast.LENGTH_LONG).show()
            }
        } })
        audio = current
        audioControl.text = "Sesi kapat"
        current.start()
    }

    private fun closeAudio() {
        audio?.close()
        audio = null
        audioControl.text = "Sesi tablette aç"
    }

    private fun refreshPairing() {
        val known = savedPc
        codeLabel.visibility = if (known == null) View.VISIBLE else View.GONE
        code.visibility = codeLabel.visibility
        savedLabel.visibility = if (known == null) View.GONE else View.VISIBLE
        savedActions.visibility = savedLabel.visibility
        usbConnect.visibility = if (known == null) View.GONE else View.VISIBLE
        if (known != null) savedLabel.text = "Kayıtlı PC · ${known.host}"
    }

    private fun forgetPc() {
        AlertDialog.Builder(this).setTitle("PC’yi unut?")
            .setMessage("Tekrar bağlanmak için Windows’tan yeni bir eşleştirme kodu girmen gerekir.")
            .setNegativeButton("Vazgeç", null)
            .setPositiveButton("Unut") { _, _ ->
                storage.forget()
                savedPc = null
                code.text.clear()
                refreshPairing()
                setNotice("PC unutuldu.")
            }.show()
    }

    private fun changeAddress() {
        val current = savedPc ?: return
        val field = EditText(this).apply {
            setSingleLine(true)
            inputType = InputType.TYPE_CLASS_PHONE
            setText(current.host)
            selectAll()
        }
        val dialog = AlertDialog.Builder(this).setTitle("PC’nin yeni IPv4 adresi")
            .setView(field).setNegativeButton("Vazgeç", null).setPositiveButton("Kaydet", null).create()
        dialog.setOnShowListener {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
                val updated = current.atAddress(field.text.toString().trim())
                if (updated == null) field.error = "Geçerli bir yerel IPv4 adresi gir."
                else if (!storage.save(updated)) field.error = "Adres kaydedilemedi."
                else {
                    savedPc = updated
                    refreshPairing()
                    dialog.dismiss()
                }
            }
        }
        dialog.show()
    }

    private fun connect(pad: Boolean, usb: Boolean = false) {
        if (mode != Mode.HOME) return
        val pc = savedPc ?: Pairing.parse(code.text.toString().trim())
        if (pc == null) {
            setNotice(getString(R.string.invalid_pairing), error = true)
            code.requestFocus()
            return
        }
        pairing = if (usb) pc.atAddress("127.0.0.1") ?: return else pc
        hideKeyboard()
        connect.isEnabled = false
        openPad.isEnabled = false
        usbConnect.isEnabled = false
        code.isEnabled = false
        progress.visibility = View.VISIBLE
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        penRetries = 0
        penReadyAt = 0L
        if (pad) {
            mode = Mode.PEN_CONNECTING
            setNotice(getString(R.string.connecting_pen))
            startPen()
        } else {
            mode = Mode.VIDEO_CONNECTING
            setNotice(getString(R.string.connecting_video))
            sessionLayout.visibility = View.VISIBLE
            video.visibility = View.VISIBLE
            startVideo()
        }
    }

    private fun startVideo() {
        val pc = pairing ?: return
        if ((mode != Mode.VIDEO_CONNECTING && mode !is Mode.Recovering) ||
            receiver != null || !video.holder.surface.isValid) return
        lateinit var link: LiveVideo
        link = LiveVideo(pc, video.holder.surface, onFormat = { width, height, _ -> runOnUiThread {
            if (receiver !== link) return@runOnUiThread
            videoWidth = width
            videoHeight = height
            fitVideo()
        } }, onFirstFrame = { runOnUiThread {
            if (receiver !== link) return@runOnUiThread
            timer.removeCallbacks(videoTimeout)
            val resumed = mode is Mode.Recovering
            mode = Mode.VIDEO
            if (resumed) {
                clearRecoveryFrame()
                setPenNotice(null)
                retryVideo.visibility = View.GONE
                Log.i(Tag, "Video reconnected")
            } else showSession(pc)
            Log.i(Tag, "First frame ${videoWidth}x${videoHeight}")
            timer.postDelayed({ if (receiver === link) Log.i(Tag, "Video status ${link.diagnostic()}") }, 6_000)
            startPen()
            startTouch(pc)
        } }, onError = { failure -> runOnUiThread {
            if (receiver === link) videoInterrupted(failure)
        } })
        receiver = link
        timer.postDelayed(videoTimeout, if (mode is Mode.Recovering) 7_000 else 12_000)
        link.start()
    }

    private fun videoInterrupted(status: Int?) {
        val interrupted = mode
        if ((interrupted != Mode.VIDEO && interrupted !is Mode.Recovering) || status == 401 || status == 403) {
            showHome(connectionError(status))
            return
        }
        timer.removeCallbacks(videoTimeout)
        timer.removeCallbacks(resumeVideo)
        val attempts = (interrupted as? Mode.Recovering)?.attempts ?: 0
        mode = Mode.Recovering(attempts)
        receiver?.close()
        receiver = null
        closePenLink()
        closeTouch()
        penSurface.visibility = View.INVISIBLE
        if (interrupted == Mode.VIDEO) {
            val session = pairing
            copyVideo { frame ->
                if (frame != null && mode is Mode.Recovering && pairing === session) {
                    recoveryBitmap = frame
                    recoveryImage.setImageBitmap(frame)
                    recoveryImage.visibility = View.VISIBLE
                } else frame?.recycle()
            }
        }
        if (attempts < VideoRetryMs.size) {
            mode = Mode.Recovering(attempts + 1)
            setPenNotice("Görüntü yeniden bağlanıyor.")
            timer.postDelayed(resumeVideo, VideoRetryMs[attempts])
        } else {
            setPenNotice("Görüntü geri gelmedi. PC’de yayının açık olduğuna bak.")
            retryVideo.visibility = View.VISIBLE
        }
    }

    private fun clearRecoveryFrame() {
        recoveryImage.setImageDrawable(null)
        recoveryImage.visibility = View.GONE
        recoveryBitmap?.recycle()
        recoveryBitmap = null
    }

    private fun showSession(pc: Pairing) {
        if (pc.persistent && savedPc == null) {
            if (storage.save(pc)) savedPc = pc
            else setPenNotice("Bu bağlantı açıldı, ancak PC kaydedilemedi.")
        }
        code.text.clear()
        home.visibility = View.GONE
        sessionLayout.visibility = View.VISIBLE
        leave.text = if (mode == Mode.PEN) "Geri dön" else "Bağlantıyı kes"
        audioControl.visibility = if (mode == Mode.VIDEO) View.VISIBLE else View.GONE
        freezeControl.visibility = audioControl.visibility
        leave.visibility = View.VISIBLE
        findCursor.visibility = if (mode == Mode.PEN) View.VISIBLE else View.GONE
        reveal(leave)
    }

    private fun startTouch(pc: Pairing) {
        if (touch != null || mode != Mode.VIDEO) return
        lateinit var connection: TouchLink
        connection = TouchLink(pc, onReady = { runOnUiThread {
            if (touch !== connection || mode != Mode.VIDEO) return@runOnUiThread
            penSurface.setTouch(connection.takeIf { touchEnabled })
            if (frozenBitmap == null) penSurface.visibility = View.VISIBLE
            touchControl.text = if (touchEnabled) "Dokunmatiği kapat" else "Dokunmatiği aç"
            touchControl.visibility = View.VISIBLE
            reveal(touchControl)
        } }, onStop = { runOnUiThread {
            if (touch === connection) closeTouch()
        } })
        touch = connection
        connection.start()
    }

    private fun toggleTouch() {
        val connection = touch ?: return
        touchEnabled = !touchEnabled
        penSurface.setTouch(if (touchEnabled) connection else null)
        touchControl.text = if (touchEnabled) "Dokunmatiği kapat" else "Dokunmatiği aç"
        touchControl.performHapticFeedback(android.view.HapticFeedbackConstants.CLOCK_TICK)
    }

    private fun closeTouch() {
        val active = touch
        touch = null
        penSurface.setTouch(null)
        touchControl.visibility = View.GONE
        active?.close()
    }

    private fun startPen() {
        val pc = pairing ?: return
        if (pen != null || mode !in listOf(Mode.VIDEO, Mode.PEN, Mode.PEN_CONNECTING)) return
        lateinit var link: PenLink
        link = PenLink(pc, onReady = { width, height -> runOnUiThread {
            if (pen !== link) return@runOnUiThread
            timer.removeCallbacks(penTimeout)
            penReadyAt = SystemClock.elapsedRealtime()
            if (mode == Mode.PEN_CONNECTING) {
                mode = Mode.PEN
                showSession(pc)
                penSurface.layoutParams = FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER)
                penSurface.contentDescription = getString(R.string.pen_pad_area)
            }
            if (mode == Mode.PEN) {
                setPenNotice("Hedef: seçili Windows ekranı ($width × $height)\n${getString(R.string.pen_pad_guide)}")
                findCursor.isEnabled = true
            } else fitVideo()
            penSurface.attach(link, width, height, padOnly = mode == Mode.PEN)
            if (frozenBitmap == null && mode !is Mode.Recovering) penSurface.visibility = View.VISIBLE
        } }, onStop = { failure -> runOnUiThread {
            if (pen === link) penInterrupted(failure)
        } })
        pen = link
        timer.postDelayed(penTimeout, 8_000)
        link.start()
    }

    private fun penInterrupted(failure: Int?) {
        if (mode !in listOf(Mode.VIDEO, Mode.PEN, Mode.PEN_CONNECTING)) return
        if (penReadyAt != 0L && SystemClock.elapsedRealtime() - penReadyAt >= StablePenMs) penRetries = 0
        penReadyAt = 0L
        val denied = failure == 401 || failure == 403
        if (mode == Mode.PEN_CONNECTING && (denied || penRetries >= InitialPenRetries)) {
            showHome(when (failure) {
                401 -> connectionError(failure)
                403 -> getString(R.string.pen_permission)
                else -> "Kalem bağlantısı kurulamadı. PC’de yayını ve yerel ağı kontrol et."
            })
            return
        }

        // Drop the transport, not the view. In video mode an input outage has no visual side effect.
        closePenLink()
        if (denied) {
            if (mode == Mode.PEN) setPenNotice(getString(R.string.pen_permission))
            return
        }
        val delay = PenRetryMs[penRetries.coerceAtMost(PenRetryMs.lastIndex)]
        penRetries = (penRetries + 1).coerceAtMost(PenRetryMs.size)
        timer.postDelayed(retryPen, delay)
    }

    private fun closePenLink() {
        timer.removeCallbacks(penTimeout)
        timer.removeCallbacks(retryPen)
        val active = pen
        pen = null
        penSurface.detach()
        findCursor.isEnabled = false
        active?.close()
    }

    private fun setPenNotice(message: String?) {
        penNotice.text = message
        penNotice.visibility = if (message == null) View.GONE else View.VISIBLE
    }

    private fun fitVideo() {
        if (videoWidth == 0 || videoHeight == 0) return
        val width = workspace.width
        val height = workspace.height
        if (width <= 0 || height <= 0) return
        val ratio = videoWidth.toFloat() / videoHeight
        val fittedWidth = minOf(width, (height * ratio).toInt())
        val fittedHeight = minOf(height, (fittedWidth / ratio).toInt())
        fun fit(view: View) {
            if (view.layoutParams.width != fittedWidth || view.layoutParams.height != fittedHeight) {
                view.layoutParams = FrameLayout.LayoutParams(fittedWidth, fittedHeight, Gravity.CENTER)
            }
        }
        fit(video)
        fit(recoveryImage)
        if (frozenBitmap != null) fit(frozenLayer)
        if (mode == Mode.VIDEO || mode is Mode.Recovering) fit(penSurface)
    }

    private fun showHome(message: String? = null) {
        mode = Mode.HOME
        retryVideo.visibility = View.GONE
        clearRecoveryFrame()
        clearFrozenFrame()
        closeAudio()
        audioControl.visibility = View.GONE
        freezeControl.visibility = View.GONE
        timer.removeCallbacksAndMessages(null)
        val active = receiver
        receiver = null
        active?.close()
        closePenLink()
        closeTouch()
        touchEnabled = true
        penSurface.visibility = View.GONE
        penSurface.contentDescription = null
        pairing = null
        videoWidth = 0
        videoHeight = 0
        video.visibility = View.GONE
        sessionLayout.visibility = View.GONE
        leave.visibility = View.GONE
        findCursor.visibility = View.GONE
        notes.visibility = View.GONE
        setPenNotice(null)
        progress.visibility = View.GONE
        val wasHidden = home.visibility != View.VISIBLE
        home.visibility = View.VISIBLE
        refreshPairing()
        code.isEnabled = true
        connect.isEnabled = true
        openPad.isEnabled = true
        usbConnect.isEnabled = true
        setNotice(message ?: "PC ve tablet aynı yerel ağda olmalı.", error = message != null)
        if (wasHidden) reveal(home)
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    override fun onStop() {
        notebookCanvas.flushInk()
        if (mode != Mode.HOME && mode != Mode.NOTES) {
            Log.w(Tag, "Activity stopped in $mode")
            showHome()
        }
        super.onStop()
    }

    override fun onKeyUp(keyCode: Int, event: KeyEvent): Boolean {
        if (Build.VERSION.SDK_INT < 33 && keyCode == KeyEvent.KEYCODE_BACK && mode != Mode.HOME) {
            showHome()
            return true
        }
        return super.onKeyUp(keyCode, event)
    }

    private fun hideKeyboard() = getSystemService(InputMethodManager::class.java)
        .hideSoftInputFromWindow(code.windowToken, 0)

    private fun setNotice(text: String, error: Boolean = false) {
        notice.text = text
        notice.setTextColor(if (error) ErrorInk else Muted)
    }

    private fun connectionError(status: Int?): String = when (status) {
        401 -> "Windows eşleşmesi değişmiş. PC’yi unut ve yeniden eşleştir."
        409 -> "Bu yayına başka bir görüntü bağlı. Önce onu kapat."
        else -> "PC’ye ulaşılamadı. Windows’ta yayını ve kayıtlı adresi kontrol et."
    }

    private fun reveal(view: View) {
        view.animate().cancel()
        if (!ValueAnimator.areAnimatorsEnabled()) return
        view.alpha = 0f
        view.translationY = dp(8).toFloat()
        view.animate().alpha(1f).translationY(0f).setDuration(220).setInterpolator(DecelerateInterpolator()).start()
    }

    private fun button(text: String, primary: Boolean = false, clicked: () -> Unit) = Button(this).apply {
        this.text = text
        isAllCaps = false
        minHeight = dp(48)
        if (primary) {
            setTextColor(Background)
            backgroundTintList = ColorStateList.valueOf(Accent)
        }
        setOnClickListener { clicked() }
    }

    private fun heading(value: String, size: Float) = label(value, size, Ink).apply {
        setTypeface(null, Typeface.BOLD)
        setAccessibilityHeading(true)
    }

    private fun label(value: String, size: Float, color: Int) = TextView(this).apply {
        text = value
        textSize = size
        setTextColor(color)
    }

    private fun item(top: Int) = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(top) }
    private fun dp(value: Int) = (resources.displayMetrics.density * value + 0.5f).toInt()

    private companion object {
        const val ExportRequest = 501
        const val Tag = "EkranKalem"
        const val InitialPenRetries = 3
        const val StablePenMs = 10_000L
        val PenRetryMs = longArrayOf(250, 500, 1_000, 2_000, 3_000)
        val VideoRetryMs = longArrayOf(350, 850, 1_700, 3_000, 4_000)
        val Background = 0xff141a23.toInt()
        val Panel = 0xff202b3a.toInt()
        val Ink = 0xffeff4fb.toInt()
        val Muted = 0xffb3c2d6.toInt()
        val Accent = 0xffa9d0ff.toInt()
        val ErrorInk = 0xffffb4a9.toInt()
    }
}
