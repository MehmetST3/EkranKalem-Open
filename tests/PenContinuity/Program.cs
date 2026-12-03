using System.Buffers.Binary;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using EkranKalem.Streaming;

if (args is not [var ip] || !IPAddress.TryParse(ip, out var address) || !DisplayServer.IsLocal(address))
    return 2;

await using var pattern = await DisplayServer.StartAsync(IPAddress.Loopback, 0, DisplaySource.TestPattern);
var source = pattern.PairingCode.Split(':');
using var sourceClient = new HttpClient(new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
        certificate is not null && CryptographicOperations.FixedTimeEquals(
            certificate.GetCertHash(HashAlgorithmName.SHA256), Convert.FromHexString(source[4])),
});

using var certificate = DisplayServer.CreateCertificate(address, TimeSpan.FromMinutes(10));
var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
var builder = WebApplication.CreateSlimBuilder([]);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => server.Listen(address, 0, listener => listener.UseHttps(certificate)));
await using var app = builder.Build();
app.UseWebSockets();

var videoRequests = 0;
var penAttempts = 0;
const int forcedPenDrops = 4;
const ushort patternWidth = 1280;
const ushort patternHeight = 800;

bool IsPaired(HttpContext context) => context.Request.Headers.Authorization == $"Bearer {token}";

app.MapGet("/display.h264", async context =>
{
    if (!IsPaired(context)) { context.Response.StatusCode = 401; return; }
    Interlocked.Increment(ref videoRequests);
    using var request = new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{source[2]}/display.h264");
    request.Headers.Authorization = new("Bearer", source[3]);
    using var upstream = await sourceClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
    context.Response.StatusCode = (int)upstream.StatusCode;
    await using var stream = await upstream.Content.ReadAsStreamAsync(context.RequestAborted);
    var bytes = new byte[8 * 1024];
    int read;
    while ((read = await stream.ReadAsync(bytes, context.RequestAborted)) > 0)
    {
        await context.Response.Body.WriteAsync(bytes.AsMemory(0, read), context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }
});

app.MapGet("/pen", async context =>
{
    if (!IsPaired(context)) { context.Response.StatusCode = 401; return; }
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var attempt = Interlocked.Increment(ref penAttempts);
    if (attempt <= forcedPenDrops)
    {
        await Task.Delay(350, context.RequestAborted);
        context.Abort();
        return;
    }

    var dimensions = new byte[2 * sizeof(ushort)];
    BinaryPrimitives.WriteUInt16BigEndian(dimensions, patternWidth);
    BinaryPrimitives.WriteUInt16BigEndian(dimensions.AsSpan(sizeof(ushort)), patternHeight);
    await socket.SendAsync(dimensions.AsMemory(), WebSocketMessageType.Binary, true, context.RequestAborted);
    Console.WriteLine("PEN READY");
    var bytes = new byte[8];
    var down = false;
    var moved = false;
    while (socket.State == WebSocketState.Open)
    {
        var packet = await socket.ReceiveAsync(bytes.AsMemory(), context.RequestAborted);
        if (packet.MessageType == WebSocketMessageType.Close)
            return;
        if (packet.Count != bytes.Length || !packet.EndOfMessage || packet.MessageType != WebSocketMessageType.Binary)
            continue;
        var phase = (PenPhase)bytes[1];
        down |= phase == PenPhase.Down;
        moved |= down && phase == PenPhase.Move;
        if (moved && phase == PenPhase.Up)
        {
            Console.WriteLine($"PEN INPUT video_requests={Volatile.Read(ref videoRequests)}");
            down = moved = false;
        }
    }
});

await app.StartAsync();
var port = new Uri(app.Urls.Single()).Port;
var pin = Convert.ToHexStringLower(certificate.GetCertHash(HashAlgorithmName.SHA256));
Console.WriteLine($"EK1:{address}:{port}:{token}:{pin}");
await app.WaitForShutdownAsync();
return 0;
