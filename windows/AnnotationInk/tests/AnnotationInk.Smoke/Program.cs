using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EkranKalem.Annotation;

internal static class Program
{
    private const int ExtendedStyle = -20;
    private const int ClickThrough = 0x20;
    private const int Layered = 0x80000;
    private const int NoActivate = 0x08000000;
    private const int CbtHook = 5;
    private const int CreatingWindow = 3;

    [STAThread]
    private static int Main(string[] args)
    {
        if (!Environment.UserInteractive)
        {
            Console.Error.WriteLine("STA smoke requires an interactive Windows desktop.");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        if (args is ["--manual"])
        {
            using var session = new AnnotationSession();
            app.ShutdownMode = ShutdownMode.OnLastWindowClose;
            session.Show();
            return app.Run();
        }

        try
        {
            (string Label, Action Test)[] checks =
            [
                ("Constructor and Dispose before Show leave the host's windows alone", ConstructorIsWindowless),
                ("STA Show creates two topmost HWNDs over the primary display", OpensPrimaryLayers),
                ("A physical desktop point selects its monitor for ink and toolbar", OpensSelectedMonitorLayers),
                ("IsOpen remains false while both HWNDs are being created", OpeningLifecycle),
                ("A toolbar Show failure closes both layers and the session", FailedOpening),
                ("Turkish tool controls switch input, black default, color, erase, undo and clear", LocalControls),
                ("Four labeled pen widths change future ink without disabling pressure", PenWidths),
                ("Eight named swatches select distinct future ink", InkPalette),
                ("Hiding ink preserves strokes and passes input through without hiding the rail", InkVisibility),
                ("Kapat closes both native handles without shutting down the host", CloseActionClosesBoth),
                ("Closing either window also disposes the session", NativeWindowClosure),
                ("A closing toolbar rejects remote changes before its owner closes", RejectRemoteEraserWhileClosing),
                ("Dispose from a worker closes both native handles", WorkerDisposal),
            ];

            int failures = 0;
            foreach ((string label, Action test) in checks)
            {
                try
                {
                    test();
                    Console.WriteLine($"PASS: {label}");
                }
                catch (Exception error)
                {
                    failures++;
                    Console.Error.WriteLine($"FAIL: {label}\n{error}");
                }
            }

            if (failures != 0)
                return 1;

            Console.WriteLine($"PASS: AnnotationInk STA smoke ({checks.Length} checks)");
            return 0;
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void ConstructorIsWindowless()
    {
        using var session = Task.Run(() => new AnnotationSession()).GetAwaiter().GetResult();
        Require(!session.IsOpen, "A new session reports open.");
        Require(WpfWindows().Length == 0, "Construction opened a window.");
        session.Dispose();
        session.Dispose();
        Require(!session.IsOpen, "A session disposed before Show reports open.");
        Throws<ObjectDisposedException>(session.Show);
        Require(WpfWindows().Length == 0, "Disposing before Show opened a window.");
    }

    private static void OpensPrimaryLayers()
    {
        using var session = new AnnotationSession();
        Throws<InvalidOperationException>(() => Task.Run(session.Show).GetAwaiter().GetResult());
        Require(!session.IsOpen, "A Show rejected off the UI thread reports open.");
        session.Show();
        session.Show();
        Require(session.IsOpen, "Show returned without opening the session.");
        Throws<InvalidOperationException>(() => Task.Run(session.Show).GetAwaiter().GetResult());

        (Window ink, Window toolbar, InkCanvas canvas) = Layers();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Require(ink.IsLoaded && toolbar.IsLoaded, "The WPF layers did not finish loading.");
        Require(ink.IsVisible && toolbar.IsVisible && ink.Topmost && toolbar.Topmost, "Layers are not topmost.");
        Require(toolbar.Owner == ink, "The toolbar is not stacked above its ink window.");
        Require(toolbar.ActualWidth < 130 && toolbar.ActualHeight > toolbar.ActualWidth, "The toolbar is not a rail.");
        Require(GetWindowRect(Handle(ink), out NativeRect bounds), "Ink HWND has no bounds.");
        Require(bounds.Left == 0 && bounds.Top == 0 && bounds.Right == GetSystemMetrics(0) &&
                bounds.Bottom == GetSystemMetrics(1), "Ink HWND does not cover the primary display.");
        Require(canvas.EditingMode == InkCanvasEditingMode.None && !canvas.IsHitTestVisible, "Show is not in Gez.");
        Require(HasFlags(ink, Layered | ClickThrough | NoActivate), "Ink HWND does not start layered and click-through.");
        Require(!HasFlags(toolbar, ClickThrough), "The toolbar must remain interactive in Gez.");
    }

    private static void OpensSelectedMonitorLayers()
    {
        var monitors = new List<(NativeRect Screen, NativeRect Work)>();
        MonitorEnumeration callback = (nint monitor, nint deviceContext, ref NativeRect bounds, nint data) =>
        {
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            Require(GetMonitorInfo(monitor, ref info), "Could not read monitor geometry.");
            monitors.Add((info.Screen, info.Work));
            return true;
        };
        Require(EnumDisplayMonitors(0, 0, callback, 0), "Could not enumerate displays.");
        Require(monitors.Count > 0, "No display found.");

        foreach ((NativeRect screen, NativeRect work) in monitors)
        {
            int x = screen.Left + (screen.Right - screen.Left) / 2;
            int y = screen.Top + (screen.Bottom - screen.Top) / 2;
            using var session = new AnnotationSession(x, y);
            Require(WpfWindows().Length == 0, "Selecting a display opened windows before Show.");
            session.Show();
            (Window ink, Window toolbar, InkCanvas canvas) = Layers();
            Require(GetWindowRect(Handle(ink), out NativeRect inkBounds), "Ink HWND has no bounds.");
            Require(inkBounds.Left == screen.Left && inkBounds.Top == screen.Top &&
                    inkBounds.Right == screen.Right && inkBounds.Bottom == screen.Bottom,
                $"Ink HWND missed the selected physical monitor at ({x}, {y}).");
            Require(GetWindowRect(Handle(toolbar), out NativeRect toolbarBounds), "Toolbar HWND has no bounds.");
            Require(toolbarBounds.Left >= work.Left && toolbarBounds.Top >= work.Top &&
                    toolbarBounds.Right <= work.Right && toolbarBounds.Bottom <= work.Bottom,
                $"Toolbar escaped the selected monitor's work area at ({x}, {y}).");
            Require(canvas.EditingMode == InkCanvasEditingMode.None && !canvas.IsHitTestVisible &&
                    HasFlags(ink, Layered | ClickThrough | NoActivate), "Monitor selection changed the default Gez mode.");
        }
    }

    private static void OpeningLifecycle()
    {
        using var session = new AnnotationSession();
        bool sawInkCreation = false;
        bool sawToolbarCreation = false;
        bool openedEarly = false;

        ObserveWindowCreation(() =>
        {
            int windowCount = WpfWindows().Length;
            sawInkCreation |= windowCount == 1;
            sawToolbarCreation |= windowCount == 2;
            openedEarly |= session.IsOpen;
        }, session.Show);

        Require(sawInkCreation && sawToolbarCreation, "The hook did not observe creation of both layers.");
        Require(!openedEarly, "IsOpen became true while a layer's Show was still in progress.");
        Require(session.IsOpen, "IsOpen did not become true after both Show calls.");
    }

    private static void FailedOpening()
    {
        using var session = new AnnotationSession();
        var failure = new InvalidOperationException("Injected toolbar Show failure.");
        Window? toolbar = null;
        nint inkHandle = 0;
        nint toolbarHandle = 0;

        ObserveWindowCreation(() =>
        {
            if (toolbar is not null || WpfWindows().SingleOrDefault(window => window.Owner is not null) is not { } layer)
                return;

            toolbar = layer;
            layer.SourceInitialized += (_, _) =>
            {
                inkHandle = Handle(layer.Owner);
                toolbarHandle = Handle(layer);
                throw failure;
            };
        }, () =>
        {
            try
            {
                session.Show();
                throw new InvalidOperationException("The injected Show failure was not raised.");
            }
            catch (InvalidOperationException error) when (ReferenceEquals(error, failure))
            {
            }
        });

        Require(inkHandle != 0 && toolbarHandle != 0, "The failure did not occur during toolbar Show.");
        Require(!session.IsOpen, "A failed Show left the session open.");
        CheckClosed(inkHandle, toolbarHandle);
        Throws<ObjectDisposedException>(session.Show);
    }

    private static void LocalControls()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window ink, Window toolbar, InkCanvas canvas) = Layers();

        Require(!Control<Button>(toolbar, "Geri al").IsEnabled, "Empty history can be undone.");
        Require(!Control<Button>(toolbar, "Temizle").IsEnabled, "An empty canvas can be cleared.");
        Require(Control<RadioButton>(toolbar, "Renk: Siyah").IsChecked == true, "Black is not selected on Show.");
        Require(canvas.DefaultDrawingAttributes.Color == Color.FromRgb(17, 17, 17), "The ink does not start black.");

        Choose(toolbar, "Kalem");
        Require(canvas.EditingMode == InkCanvasEditingMode.Ink && !canvas.DefaultDrawingAttributes.IsHighlighter,
            "Kalem does not draw normal ink.");
        Require(canvas.IsHitTestVisible && canvas.Background is SolidColorBrush { Color.A: > 0 },
            "The drawing layer is not hit-testable on blank pixels.");
        Require(HasFlags(ink, Layered | NoActivate) && !HasFlags(ink, ClickThrough), "Drawing is still click-through.");
        Color penColor = canvas.DefaultDrawingAttributes.Color;
        Require(penColor == Color.FromRgb(17, 17, 17), "Default ink must be dark on white video pages.");
        Stroke pen = AddStroke(canvas, 36);

        Choose(toolbar, "Renk: Sarı");
        Choose(toolbar, "Fosforlu kalem");
        Require(canvas.EditingMode == InkCanvasEditingMode.Ink && canvas.DefaultDrawingAttributes.IsHighlighter,
            "Fosforlu kalem does not use WPF highlighter ink.");
        Require(canvas.DefaultDrawingAttributes.Width > pen.DrawingAttributes.Width, "The highlighter is not wider.");
        Require(canvas.DefaultDrawingAttributes.Color != penColor && pen.DrawingAttributes.Color == penColor,
            "Color selection did not affect only future ink.");
        Stroke highlight = AddStroke(canvas, 58);

        Choose(toolbar, "Gez");
        Require(canvas.EditingMode == InkCanvasEditingMode.None && !canvas.IsHitTestVisible, "Gez still intercepts ink.");
        Require(HasFlags(ink, Layered | ClickThrough) && !HasFlags(toolbar, ClickThrough), "Gez has wrong HWND flags.");
        Require(canvas.Strokes.SequenceEqual([pen, highlight]), "Gez removed existing ink.");

        Choose(toolbar, "Silgi");
        Require(canvas.EditingMode == InkCanvasEditingMode.EraseByStroke && !HasFlags(ink, ClickThrough),
            "Silgi does not enable WPF whole-stroke erasing.");
        canvas.Strokes.Remove(pen);
        InvokeCommand(toolbar, "Geri al");
        Require(canvas.Strokes.SequenceEqual([pen, highlight]), "Undo did not restore the original stroke order.");

        InvokeCommand(toolbar, "Temizle");
        Require(canvas.Strokes.Count == 0 && !Control<Button>(toolbar, "Temizle").IsEnabled, "Clear left ink behind.");
        InvokeCommand(toolbar, "Geri al");
        Require(canvas.Strokes.SequenceEqual([pen, highlight]), "Clear could not be undone as one action.");
        InvokeCommand(toolbar, "Geri al");
        Require(canvas.Strokes.SequenceEqual([pen]), "Undo did not remove the last stroke.");
        InvokeCommand(toolbar, "Geri al");
        Require(canvas.Strokes.Count == 0 && !Control<Button>(toolbar, "Geri al").IsEnabled, "Undo history did not end.");
    }

    private static void PenWidths()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window _, Window toolbar, InkCanvas canvas) = Layers();
        (string Label, double Width)[] widths = [("İnce", 2), ("Orta", 3), ("Kalın", 6), ("Çok kalın", 10)];
        RadioButton[] choices = widths.Select(width => Control<RadioButton>(toolbar, $"Kalınlık: {width.Label}"))
            .ToArray();

        Require(choices[1].IsChecked == true, "Orta is not the default width.");
        Choose(toolbar, "Kalem");
        Stroke original = AddStroke(canvas, 36);
        Require(original.DrawingAttributes.Width == 3 && original.DrawingAttributes.Height == 3,
            "The default pen tip is not medium.");

        for (int i = 0; i < widths.Length; i++)
        {
            RadioButton choice = choices[i];
            (string label, double width) = widths[i];
            Require(choice.Content is string text && text == label, $"The {label} width has no visible label.");
            choice.IsChecked = true;
            Require(choices.Single(button => button.IsChecked == true) == choice, $"The {label} width is not selected.");
            DrawingAttributes tip = AddStroke(canvas, 58).DrawingAttributes;
            Require(tip.Width == width && tip.Height == width, $"The {label} width was not applied to new ink.");
            Require(!tip.IgnorePressure, $"The {label} preset disabled pressure.");
        }

        Choose(toolbar, "Fosforlu kalem");
        choices[0].IsChecked = true;
        Require(canvas.DefaultDrawingAttributes is { IsHighlighter: true, Width: 16, Height: 8 },
            "A pen width changed the highlighter tip.");
        Choose(toolbar, "Kalem");
        Require(canvas.DefaultDrawingAttributes.Width == 2, "The width did not persist when returning to Kalem.");
        Require(original.DrawingAttributes.Width == 3, "A width change resized an existing stroke.");
    }

    private static void InkPalette()
    {
        using var session = new AnnotationSession();
        session.Show();
        (_, Window toolbar, InkCanvas canvas) = Layers();
        Choose(toolbar, "Kalem");
        Stroke original = AddStroke(canvas, 35);
        var colors = new HashSet<Color>();
        foreach (string name in new[] { "Siyah", "Mavi", "Sarı", "Kırık beyaz", "Kırmızı", "Yeşil", "Turuncu", "Mor" })
        {
            var swatch = Control<RadioButton>(toolbar, $"Renk: {name}");
            swatch.IsChecked = true;
            Require(swatch.Content is SolidColorBrush brush && canvas.DefaultDrawingAttributes.Color == brush.Color,
                $"{name} did not change the next stroke.");
            Require(colors.Add(canvas.DefaultDrawingAttributes.Color), $"{name} duplicates another color.");
        }
        Require(original.DrawingAttributes.Color == Color.FromRgb(17, 17, 17), "Palette changed existing ink.");
    }

    private static void InkVisibility()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window ink, Window toolbar, InkCanvas canvas) = Layers();
        Choose(toolbar, "Kalem");
        Stroke pen = AddStroke(canvas, 36);

        InvokeCommand(toolbar, "Çizimleri gizle");
        Require(!canvas.IsVisible && ink.IsVisible && toolbar.IsVisible && toolbar.Owner == ink && session.IsOpen,
            "Hiding strokes did not leave both owned layers live with only the rail visible.");
        Require(canvas.EditingMode == InkCanvasEditingMode.None && canvas.EditingModeInverted == InkCanvasEditingMode.None &&
                !canvas.IsHitTestVisible, "Hidden ink still takes pen input.");
        Require(HasFlags(ink, Layered | NoActivate | ClickThrough) && !HasFlags(toolbar, ClickThrough),
            "Hidden ink must pass clicks through while the rail stays interactive.");
        Require(canvas.Strokes.SequenceEqual([pen]), "Hiding ink removed a stroke.");
        Require(Control<RadioButton>(toolbar, "Kalem").IsChecked == true, "Hiding ink deselected the pen.");

        Choose(toolbar, "Silgi");
        Require(HasFlags(ink, ClickThrough) && !canvas.IsHitTestVisible, "A hidden tool switch intercepted input.");
        Choose(toolbar, "Kalem");
        InvokeCommand(toolbar, "Çizimleri göster");
        Require(canvas.IsVisible && canvas.IsHitTestVisible && canvas.EditingMode == InkCanvasEditingMode.Ink &&
                !HasFlags(ink, ClickThrough), "Showing ink did not restore the visible pen layer.");
        Require(canvas.Strokes.SequenceEqual([pen]), "Showing ink did not restore the original stroke.");

        Choose(toolbar, "Gez");
        InvokeCommand(toolbar, "Çizimleri gizle");
        InvokeCommand(toolbar, "Çizimleri göster");
        Require(canvas.IsVisible && HasFlags(ink, ClickThrough), "Showing ink in Gez took clicks from the host.");
        InvokeCommand(toolbar, "Geri al");
        Require(canvas.Strokes.Count == 0 && !Control<Button>(toolbar, "Geri al").IsEnabled,
            "A visibility toggle added an undo step.");
    }

    private static void CloseActionClosesBoth()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window ink, Window toolbar, _) = Layers();
        nint inkHandle = Handle(ink);
        nint toolbarHandle = Handle(toolbar);
        InvokeCommand(toolbar, "Kapat");
        Require(!session.IsOpen, "Kapat left the session open.");
        CheckClosed(inkHandle, toolbarHandle);
        Throws<ObjectDisposedException>(session.Show);
    }

    private static void NativeWindowClosure()
    {
        foreach (bool closeToolbar in new[] { false, true })
        {
            using var session = new AnnotationSession();
            session.Show();
            (Window ink, Window toolbar, _) = Layers();
            nint inkHandle = Handle(ink);
            nint toolbarHandle = Handle(toolbar);
            (closeToolbar ? toolbar : ink).Close();
            Require(!session.IsOpen, "IsOpen stayed true after one window closed.");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            CheckClosed(inkHandle, toolbarHandle);
            Throws<ObjectDisposedException>(session.Show);
        }
    }

    private static void RejectRemoteEraserWhileClosing()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window ink, Window toolbar, InkCanvas canvas) = Layers();
        nint inkHandle = Handle(ink);
        nint toolbarHandle = Handle(toolbar);
        Choose(toolbar, "Kalem");
        InkCanvasEditingMode? modeBeforeOwnerClosed = null;
        toolbar.Closed += (_, _) =>
        {
            if (IsWindow(inkHandle))
            {
                session.SetRemotePenEraser(true);
                modeBeforeOwnerClosed = canvas.EditingMode;
            }
        };
        toolbar.Close();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        CheckClosed(inkHandle, toolbarHandle);
        Require(modeBeforeOwnerClosed == InkCanvasEditingMode.Ink, "Remote eraser changed ink while the session was closing.");
    }

    private static void WorkerDisposal()
    {
        using var session = new AnnotationSession();
        session.Show();
        (Window ink, Window toolbar, _) = Layers();
        nint inkHandle = Handle(ink);
        nint toolbarHandle = Handle(toolbar);
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        Task disposal = Task.Run(session.Dispose);
        _ = disposal.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        disposal.GetAwaiter().GetResult();
        session.Dispose();
        Require(!session.IsOpen, "Worker Dispose left the session open.");
        CheckClosed(inkHandle, toolbarHandle);
    }

    private static void CheckClosed(nint ink, nint toolbar)
    {
        Require(WpfWindows().Length == 0 && !IsWindow(ink) && !IsWindow(toolbar), "An overlay HWND leaked.");
        Require(!Dispatcher.CurrentDispatcher.HasShutdownStarted, "The library shut down its host.");
    }

    private static Window[] WpfWindows() => Application.Current.Windows.Cast<Window>().ToArray();

    private static (Window Ink, Window Toolbar, InkCanvas Canvas) Layers()
    {
        Window[] windows = WpfWindows();
        Require(windows.Length == 2, $"Expected two WPF windows, found {windows.Length}.");
        Window ink = windows.Single(window => window.Content is InkCanvas);
        return (ink, windows.Single(window => window != ink), (InkCanvas)ink.Content);
    }

    private static Stroke AddStroke(InkCanvas canvas, int top)
    {
        var points = new StylusPointCollection([new StylusPoint(40, top), new StylusPoint(160, top + 10)]);
        var stroke = new Stroke(points, canvas.DefaultDrawingAttributes.Clone());
        canvas.Strokes.Add(stroke);
        return stroke;
    }

    private static void Choose(Window toolbar, string label) => Control<RadioButton>(toolbar, label).IsChecked = true;

    private static void InvokeCommand(Window toolbar, string label)
    {
        Button button = Control<Button>(toolbar, label);
        Require(button.IsEnabled && button.Command?.CanExecute(button.CommandParameter) == true, $"{label} is disabled.");
        button.Command!.Execute(button.CommandParameter);
    }

    private static T Control<T>(Window toolbar, string label) where T : ButtonBase
    {
        T control = Descendants(toolbar).OfType<T>().SingleOrDefault(control => AutomationProperties.GetName(control) == label)
            ?? throw new InvalidOperationException($"Missing {label} control.");
        Require(control.ToolTip is string text && !string.IsNullOrWhiteSpace(text), $"{label} has no tooltip.");
        return control;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (DependencyObject descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void ObserveWindowCreation(Action observe, Action show)
    {
        // A thread-local CBT hook observes HWND creation synchronously inside Show without injecting input.
        HookProcedure callback = (code, window, details) =>
        {
            if (code == CreatingWindow)
                observe();
            return CallNextHookEx(0, code, window, details);
        };
        nint hook = SetWindowsHookEx(CbtHook, callback, 0, GetCurrentThreadId());
        Require(hook != 0, $"Could not observe HWND creation: {Marshal.GetLastPInvokeError()}.");
        try
        {
            show();
        }
        finally
        {
            _ = UnhookWindowsHookEx(hook);
            GC.KeepAlive(callback);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    private static bool HasFlags(Window window, int flags) => (GetWindowLong(Handle(window), ExtendedStyle) & flags) == flags;

    private delegate nint HookProcedure(int code, nint window, nint details);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetWindowsHookEx(int id, HookProcedure callback, nint module, uint thread);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint CallNextHookEx(nint hook, int code, nint window, nint details);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        internal uint Size;
        internal NativeRect Screen;
        internal NativeRect Work;
        internal uint Flags;
    }

    private delegate bool MonitorEnumeration(nint monitor, nint deviceContext, ref NativeRect bounds, nint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint deviceContext, nint clip, MonitorEnumeration callback, nint data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect bounds);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint window);
}
