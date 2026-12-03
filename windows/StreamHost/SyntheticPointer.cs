using System.Diagnostics;

namespace EkranKalem.Streaming;

internal static class SyntheticPointer
{
    internal const uint InRange = 0x2;
    internal const uint InContact = 0x4;
    internal const uint Canceled = 0x8000;
    internal const uint Down = 0x10000;
    internal const uint Update = 0x20000;
    internal const uint Up = 0x40000;

    // Arrivals can be bunched by Wi-Fi; the Windows pen burst regression reproduced
    // ERROR_INVALID_PARAMETER with back-to-back injections and passed with 1 ms spacing.
    private static readonly TimeSpan FrameSpacing = TimeSpan.FromMilliseconds(1);

    internal static void WaitForFrame(long previous)
    {
        while (previous != 0 && Stopwatch.GetElapsedTime(previous) < FrameSpacing)
            Thread.SpinWait(32);
    }

    internal static int Scale(ushort coordinate, int span) =>
        (int)Math.Round(coordinate * ((span - 1d) / ushort.MaxValue));
}
