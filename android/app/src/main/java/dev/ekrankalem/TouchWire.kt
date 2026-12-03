package dev.ekrankalem

import okio.Buffer
import okio.ByteString

internal object TouchWire {
    const val CONTACT_LIMIT = 2
    private const val VERSION = 1
    private const val CANCEL_ALL = 255
    private const val CONTACT_BYTES = 5

    data class Contact(val id: Int, val x: Int, val y: Int)
    data class Frame(val contacts: List<Contact>, val canceled: Boolean = false)

    fun encode(contacts: List<Contact>): ByteString {
        require(contacts.size <= CONTACT_LIMIT && contacts.all {
            it.id in 1..32 && it.x in 0..65535 && it.y in 0..65535
        } && contacts.map { it.id }.distinct().size == contacts.size) { "Invalid touch contacts" }
        val packet = Buffer().writeByte(VERSION).writeByte(contacts.size)
        contacts.forEach { packet.writeByte(it.id).writeShort(it.x).writeShort(it.y) }
        return packet.readByteString()
    }

    fun cancel(): ByteString = Buffer().writeByte(VERSION).writeByte(CANCEL_ALL).readByteString()

    fun decode(packet: ByteArray): Frame? {
        if (packet.size < 2 || (packet[0].toInt() and 0xff) != VERSION) return null
        val count = packet[1].toInt() and 0xff
        if (count == CANCEL_ALL) return if (packet.size == 2) Frame(emptyList(), canceled = true) else null
        if (count > CONTACT_LIMIT || packet.size != 2 + count * CONTACT_BYTES) return null

        val contacts = ArrayList<Contact>(count)
        val ids = HashSet<Int>(count)
        for (index in 0 until count) {
            val start = 2 + index * CONTACT_BYTES
            val id = packet[start].toInt() and 0xff
            if (id !in 1..32 || !ids.add(id)) return null
            val x = ((packet[start + 1].toInt() and 0xff) shl 8) or (packet[start + 2].toInt() and 0xff)
            val y = ((packet[start + 3].toInt() and 0xff) shl 8) or (packet[start + 4].toInt() and 0xff)
            contacts.add(Contact(id, x, y))
        }
        return Frame(contacts)
    }
}
