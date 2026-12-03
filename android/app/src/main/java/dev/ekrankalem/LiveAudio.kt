package dev.ekrankalem

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import java.io.DataInputStream
import java.io.IOException
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

internal class LiveAudio(pairing: Pairing, private val ready: () -> Unit, private val failed: (Int?) -> Unit) : AutoCloseable {
    private val client = pairing.secureClient()
    private val call = client.newCall(pairing.audioRequest())
    private val closed = AtomicBoolean()

    fun start() {
        thread(name = "EkranKalem audio", isDaemon = true) {
            try {
                call.execute().use { response ->
                    if (!response.isSuccessful) {
                        if (!closed.get()) failed(response.code)
                        return@thread
                    }
                    val body = response.body ?: throw IOException("Missing PCM response")
                    play(DataInputStream(body.byteStream()))
                }
            } catch (_: Exception) {
                if (!closed.get()) failed(null)
            } finally {
                client.connectionPool.evictAll()
            }
        }
    }

    private fun play(input: DataInputStream) {
        if (input.readInt() != 0x454B4131) throw IOException("Unsupported PCM header")
        val rate = input.readInt()
        if (rate !in 8_000..96_000) throw IOException("Invalid audio sample rate")
        val channels = AudioFormat.CHANNEL_OUT_STEREO
        val encoding = AudioFormat.ENCODING_PCM_16BIT
        val minimum = AudioTrack.getMinBufferSize(rate, channels, encoding)
        if (minimum <= 0) throw IOException("Audio output unavailable")
        val player = AudioTrack.Builder()
            .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).build())
            .setAudioFormat(AudioFormat.Builder().setSampleRate(rate).setChannelMask(channels).setEncoding(encoding).build())
            .setTransferMode(AudioTrack.MODE_STREAM)
            .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
            .setBufferSizeInBytes(maxOf(minimum, rate / 10 * 4))
            .build()
        try {
            val pcm = ByteArray(rate / 100 * 4)
            player.play()
            var notified = false
            while (!closed.get()) {
                input.readFully(pcm)
                var offset = 0
                while (offset < pcm.size && !closed.get()) {
                    val count = player.write(pcm, offset, pcm.size - offset, AudioTrack.WRITE_BLOCKING)
                    if (count <= 0) throw IOException("PCM write failed")
                    offset += count
                }
                if (!notified && !closed.get()) {
                    notified = true
                    ready()
                }
            }
        } finally {
            player.release()
        }
    }

    override fun close() {
        if (closed.compareAndSet(false, true)) {
            thread(name = "EkranKalem end audio", isDaemon = true) { call.cancel() }
        }
    }
}
