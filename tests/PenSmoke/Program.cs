using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using EkranKalem.Annotation;
using EkranKalem.Streaming;

internal static class PenSmoke
{
    private const int WmPointerUpdate = 0x0245;
    private const int WmPointerDown = 0x0246;
    private const int WmPointerUp = 0x0247;
    private static readonly nint PerMonitorAwareV2 = new(-4);

    [STAThread]
    private static int Main(string[] args)
    {
        var onVirtual = args is ["--tablet-host", _, "--pairing-pipe", _, "--extended"];
        IPAddress? tabletHost = null;
        if (args.Length > 0 && ((!onVirtual && args is not ["--tablet-host", _, "--pairing-pipe", _]) ||
            !IPAddress.TryParse(args[1], out tabletHost) || !DisplayServer.IsLocal(tabletHost) ||
            IPAddress.IsLoopback(tabletHost)))
        {
            Console.Error.WriteLine("Run PenSmoke locally with no arguments; use tablet_smoke.py for tablet tests.");
            return 2;
        }

        using var pairingPipe = tabletHost is not null ? OpenPairingPipe(args[3]) : null;
        if (tabletHost is not null && pairingPipe is null)
            return 2;

        var target = WindowsMonitor.Connected().SingleOrDefault(monitor => onVirtual
            ? monitor.IsAmyuni && !monitor.IsPrimary : monitor.IsPrimary);
        if (target is null)
        {
            Console.Error.WriteLine("Expected Windows pen target monitor is not present.");
            return 1;
        }

        var app = new Application();
        var window = new Window
        {
            Title = "EkranKalem — kalem testi",
            Width = 420,
            Height = 280,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = (SystemParameters.PrimaryScreenWidth - 420) / 2,
            Top = (SystemParameters.PrimaryScreenHeight - 280) / 2,
            Content = new TextBlock { Text = "EkranKalem Windows Ink testi", Margin = new Thickness(24) },
        };
        var exit = 1;
        if (onVirtual)
        {
            window.SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                // Monitor bounds are physical pixels; query and position the HWND in the same DPI context.
                var previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
                if (previous == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                try
                {
                    if (!GetWindowRect(handle, out var bounds))
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                    const uint noSizeNoZOrderNoActivate = 0x1 | 0x4 | 0x10;
                    if (!SetWindowPos(handle, IntPtr.Zero,
                            target.Left + (target.Width - (bounds.Right - bounds.Left)) / 2,
                            target.Top + (target.Height - (bounds.Bottom - bounds.Top)) / 2,
                            0, 0, noSizeNoZOrderNoActivate))
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
                finally { SetThreadDpiAwarenessContext(previous); }
            };
        }
        window.ContentRendered += async (_, _) =>
        {
            try
            {
                if (tabletHost is null)
                {
                    await CheckPen(window);
                    Console.WriteLine("PASS: pen disabled by default, auth required, Windows receives pressure and lifts on disconnect");
                    await CheckPenRange(window);
                    Console.WriteLine("PASS: pen leaves and returns on the same WebSocket, even across an interrupted stroke");
                    await CheckPenBursts(window);
                    Console.WriteLine("PASS: back-to-back pen samples deliver three complete strokes on one connection");
                    await CheckOverlay(window);
                    Console.WriteLine("PASS: Windows Ink draws, erases and commits one straight line; Gez passes clicks through");
                }
                else
                {
                    await CheckTabletPen(window, tabletHost, target, pairingPipe!);
                    var output = onVirtual ? "on the separate virtual monitor" : "on the primary monitor";
                    Console.WriteLine($"PASS: three tablet stylus strokes arrived over Wi-Fi {output}");
                }
                exit = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally { window.Close(); }
        };
        app.Run(window);
        return exit;
    }

    private static AnonymousPipeClientStream? OpenPairingPipe(string handle)
    {
        try { return new AnonymousPipeClientStream(PipeDirection.Out, handle); }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The pen fixture needs an inherited pairing pipe from tablet_smoke.py.");
            return null;
        }
    }

    private static async Task CheckTabletPen(Window window, IPAddress address, WindowsMonitor target,
        AnonymousPipeClientStream pairingPipe)
    {
        const int expectedStrokes = 3;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(46));
        var handle = new WindowInteropHelper(window).Handle;
        var center = new Pixel(target.Left + target.Width / 2, target.Top + target.Height / 2);
        var (occupant, bounds) = InspectPhysicalTarget(handle, center);
        if (occupant != handle)
        {
            throw new InvalidOperationException($"The test window does not own the selected monitor center {center}. " +
                $"Display {target.DeviceName}, window bounds {bounds}, top window 0x{occupant:X}.");
        }

        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var strokes = new StrokeProgress();
        var pointerMessages = new HashSet<int>();
        HwndSource.FromHwnd(handle)!.AddHook((IntPtr _, int message, IntPtr wParam, IntPtr _, ref bool _) =>
        {
            if (message is not (WmPointerUpdate or WmPointerDown or WmPointerUp))
                return IntPtr.Zero;

            pointerMessages.Add(message);
            if (!WindowsPen.TryGetPointerPenPressure(GetPointerId(wParam), out var pressure))
                return IntPtr.Zero;

            strokes.Observe(message, downPressureMatches: pressure > 0, movePressureMatches: pressure > 0);
            if (strokes.Completed == expectedStrokes)
                complete.TrySetResult();
            return IntPtr.Zero;
        });

        await using var server = await DisplayServer.StartAsync(address, 0, allowPen: true, monitor: target);
        // Send the temporary bearer only on the inherited handle, never through console output.
        await using (var pairing = new StreamWriter(pairingPipe, Encoding.ASCII))
            await pairing.WriteLineAsync(server.PairingCode.AsMemory(), deadline.Token);

        try { await complete.Task.WaitAsync(deadline.Token); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            var received = string.Join(", ", pointerMessages.Select(message => $"0x{message:X4}"));
            var (currentWindow, _) = InspectPhysicalTarget(handle, center);
            throw new TimeoutException($"Received {strokes.Completed}/{expectedStrokes} tablet strokes on {target.DeviceName}; " +
                $"received [{received}], pressure down={strokes.Down}, pressure move={strokes.Moved}, " +
                $"fixture still owns center={currentWindow == handle}.");
        }
    }

    private static (nint Occupant, NativeRect Bounds) InspectPhysicalTarget(nint handle, Pixel point)
    {
        // WindowsMonitor uses physical coordinates; a WPF thread can see a DPI-scaled desktop.
        var previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        if (previous == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            if (!GetWindowRect(handle, out var bounds))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            return (WindowFromPoint(point), bounds);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    private static async Task CheckPen(Window window)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(14));
        using var viewer = AsSocket();
        await using (var disabled = await DisplayServer.StartAsync(IPAddress.Loopback, 0))
            await ExpectRejected(viewer, disabled.PairingCode, withToken: true, deadline.Token);

        using var anonymous = AsSocket();
        using var paired = AsSocket();
        await using var server = await DisplayServer.StartAsync(IPAddress.Loopback, 0, allowPen: true);
        await ExpectRejected(anonymous, server.PairingCode, withToken: false, deadline.Token);

        var handle = new WindowInteropHelper(window).Handle;
        var source = HwndSource.FromHwnd(handle)!;
        bool sawDown = false;
        var lifted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.AddHook((IntPtr _, int message, IntPtr wParam, IntPtr _, ref bool _) =>
        {
            if (message == WmPointerDown &&
                WindowsPen.TryGetPointerPenPressure(GetPointerId(wParam), out var pressure))
                sawDown = pressure == 600;
            if (message == WmPointerUp)
                lifted.TrySetResult();
            return IntPtr.Zero;
        });
        await Connect(paired, server.PairingCode, withToken: true, deadline.Token);
        var (width, height) = await ReadDisplaySizeAsync(paired, deadline.Token);

        var inside = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 2));
        var center = new Pixel((int)inside.X, (int)inside.Y);
        if (WindowFromPoint(center) != handle || center.X < 0 || center.Y < 0 || center.X >= width || center.Y >= height)
            throw new InvalidOperationException("The test window does not own the proposed pen destination.");
        await SendPen(paired, PenPhase.Down, Normalize(center.X, width), Normalize(center.Y, height),
            600, deadline.Token);
        while (!sawDown)
            await Task.Delay(20, deadline.Token);
        await paired.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", deadline.Token);
        await lifted.Task.WaitAsync(deadline.Token);
    }

    private static async Task CheckPenRange(Window window)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await DisplayServer.StartAsync(IPAddress.Loopback, 0, allowPen: true);
        using var paired = AsSocket();
        await Connect(paired, server.PairingCode, withToken: true, deadline.Token);

        var (width, height) = await ReadDisplaySizeAsync(paired, deadline.Token);

        var point = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 2));
        var center = new Pixel((int)point.X, (int)point.Y);
        var handle = new WindowInteropHelper(window).Handle;
        if (WindowFromPoint(center) != handle)
            throw new InvalidOperationException("The test window does not own the hover test destination.");

        var downCount = 0;
        var sawHover = false;
        var observed = new List<string>();
        var source = HwndSource.FromHwnd(handle)!;
        IntPtr Observe(IntPtr _, int code, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (code is WmPointerDown or WmPointerUpdate or WmPointerUp &&
                WindowsPen.TryGetPointerPenPressure(GetPointerId(wParam), out var pressure))
            {
                observed.Add($"{code:X}:{pressure}");
                if (code == WmPointerDown && pressure == 603)
                    downCount++;
                if (code == WmPointerUpdate && pressure == 0)
                    sawHover = true;
            }
            return IntPtr.Zero;
        }
        source.AddHook(Observe);
        try
        {
            var x = Normalize(center.X, width);
            var y = Normalize(center.Y, height);

            async Task Send(PenPhase phase, ushort pressure = 0)
            {
                await SendPen(paired, phase, x, y, pressure, deadline.Token);
                await Task.Delay(30, deadline.Token);
            }

            await Send(PenPhase.Hover);
            while (!sawHover)
                await Task.Delay(20, deadline.Token);
            await Send(PenPhase.Down, 603);
            while (downCount < 1)
                await Task.Delay(20, deadline.Token);
            await Send(PenPhase.Leave);
            // Android may deliver the end of the cancelled gesture after hover exit.
            await Send(PenPhase.Up);
            await Send(PenPhase.Hover);
            await Send(PenPhase.Down, 603);
            await Send(PenPhase.Up);
            while (downCount != 2)
                await Task.Delay(20, deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"Expected two pen contacts after hover exit; saw {downCount}: " +
                string.Join(",", observed));
        }
        finally { source.RemoveHook(Observe); }
    }

    private static async Task CheckPenBursts(Window window)
    {
        const int expectedStrokes = 3;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var handle = new WindowInteropHelper(window).Handle;
        var source = HwndSource.FromHwnd(handle)!;
        var inside = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 2));
        var origin = new Pixel((int)inside.X - 28, (int)inside.Y);
        if (WindowFromPoint(origin) != handle || WindowFromPoint(new Pixel(origin.X + 56, origin.Y)) != handle)
            throw new InvalidOperationException("The test does not own the burst input destination.");

        var strokes = new StrokeProgress();
        IntPtr Observe(IntPtr _, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message is not (WmPointerDown or WmPointerUp or WmPointerUpdate) ||
                !WindowsPen.TryGetPointerPenPressure(GetPointerId(wParam), out var pressure))
                return IntPtr.Zero;

            strokes.Observe(message, downPressureMatches: pressure == 520, movePressureMatches: pressure == 660);

            return IntPtr.Zero;
        }

        source.AddHook(Observe);
        try
        {
            await using var server = await DisplayServer.StartAsync(IPAddress.Loopback, 0, allowPen: true);
            using var paired = AsSocket();
            await Connect(paired, server.PairingCode, withToken: true, deadline.Token);
            var (width, height) = await ReadDisplaySizeAsync(paired, deadline.Token);
            var y = Normalize(origin.Y, height);
            Task Send(PenPhase phase, int offset, ushort pressure = 0) =>
                SendPen(paired, phase, Normalize(origin.X + offset, width), y, pressure, deadline.Token);

            for (int stroke = 1; stroke <= expectedStrokes; stroke++)
            {
                await Send(PenPhase.Hover, 0);
                await Send(PenPhase.Down, 0, 520);
                for (int offset = 1; offset <= 56; offset++)
                    await Send(PenPhase.Move, offset, 660);

                // Let Windows deliver at least one contact move before ending this stroke.
                await Task.Delay(40, deadline.Token);
                await Send(PenPhase.Up, 56);
                await Send(PenPhase.Leave, 56);
                while (strokes.Completed < stroke)
                    await Task.Delay(20, deadline.Token);
            }

            await paired.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"Only {strokes.Completed}/{expectedStrokes} complete strokes survived the pen bursts.");
        }
        finally { source.RemoveHook(Observe); }
    }

    private static async Task CheckOverlay(Window target)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var origin = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
        var point = new Pixel((int)origin.X, (int)origin.Y);
        var targetHandle = new WindowInteropHelper(target).Handle;
        if (WindowFromPoint(point) != targetHandle)
            throw new InvalidOperationException("The test window does not own the ink destination.");

        using var notes = new AnnotationSession();
        notes.Show();
        var overlay = Application.Current.Windows.Cast<Window>().Single(window => window.Content is InkCanvas);
        var toolbar = overlay.OwnedWindows.Cast<Window>().Single();
        var canvas = (InkCanvas)overlay.Content;
        ((ToggleButton)toolbar.FindName("PenTool")).IsChecked = true;
        var overlayHandle = new WindowInteropHelper(overlay).Handle;
        // WPF layout-idle and the compositor committing the layer are different events.
        using (var frame = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            try
            {
                while (WindowFromPoint(point) != overlayHandle)
                    await Task.Delay(20, frame.Token);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException($"Ink layer was not hit-testable after composition. " +
                    $"Mode: {canvas.EditingMode}; point: {point}; current: {WindowFromPoint(point):X}; ink: {overlayHandle:X}.");
            }
        }
        if (WindowFromPoint(point) != overlayHandle || WindowFromPoint(new Pixel(point.X + 40, point.Y)) != overlayHandle)
            throw new InvalidOperationException("The drawing layer does not receive pen input at the test coordinates.");

        await using var server = await DisplayServer.StartAsync(IPAddress.Loopback, 0, allowPen: true,
            setInkEraser: enabled => overlay.Dispatcher.Invoke(() => notes.SetRemotePenEraser(enabled)));
        using var paired = AsSocket();
        await Connect(paired, server.PairingCode, withToken: true, deadline.Token);
        var (width, height) = await ReadDisplaySizeAsync(paired, deadline.Token);
        if (point.X < 0 || point.Y < 0 || point.X + 40 >= width || point.Y >= height)
            throw new InvalidOperationException("The test points are not on the selected Windows display.");
        var y = Normalize(point.Y, height);

        async Task Send(PenPhase phase, int offset, ushort pressure, int verticalOffset = 0)
        {
            var sampleY = Normalize(point.Y + verticalOffset, height);
            await SendPen(paired, phase, Normalize(point.X + offset, width), sampleY, pressure, deadline.Token);
            await Task.Delay(30, deadline.Token);
        }

        await Send(PenPhase.Down, 0, 600);
        await Send(PenPhase.Move, 20, 650);
        await Send(PenPhase.Move, 40, 700);
        await Send(PenPhase.Up, 40, 0);
        while (canvas.Strokes.Count == 0)
            await Task.Delay(30, deadline.Token);

        async Task Erase(PenPhase phase, int offset, ushort pressure)
        {
            await SendPen(paired, phase, Normalize(point.X + offset, width), y, pressure, deadline.Token, erase: true);
            await Task.Delay(30, deadline.Token);
        }

        await Erase(PenPhase.Hover, 0, 0);
        await Erase(PenPhase.Down, 0, 600);
        await Erase(PenPhase.Move, 40, 650);
        await Erase(PenPhase.Up, 40, 0);
        using (var eraseWait = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            try
            {
                while (canvas.Strokes.Count != 0)
                    await Task.Delay(30, eraseWait.Token);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException($"Pen-button erase did not remove ink: " +
                    $"WPF mode={canvas.ActiveEditingMode}, strokes={canvas.Strokes.Count}.");
            }
        }
        ((Button)toolbar.FindName("UndoButton")).Command.Execute(null);
        if (canvas.Strokes.Count != 1)
            throw new InvalidOperationException("Undo after the pen-button eraser did not restore the stroke.");

        var original = canvas.Strokes[0];
        ((ToggleButton)toolbar.FindName("StraightLineTool")).IsChecked = true;
        ((ToggleButton)toolbar.FindName("VeryThickWidth")).IsChecked = true;
        if (WindowFromPoint(new Pixel(point.X + 20, point.Y + 22)) != overlayHandle)
            throw new InvalidOperationException("The test does not own the straight-line drag area.");

        var dragEvents = new List<string>();
        IntPtr ObserveDrag(IntPtr _, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message is WmPointerUpdate or WmPointerDown or WmPointerUp)
                dragEvents.Add($"0x{message:X}");
            return IntPtr.Zero;
        }
        var lineSource = HwndSource.FromHwnd(overlayHandle)!;
        lineSource.AddHook(ObserveDrag);
        StylusDownEventHandler routedDown = (_, args) => dragEvents.Add($"stylus-down:{args.Handled}/{args.StylusDevice.Inverted}");
        StylusEventHandler routedMove = (_, args) => dragEvents.Add($"stylus-move:{args.Handled}");
        canvas.AddHandler(Stylus.PreviewStylusDownEvent, routedDown, true);
        canvas.AddHandler(Stylus.PreviewStylusMoveEvent, routedMove, true);
        try
        {
            // Exercise a fresh approach after using the opposite pen tool.
            await Send(PenPhase.Leave, 40, 0);
            await Send(PenPhase.Hover, 0, 0);
            await Send(PenPhase.Down, 0, 600);
            await Send(PenPhase.Move, 20, 600, verticalOffset: 22);
            using var previewWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (canvas.Children.OfType<System.Windows.Shapes.Line>().SingleOrDefault() is not { } preview ||
                   preview.Y2 <= preview.Y1 + 5)
                await Task.Delay(20, previewWait.Token);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException($"No moving line preview; mode={canvas.EditingMode}, " +
                $"drafts={canvas.Children.Count}, strokes={canvas.Strokes.Count}, native events=[{string.Join(", ", dragEvents)}].");
        }
        finally
        {
            lineSource.RemoveHook(ObserveDrag);
            canvas.RemoveHandler(Stylus.PreviewStylusDownEvent, routedDown);
            canvas.RemoveHandler(Stylus.PreviewStylusMoveEvent, routedMove);
        }
        if (canvas.Strokes.Count != 1)
            throw new InvalidOperationException("A straight-line preview committed ink before lift.");

        // Windows reports the last in-contact coordinate in StylusUp.
        await Send(PenPhase.Move, 40, 600);
        await Send(PenPhase.Up, 40, 0);
        while (canvas.Strokes.Count < 2)
            await Task.Delay(20, deadline.Token);
        var line = canvas.Strokes[1];
        if (canvas.Strokes.Count != 2 || line.StylusPoints.Count != 2 ||
            Math.Abs(line.StylusPoints[1].Y - line.StylusPoints[0].Y) > 1 ||
            line.StylusPoints[1].X <= line.StylusPoints[0].X || line.DrawingAttributes.Width != 10 ||
            canvas.Children.OfType<System.Windows.Shapes.Line>().Any())
            throw new InvalidOperationException($"The drag did not commit exactly one straight, very thick stroke: " +
                $"strokes={canvas.Strokes.Count}, width={line.DrawingAttributes.Width}, drafts={canvas.Children.Count}, " +
                $"points=[{string.Join(", ", line.StylusPoints.Select(p => $"({p.X:0.##},{p.Y:0.##})"))}].");

        ((Button)toolbar.FindName("UndoButton")).Command.Execute(null);
        if (canvas.Strokes.Count != 1 || canvas.Strokes[0] != original)
            throw new InvalidOperationException("Straight-line undo did not keep the earlier ink.");

        ((ToggleButton)toolbar.FindName("BrowseTool")).IsChecked = true;
        await overlay.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (WindowFromPoint(point) != targetHandle || canvas.Strokes.Count != 1)
            throw new InvalidOperationException("Gez did not keep the line while exposing the underlying window.");

        await paired.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", deadline.Token);
    }

    private static ClientWebSocket AsSocket() => new();

    private static async Task<(int Width, int Height)> ReadDisplaySizeAsync(ClientWebSocket socket, CancellationToken limit)
    {
        var greeting = new byte[4];
        var message = await socket.ReceiveAsync(greeting.AsMemory(), limit);
        if (message.Count != greeting.Length || message.MessageType != WebSocketMessageType.Binary || !message.EndOfMessage)
            throw new InvalidOperationException("Expected a complete binary display-size message of four bytes.");

        var width = BinaryPrimitives.ReadUInt16BigEndian(greeting);
        var height = BinaryPrimitives.ReadUInt16BigEndian(greeting.AsSpan(2));
        if (width < 2 || height < 2)
            throw new InvalidOperationException($"Invalid pen display dimensions: {width} × {height}.");
        return (width, height);
    }

    private enum StrokeStage { Idle, Down, Moved }

    private sealed class StrokeProgress
    {
        private StrokeStage stage;

        public int Completed { get; private set; }
        public bool Down => stage is not StrokeStage.Idle;
        public bool Moved => stage is StrokeStage.Moved;

        public void Observe(int message, bool downPressureMatches, bool movePressureMatches)
        {
            if (message == WmPointerDown)
                stage = downPressureMatches ? StrokeStage.Down : StrokeStage.Idle;
            else if (message == WmPointerUpdate && stage is not StrokeStage.Idle && movePressureMatches)
                stage = StrokeStage.Moved;
            else if (message == WmPointerUp)
            {
                if (stage == StrokeStage.Moved)
                    Completed++;
                stage = StrokeStage.Idle;
            }
        }
    }

    private static uint GetPointerId(IntPtr wParam) => (uint)wParam.ToInt64() & 0xffff;

    private static Task SendPen(ClientWebSocket socket, PenPhase phase, ushort x, ushort y,
        ushort pressure, CancellationToken limit, bool erase = false)
    {
        var packet = new byte[8];
        packet[0] = 1;
        packet[1] = (byte)((byte)phase | (erase ? 0x80 : 0));
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), x);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), y);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), pressure);
        return socket.SendAsync(packet.AsMemory(), WebSocketMessageType.Binary, true, limit).AsTask();
    }

    private static ushort Normalize(int value, int span) => (ushort)Math.Round(value * (65535d / (span - 1)));

    private static async Task ExpectRejected(ClientWebSocket socket, string code, bool withToken, CancellationToken limit)
    {
        try { await Connect(socket, code, withToken, limit); }
        catch (WebSocketException) { return; }
        throw new InvalidOperationException("A disabled or unpaired socket was accepted.");
    }

    private static Task Connect(ClientWebSocket socket, string code, bool withToken, CancellationToken limit)
    {
        var fields = code.Split(':');
        var expected = Convert.FromHexString(fields[4]);
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && CryptographicOperations.FixedTimeEquals(certificate.GetCertHash(HashAlgorithmName.SHA256), expected);
        if (withToken)
            socket.Options.SetRequestHeader("Authorization", "Bearer " + fields[3]);
        return socket.ConnectAsync(new Uri($"wss://{fields[1]}:{fields[2]}/pen"), limit);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pixel(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Pixel pixel);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
