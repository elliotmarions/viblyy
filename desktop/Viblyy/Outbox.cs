using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;

namespace Viblyy;

/// <summary>
/// The app's one way out: what it decided, to the extension, so the music in the browser's
/// tabs follows Claude Desktop and Claude Code too.
///
/// The extension cannot be reached from here. Only Chrome starts a Native Messaging host,
/// so the extension keeps a port open (<c>connectNative</c>), Chrome keeps a relay running
/// behind it (<see cref="NativeHost"/>), and the relay connects to this pipe and reads.
/// Each browser profile with the switch on is one relay and one connection.
///
/// The same door as the inbox, turned the other way: <see cref="PipeOptions.CurrentUserOnly"/>,
/// the user's SID in the name, and no socket a web page could open.
/// </summary>
public sealed class Outbox(string pipeName, Action<string>? log = null)
{
    /// <summary>
    /// How long one write may take. A relay that stops reading must not hold the others up,
    /// nor fill the queue: it is dropped, and connects again when it reads again.
    /// </summary>
    public const int WriteTimeoutMs = 1000;

    private const int OutBufferBytes = 16 * 1024;

    private readonly Action<string> _log = log ?? (_ => { });
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    private readonly List<NamedPipeServerStream> _readers = [];
    private readonly object _gate = new();

    public static string NameFor(string inboxPipeName) => inboxPipeName + "-out";

    public int Readers { get { lock (_gate) return _readers.Count; } }

    /// <summary>
    /// One line to every relay connected now. Never blocks: called from the turn loop, which
    /// must not wait for a browser.
    /// </summary>
    public void Send(string line) => _lines.Writer.TryWrite(line);

    private string? _state;

    /// <summary>
    /// What the app is doing (<see cref="NativeHost.StateForExtension"/>): sent when it differs
    /// from the last, and kept, so a relay that connects later is told it at once instead of
    /// at the next change. The loop calls this after every step, and most steps change nothing.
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

    public async Task RunAsync(CancellationToken ct)
    {
        var writing = WriteAsync(ct);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.Out,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: 0,
                    // Room for many lines, so a write is done when it is buffered rather than
                    // when the relay has read it. With none, one relay slow to read held the
                    // line back from every relay after it (measured in OutboxTests).
                    outBufferSize: OutBufferBytes);

                try
                {
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    break;
                }

                string? state;
                lock (_gate)
                {
                    _readers.Add(server);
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
        }
    }

    private async Task WriteAsync(CancellationToken ct)
    {
        await foreach (var line in _lines.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            NamedPipeServerStream[] readers;
            lock (_gate) readers = [.. _readers];

            foreach (var reader in readers)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(WriteTimeoutMs);
                    await reader.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
                    await reader.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    if (ct.IsCancellationRequested) return;
                    // A browser that was closed. Its relay exited with it; the next one connects anew.
                    lock (_gate) _readers.Remove(reader);
                    await reader.DisposeAsync().ConfigureAwait(false);
                    _log($"a browser stopped listening ({Readers})");
                }
            }
        }
    }
}
