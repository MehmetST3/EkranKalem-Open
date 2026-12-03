using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EkranKalem.Streaming;

public sealed record WindowsMonitor
{
    private WindowsMonitor(IntPtr handle, MonitorInfo info, VirtualDriver driver)
    {
        Handle = handle;
        Left = info.Bounds.Left;
        Top = info.Bounds.Top;
        Width = info.Bounds.Right - info.Bounds.Left;
        Height = info.Bounds.Bottom - info.Bounds.Top;
        IsPrimary = (info.Flags & 1) != 0;
        DeviceName = info.DeviceName;
        Driver = driver;
    }

    internal IntPtr Handle { get; }
    public int Left { get; }
    public int Top { get; }
    public int Width { get; }
    public int Height { get; }
    public bool IsPrimary { get; }
    private VirtualDriver Driver { get; }
    public bool IsVirtual => Driver != VirtualDriver.None;
    public bool IsAmyuni => Driver == VirtualDriver.Amyuni;
    public string DeviceName { get; }
    public string Label
    {
        get
        {
            var name = DeviceName.Replace(@"\\.\DISPLAY", "Ekran ");
            if (IsVirtual)
                name = $"Sanal ekran ({name})";
            else if (IsPrimary)
                name = "Ana ekran";
            return $"{name} · {Width} × {Height}";
        }
    }

    public static IReadOnlyList<WindowsMonitor> Connected()
    {
        if (!OperatingSystem.IsWindows())
            return [];

        // Use physical desktop coordinates on mixed-DPI monitor layouts, even in the CLI host.
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // PER_MONITOR_AWARE_V2
        try
        {
            var virtualOutputs = FindVirtualOutputs();
            var monitors = new List<WindowsMonitor>();
            var success = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                    monitors.Add(new WindowsMonitor(monitor, info, virtualOutputs.GetValueOrDefault(info.DeviceName)));
                return true;
            }, IntPtr.Zero);
            if (!success)
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            return monitors.OrderByDescending(monitor => monitor.IsPrimary)
                .ThenBy(monitor => monitor.DeviceName, StringComparer.Ordinal).ToArray();
        }
        finally
        {
            if (previous != IntPtr.Zero)
                SetThreadDpiAwarenessContext(previous);
        }
    }

    private enum VirtualDriver { None, Mtt, Amyuni }

    private static Dictionary<string, VirtualDriver> FindVirtualOutputs()
    {
        // DISPLAY numbers can change. Match the supported IddCx adapter's Windows metadata instead.
        var outputs = new Dictionary<string, VirtualDriver>(StringComparer.OrdinalIgnoreCase);
        for (uint index = 0; ; index++)
        {
            var adapter = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevicesW(null, index, ref adapter, 0))
                return outputs;

            if (adapter.Description.Equals("USB Mobile Monitor Virtual Display", StringComparison.OrdinalIgnoreCase))
                outputs[adapter.Name] = VirtualDriver.Amyuni;
            else if (adapter.DeviceId.StartsWith(@"ROOT\MTTVDD", StringComparison.OrdinalIgnoreCase) ||
                adapter.Description.Contains("MttVDD", StringComparison.OrdinalIgnoreCase) ||
                adapter.Description.Contains("Virtual Display Driver by MTT", StringComparison.OrdinalIgnoreCase))
                outputs[adapter.Name] = VirtualDriver.Mtt;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rectangle Bounds, WorkArea;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rectangle, IntPtr state);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? name, uint index, ref DisplayDevice device, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
