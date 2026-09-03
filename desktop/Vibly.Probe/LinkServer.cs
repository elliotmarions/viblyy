using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vibly.Probe;

/// <summary>
/// Step 4: the transport between the sensor in the browser and the audio layer here.
///
/// Two checks, and neither suffices alone:
///
/// <list type="bullet">
/// <item><c>Origin</c> is set by the browser and cannot be forged by a page. It stops
/// any site from opening a WebSocket to 127.0.0.1 and using the app as a remote control
/// for your audio.</item>
/// <item>The token stops what Origin cannot: another <em>program</em> on the machine
/// writes whatever header it likes.</item>
/// </list>
///
/// No state machine here - commands are carried out as they come. That moves in at step 6.
/// </summary>
public sealed class LinkServer : IDisposable
{
    /// <summary>Pinned by the <c>key</c> field in the extension manifest. See README.</summary>
    public const string ExtensionId = "fkfinomohnahlbcnpfaehlhpmelkhdgo";

    /// <summary>
    /// A range instead of a fixed port: an occupied port is a normal state on a development
    /// machine. The sensor tries the same ports in the same order.
    /// </summary>
    public static readonly int[] Ports = { 8393, 8394, 8395, 8396, 8397 };

    private const string Path = "/vibly";
    private const int HandshakeTimeoutMs = 3000;
    private const int MaxMessageBytes = 64 * 1024;

    private static readonly string AllowedOrigin = $"chrome-extension://{ExtensionId}";
    private static readonly JsonSerializerOptions Json = new();

    private readonly AudioSessionController _audio;
    private readonly MediaControls _media;
    private readonly byte[] _token;
    private readonly HttpListener _listener = new();

    // Two sensors can be connected at once - two browsers, or a tab that has just been
    // reloaded before the old connection had time to die. Fades must not interleave: two
    // simultaneous ramps against the same process give a stuttering result and a lost
    // original volume.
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
    /// Binds the first free port in the range. Loopback only - never 0.0.0.0, which would
    /// have made the machine's audio controllable from the network.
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
                Log($"port {port} could not be bound: {ex.Message}");
            }
        }
        return false;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        // The watchdog keeps the audio list warm so a duck can go straight out instead of
        // measuring first - see AudioSessionController.WatchAsync. It lives as long as the
        // server and does not need to be awaited; if it dies it logs that itself.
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
                return;   // the listener was closed
            }

            // Deliberately no await: a slow handshake must not hold up the next client.
            _ = HandleAsync(context, ct);
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken ct)
    {
        var request = context.Request;

        if (!string.Equals(request.Url?.AbsolutePath, Path, StringComparison.Ordinal))
        {
            Reject(context, 404, "unknown path");
            return;
        }

        // Before the upgrade, not after: a rejected connection must never have been a
        // WebSocket even for a moment.
        var origin = request.Headers["Origin"];
        if (!string.Equals(origin, AllowedOrigin, StringComparison.Ordinal))
        {
            Log($"rejected connection with Origin {origin ?? "(missing)"}");
            Reject(context, 403, "wrong origin");
            return;
        }

        if (!request.IsWebSocketRequest)
        {
            Reject(context, 400, "expected a WebSocket");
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
            Log($"the upgrade failed: {ex.Message}");
            return;
        }

        Interlocked.Increment(ref _clients);
        try
        {
            await ConverseAsync(socket, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log($"the connection died: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _clients);
            socket.Dispose();
        }
    }

    private async Task ConverseAsync(WebSocket socket, CancellationToken ct)
    {
        // The handshake has a clock of its own. A connection that opens and then falls
        // silent must not be able to hold a socket open indefinitely.
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshake.CancelAfter(HandshakeTimeoutMs);

        using var hello = await ReceiveAsync(socket, handshake.Token).ConfigureAwait(false);
        if (hello is null)
        {
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "no handshake").ConfigureAwait(false);
            return;
        }

        if (!IsValidHello(hello))
        {
            await SendAsync(socket, new { type = "error", code = "bad-token" }, ct).ConfigureAwait(false);
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "wrong token").ConfigureAwait(false);
            Log("rejected a connection with the wrong token");
            return;
        }

        Log($"sensor connected ({_clients} in total)");

        // Only what the watchdog has already measured, never a measurement here. The
        // handshake used to enumerate audio devices while the sensor waited - 14.7 s on a
        // machine with six output devices, against the 5 seconds the protocol allows. The
        // connection failed every time, and the fault looked like "the app is not responding".
        await SendAsync(socket, new
        {
            type = "welcome",
            app = "vibly-probe",
            protocol = 1,
            sources = _audio.Warmed?.Select(Describe).ToArray() ?? Array.Empty<object>(),
        }, ct).ConfigureAwait(false);

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var message = await ReceiveAsync(socket, ct).ConfigureAwait(false);
            if (message is null) break;
            await DispatchAsync(socket, message, ct).ConfigureAwait(false);
        }

        Log("sensor disconnected");
    }

    private bool IsValidHello(JsonDocument hello)
    {
        var root = hello.RootElement;
        if (Type(root) != "hello") return false;
        if (!root.TryGetProperty("token", out var t) || t.ValueKind != JsonValueKind.String) return false;

        var offered = Encoding.UTF8.GetBytes(t.GetString() ?? "");

        // Fixed time: a comparison that stops at the first wrong character leaks how far a
        // guess got.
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

                Log($"ducked {affected.Count} source(s) to {volume:P0} of their own volume");

                // The check takes its own semaphore each round - see ReassertAsync. It must
                // not sit in the block above: a `restore` that comes in meanwhile should go
                // first, not wait it out. The level to defend is not passed along: it is per
                // process since `volume` became a proportion, and the check reads it from the
                // same bookkeeping the duck wrote.
                var unsupported = await _audio.ReassertAsync(affected, _gate, ct)
                    .ConfigureAwait(false);

                var pausedInstead = new List<string>();
                foreach (var source in unsupported)
                {
                    if (await _media.PauseSourceAsync(source, ct).ConfigureAwait(false))
                    {
                        pausedInstead.Add(source.ProcessName);
                        Log($"{source.ProcessName}: could not be ducked - paused instead");
                    }
                    else
                    {
                        // No SMTC session with that name, or one that cannot be paused.
                        // Then the source is out of reach, and that must show.
                        Log($"{source.ProcessName}: could neither be ducked nor paused");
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

                // The fallback in `duck` may have paused a source instead of ducking it.
                // The volume ramp above never reaches it - a paused player has the right
                // volume and still is not playing. ResumeAsync only takes back what we
                // paused ourselves, so the line is inert when the fallback has not fired.
                var unpaused = await _media.ResumeAsync(ct).ConfigureAwait(false);

                Log($"restored {count} source(s)" +
                    (unpaused.Count > 0 ? $" and resumed {unpaused.Count} paused" : ""));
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
                // No fade and no volume to keep track of, but the same semaphore: a pause
                // in the middle of a running ramp would have left the volume halfway down
                // with the bookkeeping in an uncertain state.
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                IReadOnlyList<string> paused;
                try { paused = await _media.PauseAsync(ct).ConfigureAwait(false); }
                finally { _gate.Release(); }

                Log($"paused {paused.Count} players");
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

                Log($"resumed {resumed.Count} players");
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
    /// The browsers come along in the list even though we never touch them. The sensor
    /// needs to know they exist in order to say "the music is playing in a tab" instead of
    /// "no music found".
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

    // ------------------------------------------------------------ plumbing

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
    /// Reads a whole message, however many frames it has been split into. Returns null when
    /// the other side closes or sends something we cannot interpret.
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
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "message too big").ConfigureAwait(false);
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
            // The other side got away first. The next ReceiveAsync ends the loop.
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
            // Already closed.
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
            // The client gave up first.
        }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[vibly/link] {message}");

    public void Dispose()
    {
        try { _listener.Close(); } catch (ObjectDisposedException) { /* already closed */ }
        _gate.Dispose();
    }
}
