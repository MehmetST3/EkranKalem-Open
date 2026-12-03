using System.Net;
using EkranKalem.Streaming;

// Bind a temporary loopback listener. Don't connect a viewer or alter a display mode.
var monitors = WindowsMonitor.Connected();
var low = monitors.FirstOrDefault(output => output.IsVirtual && WindowsDisplayModes.Current(output).Hertz == 60)
    ?? monitors.FirstOrDefault(output => WindowsDisplayModes.Current(output).Hertz == 60);
if (low is null)
    throw new InvalidOperationException("A real 60 Hz display is required for this test.");

var rejected = false;
try
{
    await using var unsupported = await DisplayServer.StartAsync(IPAddress.Loopback, 0, monitor: low,
        framesPerSecond: 120);
}
catch (ArgumentOutOfRangeException error) when (error.ParamName == "framesPerSecond")
{
    rejected = true;
}
if (!rejected)
    throw new InvalidOperationException("A 60 Hz Windows output accepted a 120 fps desktop session.");

await using (var regular = await DisplayServer.StartAsync(IPAddress.Loopback, 0, monitor: low, framesPerSecond: 60))
    Console.WriteLine($"PASS: 60 Hz {(low.IsVirtual ? "virtual" : "physical")} output allows 60 fps and rejects 120 fps");

var high = monitors.FirstOrDefault(output => WindowsDisplayModes.Current(output).Hertz >= 120);
if (high is null)
    throw new InvalidOperationException("A real 120 Hz or faster display is required for the positive case.");

await using var fast = await DisplayServer.StartAsync(IPAddress.Loopback, 0, monitor: high, framesPerSecond: 120);
Console.WriteLine($"PASS: a {WindowsDisplayModes.Current(high).Hertz} Hz output allows the 120 fps target");
