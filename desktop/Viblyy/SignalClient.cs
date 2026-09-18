using System.IO.Pipes;
using System.Text;

namespace Viblyy;

/// <summary>
/// The sending half, as run by <c>viblyy signal</c> from a hook.
///
/// A hook runs in the user's terminal and the terminal waits for it. So this writes its
/// line and is done, and when nothing listens it gives up after
/// <see cref="ConnectTimeoutMs"/> and reports that rather than throwing. The music app
/// being closed is a normal state, not an error, and a hook that fails because of it would
/// be a worse product than no hook.
/// </summary>
public static class SignalClient
{
    /// <summary>
    /// How long to wait for the pipe. It is also what a hook costs when the app is closed:
    /// a pipe that does not exist is retried until this runs out. A running app with every
    /// instance busy is served well within it.
    /// </summary>
    public const int ConnectTimeoutMs = 200;

    /// <returns>True if the line reached the app.</returns>
    public static bool TrySend(string pipeName, Signal signal, int timeoutMs = ConnectTimeoutMs)
    {
        try
        {
            // CurrentUserOnly on the client side checks that the pipe's owner is this user.
            // Without it, another account could create a pipe of the same name first and
            // collect what the hooks say.
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeoutMs);

            pipe.Write(Encoding.UTF8.GetBytes(signal.ToLine() + "\n"));
            pipe.Flush();

            // Close only once the app has read the line; closing first can leave it unread
            // if the app is slow to get to this connection.
            pipe.WaitForPipeDrain();
            return true;
        }
        catch (TimeoutException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
