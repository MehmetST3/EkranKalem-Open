using System.Net;
using EkranKalem.Streaming;

if (args is ["--list-monitors"])
{
    foreach (var output in WindowsMonitor.Connected())
    {
        var role = output.IsPrimary ? "primary" : "secondary";
        var kind = output.IsVirtual ? "virtual" : "physical";
        Console.WriteLine($"{output.DeviceName}\t{output.Width}x{output.Height}\t{role}\t{kind}");
    }
    return 0;
}

if (args is ["--enable-amyuni"] or ["--disable-amyuni"])
{
    try
    {
        AmyuniDisplay.SetConnected(args[0] == "--enable-amyuni");
        Console.WriteLine("Windows sanal ekran aygıtı komutu kabul etti.");
        return 0;
    }
    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine(error.Message);
        return 1;
    }
}

if (args is ["--amyuni-modes"] or ["--fit-amyuni"])
{
    var amyuni = WindowsMonitor.Connected().SingleOrDefault(output => output.IsAmyuni && !output.IsPrimary);
    if (amyuni is null)
    {
        Console.Error.WriteLine("Ayrı Amyuni sanal ekranı bulunamadı.");
        return 1;
    }

    if (args[0] == "--fit-amyuni" && !WindowsDisplayModes.FitAmyuniTablet(amyuni))
    {
        Console.Error.WriteLine("Windows 2560 × 1600 sanal ekran modunu sunmuyor.");
        return 1;
    }

    Console.WriteLine($"Current: {WindowsDisplayModes.Current(amyuni)}");
    foreach (var mode in WindowsDisplayModes.Available(amyuni))
        Console.WriteLine($"{mode.Width}x{mode.Height}\t{mode.Hertz}Hz");
    return 0;
}

const string monitorArgument = "--monitor=";
var options = args.Skip(2).ToArray();
var videoOptions = options.Where(option => option != "--audio").ToArray();
if (args.Length is < 2 or > 4 ||
    !IPAddress.TryParse(args[0], out var address) || address.ToString() != args[0] || !DisplayServer.IsLocal(address) ||
    !int.TryParse(args[1], out var port) || port is < 1024 or > 65535 ||
    options.Length != options.Distinct(StringComparer.Ordinal).Count() || videoOptions.Length > 1 ||
    videoOptions.Any(option => option is not ("--test-pattern" or "--test-native-120") &&
        !option.StartsWith(monitorArgument, StringComparison.Ordinal)))
{
    Console.Error.WriteLine("Kullanım: StreamHost <yerel IPv4> <1024-65535> [--monitor=<ad> | --test-pattern | --test-native-120] [--audio]");
    return 2;
}

var option = videoOptions.SingleOrDefault() ?? string.Empty;
var source = option switch
{
    "--test-pattern" => DisplaySource.TestPattern,
    "--test-native-120" => DisplaySource.NativeRateTest,
    _ => DisplaySource.Desktop,
};
WindowsMonitor? monitor = null;
if (option.StartsWith(monitorArgument, StringComparison.Ordinal))
{
    monitor = WindowsMonitor.Connected().FirstOrDefault(output => output.DeviceName == option[monitorArgument.Length..]);
    if (monitor is null)
    {
        Console.Error.WriteLine("Windows'ta bu ekran bulunamadı. --list-monitors ile ekran adlarını listele.");
        return 2;
    }
}

await using var server = await DisplayServer.StartAsync(address, port, source, monitor: monitor,
    allowAudio: options.Contains("--audio"));
// This value is shown only to the operator as the pairing credential, never in request logs.
Console.WriteLine(server.PairingCode);
await server.WaitForShutdownAsync();
return 0;
