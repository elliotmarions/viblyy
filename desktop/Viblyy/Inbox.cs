using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace Viblyy;

/// <summary>
/// The app's one way in: a named pipe that every signal source writes to.
///
/// Not a socket, and that is the point. The WebSocket that once linked the extension to
/// this app was removed because any web page can open a connection to 127.0.0.1, and a
/// token was all that stood between a page and the user's volume. A named pipe cannot be
/// reached from a browser at all. <see cref="PipeOptions.CurrentUserOnly"/> sets its ACL to
/// the current user, so other accounts on the machine are out too, and there is nothing
/// to pair and no token to keep.
///
/// The name carries the user's SID. Two people signed in to the same machine each get
/// their own pipe, instead of the second one's app failing to start — or, worse, starting
/// and sharing the first one's instances.
/// </summary>
public sealed class Inbox
{
    private readonly string _pipeName;
    private readonly Action<Signal> _onSignal;
    private readonly Action<string> _log;

    public Inbox(string pipeName, Action<Signal> onSignal, Action<string>? log = null)
    {
        _pipeName = pipeName;
        _onSignal = onSignal;
        _log = log ?? (_ => { });
    }

    public static string PipeNameForCurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return $"viblyy-{identity.User?.Value ?? identity.Name}";
    }

    /// <summary>
    /// Accepts connections until cancelled. Each connection is read on its own, and a new
    /// instance is listening before the previous one is read — a hook that fires while
    /// another is being handled waits for a free instance rather than finding no pipe.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(
                _pipeName,
                PipeDirection.In,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            try
            {
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }

            _ = ReadAsync(server, ct);
        }
    }

    private async Task ReadAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                using var reader = new StreamReader(server, new UTF8Encoding(false));
                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    if (!Signal.TryParse(line, out var signal, out var error))
                    {
                        _log($"refused a line: {error}");
                        continue;
                    }

                    // A fault in whoever handles the signal must not take the inbox down with
                    // it. The next hook would find no pipe and exit silently, and the music
                    // would simply stop following the AI — with nothing anywhere saying why.
                    try { _onSignal(signal); }
                    catch (Exception e) { _log($"handling {signal.Event} from {signal.Source} failed: {e.Message}"); }
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException e) { _log($"a connection broke: {e.Message}"); }
        }
    }
}
