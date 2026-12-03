using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static EkranKalem.Streaming.SyntheticPointer;

namespace EkranKalem.Streaming;

internal enum PenPhase : byte { Hover = 1, Down = 2, Move = 3, Up = 4, Leave = 5 }

internal sealed class WindowsPen : IDisposable
{
    private enum State { Outside, Hovering, Contact }

    private const uint PenPointer = 3;
    private const uint FeedbackNone = 3;
    private const uint PressureAvailable = 1;
    private const uint EraserFlags = 0x2 | 0x4; // PEN_FLAG_INVERTED | PEN_FLAG_ERASER
    private const int VirtualScreenX = 76;
    private const int VirtualScreenY = 77;
    private readonly int _originX;
    private readonly int _originY;
    private IntPtr _device;
    private Pixel _last;
    private State _state;
    private bool _erasing;
    private long _lastInjection;

    public WindowsPen(WindowsMonitor monitor)
    {
        Width = checked((ushort)monitor.Width);
        Height = checked((ushort)monitor.Height);
        (_originX, _originY) = GetMonitorOrigin(monitor);

        if (Width == 0 || Height == 0)
            throw new Win32Exception("Kalemin eşleneceği Windows ekranı bulunamadı.");

        _device = CreateSyntheticPointerDevice(PenPointer, 1, FeedbackNone);
        if (_device == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public ushort Width { get; }
    public ushort Height { get; }

    internal static (int X, int Y) GetMonitorOrigin(WindowsMonitor monitor)
    {
        // Synthetic pointer coordinates are relative to the virtual desktop, not the primary monitor.
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // PER_MONITOR_AWARE_V2
        try { return (monitor.Left - GetSystemMetrics(VirtualScreenX), monitor.Top - GetSystemMetrics(VirtualScreenY)); }
        finally
        {
            if (previous != IntPtr.Zero)
                SetThreadDpiAwarenessContext(previous);
        }
    }

    internal static bool TryGetPointerPenPressure(uint pointerId, out uint pressure)
    {
        var found = GetPointerPenInfo(pointerId, out var info);
        pressure = found ? info.Pressure : 0;
        return found;
    }

    public void Apply(PenPhase phase, ushort x, ushort y, ushort pressure, bool erase = false)
    {
        if (phase == PenPhase.Leave)
        {
            Lift();
            return;
        }

        var position = new Pixel(Scale(x, Width) + _originX, Scale(y, Height) + _originY);
        if (_state == State.Hovering && erase != _erasing)
            Lift();

        switch (phase)
        {
            case PenPhase.Hover when _state != State.Contact:
                _erasing = erase;
                Send(position, InRange | Update, 0);
                _state = State.Hovering;
                break;
            case PenPhase.Down:
                if (_state == State.Contact)
                    Lift();
                _erasing = erase;
                Send(position, InRange | InContact | Down, pressure);
                _state = State.Contact;
                break;
            case PenPhase.Move when _state == State.Contact:
                Send(position, InRange | InContact | Update, pressure);
                break;
            case PenPhase.Up when _state == State.Contact:
                Send(position, InRange | Up, 0);
                _state = State.Hovering;
                break;
            default:
                // An up or move may follow an Android cancellation. Ignore it until the next down.
                return;
        }

        _last = position;
    }

    public void Lift()
    {
        if (_state == State.Contact)
        {
            Send(_last, InRange | Up, 0);
            _state = State.Hovering;
        }

        if (_state == State.Hovering)
        {
            Send(_last, Update, 0);
            _state = State.Outside;
        }
    }

    public void Dispose()
    {
        if (_device == IntPtr.Zero)
            return;

        try { Lift(); }
        catch (Win32Exception) { /* OS disposal still removes the device and cancels its active pointer. */ }
        finally
        {
            DestroySyntheticPointerDevice(_device);
            _device = IntPtr.Zero;
        }
    }

    private void Send(Pixel position, uint flags, ushort pressure)
    {
        var info = new PointerTypeInfo
        {
            Type = PenPointer,
            Value = new PointerUnion
            {
                Pen = new PenInfo
                {
                    Info = new PointerInfo { Type = PenPointer, Id = 1, Flags = flags, Position = position },
                    Flags = _erasing ? EraserFlags : 0,
                    Mask = (flags & InContact) == 0 ? 0 : PressureAvailable,
                    Pressure = pressure,
                },
            },
        };
        WaitForFrame(_lastInjection);
        if (!InjectSyntheticPointerInput(_device, in info, 1))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        _lastInjection = Stopwatch.GetTimestamp();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Pixel(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerInfo
    {
        public uint Type, Id, FrameId, Flags;
        public IntPtr Source, Target;
        public Pixel Position, PositionHimetric, RawPosition, RawHimetric;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public uint ButtonChange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PenInfo
    {
        public PointerInfo Info;
        public uint Flags, Mask, Pressure, Rotation;
        public int TiltX, TiltY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TouchInfo
    {
        public PointerInfo Info;
        public uint Flags, Mask;
        public Pixel ContactTopLeft, ContactBottomRight, RawTopLeft, RawBottomRight;
        public uint Orientation, Pressure;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct PointerUnion
    {
        [FieldOffset(0)] public PenInfo Pen;
        [FieldOffset(0)] public TouchInfo Touch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerTypeInfo
    {
        public uint Type;
        public PointerUnion Value;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr CreateSyntheticPointerDevice(uint pointerType, uint count, uint feedbackMode);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(IntPtr device, in PointerTypeInfo pointer, uint count);

    [DllImport("user32.dll")]
    internal static extern void DestroySyntheticPointerDevice(IntPtr device);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerPenInfo(uint pointerId, out PenInfo info);
}
