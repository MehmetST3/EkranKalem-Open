using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EkranKalem.Streaming;

public readonly record struct WindowsDisplayMode(int Width, int Height, int Hertz);

public static class WindowsDisplayModes
{
    public const int HighFrameRate = 120;
    private const int CurrentSettings = -1;
    private const uint ChangeTest = 0x2;
    private const uint UpdateRegistry = 0x1;
    private const uint WidthField = 0x80000;
    private const uint HeightField = 0x100000;
    private const uint FrequencyField = 0x400000;

    public static WindowsDisplayMode Current(WindowsMonitor monitor)
    {
        var mode = Read(monitor.DeviceName, CurrentSettings) ??
            throw new Win32Exception("Windows ekran modu okunamadı.");
        return ToMode(mode);
    }

    public static int CurrentHertz(WindowsMonitor monitor) =>
        Read(monitor.DeviceName, CurrentSettings) is { } mode && mode.Frequency > 1
            ? (int)mode.Frequency : 0;

    public static IReadOnlyList<WindowsDisplayMode> Available(WindowsMonitor monitor) =>
        Enumerate(monitor.DeviceName).Select(ToMode).Distinct().ToArray();

    public static bool FitAmyuniTablet(WindowsMonitor monitor)
    {
        if (!monitor.IsAmyuni || monitor.IsPrimary)
            throw new InvalidOperationException("Yalnızca ayrı Amyuni sanal ekranının modu değiştirilebilir.");

        const int width = 2560;
        const int height = 1600;
        var available = Enumerate(monitor.DeviceName).Where(mode => mode.Width == width && mode.Height == height)
            .OrderByDescending(mode => mode.Frequency).ToArray();
        if (available.Length == 0)
            return false;

        var current = Current(monitor);
        var desired = available[0];
        if (current == ToMode(desired))
            return true;

        desired.Fields = WidthField | HeightField | FrequencyField;
        var test = ChangeDisplaySettingsExW(monitor.DeviceName, in desired, IntPtr.Zero, ChangeTest, IntPtr.Zero);
        if (test != 0)
            throw new InvalidOperationException($"Sanal ekran {width} × {height} modunu kabul etmedi ({test}).");

        var change = ChangeDisplaySettingsExW(monitor.DeviceName, in desired, IntPtr.Zero, UpdateRegistry, IntPtr.Zero);
        if (change != 0)
            throw new InvalidOperationException($"Sanal ekran modu uygulanamadı ({change}).");
        return true;
    }

    private static IEnumerable<DeviceMode> Enumerate(string name)
    {
        for (var index = 0; Read(name, index) is { } mode; index++)
            yield return mode;
    }

    private static DeviceMode? Read(string name, int index)
    {
        var mode = new DeviceMode { Size = (ushort)Marshal.SizeOf<DeviceMode>() };
        return EnumDisplaySettingsW(name, index, ref mode) ? mode : null;
    }

    private static WindowsDisplayMode ToMode(DeviceMode mode) =>
        new((int)mode.Width, (int)mode.Height, (int)mode.Frequency);

    // Win32 DEVMODEW with the display arm of its printer/display union.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int X, Y;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TtOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPixel, Width, Height, DisplayFlags, Frequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string name, int index, ref DeviceMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ChangeDisplaySettingsExW(string name, in DeviceMode mode, IntPtr window, uint flags, IntPtr data);
}
