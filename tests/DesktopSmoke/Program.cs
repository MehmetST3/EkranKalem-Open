using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

internal static class DesktopSmoke
{
    [STAThread]
    private static int Main(string[] args)
    {
        var extended = args is [_, "--serve-extended"];
        var usb = args is [_, "--serve-usb"];
        var highRate = args is [_, "--serve-120"];
        var compact = args is [_, "--serve-compact"];
        var detail = args is [_, "--serve-detail"];
        var checkRates = args is [_, "--check-rates"];
        var serve = args is [_, "--serve"] || extended || usb || highRate || compact || detail;
        var exe = Path.GetFullPath(args.Length == 0
            ? "windows/ControlPanel/bin/Debug/net10.0-windows/EkranKalem.exe"
            : args[0]);
        if (!File.Exists(exe))
        {
            Console.Error.WriteLine("RED: Windows companion is not built.");
            return 1;
        }

        var start = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to launch companion.");
        var errorOutput = process.StandardError.ReadToEndAsync();
        try
        {
            if (!process.WaitForInputIdle(8_000))
                throw new InvalidOperationException("Windows companion did not become idle.");

            Until(() => { process.Refresh(); return process.MainWindowHandle != IntPtr.Zero; });
            var window = AutomationElement.FromHandle(process.MainWindowHandle);
            if (checkRates)
            {
                CheckRateOptions(window);
                return 0;
            }
            if (extended) ChooseVirtualMonitor(window);
            if (compact) SelectChoice(window, "QualityChoice", "QualityCompact");
            if (detail) SelectChoice(window, "QualityChoice", "QualityDetail");
            if (usb)
                ((TogglePattern)Find(window, "AllowUsb").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            if (highRate)
                SelectChoice(window, "FrameRate", "Rate120");
            if (Find(window, "MonitorChoice") is not { Current.IsEnabled: true } monitorList ||
                ((SelectionPattern)monitorList.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Length == 0)
                throw new InvalidOperationException("Windows monitor selection is not available.");
            var firstCode = StartAndGetCode(window);
            if (serve)
            {
                // The device test reads this via its private pipe, not the terminal log.
                Console.WriteLine(firstCode);
                Console.ReadLine();
                Stop(window);
                return 0;
            }
            Stop(window);
            var nextCode = StartAndGetCode(window);
            Stop(window);
            if (firstCode != nextCode)
                throw new InvalidOperationException("The saved pairing identity changed between broadcasts.");

            Invoke(Find(window, "OpenInk"));
            Until(() => ToolbarIsVisible(process.Id));
            Console.WriteLine("PASS: Windows paired stream start/stop, stable pairing identity and native annotation toolbar");
            return 0;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.CloseMainWindow();
                if (!process.WaitForExit(5_000))
                    process.Kill(entireProcessTree: true);
            }
            Console.Error.Write(errorOutput.GetAwaiter().GetResult());
        }
    }

    private static void CheckRateOptions(AutomationElement window)
    {
        // Change the UI selection, not the Windows display configuration or saved preferences.
        SelectChoice(window, "DisplayMode", "ModeMirror");
        SelectChoice(window, "DisplayMode", "ModeExtended");
        var hint = Find(window, "RateHint");
        Until(() => hint.Current.Name.Contains("60 Hz", StringComparison.Ordinal));
        AssertHighRateItem(window, enabled: false);

        SelectChoice(window, "DisplayMode", "ModeMirror");
        Until(() => hint.Current.Name.Contains("180 Hz", StringComparison.Ordinal));
        AssertHighRateItem(window, enabled: true);
        Console.WriteLine("PASS: installed UI gates 120 fps on 60 Hz Extend and allows it on the 180 Hz source");
    }

    private static void AssertHighRateItem(AutomationElement window, bool enabled)
    {
        var selector = Find(window, "FrameRate");
        var choices = (ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        choices.Expand();
        AutomationElement? item = null;
        Until(() => (item = Find(selector, "Rate120")) is not null);
        if (item!.Current.IsEnabled != enabled)
            throw new InvalidOperationException("The 120 fps option does not match the selected output's active speed.");
        choices.Collapse();
    }

    private static void ChooseVirtualMonitor(AutomationElement window)
    {
        SelectChoice(window, "DisplayMode", "ModeExtended");
        Until(() =>
        {
            var monitors = (SelectionPattern)Find(window, "MonitorChoice").GetCurrentPattern(SelectionPattern.Pattern);
            return monitors.Current.GetSelection().Any(output => output.Current.Name.Contains("2560 × 1600"));
        });
    }

    private static void SelectChoice(AutomationElement window, string selectorId, string choiceId)
    {
        var selector = Find(window, selectorId);
        var choices = (ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        choices.Expand();
        AutomationElement? item = null;
        Until(() => (item = Find(selector, choiceId)) is not null);
        ((SelectionItemPattern)item!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        if (choices.Current.ExpandCollapseState == ExpandCollapseState.Expanded)
            choices.Collapse();
    }

    private static string StartAndGetCode(AutomationElement window)
    {
        Invoke(Find(window, "StartStream"));
        try
        {
            Until(() => Find(window, "PairingDetails") is { Current.IsOffscreen: false });
            var details = (ExpandCollapsePattern)Find(window, "PairingDetails").GetCurrentPattern(ExpandCollapsePattern.Pattern);
            if (details.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                details.Expand();
            var codePattern = new Regex("^EK2:[0-9.]+:[1-9][0-9]{0,4}:[0-9a-f]{32}:[0-9a-f]{64}$");
            string? code = null;
            Until(() => Find(window, "PairingCode") is { } field && !field.Current.IsOffscreen &&
                field.GetCurrentPattern(ValuePattern.Pattern) is ValuePattern value &&
                codePattern.IsMatch(code = value.Current.Value));
            return code!;
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine($"Companion status: {Find(window, "StatusLine")?.Current.Name}");
            throw;
        }
    }

    private static void Stop(AutomationElement window)
    {
        Invoke(Find(window, "StopStream"));
        Until(() => Find(window, "StartStream").Current.IsEnabled);
        if (Find(window, "PairingCode") is { Current.IsOffscreen: false })
            throw new InvalidOperationException("Pairing code still visible after stopping.");
    }

    private static AutomationElement Find(AutomationElement window, string id) =>
        window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

    private static void Invoke(AutomationElement element) =>
        ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static bool ToolbarIsVisible(int processId)
    {
        var visible = false;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out int owner);
            if (owner != processId || !IsWindowVisible(handle))
                return true;

            var title = new StringBuilder(128);
            GetWindowText(handle, title, title.Capacity);
            visible = title.ToString() == "EkranKalem araçları";
            return !visible;
        }, IntPtr.Zero);
        return visible;
    }

    private delegate bool EnumWindow(IntPtr window, IntPtr state);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, IntPtr state);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out int processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder title, int capacity);

    private static void Until(Func<bool> complete)
    {
        var clock = Stopwatch.StartNew();
        while (!complete())
        {
            if (clock.ElapsedMilliseconds > 8_000)
                throw new TimeoutException("Expected Windows UI state did not appear within eight seconds.");

            Thread.Sleep(60);
        }
    }
}
