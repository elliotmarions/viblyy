using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Flow.Probe;

/// <summary>
/// Steg 4: transporten mellan sensorn i webbläsaren och ljudlagret här.
///
/// Två kontroller, och ingen av dem räcker ensam:
///
/// <list type="bullet">
/// <item><c>Origin</c> sätts av webbläsaren och kan inte förfalskas av en sida. Den
/// stoppar vilken sajt som helst från att öppna en WebSocket mot 127.0.0.1 och
/// använda appen som fjärrkontroll för ditt ljud.</item>
/// <item>Token stoppar det Origin inte kan: ett annat <em>program</em> på maskinen
/// skriver vilken header det vill.</item>
/// </list>
///
/// Ingen state-maskin här — kommandon utförs som de kommer. Den flyttar in i steg 6.
/// </summary>
public sealed class LinkServer : IDisposable
{
    /// <summary>Låst av <c>key</c>-fältet i tilläggets manifest. Se README.</summary>
    public const string ExtensionId = "fkfinomohnahlbcnpfaehlhpmelkhdgo";

    /// <summary>
    /// Ett intervall i stället för en fast port: en upptagen port är ett normaltillstånd
    /// på en utvecklingsmaskin. Sensorn provar samma portar i samma ordning.
    /// </summary>
    public static readonly int[] Ports = { 8393, 8394, 8395, 8396, 8397 };

    private const string Path = "/flow";
    private const int HandshakeTimeoutMs = 3000;
    private const int MaxMessageBytes = 64 * 1024;

    private static readonly string AllowedOrigin = $"chrome-extension://{ExtensionId}";
    private static readonly JsonSerializerOptions Json = new();

    private readonly AudioSessionController _audio;
    private readonly MediaControls _media;
    private readonly byte[] _token;
    private readonly HttpListener _listener = new();

    // Två sensorer kan vara anslutna samtidigt — två webbläsare, eller en flik som
    // just laddats om innan den gamla anslutningen hunnit dö. Fades får inte
    // interfolieras: två samtidiga ramper mot samma process ger ett hackigt resultat
    // och en förlorad ursprungsvolym.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _clients;

    public LinkServer(AudioSessionController audio, MediaControls media, string token)
    {
        _audio = audio;
        _media = media;
        _token = Encoding.UTF8.GetBytes(token);
    }

    public int Port { get; private set; }

    /// <summary>
    /// Binder första lediga porten i intervallet. Enbart loopback — aldrig 0.0.0.0,
    /// som hade gjort ljudet på maskinen styrbart från nätverket.
    /// </summary>
    public bool Start()
    {
        foreach (var port in Ports)
        {
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                _listener.Start();
                Port = port;
                LinkStore.RecordPort(port);
                return true;
            }
            catch (HttpListenerException ex)
            {
                Log($"port {port} gick inte att binda: {ex.Message}");
            }
        }
        return false;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        // Vakten håller ljudlistan varm så att en dämpning kan gå direkt i stället för
        // att mäta först — se AudioSessionController.WatchAsync. Den lever lika länge
        // som servern och behöver inte inväntas; dör den loggar den själv.
        _ = _audio.WatchAsync(ct: ct);

        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;   // lyssnaren stängdes
            }

            // Medvetet ingen await: en långsam handskakning får inte hindra nästa klient.
            _ = HandleAsync(context, ct);
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken ct)
    {
        var request = context.Request;

        if (!string.Equals(request.Url?.AbsolutePath, Path, StringComparison.Ordinal))
        {
            Reject(context, 404, "okänd sökväg");
            return;
        }

        // Före uppgraderingen, inte efter: en avvisad anslutning ska aldrig ha varit
        // en WebSocket ens ett ögonblick.
        var origin = request.Headers["Origin"];
        if (!string.Equals(origin, AllowedOrigin, StringComparison.Ordinal))
        {
            Log($"avvisade anslutning med Origin {origin ?? "(saknas)"}");
            Reject(context, 403, "fel origin");
            return;
        }

        if (!request.IsWebSocketRequest)
        {
            Reject(context, 400, "förväntade en WebSocket");
            return;
        }

        WebSocket socket;
        try
        {
            var ws = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
            socket = ws.WebSocket;
        }
        catch (Exception ex)
        {
            Log($"uppgraderingen misslyckades: {ex.Message}");
            return;
        }

        Interlocked.Increment(ref _clients);
        try
        {
            await ConverseAsync(socket, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log($"anslutningen dog: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _clients);
            socket.Dispose();
        }
    }

    private async Task ConverseAsync(WebSocket socket, CancellationToken ct)
    {
        // Handskakningen har egen klocka. En anslutning som öppnas och sedan tiger ska
        // inte kunna hålla en socket öppen hur länge som helst.
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshake.CancelAfter(HandshakeTimeoutMs);

        using var hello = await ReceiveAsync(socket, handshake.Token).ConfigureAwait(false);
        if (hello is null)
        {
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "ingen handskakning").ConfigureAwait(false);
            return;
        }

        if (!IsValidHello(hello))
        {
            await SendAsync(socket, new { type = "error", code = "bad-token" }, ct).ConfigureAwait(false);
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "fel token").ConfigureAwait(false);
            Log("avvisade en anslutning med fel token");
            return;
        }

        Log($"sensor ansluten ({_clients} totalt)");

        // Bara det vakten redan mätt, aldrig en mätning här. Handskakningen låg
        // tidigare och räknade upp ljudenheter medan sensorn väntade — 14,7 s på en
        // maskin med sex utenheter, mot de 5 sekunder protokollet ger. Anslutningen
        // föll varje gång, och felet såg ut som "appen svarar inte".
        await SendAsync(socket, new
        {
            type = "welcome",
            app = "flow-probe",
            protocol = 1,
            sources = _audio.Warmed?.Select(Describe).ToArray() ?? Array.Empty<object>(),
        }, ct).ConfigureAwait(false);

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var message = await ReceiveAsync(socket, ct).ConfigureAwait(false);
            if (message is null) break;
            await DispatchAsync(socket, message, ct).ConfigureAwait(false);
        }

        Log("sensor frånkopplad");
    }

    private bool IsValidHello(JsonDocument hello)
    {
        var root = hello.RootElement;
        if (Type(root) != "hello") return false;
        if (!root.TryGetProperty("token", out var t) || t.ValueKind != JsonValueKind.String) return false;

        var offered = Encoding.UTF8.GetBytes(t.GetString() ?? "");

        // Fast tid: en jämförelse som avbryter vid första felaktiga tecknet läcker
        // hur långt en gissning kom.
        return CryptographicOperations.FixedTimeEquals(offered, _token);
    }

    private async Task DispatchAsync(WebSocket socket, JsonDocument message, CancellationToken ct)
    {
        var root = message.RootElement;
        var type = Type(root);
        var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
            ? idEl.GetInt32() : (int?)null;

        switch (type)
        {
            case "ping":
                await SendAsync(socket, new { type = "pong", id }, ct).ConfigureAwait(false);
                break;

            case "duck":
            {
                var volume = Float(root, "volume", 0.15f);
                var fade = Int(root, "fadeMs", 900);

                await _gate.WaitAsync(ct).ConfigureAwait(false);
                IReadOnlyList<AudioSource> affected;
                try { affected = await _audio.DuckPlayingAsync(volume, fade, ct).ConfigureAwait(false); }
                finally { _gate.Release(); }

                Log($"dämpade {affected.Count} källa/källor till {volume:P0} av sin egen volym");

                // Kontrollen tar sin egen semafor per varv — se ReassertAsync. Den får
                // inte ligga i blocket ovan: en `restore` som kommer in under tiden ska
                // gå före, inte vänta ut den. Nivån att försvara skickas inte med: den
                // är per process sedan `volume` blev en andel, och kontrollen läser den
                // ur samma bokföring som dämpningen skrev.
                var unsupported = await _audio.ReassertAsync(affected, _gate, ct)
                    .ConfigureAwait(false);

                var pausedInstead = new List<string>();
                foreach (var source in unsupported)
                {
                    if (await _media.PauseSourceAsync(source, ct).ConfigureAwait(false))
                    {
                        pausedInstead.Add(source.ProcessName);
                        Log($"{source.ProcessName}: gick inte att dämpa — pausade i stället");
                    }
                    else
                    {
                        // Ingen SMTC-session med det namnet, eller en som inte går att
                        // pausa. Då är källan utom räckhåll, och det ska synas.
                        Log($"{source.ProcessName}: gick varken att dämpa eller pausa");
                    }
                }

                await SendAsync(socket, new
                {
                    type = "ack",
                    id,
                    of = "duck",
                    affected = affected.Select(Describe).ToArray(),
                    pausedInstead = pausedInstead.ToArray(),
                }, ct).ConfigureAwait(false);
                break;
            }

            case "restore":
            {
                var fade = Int(root, "fadeMs", 450);

                await _gate.WaitAsync(ct).ConfigureAwait(false);
                int count;
                try { count = await _audio.RestoreAllAsync(fade, ct).ConfigureAwait(false); }
                finally { _gate.Release(); }

                // Fallbacken i `duck` kan ha pausat en källa i stället för att dämpa
                // den. Volymrampen ovan når aldrig dit — en pausad spelare har rätt
                // volym och spelar ändå inte. ResumeAsync tar bara tillbaka det vi
                // själva pausat, så raden är verkningslös när fallbacken inte slagit.
                var unpaused = await _media.ResumeAsync(ct).ConfigureAwait(false);

                Log($"återställde {count} källa/källor" +
                    (unpaused.Count > 0 ? $" och återupptog {unpaused.Count} pausad(e)" : ""));
                await SendAsync(socket, new
                {
                    type = "ack",
                    id,
                    of = "restore",
                    restored = count,
                    resumed = unpaused,
                }, ct).ConfigureAwait(false);
                break;
            }

            case "pause":
            {
                // Ingen fade och ingen volym att hålla ordning på, men samma semafor:
                // en paus mitt i en pågående ramp hade lämnat volymen halvvägs nere
                // med bokföringen i osäkert skick.
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                IReadOnlyList<string> paused;
                try { paused = await _media.PauseAsync(ct).ConfigureAwait(false); }
                finally { _gate.Release(); }

                Log($"pausade {paused.Count} spelare");
                await SendAsync(socket, new { type = "ack", id, of = "pause", affected = paused }, ct)
                    .ConfigureAwait(false);
                break;
            }

            case "resume":
            {
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                IReadOnlyList<string> resumed;
                try { resumed = await _media.ResumeAsync(ct).ConfigureAwait(false); }
                finally { _gate.Release(); }

                Log($"återupptog {resumed.Count} spelare");
                await SendAsync(socket, new { type = "ack", id, of = "resume", resumed }, ct)
                    .ConfigureAwait(false);
                break;
            }

            case "status":
                await SendAsync(socket, new
                {
                    type = "status",
                    id,
                    port = Port,
                    clients = _clients,
                    sources = await SnapshotAsync(ct).ConfigureAwait(false),
                }, ct).ConfigureAwait(false);
                break;

            default:
                await SendAsync(socket, new { type = "error", id, code = "unknown-command", of = type }, ct)
                    .ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Webbläsarna följer med i listan trots att vi aldrig rör dem. Sensorn behöver
    /// veta att de finns för att kunna säga "musiken spelas i en flik" i stället för
    /// "ingen musik hittad".
    /// </summary>
    private async Task<object[]> SnapshotAsync(CancellationToken ct)
    {
        var sources = _audio.Warmed ?? await _audio.ListWithPeakAsync(ct: ct).ConfigureAwait(false);
        return sources.Select(Describe).ToArray();
    }

    private static object Describe(AudioSource s) => new
    {
        pid = s.ProcessId,
        name = s.ProcessName,
        device = s.DeviceName,
        volume = s.Volume,
        playing = s.IsPlaying,
        browser = s.IsBrowser,
    };

    // ------------------------------------------------------------ ramverk

    private static string? Type(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
            ? t.GetString()
            : null;

    private static float Float(JsonElement root, string name, float fallback) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var v)
            ? Math.Clamp(v, 0f, 1f) : fallback;

    private static int Int(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v)
            ? Math.Clamp(v, 0, 10_000) : fallback;

    /// <summary>
    /// Läser ett helt meddelande, hur många frames det än delats upp i. Returnerar
    /// null när motparten stänger eller skickar något vi inte kan tolka.
    /// </summary>
    private static async Task<JsonDocument?> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[8 * 1024];
        using var assembled = new MemoryStream();

        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
                return null;
            }

            if (result.MessageType == WebSocketMessageType.Close) return null;

            assembled.Write(buffer, 0, result.Count);
            if (assembled.Length > MaxMessageBytes)
            {
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "för stort meddelande").ConfigureAwait(false);
                return null;
            }

            if (result.EndOfMessage) break;
        }

        try
        {
            return JsonDocument.Parse(assembled.ToArray());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task SendAsync(WebSocket socket, object payload, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        try
        {
            await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Motparten hann försvinna. Nästa ReceiveAsync avslutar slingan.
        }
    }

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, string reason)
    {
        try
        {
            await socket.CloseAsync(status, reason, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Redan stängd.
        }
    }

    private static void Reject(HttpListenerContext context, int status, string reason)
    {
        try
        {
            context.Response.StatusCode = status;
            context.Response.Close(Encoding.UTF8.GetBytes(reason), willBlock: false);
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
        {
            // Klienten gav upp först.
        }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[flow/link] {message}");

    public void Dispose()
    {
        try { _listener.Close(); } catch (ObjectDisposedException) { /* redan stängd */ }
        _gate.Dispose();
    }
}
