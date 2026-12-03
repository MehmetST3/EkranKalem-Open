using System.ComponentModel;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace EkranKalem.Streaming;

public enum DisplaySource { Desktop, TestPattern, NativeRateTest }
public enum VideoQuality { Balanced, Compact, Detail }

public sealed class DisplayServer : IAsyncDisposable
{
    private const int MaximumFrameBytes = 2 * 1024 * 1024;
    private const int PenPacketBytes = 8;
    // Give VBR room for a short burst without budgeting a deep encoder buffer for interactive ink.
    private const int EncoderBufferMilliseconds = 50;
    private static readonly TimeSpan VideoIoTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan VideoHeartbeat = TimeSpan.FromSeconds(2);
    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly SemaphoreSlim _viewer = new(1);
    private readonly SemaphoreSlim _penClient = new(1);
    private readonly SemaphoreSlim _touchClient = new(1);
    private readonly SemaphoreSlim _audioClient = new(1);
    private readonly byte[] _expectedAuthorization;
    private readonly DisplaySource _source;
    private readonly bool _allowPen;
    private readonly bool _allowTouch;
    private readonly bool _allowAudio;
    private readonly WindowsMonitor? _monitor;
    private readonly int _framesPerSecond;
    private readonly VideoQuality _quality;
    private readonly Action<bool>? _setInkEraser;

    private DisplayServer(WebApplication app, X509Certificate2 certificate, string token, DisplaySource source,
        bool allowPen, bool allowTouch, bool allowAudio, WindowsMonitor? monitor, int framesPerSecond,
        Action<bool>? setInkEraser, VideoQuality quality)
    {
        _app = app;
        _certificate = certificate;
        _expectedAuthorization = Encoding.ASCII.GetBytes($"Bearer {token}");
        _source = source;
        _allowPen = allowPen;
        _allowTouch = allowTouch;
        _allowAudio = allowAudio;
        _monitor = monitor;
        _setInkEraser = setInkEraser;
        _quality = quality;
        _framesPerSecond = source switch
        {
            DisplaySource.TestPattern => 60,
            DisplaySource.NativeRateTest => WindowsDisplayModes.HighFrameRate,
            _ => framesPerSecond,
        };
    }

    public string PairingCode { get; private set; } = string.Empty;

    public static async Task<DisplayServer> StartAsync(IPAddress address, int port,
        DisplaySource source = DisplaySource.Desktop, bool allowPen = false,
        WindowsMonitor? monitor = null, int framesPerSecond = 60,
        X509Certificate2? savedCertificate = null, string? savedToken = null, bool allowTouch = false,
        bool allowAudio = false, bool allowUsb = false, Action<bool>? setInkEraser = null,
        VideoQuality quality = VideoQuality.Balanced)
    {
        using var unclaimedCertificate = new CertificateOwnership(savedCertificate);
        if (!IsLocal(address))
            throw new ArgumentException("Özel bir yerel ağ adresi seç.", nameof(address));
        if (port is not 0 and (< 1024 or > 65535))
            throw new ArgumentOutOfRangeException(nameof(port));
        if (framesPerSecond is not (60 or WindowsDisplayModes.HighFrameRate))
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        if (!Enum.IsDefined(quality))
            throw new ArgumentOutOfRangeException(nameof(quality));
        if ((savedCertificate is null) != (savedToken is null))
            throw new ArgumentException("Sertifika ve eşleşme anahtarı birlikte gerekli.");
        if (!OperatingSystem.IsWindows() && (source == DisplaySource.Desktop || allowPen || allowTouch || allowAudio))
            throw new PlatformNotSupportedException("Masaüstü yakalama ve giriş aktarımı için Windows gerekir.");

        if (source == DisplaySource.Desktop || allowPen || allowTouch)
        {
            var connected = WindowsMonitor.Connected();
            monitor = monitor is null ? connected.FirstOrDefault(item => item.IsPrimary)
                : connected.FirstOrDefault(item => item.DeviceName == monitor.DeviceName && item.IsVirtual == monitor.IsVirtual);
            if (monitor is null)
                throw new InvalidOperationException("Seçilen ekran Windows'ta görünmüyor.");

            if (source == DisplaySource.Desktop && framesPerSecond == WindowsDisplayModes.HighFrameRate &&
                WindowsDisplayModes.CurrentHertz(monitor) < framesPerSecond)
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond),
                    $"{framesPerSecond} fps için seçilen ekranı Windows’ta en az {framesPerSecond} Hz’e ayarla.");
        }

        var certificate = unclaimedCertificate.Take() ?? CreateCertificate(address, TimeSpan.FromHours(8));
        DisplayServer? server = null;
        try
        {
            var builder = WebApplication.CreateSlimBuilder(Array.Empty<string>());
            builder.Logging.ClearProviders();
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(5));
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxConcurrentConnections = 8;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
                void Secure(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions listener) => listener.UseHttps(https =>
                {
                    https.ServerCertificate = certificate;
                    https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                });
                options.Listen(address, port, Secure);
                if (allowUsb && port != 0 && !IPAddress.IsLoopback(address))
                    options.Listen(IPAddress.Loopback, port, Secure);
            });

            var app = builder.Build();
            var token = savedToken ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            server = new DisplayServer(app, certificate, token, source, allowPen, allowTouch, allowAudio,
                monitor, framesPerSecond, setInkEraser, quality);
            if (allowPen || allowTouch)
            {
                app.UseWebSockets(new WebSocketOptions
                {
                    KeepAliveInterval = TimeSpan.FromSeconds(10),
                    KeepAliveTimeout = TimeSpan.FromSeconds(8),
                });
            }

            app.MapGet("/display.ts", context => server.SendDisplayAsync(context, direct: false));
            app.MapGet("/display.h264", context => server.SendDisplayAsync(context, direct: true));
            app.MapGet("/pen", server.ReceivePenAsync);
            app.MapGet("/touch", server.ReceiveTouchAsync);
            app.MapGet("/audio.pcm", server.SendAudioAsync);
            await app.StartAsync();
            var listeners = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            var endpoint = new Uri(listeners!.Addresses.First());
            var pin = Convert.ToHexStringLower(certificate.GetCertHash(HashAlgorithmName.SHA256));
            server.PairingCode = $"{(savedToken is null ? "EK1" : "EK2")}:{address}:{endpoint.Port}:{token}:{pin}";
            return server;
        }
        catch
        {
            if (server is not null)
                await server.DisposeAsync();
            else
                certificate.Dispose();
            throw;
        }
    }

    public static bool IsLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] is 10 or 127 ||
            (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 192 && bytes[1] == 168));
    }

    public Task WaitForShutdownAsync() => _app.WaitForShutdownAsync();

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.StopAsync();
        }
        finally
        {
            try { await _app.DisposeAsync(); }
            finally
            {
                _viewer.Dispose();
                _penClient.Dispose();
                _touchClient.Dispose();
                _audioClient.Dispose();
                _certificate.Dispose();
                CryptographicOperations.ZeroMemory(_expectedAuthorization);
                PairingCode = string.Empty;
            }
        }
    }

    public const string PairingDnsName = "ekrankalem.local";

    public static X509Certificate2 CreateCertificate(IPAddress? address, TimeSpan validity)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=EkranKalem", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        if (address is null)
            san.AddDnsName(PairingDnsName);
        else
            san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.Add(validity));
        // Schannel needs OS access to the key. This temporary user key container is removed on Dispose.
        var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var pkcs12 = generated.Export(X509ContentType.Pkcs12, password);
        try
        {
            return X509CertificateLoader.LoadPkcs12(pkcs12, password,
                X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs12);
        }
    }

    private async Task SendAudioAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsPaired(context))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (!_allowAudio)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, _app.Lifetime.ApplicationStopping);
        if (!await _audioClient.WaitAsync(0, lifetime.Token))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        try
        {
            context.Response.ContentType = "application/octet-stream";
            await WindowsAudio.CopyToAsync(context.Response.Body, lifetime.Token);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or NotSupportedException)
        {
            if (!context.Response.HasStarted)
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            else
                context.Abort();
            if (!lifetime.IsCancellationRequested)
                Console.Error.WriteLine($"Ses yayını durdu: {error.Message}");
        }
        finally { _audioClient.Release(); }
    }

    private async Task SendDisplayAsync(HttpContext context, bool direct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsPaired(context))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!await _viewer.WaitAsync(0, context.RequestAborted))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        try
        {
            await StreamDisplayAsync(context, direct);
        }
        finally
        {
            _viewer.Release();
        }
    }

    private bool IsPaired(HttpContext context)
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        return authorization.Length == _expectedAuthorization.Length &&
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(authorization), _expectedAuthorization);
    }

    private delegate bool AcceptInputPacket(ReadOnlySpan<byte> packet);

    private Task ReceivePenAsync(HttpContext context) => RunInputSessionAsync(context, _allowPen, _penClient,
        "kalem", () => new WindowsPen(_monitor!), async (pen, socket, stop) =>
        {
            var dimensions = new byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(dimensions, pen.Width);
            BinaryPrimitives.WriteUInt16BigEndian(dimensions.AsSpan(2), pen.Height);
            try
            {
                await socket.SendAsync(dimensions.AsMemory(), WebSocketMessageType.Binary, true, stop);
                await ReadInputPacketsAsync(socket, PenPacketBytes, packet => ApplyPenPacket(pen, packet), stop);
            }
            finally
            {
                try { pen.Lift(); }
                finally { _setInkEraser?.Invoke(false); }
            }
        }, prepareResponse: response => response.Headers["X-EkranKalem-Pen-Eraser"] = "1");

    private Task ReceiveTouchAsync(HttpContext context) => RunInputSessionAsync(context, _allowTouch, _touchClient,
        "dokunmatik", () => new WindowsTouch(_monitor!),
        (touch, socket, stop) => ReadInputPacketsAsync(socket, TouchPacket.MaxBytes, touch.Apply, stop));

    private bool ApplyPenPacket(WindowsPen pen, ReadOnlySpan<byte> packet)
    {
        if (packet.Length != PenPacketBytes || packet[0] != 1)
            return false;

        const byte eraserBit = 0x80;
        var phase = (PenPhase)(packet[1] & ~eraserBit);
        var pressure = BinaryPrimitives.ReadUInt16BigEndian(packet[6..]);
        if (phase is < PenPhase.Hover or > PenPhase.Leave || pressure > 1024)
            return false;

        var x = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
        var y = BinaryPrimitives.ReadUInt16BigEndian(packet[4..]);
        var erase = (packet[1] & eraserBit) != 0;
        // This Windows build can discard synthetic eraser flags. Our ink layer
        // changes tools on its dispatcher before the matching contact is injected.
        if (phase == PenPhase.Down)
            _setInkEraser?.Invoke(erase);
        pen.Apply(phase, x, y, pressure, erase);
        return true;
    }

    private async Task RunInputSessionAsync<TInput>(HttpContext context, bool enabled, SemaphoreSlim admission,
        string label, Func<TInput> create, Func<TInput, WebSocket, CancellationToken, Task> receive,
        Action<HttpResponse>? prepareResponse = null) where TInput : IDisposable
    {
        if (!IsPaired(context))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!enabled)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, _app.Lifetime.ApplicationStopping);
        if (!await admission.WaitAsync(0, lifetime.Token))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        try
        {
            using var device = create();
            prepareResponse?.Invoke(context.Response);
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await receive(device, socket, lifetime.Token);
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", closing.Token);
        }
        catch (WebSocketException) { /* A vanished peer still releases the Windows pointer. */ }
        catch (OperationCanceledException) { /* The socket or local session is closing. */ }
        catch (Win32Exception error)
        {
            Console.Error.WriteLine($"Windows {label} girişi durdu: {error.NativeErrorCode}.");
            if (!context.Response.HasStarted)
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        finally { admission.Release(); }
    }

    private static async Task ReadInputPacketsAsync(WebSocket socket, int capacity, AcceptInputPacket apply,
        CancellationToken stop)
    {
        const int samplesPerSecond = 500;
        var packet = new byte[capacity];
        var second = Stopwatch.StartNew();
        int samples = 0;
        while (socket.State == WebSocketState.Open)
        {
            var message = await socket.ReceiveAsync(packet.AsMemory(), stop);
            if (message.MessageType == WebSocketMessageType.Close)
                return;

            if (second.ElapsedMilliseconds >= 1_000)
            {
                second.Restart();
                samples = 0;
            }

            if (++samples > samplesPerSecond || !message.EndOfMessage || message.MessageType != WebSocketMessageType.Binary ||
                !apply(packet.AsSpan(0, message.Count)))
                return;
        }
    }

    private async Task StreamDisplayAsync(HttpContext context, bool direct)
    {
        var startInfo = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var rate = _framesPerSecond.ToString(CultureInfo.InvariantCulture);
        var (width, height) = _source switch
        {
            DisplaySource.TestPattern => (1280, 800),
            DisplaySource.NativeRateTest => (2560, 1600),
            _ => (_monitor!.Width, _monitor.Height),
        };
        AddArguments(startInfo, "-nostdin", "-nostats", "-hide_banner", "-loglevel", "error");
        if (_source == DisplaySource.Desktop)
        {
            var monitor = _monitor!;
            var captureRate = _framesPerSecond;
            if (_framesPerSecond == WindowsDisplayModes.HighFrameRate)
            {
                var hertz = WindowsDisplayModes.CurrentHertz(monitor);
                if (hertz < _framesPerSecond)
                {
                    // Windows can change the display mode after the listener started.
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    return;
                }
                captureRate = Math.Min(hertz, 360);
            }
            var capture = FormattableString.Invariant(
                $"gfxcapture=hmonitor={(nuint)monitor.Handle}:max_framerate={captureRate}");
            // At 180 Hz, a 120 Hz capture interval skips every other presentation (90 fps).
            // Take at most one new surface per target bucket; don't synthesize frames after an idle period.
            if (captureRate > _framesPerSecond)
                capture += $",select='isnan(prev_selected_t)+gt(floor(t*{rate}),floor(prev_selected_t*{rate}))'";
            AddArguments(startInfo, "-filter_complex", capture + "[desktop]", "-map", "[desktop]");
        }
        else
        {
            AddArguments(startInfo, "-re", "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate={rate}", "-map", "0:v:0");
        }

        if (_source == DisplaySource.TestPattern)
        {
            AddArguments(startInfo, "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency");
        }
        else
            AddHardwareEncoder(startInfo);

        var keyframeInterval = _source == DisplaySource.Desktop ? rate : "30";
        AddArguments(startInfo, "-an", "-g", keyframeInterval, "-bf", "0", "-flush_packets", "1");
        if (direct)
        {
            // Write the encoded packet length first so an idle desktop doesn't need a second frame to display the first.
            var packetFilter = _source == DisplaySource.Desktop
                // NVENC's packed sRGB conversion produces limited-range BT.601 coefficients.
                ? "h264_mp4toannexb,h264_metadata=colour_primaries=1:transfer_characteristics=13:matrix_coefficients=5:video_full_range_flag=0"
                : "h264_mp4toannexb";
            AddArguments(startInfo, "-fps_mode", "passthrough", "-bsf:v", packetFilter, "-f", "tee",
                "[f=framecrc:flush_packets=1]pipe:2|[f=h264:flush_packets=1]pipe:1");
        }
        else
            AddArguments(startInfo, "-r", rate, "-fps_mode", "cfr", "-muxdelay", "0", "-muxpreload", "0", "-f", "mpegts", "pipe:1");
        Process? encoder;
        try
        {
            encoder = Process.Start(startInfo);
        }
        catch (Win32Exception)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            Console.Error.WriteLine("FFmpeg başlatılamadı. Kurulu olduğunu ve PATH üzerinde bulunduğunu kontrol et.");
            return;
        }

        if (encoder is null)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using (encoder)
        {
            var errorOutput = direct ? null : encoder.StandardError.ReadToEndAsync();
            try
            {
                if (direct)
                    await CopyFramedDisplayAsync(context, encoder, width, height);
                else
                    await CopyLegacyDisplayAsync(context, encoder.StandardOutput.BaseStream);
            }
            finally
            {
                if (!encoder.HasExited)
                {
                    try { encoder.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { /* It exited after HasExited. */ }
                }

                await encoder.WaitForExitAsync();
                if (errorOutput is not null)
                {
                    var errors = await errorOutput;
                    if (context.Response.StatusCode == StatusCodes.Status503ServiceUnavailable && errors.Length > 0)
                        Console.Error.WriteLine(errors);
                }
            }
        }
    }

    private void AddHardwareEncoder(ProcessStartInfo startInfo)
    {
        var (megabits, quality, preset) = _quality switch
        {
            VideoQuality.Compact => (8, 25, "p1"),
            VideoQuality.Detail => (20, 18, "p2"),
            _ => (12, 20, "p2"),
        };
        if (_framesPerSecond == WindowsDisplayModes.HighFrameRate) megabits *= 2;
        var bitrate = FormattableString.Invariant($"{megabits}M");
        var buffer = FormattableString.Invariant($"{megabits * EncoderBufferMilliseconds}k");
        AddArguments(startInfo, "-c:v", "h264_nvenc", "-preset", preset, "-tune", "ull", "-zerolatency", "1", "-delay", "0",
            "-rc", "vbr", "-cq", quality.ToString(CultureInfo.InvariantCulture), "-spatial-aq", "1",
            "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", buffer);
    }

    private async Task CopyFramedDisplayAsync(HttpContext context, Process encoder, int width, int height)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, _app.Lifetime.ApplicationStopping);
        var stopped = lifetime.Token;
        using var io = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        var packet = new byte[sizeof(int) + MaximumFrameBytes];
        var sizes = encoder.StandardError;
        var video = encoder.StandardOutput.BaseStream;
        try
        {
            io.CancelAfter(VideoIoTimeout);
            var size = await ReadFrameSizeAsync(sizes, io.Token);
            if (size == 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            context.Response.ContentType = "video/h264";
            var header = new byte[10];
            "EKV2"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), checked((ushort)width));
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), checked((ushort)height));
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), checked((ushort)_framesPerSecond));
            await context.Response.Body.WriteAsync(header, io.Token);

            while (size > 0)
            {
                io.CancelAfter(VideoIoTimeout);
                await video.ReadExactlyAsync(packet.AsMemory(sizeof(int), size), io.Token);
                BinaryPrimitives.WriteInt32BigEndian(packet, size);
                await context.Response.Body.WriteAsync(packet.AsMemory(0, sizeof(int) + size), io.Token);
                await context.Response.Body.FlushAsync(io.Token);
                io.CancelAfter(Timeout.InfiniteTimeSpan);

                // Graphics Capture is event-driven. Keep the response alive while the last frame stays visible.
                var next = ReadFrameSizeAsync(sizes, stopped);
                while (true)
                {
                    try
                    {
                        size = await next.WaitAsync(VideoHeartbeat, stopped);
                        break;
                    }
                    catch (TimeoutException)
                    {
                        io.CancelAfter(VideoIoTimeout);
                        Array.Clear(packet, 0, sizeof(int));
                        await context.Response.Body.WriteAsync(packet.AsMemory(0, sizeof(int)), io.Token);
                        await context.Response.Body.FlushAsync(io.Token);
                        io.CancelAfter(Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (context.Response.HasStarted)
                context.Abort();
            else if (!stopped.IsCancellationRequested)
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        catch (IOException error) when (!stopped.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Görüntü akışı durdu: {error.Message}");
            if (context.Response.HasStarted)
                context.Abort();
            else
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        finally
        {
            await lifetime.CancelAsync();
        }
    }

    private static async Task<int> ReadFrameSizeAsync(StreamReader packets, CancellationToken cancellation)
    {
        while (await packets.ReadLineAsync(cancellation) is { } line)
        {
            if (line.StartsWith('#'))
                continue;

            if (!line.StartsWith("0,", StringComparison.Ordinal))
            {
                if (line.Length > 0)
                    Console.Error.WriteLine(line);
                continue;
            }

            // FFmpeg framecrc writes stream, DTS, PTS, duration, packet size, then checksum.
            var fields = line.Split(',', 6, StringSplitOptions.TrimEntries);
            if (fields.Length < 6 || !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
                || size is <= 0 or > MaximumFrameBytes)
                throw new InvalidDataException("Geçersiz kodlanmış video karesi boyutu.");

            return size;
        }

        return 0;
    }

    private async Task CopyLegacyDisplayAsync(HttpContext context, Stream source)
    {
        var stopping = _app.Lifetime.ApplicationStopping;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
        var buffer = new byte[16 * 1024];
        try
        {
            timeout.CancelAfter(VideoIoTimeout);
            var count = await source.ReadAsync(buffer, timeout.Token);
            if (count == 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            context.Response.ContentType = "video/mp2t";
            while (count > 0)
            {
                await context.Response.Body.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                timeout.CancelAfter(VideoIoTimeout);
                count = await source.ReadAsync(buffer, timeout.Token);
            }
        }
        catch (OperationCanceledException)
        {
            if (context.Response.HasStarted)
                context.Abort();
            else if (!context.RequestAborted.IsCancellationRequested && !stopping.IsCancellationRequested)
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    private static void AddArguments(ProcessStartInfo process, params string[] arguments)
    {
        foreach (var argument in arguments)
            process.ArgumentList.Add(argument);
    }

    private sealed class CertificateOwnership(X509Certificate2? certificate) : IDisposable
    {
        public X509Certificate2? Take()
        {
            var owned = certificate;
            certificate = null;
            return owned;
        }

        public void Dispose() => certificate?.Dispose();
    }
}
