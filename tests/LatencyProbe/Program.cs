// LatencyProbe — Windows .NET 10 WPF QA fixture (no dependencies).
// Displays a known high-contrast B/W strip clock on an explicitly selected
// physical screen. Primary screen is the default; --window is for
// expected-display QA only (not a latency measurement path).
//
// Strip geometry (fractions of the fixture client area, mirrored in
// decode_latency.py — keep them in sync):
//   STRIP_LEFT = 0.05, STRIP_RIGHT = 0.95, STRIP_TOP = 0.40, STRIP_BOTTOM = 0.60
//   16 cells left-to-right: [G1=1][G0=0][D9..D0][C3..C0]
//     G1/G0  : guard bits, always white/black. Validate polarity + framing.
//     D9..D0 : low 10 bits of GetTickCount64()/10 (10-ms ticks, MSB first).
//              10 ms quantum survives video compression; 1-ms flicker would not.
//              Wrap window = 1024 * 10 ms = 10.24 s.
//     C3..C0 : checksum = XOR-fold (D ^ D>>4 ^ D>>8) & 0xF over all 10 data bits.
//              Any single-bit tear flips C and the frame is rejected.
//              A torn/transition read fails the checksum and is rejected.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal static class Program
{
    // Shared geometry constants — must match decode_latency.py.
    internal const double StripLeft = 0.05;
    internal const double StripRight = 0.95;
    internal const double StripTop = 0.40;
    internal const double StripBottom = 0.60;
    internal const int DataBits = 10;
    internal const int TotalCells = 16;

    [STAThread]
    private static int Main(string[] args)
    {
        int screen = 0;
        bool windowed = false;
        int seconds = 0;
        bool list = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--screen" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out screen) || screen < 0)
                    {
                        Console.Error.WriteLine("ERROR: --screen needs a monitor index >= 0.");
                        return 2;
                    }
                    break;
                case "--window":
                    windowed = true;
                    break;
                case "--seconds" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out seconds) || seconds <= 0)
                    {
                        Console.Error.WriteLine("ERROR: --seconds needs a positive number.");
                        return 2;
                    }
                    break;
                case "--list":
                    list = true;
                    break;
                case "--help":
                case "-h":
                    PrintHelp();
                    return 0;
                default:
                    Console.Error.WriteLine($"ERROR: unknown argument '{args[i]}'. See --help.");
                    return 2;
            }
        }

        var monitors = MonitorUtil.GetMonitors();
        if (monitors.Count == 0)
        {
            Console.Error.WriteLine("ERROR: no monitors enumerated.");
            return 1;
        }

        if (list)
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                var m = monitors[i];
                Console.WriteLine($"[{i}] {(m.IsPrimary ? "primary" : "secondary")} " +
                    $"left={m.Left} top={m.Top} width={m.Width} height={m.Height}");
            }
            return 0;
        }

        if (screen >= monitors.Count)
        {
            Console.Error.WriteLine($"ERROR: --screen {screen} out of range (0..{monitors.Count - 1}). See --list.");
            return 2;
        }

        var target = monitors[screen];
        Console.WriteLine($"LatencyProbe on monitor [{screen}] " +
            $"{(target.IsPrimary ? "primary" : "secondary")} " +
            $"{target.Width}x{target.Height} @ ({target.Left},{target.Top})" +
            (windowed ? " windowed (expected-display QA only)" : " fullscreen"));

        var app = new Application();
        Window win;
        if (windowed)
        {
            win = new Window
            {
                Title = "LatencyProbe (windowed QA — not a measurement path)",
                Width = 1280,
                Height = 400,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = Brushes.Black,
                Topmost = false,
            };
        }
        else
        {
            win = new Window
            {
                Title = "LatencyProbe",
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = target.Left,
                Top = target.Top,
                Width = target.Width,
                Height = target.Height,
                Background = Brushes.Black,
                Topmost = true,
                ShowInTaskbar = true,
                Cursor = Cursors.None,
            };
        }

        var clock = new StripClock();
        win.Content = clock;
        win.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                win.Close();
        };

        DispatcherTimer? autoClose = null;
        if (seconds > 0)
        {
            autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            autoClose.Tick += (_, _) => win.Close();
            autoClose.Start();
        }

        app.Run(win);
        autoClose?.Stop();
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            LatencyProbe — B/W strip-clock fixture for tablet display-latency QA.
            Usage:
              LatencyProbe [--screen N] [--window] [--seconds N] [--list]
              --screen N   Physical monitor index, 0 = primary (default 0). REQUIRED to be
                           explicit for any measurement; primary is the default.
              --window     Windowed 1280x400 QA preview of the expected display.
                           For eyeball QA only — never measure latency from it.
              --seconds N  Auto-close after N seconds (for scripted QA runs).
              --list       List monitors and exit.
              Esc closes the fixture.
            Clock: 16 cells [G1=1][G0=0][D9..D0 = low 10 bits of GetTickCount64/10ms]
                   [C3..C0 = inverted low nibble]. Wrap every 10.24 s.
            """);
    }

    [DllImport("kernel32.dll")]
    internal static extern ulong GetTickCount64();

    internal static int CurrentTick10() => (int)((GetTickCount64() / 10UL) & 0x3FFUL);

    internal static int Checksum(int data10) => (data10 ^ (data10 >> 4) ^ (data10 >> 8)) & 0xF;

    // Bit i (0 = leftmost cell) -> 1 = white, 0 = black.
    internal static int CellBit(int cellIndex, int data10)
    {
        if (cellIndex == 0) return 1;   // guard white
        if (cellIndex == 1) return 0;   // guard black
        if (cellIndex < 12) return (data10 >> (11 - cellIndex)) & 1; // D9..D0, MSB first
        return (Checksum(data10) >> (15 - cellIndex)) & 1;            // C3..C0, MSB first
    }
}

// Full-client-area element: black field, centered 16-cell strip, human-readable
// tick line below it (outside the decoded strip geometry).
internal sealed class StripClock : FrameworkElement
{
    private readonly Typeface _typeface = new("Segoe UI");

    public StripClock()
    {
        Loaded += (_, _) => CompositionTarget.Rendering += RenderNextFrame;
        Unloaded += (_, _) => CompositionTarget.Rendering -= RenderNextFrame;
        IsHitTestVisible = false;
    }

    private void RenderNextFrame(object? sender, EventArgs args) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));

        int data10 = Program.CurrentTick10();
        double sx = w * Program.StripLeft;
        double ex = w * Program.StripRight;
        double sy = h * Program.StripTop;
        double ey = h * Program.StripBottom;
        double cellW = (ex - sx) / Program.TotalCells;

        // White frame so the strip boundary survives letterboxing/cropping.
        dc.DrawRectangle(null, new Pen(Brushes.White, 2), new Rect(sx - 2, sy - 2, (ex - sx) + 4, (ey - sy) + 4));

        for (int i = 0; i < Program.TotalCells; i++)
        {
            var brush = Program.CellBit(i, data10) == 1 ? Brushes.White : Brushes.Black;
            dc.DrawRectangle(brush, null, new Rect(sx + i * cellW, sy, cellW + 0.5, ey - sy));
        }

        ulong tickMs = Program.GetTickCount64();
        string label = $"tick10={data10}  tickMs={tickMs}  10ms/bit  wrap=10.24s   Esc=quit";
        var text = new FormattedText(label,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, _typeface, Math.Max(12, h * 0.035),
            Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point((w - text.Width) / 2, ey + h * 0.04));
    }
}

internal sealed record MonitorRect(int Left, int Top, int Width, int Height, bool IsPrimary);

internal static class MonitorUtil
{
    public static List<MonitorRect> GetMonitors()
    {
        var list = new List<MonitorRect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            (hMon, _, _, _) =>
            {
                var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
                if (GetMonitorInfo(hMon, ref info))
                {
                    list.Add(new MonitorRect(
                        info.Monitor.Left, info.Monitor.Top,
                        info.Monitor.Right - info.Monitor.Left,
                        info.Monitor.Bottom - info.Monitor.Top,
                        (info.Flags & 1) != 0));
                }
                return true;
            }, IntPtr.Zero);
        // Sort: primary first, then left-to-right, so index 0 == primary.
        list.Sort((a, b) =>
        {
            int p = b.IsPrimary.CompareTo(a.IsPrimary);
            return p != 0 ? p : a.Left.CompareTo(b.Left);
        });
        return list;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprcClip, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfoEx
    {
        public int Size;
        public RectNative Monitor;
        public RectNative Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }
}
