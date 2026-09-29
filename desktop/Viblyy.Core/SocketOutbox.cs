using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Viblyy;

/// <summary>
/// The macOS outbox: what the Windows app's outbox pipe (Outbox) is, on a Unix domain socket.
/// What the app decided goes to the extension this way, so the music in the browser's tabs
/// follows Claude Code and the other apps too.
///
/// The extension cannot be reached from the app. Only Chrome starts a Native Messaging host,
/// so the extension keeps a port open, Chrome keeps a relay running behind it
/// (<see cref="NativeHost"/>), and the relay connects to this socket and reads. Each browser
/// profile with the switch on is one relay and one connection.
///
/// The socket sits beside the inbox's, in the folder made for this user alone (0700), so no
/// other account can connect, as with the inbox (<see cref="SocketInbox"/>).
/// </summary>
public sealed class SocketOutbox(string socketPath, Action<string>? log = null)
{
    /// <summary>
    /// How long one write may take. A relay that stops reading must not hold the others up,
    /// nor fill the queue: it is dropped, and connects again when it reads again.
    /// </summary>
    public const int WriteTimeoutMs = 1000;

    private readonly Action<string> _log = log ?? (_ => { });
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    private readonly List<Socket> _readers = [];
    private readonly object _gate = new();
    private string? _state;

    public int Readers { get { lock (_gate) return _readers.Count; } }

    /// <summary>
    /// One line to every relay connected now. Never blocks: called from the turn loop, which
    /// must not wait for a browser.
    /// </summary>
    public void Send(string line) => _lines.Writer.TryWrite(line);

    /// <summary>
    /// What the app is doing (<see cref="NativeHost.StateForExtension"/>): sent when it differs
    /// from the last, and kept, so a relay that connects later is told it at once.
    /// </summary>
    public void Publish(string state)
    {
        lock (_gate)
        {
            if (state == _state) return;
            _state = state;
        }
        Send(state);
    }

    /// <summary>Accepts relays until cancelled, then removes the socket's file.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        SocketInbox.PrepareFolder(Path.GetDirectoryName(socketPath)!);
        // A file left by a run that crashed; the single-instance check comes before this.
        TryDelete(socketPath);

        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        listener.Listen(16);
        var writing = WriteAsync(ct);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Socket reader;
                try
                {
                    reader = await listener.AcceptAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                string? state;
                lock (_gate)
                {
                    _readers.Add(reader);
                    state = _state;
                }
                _log($"a browser is listening ({Readers})");
                // To every reader, not only the new one: the others already have it, and a
                // state told twice is the same state.
                if (state is not null) Send(state);
            }
        }
        finally
        {
            _lines.Writer.TryComplete();
            try { await writing.ConfigureAwait(false); } catch (OperationCanceledException) { }
            lock (_gate)
            {
                foreach (var reader in _readers) reader.Dispose();
                _readers.Clear();
            }
            TryDelete(socketPath);
        }
    }

    private async Task WriteAsync(CancellationToken ct)
    {
        await foreach (var line in _lines.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            Socket[] readers;
            lock (_gate) readers = [.. _readers];

            foreach (var reader in readers)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(WriteTimeoutMs);
                    await reader.SendAsync(bytes, SocketFlags.None, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or ObjectDisposedException)
                {
                    if (ct.IsCancellationRequested) return;
                    // A browser that was closed. Its relay exited with it; the next one connects anew.
                    lock (_gate) _readers.Remove(reader);
                    reader.Dispose();
                    _log($"a browser stopped listening ({Readers})");
                }
            }
        }
    }

    /// <summary>
    /// The relay's end: the outbox opened for reading, or null when no app listens. Refused
    /// at once when nothing is there, as the inbox's client is (<see cref="SocketSignalClient"/>).
    /// </summary>
    public static TextReader? Connect(string socketPath)
    {
        if (!File.Exists(socketPath)) return null;
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
        }
        catch (SocketException)
        {
            socket.Dispose();
            return null;
        }
        return new StreamReader(new NetworkStream(socket, ownsSocket: true), new UTF8Encoding(false));
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
