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
    public static (string? Session, string? Cwd, string? Transcript, int? Tasks) ReadHookInput()
    {
        var read = Task.Run(() =>
        {
            using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            return reader.ReadToEnd();
        });
        if (!read.Wait(TimeSpan.FromMilliseconds(300)) || string.IsNullOrWhiteSpace(read.Result))
            return (null, null, null, null);
        return ParseHookInput(read.Result);
    }

    public static (string? Session, string? Cwd, string? Transcript, int? Tasks) ParseHookInput(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null, null, null);
            var root = doc.RootElement;
            return (Signal.Text(root, "session_id"), Signal.Text(root, "cwd"), Signal.Text(root, "transcript_path"), Tasks(root));
        }
        catch (JsonException)
        {
            return (null, null, null, null);
        }
    }

    /// <summary>
    /// How many tasks Claude Code has running in the background, as far as this hook says, or
    /// null when it says nothing of them.
    ///
    /// <list type="bullet">
    /// <item><c>Stop</c> hands over <c>background_tasks</c>, one entry for each task in flight
    /// and none when nothing is: Claude Code's own way of telling "done" from "waiting for
    /// background work to wake it" (its hooks reference, read 2026-10-12). Absent on a Claude
    /// Code that does not send it.</item>
    /// <item><c>PostToolUse</c> for a tool call that started one counts as 1: Bash and Agent
    /// asked with <c>run_in_background</c>, an Agent answering <c>async_launched</c> (the
    /// reference), or a result with a <c>backgroundTaskId</c> (seen in a transcript's
    /// <c>toolUseResult</c> on 2026-10-12, not in a hook's input).</item>
    /// </list>
    ///
    /// Only counted. An entry's description and command line are in the same array and are
    /// never looked at.
    /// </summary>
    private static int? Tasks(JsonElement root)
    {
        if (root.TryGetProperty("background_tasks", out var inFlight) && inFlight.ValueKind == JsonValueKind.Array)
            return inFlight.GetArrayLength();

        var asked = root.TryGetProperty("tool_input", out var input) && input.ValueKind == JsonValueKind.Object
            && input.TryGetProperty("run_in_background", out var background) && background.ValueKind == JsonValueKind.True;
        var started = root.TryGetProperty("tool_response", out var response) && response.ValueKind == JsonValueKind.Object
            && (Signal.Text(response, "status") == "async_launched" || Signal.Text(response, "backgroundTaskId") is not null);
        return asked || started ? 1 : null;
    }
}
