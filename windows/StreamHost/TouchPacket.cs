using System.Buffers.Binary;

namespace EkranKalem.Streaming;

internal readonly record struct TouchContact(byte Id, ushort X, ushort Y);

internal static class TouchPacket
{
    internal const int ContactLimit = 2;
    private const int HeaderBytes = 2;
    private const int ContactBytes = 5;
    internal const int MaxBytes = HeaderBytes + ContactBytes * ContactLimit;

    private const byte Version = 1;
    private const byte CancelAll = 255;

    internal static byte[] Encode(ReadOnlySpan<TouchContact> contacts)
    {
        if (contacts.Length > ContactLimit) throw new ArgumentOutOfRangeException(nameof(contacts));

        var packet = new byte[HeaderBytes + contacts.Length * ContactBytes];
        packet[0] = Version;
        packet[1] = (byte)contacts.Length;
        for (int index = 0; index < contacts.Length; index++)
        {
            var contact = contacts[index];
            var entry = packet.AsSpan(HeaderBytes + index * ContactBytes, ContactBytes);
            entry[0] = contact.Id;
            BinaryPrimitives.WriteUInt16BigEndian(entry[1..], contact.X);
            BinaryPrimitives.WriteUInt16BigEndian(entry[3..], contact.Y);
        }

        Span<TouchContact> checkedContacts = stackalloc TouchContact[ContactLimit];
        if (!TryDecode(packet, checkedContacts, out _, out _))
            throw new ArgumentException("Invalid touch contact IDs.", nameof(contacts));
        return packet;
    }

    internal static byte[] EncodeCancel() => [Version, CancelAll];

    internal static bool TryDecode(ReadOnlySpan<byte> packet, Span<TouchContact> contacts,
        out int count, out bool canceled)
    {
        count = 0;
        canceled = false;
        if (packet.Length < HeaderBytes || packet[0] != Version) return false;

        int supplied = packet[1];
        if (supplied == CancelAll)
        {
            if (packet.Length != HeaderBytes) return false;
            canceled = true;
            return true;
        }
        if (supplied > ContactLimit || packet.Length != HeaderBytes + supplied * ContactBytes || contacts.Length < supplied)
            return false;

        uint seen = 0;
        for (int index = 0; index < supplied; index++)
        {
            byte id = packet[HeaderBytes + index * ContactBytes];
            if (id is < 1 or > 32) return false;
            uint bit = 1u << (id - 1);
            if ((seen & bit) != 0) return false;
            seen |= bit;
        }
        for (int index = 0; index < supplied; index++)
        {
            var entry = packet.Slice(HeaderBytes + index * ContactBytes, ContactBytes);
            contacts[index] = new TouchContact(entry[0],
                BinaryPrimitives.ReadUInt16BigEndian(entry[1..]),
                BinaryPrimitives.ReadUInt16BigEndian(entry[3..]));
        }
        count = supplied;
        return true;
    }
}
