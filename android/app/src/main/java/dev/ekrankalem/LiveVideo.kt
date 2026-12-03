package dev.ekrankalem

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.SystemClock
import android.util.Log
import android.view.Surface
import java.io.DataInputStream
import java.io.IOException
import java.nio.ByteBuffer
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import kotlin.concurrent.thread

internal class LiveVideo(
    private val pairing: Pairing,
    private val surface: Surface,
    private val onFormat: (Int, Int, Int) -> Unit,
    private val onFirstFrame: () -> Unit,
    private val onError: (Int?) -> Unit,
) : AutoCloseable {
    private val client = pairing.secureClient()
    private val call = client.newCall(pairing.videoRequest())
    private val closed = AtomicBoolean(false)
    @Volatile private var phase = "HTTP"
    @Volatile private var inputCount = 0L
    @Volatile private var outputCount = 0

    fun diagnostic(): String = "$phase input=$inputCount output=$outputCount closed=${closed.get()}"

    fun start() {
        thread(name = "EkranKalem video", isDaemon = true) {
            try {
                if (closed.get()) return@thread
                call.execute().use { response ->
                    if (!response.isSuccessful) {
                        if (!closed.get()) onError(response.code)
                        return@thread
                    }
                    val body = response.body ?: throw IOException("Missing video body")
                    decode(DataInputStream(body.byteStream()))
                }
            } catch (error: Exception) {
                if (!closed.get()) {
                    Log.w(Tag, "Playback stopped: ${error.javaClass.simpleName}")
                    onError(null)
                }
            } finally {
                closed.set(true)
                client.connectionPool.evictAll()
            }
        }
    }

    private fun decode(source: DataInputStream) {
        if (source.readInt() != VideoVersion) throw IOException("Unsupported video stream")
        val width = source.readUnsignedShort()
        val height = source.readUnsignedShort()
        val rate = source.readUnsignedShort()
        if (width !in 1..8192 || height !in 1..8192 || rate !in listOf(60, 120)) {
            throw IOException("Invalid video format")
        }
        val first = readFrame(source)
        val (sps, pps) = parameterSets(first)
        val format = MediaFormat.createVideoFormat(Mime, width, height)
        format.setByteBuffer("csd-0", ByteBuffer.wrap(sps))
        format.setByteBuffer("csd-1", ByteBuffer.wrap(pps))
        format.setInteger(MediaFormat.KEY_FRAME_RATE, rate)
        format.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, MaximumFrame)

        val decoderInfo = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.firstOrNull { info ->
            !info.isEncoder && info.isHardwareAccelerated && info.supportedTypes.any { it == Mime } &&
                info.getCapabilitiesForType(Mime).videoCapabilities?.isSizeSupported(width, height) == true
        }
        val codec = if (decoderInfo == null) MediaCodec.createDecoderByType(Mime)
            else MediaCodec.createByCodecName(decoderInfo.name)
        try {
            if (codec.codecInfo.getCapabilitiesForType(Mime).isFeatureSupported(MediaCodecInfo.CodecCapabilities.FEATURE_LowLatency)) {
                format.setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
            }
            codec.configure(format, surface, null, 0)
            codec.start()
            surface.setFrameRate(rate.toFloat(), Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE)
            onFormat(width, height, rate)
            Log.i(Tag, "Video decoder ${codec.name}")
            render(codec, first, source, rate)
        } finally {
            codec.release()
        }
    }

    private fun render(codec: MediaCodec, first: ByteArray, source: DataInputStream, rate: Int) {
        val pending = ArrayBlockingQueue<ByteArray>(3)
        val failure = AtomicReference<Exception?>()
        thread(name = "EkranKalem frames", isDaemon = true) {
            try {
                while (!closed.get()) {
                    val unit = readFrame(source)
                    if (!pending.offer(unit, 125, TimeUnit.MILLISECONDS)) throw IOException("Video decoder fell behind")
                }
            } catch (error: Exception) {
                failure.set(error)
            }
        }

        val info = MediaCodec.BufferInfo()
        var input: ByteArray? = first
        var sequence = 0L
        var submitted = 0
        var superseded = 0
        var firstFrameTime = 0L
        while (!closed.get()) {
            failure.get()?.let { throw it }
            if (input == null) input = pending.poll(2, TimeUnit.MILLISECONDS)
            input?.let { frame ->
                phase = "dequeue input"
                val index = codec.dequeueInputBuffer(1_000)
                if (index >= 0) {
                    val buffer = codec.getInputBuffer(index) ?: error("Missing input buffer")
                    buffer.clear()
                    if (frame.size > buffer.remaining()) throw IOException("Video frame is too large")
                    buffer.put(frame)
                    phase = "queue input"
                    codec.queueInputBuffer(index, 0, frame.size, sequence++ * 1_000_000L / rate, 0)
                    inputCount = sequence
                    input = null
                }
            }

            phase = "dequeue output"
            var latest = -1
            var output = codec.dequeueOutputBuffer(info, 0)
            while (output >= 0) {
                if (info.size == 0) {
                    codec.releaseOutputBuffer(output, false)
                } else {
                    // All compressed reference frames are still decoded. Don't queue multiple
                    // already-decoded frames for presentation when a newer one is ready now.
                    if (latest >= 0) {
                        codec.releaseOutputBuffer(latest, false)
                        superseded++
                    }
                    latest = output
                }
                output = codec.dequeueOutputBuffer(info, 0)
            }
            if (latest >= 0) {
                phase = "release output"
                codec.releaseOutputBuffer(latest, System.nanoTime())
                outputCount = ++submitted
                if (submitted == 1) {
                    firstFrameTime = SystemClock.elapsedRealtime()
                    onFirstFrame()
                }
            }
            val elapsed = SystemClock.elapsedRealtime() - firstFrameTime
            if (firstFrameTime > 0 && elapsed >= 5_000) {
                Log.i(Tag, "Video sample ${elapsed}ms submitted=${submitted - 1} input=$sequence superseded=$superseded")
                firstFrameTime = 0
            }
        }
    }

    override fun close() {
        if (!closed.compareAndSet(false, true)) return
        thread(name = "EkranKalem end video", isDaemon = true) { call.cancel() }
    }

    private fun readFrame(source: DataInputStream): ByteArray {
        while (!closed.get()) {
            val length = source.readInt()
            if (length == 0) continue // Static desktops only send a heartbeat until their next change.
            if (length !in 1..MaximumFrame) throw IOException("Invalid video frame length")
            return ByteArray(length).also { source.readFully(it) }
        }

        throw IOException("Video connection closed")
    }

    private companion object {
        const val Tag = "EkranKalem"
        const val Mime = "video/avc"
        const val VideoVersion = 0x454b5632 // EKV2
        const val MaximumFrame = 2 * 1024 * 1024
        val StartCode = byteArrayOf(0, 0, 0, 1)

        fun parameterSets(frame: ByteArray): Pair<ByteArray, ByteArray> {
            var sps: ByteArray? = null
            var pps: ByteArray? = null
            fun prefix(from: Int): Int {
                for (index in from until frame.size - 3) {
                    if (frame[index] == 0.toByte() && frame[index + 1] == 0.toByte() && frame[index + 2] == 1.toByte())
                        return index
                }
                return frame.size
            }

            var offset = prefix(0)
            while (offset < frame.size && (sps == null || pps == null)) {
                val start = offset + 3
                val next = prefix(start + 1)
                var end = next
                while (end > start + 1 && frame[end - 1] == 0.toByte()) end--
                when (frame[start].toInt() and 31) {
                    7 -> sps = StartCode + frame.copyOfRange(start, end)
                    8 -> pps = StartCode + frame.copyOfRange(start, end)
                }
                offset = next
            }
            return (sps ?: throw IOException("Missing H.264 SPS")) to (pps ?: throw IOException("Missing H.264 PPS"))
        }
    }
}
