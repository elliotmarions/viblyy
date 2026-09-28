using System.Text;
using System.Text.Json;

namespace Viblyy;

/// <summary>
/// <c>viblyy signal &lt;event&gt; --source &lt;name&gt; [--session &lt;id&gt;] [--cwd &lt;path&gt;] [--wsl &lt;distro&gt;]</c>,
/// read the same way by the Windows and the macOS app. What happens to the signal afterwards —
/// a named pipe or a socket, a WSL path turned into a Windows one — is each app's own.
///
/// Only a malformed command line is an error, because that is a mistake in the hook's
/// configuration and the only moment anyone will see it.
/// </summary>
public sealed record SignalCommand(string Event, string Source, string? Session, string? Cwd, string? Wsl)
{
    public static SignalCommand? Parse(string[] rest, out string? error)
    {
        error = null;
        if (rest.Length == 0 || !Signal.Events.Contains(rest[0]))
        {
            error = $"viblyy signal: the first argument must be one of {string.Join(", ", Signal.Events)}.";
            return null;
        }

        var ev = rest[0];
        string? source = null, session = null, cwd = null, wsl = null;
        for (var i = 1; i < rest.Length; i++)
        {
            var value = i + 1 < rest.Length ? rest[i + 1] : null;
            switch (rest[i])
            {
                case "--source" when value is not null: source = value; i++; break;
                case "--session" when value is not null: session = value; i++; break;
                case "--cwd" when value is not null: cwd = value; i++; break;
                case "--wsl" when value is not null: wsl = value; i++; break;
                default:
                    error = $"viblyy signal: did not understand '{rest[i]}'.";
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            error = "viblyy signal: --source is required, e.g. --source claude-code.";
            return null;
        }
        return new SignalCommand(ev, source, session, cwd, wsl);
    }

    /// <summary>
    /// Claude Code writes one JSON object to the hook's stdin and closes it. The wait is bounded
    /// anyway: a caller that leaves stdin open would otherwise hang the user's terminal on a
    /// read that never ends, and a signal without a session is better than a stuck prompt.
    /// </summary>
    public static (string? Session, string? Cwd, string? Transcript) ReadHookInput()
    {
        var read = Task.Run(() =>
        {
            using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            return reader.ReadToEnd();
        });
        if (!read.Wait(TimeSpan.FromMilliseconds(300)) || string.IsNullOrWhiteSpace(read.Result))
            return (null, null, null);
        return ParseHookInput(read.Result);
    }

    public static (string? Session, string? Cwd, string? Transcript) ParseHookInput(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null, null);
            var root = doc.RootElement;
            return (Signal.Text(root, "session_id"), Signal.Text(root, "cwd"), Signal.Text(root, "transcript_path"));
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }
}
