using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EkranKalem.Annotation;

internal readonly record struct MonitorGeometry(MonitorGeometry.PhysicalRect Bounds, MonitorGeometry.PhysicalRect WorkArea)
{
    private const uint MonitorDefaultToNull = 0;

    internal static MonitorGeometry FromPoint(int screenX, int screenY)
    {
        nint monitor = MonitorFromPoint(new PhysicalPoint(screenX, screenY), MonitorDefaultToNull);
        if (monitor == 0)
            throw new ArgumentOutOfRangeException(nameof(screenX), "Belirtilen piksel bir monitörde değil.");

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Monitör sınırları okunamadı.");

        return new MonitorGeometry(info.Bounds, info.WorkArea);
    }

    internal void Cover(Window window) => InkWindowStyle.SetBounds(new WindowInteropHelper(window).Handle,
        Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height);

    internal void PlaceToolbar(Window window, bool startAtTopRight, double inset, double horizontalStep = 0,
        double verticalStep = 0)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out PhysicalRect current))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Araç çubuğunun sınırları okunamadı.");

        double scale = GetDpiForWindow(handle) / 96.0;
        int physicalInset = (int)Math.Round(inset * scale);
        int left = startAtTopRight ? WorkArea.Right - current.Width - physicalInset
            : current.Left + (int)Math.Round(horizontalStep * scale);
        int top = startAtTopRight ? WorkArea.Top + physicalInset
            : current.Top + (int)Math.Round(verticalStep * scale);
        left = Math.Clamp(left, WorkArea.Left, Math.Max(WorkArea.Left, WorkArea.Right - current.Width));
        top = Math.Clamp(top, WorkArea.Top, Math.Max(WorkArea.Top, WorkArea.Bottom - current.Height));
        InkWindowStyle.SetBounds(handle, left, top, current.Width, current.Height);
    }

    internal double WorkHeightInDips(Window window) =>
        WorkArea.Height * 96.0 / GetDpiForWindow(new WindowInteropHelper(window).Handle);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PhysicalPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PhysicalRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;

        internal readonly int Width => Right - Left;
        internal readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal uint Size;
        internal PhysicalRect Bounds;
        internal PhysicalRect WorkArea;
        internal uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromPoint(PhysicalPoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out PhysicalRect bounds);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint window);
}
