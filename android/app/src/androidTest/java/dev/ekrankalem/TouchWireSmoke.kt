package dev.ekrankalem

import android.content.Context

internal object TouchWireSmoke {
    fun run(context: Context) {
        var checked = 0
        context.assets.open("touch-v1.tsv").bufferedReader().use { reader ->
            reader.lineSequence().drop(1).forEach { line ->
                val columns = line.split('\t', limit = 6)
                check(columns.size == 6) { "Invalid touch fixture row: $line" }
                val bytes = ByteArray(columns[2].length / 2) { index ->
                    columns[2].substring(index * 2, index * 2 + 2).toInt(16).toByte()
                }
                val frame = TouchWire.decode(bytes)
                if (columns[0] == "valid") {
                    check(frame != null) { "${columns[1]}: rejected valid frame" }
                    val contacts = if (columns[5] == "-") emptyList() else columns[5].split(';').map {
                        val parts = it.split(':')
                        TouchWire.Contact(parts[0].toInt(), parts[1].toInt(16), parts[2].toInt(16))
                    }
                    check(frame.contacts == contacts && frame.canceled == columns[4].toBooleanStrict() &&
                        frame.contacts.size == columns[3].toInt()) { "${columns[1]}: wrong contents" }
                    val encoded = if (frame.canceled) TouchWire.cancel() else TouchWire.encode(frame.contacts)
                    check(encoded.toByteArray().contentEquals(bytes)) { "${columns[1]}: encoder differs" }
                } else {
                    check(columns[0] == "invalid" && frame == null) { "${columns[1]}: accepted invalid frame" }
                }
                checked++
            }
        }
        check(checked > 0) { "No touch wire fixtures were checked" }
        check(TouchWire.CONTACT_LIMIT == 2)
        check(runCatching { TouchWire.encode(listOf(TouchWire.Contact(0, 0, 0))) }.isFailure)
        check(runCatching { TouchWire.encode(listOf(TouchWire.Contact(1, 0, 0),
            TouchWire.Contact(1, 0, 0))) }.isFailure)
    }
}
