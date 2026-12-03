using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EkranKalem.Annotation;

internal static class InkWindowStyle
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    internal static void SetBounds(nint window, int left, int top, int width, int height)
    {
        if (!SetWindowPos(window, 0, left, top, width, height, SwpNoZOrder | SwpNoActivate))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Pencere monitöre yerleştirilemedi.");
    }

    internal static void SetClickThrough(nint window, bool clickThrough)
    {
        int current = GetWindowLong(window, GwlExStyle);
        CheckWindowLong(current);

        // Keep WPF's WS_EX_LAYERED bit and any other extended styles intact.
        int next = current | WsExNoActivate;
        next = clickThrough ? next | WsExTransparent : next & ~WsExTransparent;
        if (next == current)
            return;

        CheckWindowLong(SetWindowLong(window, GwlExStyle, next));
        const uint refresh = SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged;
        if (!SetWindowPos(window, 0, 0, 0, 0, 0, refresh))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Çizim penceresinin giriş ayarı yenilenemedi.");
    }

    private static void CheckWindowLong(int value)
    {
        int error = Marshal.GetLastPInvokeError();
        if (value == 0 && error != 0)
            throw new Win32Exception(error, "Çizim penceresinin giriş ayarı değiştirilemedi.");
    }

    // GWL_EXSTYLE is a 32-bit style mask on both x86 and x64, not a pointer-sized value.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true, SetLastError = true)]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
