using System.Buffers.Binary;
using System.Runtime.InteropServices;
using EkranKalem.Streaming;

Check(new WindowsAudioFormat(1, 48000, 16, false), [0, 128, 255, 127], [0, 128, 0, 128, 255, 127, 255, 127]);
Check(new WindowsAudioFormat(2, 48000, 24, false), [0, 0, 128, 255, 255, 127], [0, 128, 255, 127]);
Check(new WindowsAudioFormat(2, 48000, 32, false), [0, 0, 0, 128, 255, 255, 255, 127], [0, 128, 255, 127]);

var floatSamples = new byte[24];
foreach (var (sample, offset) in new[]
         { (-1f, 0), (1f, 4), (float.NaN, 8), (0.5f, 12), (-100000f, 16), (100000f, 20) })
    BinaryPrimitives.WriteInt32LittleEndian(floatSamples.AsSpan(offset), BitConverter.SingleToInt32Bits(sample));
Check(new WindowsAudioFormat(2, 44100, 32, true), floatSamples,
    [0, 128, 255, 127, 0, 0, 0, 64, 0, 128, 255, 127]);

var format = Marshal.AllocCoTaskMem(40);
try
{
    Marshal.WriteInt16(format, 0, unchecked((short)0xfffe));
    Marshal.WriteInt16(format, 2, 2);
    Marshal.WriteInt32(format, 4, 48000);
    Marshal.WriteInt16(format, 12, 8);
    Marshal.WriteInt16(format, 14, 32);
    Marshal.WriteInt16(format, 16, 22);
    Marshal.WriteInt16(format, 18, 32);
    Marshal.StructureToPtr(new Guid("00000003-0000-0010-8000-00aa00389b71"), format + 24, false);
    var parsed = WindowsAudioFormat.Parse(format);
    if (parsed != new WindowsAudioFormat(2, 48000, 32, true))
        throw new Exception("WAVEFORMATEXTENSIBLE float parse failed.");

    Marshal.WriteInt16(format, 2, 6);
    try
    {
        WindowsAudioFormat.Parse(format);
        throw new Exception("Unsupported surround format was accepted.");
    }
    catch (NotSupportedException) { }
}
finally
{
    Marshal.FreeCoTaskMem(format);
}

Console.WriteLine("AudioSmoke PASS: mono duplication, PCM 16/24/32, float clipping/NaN, extensible parse, unsupported channels");

static void Check(WindowsAudioFormat format, byte[] input, byte[] expected)
{
    var actual = new byte[expected.Length];
    format.Convert(input, actual);
    if (!actual.AsSpan().SequenceEqual(expected))
        throw new Exception($"PCM conversion mismatch: {Convert.ToHexString(actual)} expected {Convert.ToHexString(expected)}");
}
