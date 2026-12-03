using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using EkranKalem.Streaming;

internal static class TouchSmoke
{
    private const int PointerDown = 0x0246;
    private const int PointerUpdate = 0x0245;
    private const int PointerUp = 0x0247;
    private const uint TouchPointerType = 2;
    private const int WmTouch = 0x0240;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--wire-only"]) return CheckWire();

        IPAddress? tabletHost = null;
        if (args.Length != 0 && (args is not ["--tablet-host", _] ||
            !IPAddress.TryParse(args[1], out tabletHost) || !DisplayServer.IsLocal(tabletHost) ||
            IPAddress.IsLoopback(tabletHost)))
            return 2;

        var app = new Application();
        var window = new Window
        {
            Title = "EkranKalem dokunmatik testi",
            Width = 420,
            Height = 280,
            Left = (SystemParameters.PrimaryScreenWidth - 420) / 2,
            Top = (SystemParameters.PrimaryScreenHeight - 280) / 2,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Topmost = true,
            Content = new TextBlock { Text = "EkranKalem dokunmatik test alanı", Margin = new Thickness(20) },
        };
        int result = 1;
        window.ContentRendered += async (_, _) =>
        {
            try
            {
                await CheckTouch(window, tabletHost);
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { window.Close(); }
        };
        app.Run(window);
        return result;
    }

    private static int CheckWire()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "protocol", "touch-v1.tsv")))
            directory = directory.Parent;
        if (directory is null) throw new FileNotFoundException("protocol/touch-v1.tsv not found");

        var path = Path.Combine(directory.FullName, "protocol", "touch-v1.tsv");
        int cases = 0;
        Span<TouchContact> contacts = stackalloc TouchContact[TouchPacket.ContactLimit];
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var columns = line.Split('\t');
            if (columns.Length != 6) throw new InvalidDataException($"Invalid fixture row: {line}");
            var packet = Convert.FromHexString(columns[2]);
            bool decoded = TouchPacket.TryDecode(packet, contacts, out int count, out bool canceled);
            bool expectedValid = columns[0] == "valid";
            if (decoded != expectedValid) throw new InvalidDataException($"{columns[1]}: decoded={decoded}");
            if (decoded)
            {
                var expected = columns[5] == "-" ? [] : columns[5].Split(';');
                if (count != int.Parse(columns[3]) || canceled != bool.Parse(columns[4]) || expected.Length != count)
                    throw new InvalidDataException($"{columns[1]}: count/cancel differs");
                for (int index = 0; index < count; index++)
                {
                    var parts = expected[index].Split(':');
                    var contact = new TouchContact(byte.Parse(parts[0]),
                        Convert.ToUInt16(parts[1], 16), Convert.ToUInt16(parts[2], 16));
                    if (contacts[index] != contact) throw new InvalidDataException($"{columns[1]}: contact {index} differs");
                }
                var encoded = canceled ? TouchPacket.EncodeCancel() : TouchPacket.Encode(contacts[..count]);
                if (!encoded.AsSpan().SequenceEqual(packet))
                    throw new InvalidDataException($"{columns[1]}: encoder differs");
            }
            else if (count != 0 || canceled)
                throw new InvalidDataException($"{columns[1]}: invalid frame changed outputs");
            cases++;
        }
        if (cases == 0) throw new InvalidDataException("No touch wire fixtures were checked");
        if (TouchPacket.MaxBytes != 12 || TouchPacket.TryDecode(Convert.FromHexString("0101010000ffff"),
                Span<TouchContact>.Empty, out int shortCount, out bool shortCanceled) || shortCount != 0 || shortCanceled)
            throw new InvalidDataException("Touch packet capacity check failed");
        Console.WriteLine($"PASS: {cases} touch wire fixtures (no window)");
        return 0;
    }

    private static async Task CheckTouch(Window window, IPAddress? tabletHost)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(tabletHost is null ? 10 : 60));
        var stop = deadline.Token;
        if (tabletHost is null)
        {
            await using var disabled = await DisplayServer.StartAsync(IPAddress.Loopback, 0);
            await ExpectRejected(disabled.PairingCode, paired: true, HttpStatusCode.Forbidden, stop);
        }

        var primary = WindowsMonitor.Connected().Single(display => display.IsPrimary);
        var center = new Pixel(primary.Width / 2, primary.Height / 2);
        var handle = new WindowInteropHelper(window).Handle;
        foreach (int offset in new[] { -70, 0, 70 })
            if (WindowFromPoint(new Pixel(center.X + offset, center.Y)) != handle)
                throw new InvalidOperationException("The test window does not own the touch destinations.");

        var down = new HashSet<uint>();
        var moved = new HashSet<uint>();
        var up = new HashSet<uint>();
        var observed = new List<string>();
        int requiredContacts = tabletHost is null ? 2 : 1;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        HwndSource.FromHwnd(handle)!.AddHook((IntPtr _, int message, IntPtr wParam, IntPtr _, ref bool _) =>
        {
            if (message == WmTouch) observed.Add("WM_TOUCH");
            if (message is not (PointerDown or PointerUpdate or PointerUp)) return IntPtr.Zero;
            uint id = (ushort)wParam.ToInt64(); // GET_POINTERID_WPARAM is the low word.
            observed.Add($"0x{message:X}:{id}");
            if (!GetPointerType(id, out uint type) || type != TouchPointerType) return IntPtr.Zero;
            if (message == PointerDown) down.Add(id);
            if (message == PointerUpdate && down.Contains(id)) moved.Add(id);
            if (message == PointerUp && moved.Contains(id) && up.Add(id) && up.Count == requiredContacts)
                completed.TrySetResult();
            return IntPtr.Zero;
        });

        // Start through the public server API; until touch is wired the authenticated route returns 404.
        await using var server = await StartTouchServer(tabletHost ?? IPAddress.Loopback);
        if (tabletHost is not null)
        {
            Console.WriteLine(server.PairingCode);
            await completed.Task.WaitAsync(stop);
            Console.WriteLine("PASS: tablet finger gesture arrived as Windows touch");
            return;
        }

        await ExpectRejected(server.PairingCode, paired: false, HttpStatusCode.Unauthorized, stop);
        using var socket = await Connect(server.PairingCode, paired: true, stop);
        var first = new Pixel(center.X - 28, center.Y);
        var second = new Pixel(center.X + 28, center.Y);
        await Send(socket, primary, stop, (1, first), (2, second));
        await Task.Delay(25, stop);
        await Send(socket, primary, stop, (1, new Pixel(first.X - 20, first.Y)), (2, new Pixel(second.X + 20, second.Y)));
        await Task.Delay(25, stop);
        await Send(socket, primary, stop);
        try { await completed.Task.WaitAsync(stop); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new IOException($"Incomplete touch: {down.Count}/{moved.Count}/{up.Count}; " +
                $"messages [{string.Join(",", observed)}]");
        }
        if (down.Count != 2 || moved.Count != 2) throw new InvalidOperationException("Expected two complete Windows contacts.");
        Console.WriteLine("PASS: authenticated two-contact Windows touch, including movement and release");
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", stop);
    }

    private static Task<DisplayServer> StartTouchServer(IPAddress address) =>
        DisplayServer.StartAsync(address, 0, DisplaySource.TestPattern, allowTouch: true);

    private static async Task ExpectRejected(string code, bool paired, HttpStatusCode expected, CancellationToken stop)
    {
        try { using var socket = await Connect(code, paired, stop); }
        catch (HttpRequestException error) when (error.StatusCode == expected) { return; }
        throw new InvalidOperationException($"Expected touch permission status {(int)expected}.");
    }

    private static async Task<ClientWebSocket> Connect(string code, bool paired, CancellationToken stop)
    {
        var parts = code.Split(':');
        var certificateHash = Convert.FromHexString(parts[4]);
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate is not null &&
            CryptographicOperations.FixedTimeEquals(certificateHash, certificate.GetCertHash(HashAlgorithmName.SHA256));
        if (paired) socket.Options.SetRequestHeader("Authorization", "Bearer " + parts[3]);
        try
        {
            await socket.ConnectAsync(new Uri($"wss://{parts[1]}:{parts[2]}/touch"), stop);
            return socket;
        }
        catch (WebSocketException error)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            throw new HttpRequestException($"Touch handshake failed with {(int)status}.", error, status);
        }
    }

    private static ValueTask Send(ClientWebSocket socket, WindowsMonitor screen, CancellationToken stop,
        params (byte Id, Pixel Point)[] contacts)
    {
        var packet = TouchPacket.Encode(contacts.Select(contact => new TouchContact(contact.Id,
            Normalize(contact.Point.X, screen.Width), Normalize(contact.Point.Y, screen.Height))).ToArray());
        return socket.SendAsync(packet.AsMemory(), WebSocketMessageType.Binary, true, stop);
    }

    private static ushort Normalize(int position, int span) => (ushort)Math.Round(position * (65535d / (span - 1)));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pixel(int X, int Y);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Pixel point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerType(uint id, out uint type);
}
