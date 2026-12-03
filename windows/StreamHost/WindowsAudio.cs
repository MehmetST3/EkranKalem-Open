using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EkranKalem.Streaming;

internal static class WindowsAudio
{
    private static readonly Guid EnumeratorClass = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid AudioClientId = new("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2");
    private static readonly Guid CaptureClientId = new("c8adbd64-e71e-48a0-a4de-185c395cd317");
    private const int ClsctxAll = 23;
    private const int Loopback = 0x20000;
    private const uint Silent = 0x2;
    private const int FramesPerWrite = 1024;

    internal static Task CopyToAsync(Stream output, CancellationToken stop) => Task.Run(() =>
    {
        try
        {
            CopyTo(output, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Cancelling a streaming response ends the capture, not the host.
        }
    });

    private static void CopyTo(Stream output, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WASAPI loopback yalnız Windows üzerinde çalışır.");

        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        IntPtr mixFormat = IntPtr.Zero;
        var started = false;
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass, true)!)!;
            enumerator.GetDefaultAudioEndpoint(0, 1, out device);
            var clientId = AudioClientId;
            device.Activate(ref clientId, ClsctxAll, IntPtr.Zero, out client);
            client.GetMixFormat(out mixFormat);
            var format = WindowsAudioFormat.Parse(mixFormat);

            client.Initialize(0, Loopback, 1_000_000, 0, mixFormat, IntPtr.Zero);
            client.GetBufferSize(out var bufferFrames);
            var captureId = CaptureClientId;
            client.GetService(ref captureId, out capture);

            var header = new byte[8] { (byte)'E', (byte)'K', (byte)'A', (byte)'1', 0, 0, 0, 0 };
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), format.SampleRate);
            output.WriteAsync(header, stop).AsTask().GetAwaiter().GetResult();

            var pcm = new byte[FramesPerWrite * 4];
            var input = new byte[FramesPerWrite * format.BytesPerFrame];
            client.Start();
            started = true;
            var clock = Stopwatch.StartNew();
            long writtenFrames = 0;
            while (!stop.IsCancellationRequested)
            {
                capture.GetNextPacketSize(out var packetFrames);
                if (packetFrames == 0)
                {
                    // WASAPI may stop delivering packets when nothing is playing; keep the PCM clock moving.
                    var dueFrames = clock.ElapsedTicks * format.SampleRate / Stopwatch.Frequency;
                    var lag = dueFrames - writtenFrames;
                    if (lag > format.SampleRate / 33)
                    {
                        if (lag > format.SampleRate / 5)
                            writtenFrames = dueFrames - format.SampleRate / 20;
                        var count = (int)Math.Min((long)FramesPerWrite, dueFrames - writtenFrames - format.SampleRate / 50);
                        pcm.AsSpan(0, count * 4).Clear();
                        output.WriteAsync(pcm.AsMemory(0, count * 4), stop).AsTask().GetAwaiter().GetResult();
                        writtenFrames += count;
                        continue;
                    }
                    stop.WaitHandle.WaitOne(10);
                    continue;
                }

                capture.GetBuffer(out var samples, out var frames, out var flags, out _, out _);
                try
                {
                    if (frames > bufferFrames)
                        throw new InvalidOperationException("WASAPI beklenenden büyük ses paketi döndürdü.");

                    for (uint offset = 0; offset < frames && !stop.IsCancellationRequested;)
                    {
                        var count = (int)Math.Min((uint)FramesPerWrite, frames - offset);
                        var bytes = count * 4;
                        if ((flags & Silent) != 0)
                            pcm.AsSpan(0, bytes).Clear();
                        else
                        {
                            var inputLength = count * format.BytesPerFrame;
                            Marshal.Copy(samples + checked((int)(offset * format.BytesPerFrame)), input, 0, inputLength);
                            format.Convert(input.AsSpan(0, inputLength), pcm.AsSpan(0, bytes));
                        }

                        output.WriteAsync(pcm.AsMemory(0, bytes), stop).AsTask().GetAwaiter().GetResult();
                        writtenFrames += count;
                        offset += (uint)count;
                    }
                }
                finally
                {
                    capture.ReleaseBuffer(frames);
                }
            }
        }
        catch (COMException error)
        {
            throw new InvalidOperationException(
                $"Varsayılan çıkış aygıtının WASAPI loopback kaydı başarısız (0x{error.HResult:X8}). " +
                "Çıkış aygıtını ve Windows ses hizmetini denetle.", error);
        }
        finally
        {
            if (started)
            {
                try { client!.Stop(); }
                catch (COMException) { /* Device may already have been removed. */ }
            }
            if (mixFormat != IntPtr.Zero)
                Marshal.FreeCoTaskMem(mixFormat);
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint stateMask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        void RegisterEndpointNotificationCallback(IntPtr callback);
        void UnregisterEndpointNotificationCallback(IntPtr callback);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int context, IntPtr activationParameters, out IAudioClient client);
        void OpenPropertyStore(int access, out IntPtr properties);
        void GetId(out IntPtr id);
        void GetState(out int state);
    }

    [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, int flags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionId);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint padding);
        void IsFormatSupported(int shareMode, IntPtr format, out IntPtr nearestMatch);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, out IAudioCaptureClient service);
    }

    [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr samples, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
