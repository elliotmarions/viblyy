using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Viblyy;

/// <summary>
/// The macOS inbox: what the Windows app's named pipe (Inbox) is, on a Unix domain socket. The
/// same lines arrive — one <see cref="Signal"/> per line, from <c>viblyy signal</c> in a hook —
/// and are handed on the same way, so the tracker cannot tell the two apart.
///
/// The socket is a file in the app's own folder, which is created for this user alone (0700),
/// so another account on the machine can neither connect nor put a socket of its own in its
/// place. That is what <c>PipeOptions.CurrentUserOnly</c> gives the pipe on Windows.
///
/// One more kind of line is understood: a control word, <c>{"control":"quit"}</c>, which is how
/// <c>viblyy quit</c> and a second start reach the running app (Windows uses a named event,
/// OpenRequest). Anything else is refused and logged, as the pipe does.
/// </summary>
public sealed class SocketInbox(string socketPath, Action<Signal> onSignal, Action<string>? onControl = null, Action<string>? log = null)
{
    private readonly Action<string> _log = log ?? (_ => { });

    public string SocketPath => socketPath;

    /// <summary>
    /// Accepts connections until cancelled, then removes the socket's file so the next hook
    /// finds nothing rather than a socket nobody answers.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        PrepareFolder(Path.GetDirectoryName(socketPath)!);
        // A file left by a run that crashed: nothing listens behind it, and bind would refuse.
        // The single-instance check (SocketSignalClient.IsListening) comes before this.
        TryDelete(socketPath);

        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        listener.Listen(16);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Socket client;
                try
                {
                    client = await listener.AcceptAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                _ = ReadAsync(client, ct);
            }
        }
        finally
        {
            TryDelete(socketPath);
        }
    }

    private async Task ReadAsync(Socket client, CancellationToken ct)
    {
        using (client)
        await using (var stream = new NetworkStream(client, ownsSocket: false))
        {
            try
            {
                using var reader = new StreamReader(stream, new UTF8Encoding(false));
                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    if (ControlOf(line) is { } word)
                    {
                        try { onControl?.Invoke(word); }
                        catch (Exception e) { _log($"handling {word} failed: {e.Message}"); }
                        continue;
                    }

                    if (!Signal.TryParse(line, out var signal, out var error))
                    {
                        _log($"refused a line: {error}");
                        continue;
                    }

                    // As in the pipe's inbox: a fault in the handler must not take the inbox
                    // down, or every later hook would find nothing and the music stop following.
                    try { onSignal(signal); }
                    catch (Exception e) { _log($"handling {signal.Event} from {signal.Source} failed: {e.Message}"); }
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException e) { _log($"a connection broke: {e.Message}"); }
        }
    }

    /// <summary>The word of a control line, or null for anything else (a signal, or garbage).</summary>
    public static string? ControlOf(string line)
    {
        if (line.Length > 256 || !line.Contains("\"control\"", StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? Signal.Text(doc.RootElement, "control") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string ControlLine(string word) => JsonSerializer.Serialize(new { control = word });

    /// <summary>The folder for this user alone. Made so on creation; an existing one is tightened.</summary>
    public static void PrepareFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            return;
        }
        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// What <c>viblyy signal</c> uses on macOS to reach the app. A closed app is the common case
/// and must cost nothing: no socket file answers at once, and a file nobody listens behind is
/// refused at once by the system, so there is no timeout to wait out — unlike the pipe, which
/// needed WaitNamedPipe (SignalClient.Exists) to learn the same.
/// </summary>
public static class SocketSignalClient
{
    public const int SendTimeoutMs = 500;

    public static bool TrySend(string socketPath, Signal signal) => TrySendLine(socketPath, signal.ToLine());

    public static bool TrySendControl(string socketPath, string word) => TrySendLine(socketPath, SocketInbox.ControlLine(word));

    /// <summary>Whether an app is listening, for the second start that should hand over instead of running twice.</summary>
    public static bool IsListening(string socketPath)
    {
        if (!File.Exists(socketPath)) return false;
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static bool TrySendLine(string socketPath, string line)
    {
        if (!File.Exists(socketPath)) return false;
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)
            {
                SendTimeout = SendTimeoutMs,
            };
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            socket.Send(Encoding.UTF8.GetBytes(line + "\n"));
            // An orderly close after the line, so the app reads it to the end rather than
            // finding the connection reset under it.
            socket.Shutdown(SocketShutdown.Send);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
