using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace EkranKalem.Streaming;

internal readonly record struct WindowsAudioFormat(ushort Channels, uint SampleRate, ushort BitsPerSample, bool IsFloat)
{
    private static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    internal int BytesPerFrame => Channels * (BitsPerSample / 8);

    internal static WindowsAudioFormat Parse(IntPtr mixFormat)
    {
        var tag = (ushort)Marshal.ReadInt16(mixFormat);
        var channels = (ushort)Marshal.ReadInt16(mixFormat, 2);
        var rate = (uint)Marshal.ReadInt32(mixFormat, 4);
        var blockAlign = (ushort)Marshal.ReadInt16(mixFormat, 12);
        var bits = (ushort)Marshal.ReadInt16(mixFormat, 14);
        var extensionSize = (ushort)Marshal.ReadInt16(mixFormat, 16);
        var validBits = bits;

        if (tag == 0xfffe && extensionSize >= 22)
        {
            validBits = (ushort)Marshal.ReadInt16(mixFormat, 18);
            var subtype = Marshal.PtrToStructure<Guid>(mixFormat + 24);
            tag = subtype == PcmSubtype ? (ushort)1 : subtype == FloatSubtype ? (ushort)3 : (ushort)0;
        }

        var isFloat = tag == 3;
        var supportedEncoding = isFloat
            ? bits == 32 && validBits == 32
            : tag == 1 && (bits is 16 or 24 or 32) && validBits >= 16 && validBits <= bits;
        if (channels is not (1 or 2) || rate == 0 || !supportedEncoding || blockAlign != channels * (bits / 8))
        {
            throw new NotSupportedException(
                $"Windows çıkış biçimi desteklenmiyor: tag={tag}, kanal={channels}, Hz={rate}, " +
                $"bit={bits}, geçerliBit={validBits}, blok={blockAlign}. " +
                "Yalnız mono/stereo PCM 16/24/32 veya float32 desteklenir.");
        }

        return new WindowsAudioFormat(channels, rate, bits, isFloat);
    }

    internal void Convert(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (source.Length % BytesPerFrame != 0 || destination.Length != source.Length / BytesPerFrame * 4)
            throw new ArgumentException("PCM giriş ve çıkış çerçeve uzunlukları uyuşmuyor.");

        var sampleBytes = BitsPerSample / 8;
        for (var frame = 0; frame < source.Length / BytesPerFrame; frame++)
        {
            var input = source.Slice(frame * BytesPerFrame);
            var left = ReadSample(input[..sampleBytes]);
            var right = Channels == 1 ? left : ReadSample(input.Slice(sampleBytes, sampleBytes));
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(frame * 4), left);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(frame * 4 + 2), right);
        }
    }

    private short ReadSample(ReadOnlySpan<byte> bytes)
    {
        if (IsFloat)
        {
            var value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
            if (!float.IsFinite(value))
                return 0;
            var scaled = (int)MathF.Round(Math.Clamp(value, -1f, 1f) * 32768f);
            return (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
        }

        return BitsPerSample switch
        {
            16 => BinaryPrimitives.ReadInt16LittleEndian(bytes),
            24 => (short)((bytes[0] | bytes[1] << 8 | bytes[2] << 16) << 8 >> 16),
            32 => (short)(BinaryPrimitives.ReadInt32LittleEndian(bytes) >> 16),
            _ => throw new NotSupportedException($"Desteklenmeyen PCM bit derinliği: {BitsPerSample}"),
        };
    }
}
