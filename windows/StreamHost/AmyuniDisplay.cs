using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace EkranKalem.Streaming;

/// <summary>Plugs or unplugs the monitor on an already-installed Amyuni USBMMIDD v2 adapter.</summary>
public static class AmyuniDisplay
{
    // Amyuni's USBMMIDD v2 plug operation, independently documented by RustDesk's driver integration.
    private static readonly Guid InterfaceClass = new("b5ffd75f-da40-4353-8ff8-b6daf6f1d8ca");
    private const uint SetMonitorIoControl = 2307084;
    private const uint PresentInterfaces = 0;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint BufferTooSmall = 0x1A;

    public static bool IsInstalled => OperatingSystem.IsWindows() && InstalledInterface() is not null;

    public static void SetConnected(bool connected)
    {
        var path = InstalledInterface() ?? throw new InvalidOperationException("Amyuni sanal ekran sürücüsü bulunamadı.");
        using var device = CreateFileW(path, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (device.IsInvalid)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        // USBMMIDD receives a 4-byte little-endian command: 0x10 to plug, 0 to unplug.
        var command = connected ? 0x10u : 0u;
        if (!DeviceIoControl(device, SetMonitorIoControl, in command, sizeof(uint), IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private static string? InstalledInterface()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var id = InterfaceClass;
            var result = CM_Get_Device_Interface_List_SizeW(out var length, ref id, null, PresentInterfaces);
            if (result != 0)
                throw new InvalidOperationException($"Sanal ekran aygıtı bulunamadı (CM 0x{result:X}).");
            if (length <= 1)
                return null;

            var paths = new char[length];
            result = CM_Get_Device_Interface_ListW(ref id, null, paths, length, PresentInterfaces);
            if (result == BufferTooSmall)
                continue;
            if (result != 0)
                throw new InvalidOperationException($"Sanal ekran aygıtı okunamadı (CM 0x{result:X}).");

            var matching = new string(paths).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(path => path.EndsWith(@"\UsbmmIddDriver", StringComparison.OrdinalIgnoreCase)).ToArray();
            return matching.Length == 1 ? matching[0] : null;
        }

        throw new InvalidOperationException("Sanal ekran aygıtı değişti. Tekrar dene.");
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass,
        string? instanceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? instanceId,
        [Out] char[] paths, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint control, in uint input, uint inputSize,
        IntPtr output, uint outputSize, out uint bytesReturned, IntPtr overlapped);
}
