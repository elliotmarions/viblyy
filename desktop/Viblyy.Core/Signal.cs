using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Viblyy;

/// <summary>
/// One word from a signal source: a Claude Code hook today, the UIA watcher later.
///
/// The sources know nothing about audio and the state machine knows nothing about where a
/// word came from; this record is the whole of what passes between them. On the pipe it is
/// one JSON object per line:
///
/// <code>{"v":1,"source":"claude-code","event":"turn-end","session":"…","cwd":"…"}</code>
///
/// <c>session</c> is the agent's own id for the conversation. Two terminals are two
/// sessions, and without it a turn-end in one would read as the end of the other.
/// <c>cwd</c> is only for showing the session to a person — the tray lists sessions by
/// folder, because nobody recognises a session id. <c>transcript</c> is the path of Claude
/// Code's transcript for the session, which <see cref="TranscriptWatcher"/> watches for the
/// answer being written. <c>icon</c> rides only on <see cref="Music"/>: the favicon of the
/// tab turned down, as a <c>data:image/…</c> URL, for the window's player. <c>tasks</c> is a
/// number and nothing else: how many tasks Claude Code has running in the background at a
/// <c>turn-end</c>, or 1 on the <c>resumed</c> of a tool call that started one
/// (<see cref="SignalCommand.ParseHookInput"/>).
/// </summary>
public sealed record Signal(string Source, string Event, string? Session = null, string? Cwd = null, string? Transcript = null, string? Icon = null, int? Tasks = null)
{
    public const int Version = 1;

    /// <summary>
    /// A line longer than this is not a signal. The pipe admits only the current user, so
    /// this is not a defence against an attacker — it is what keeps a mistake, such as a
    /// hook that pipes a whole transcript into the client, from being parsed at all.
    /// 16 KB since 2026-09-28, for a tab's favicon (<see cref="MaxIcon"/>); 4 KB before.
    /// </summary>
    public const int MaxLineLength = 16 * 1024;

    /// <summary>A favicon larger than this, as its data URL, is left out rather than cut.</summary>
    public const int MaxIcon = 12 * 1024;

    /// <summary>
    /// The six words, and one more. <c>waiting</c> and <c>resumed</c> are the permission prompt, kept apart
    /// from <c>turn-end</c> and <c>turn-start</c> because <c>resumed</c> arrives after every tool
    /// call and only the state machine knows whether that session was waiting.
    /// <c>session-end</c> is what releases a lock on a conversation that no longer exists.
    /// <c>answer</c> is the answer written to Claude Code's transcript (<see cref="TranscriptWatcher"/>),
    /// or a duck the extension has decided (<see cref="NativeHost"/>).
    /// <see cref="Music"/> is not a turn: it is what the extension turned down in its tabs,
    /// named in <c>cwd</c> for the window, and it never reaches the state machine.
    /// <see cref="Switch"/> is not a turn either: the extension's own switch, on or off.
    /// Anything else is refused at the door rather than carried inward.
    /// </summary>
    public static readonly IReadOnlySet<string> Events =
        new HashSet<string>(StringComparer.Ordinal) { "turn-start", "turn-end", "waiting", "resumed", "session-end", "answer", Music, Switch };

    /// <summary>What the extension turned down in its tabs, for the window's player (<see cref="NativeHost.ToSignal"/>).</summary>
    public const string Music = "music";

    /// <summary>
    /// The extension's switch, as its relay passes it on: the relay's process id in
    /// <c>session</c>, and <c>on</c> or <c>off</c> in <c>cwd</c> (<see cref="BrowserSwitches"/>).
    /// </summary>
    public const string Switch = "switch";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToLine() =>
        JsonSerializer.Serialize(new { v = Version, source = Source, @event = Event, session = Session, cwd = Cwd, transcript = Transcript, icon = Icon, tasks = Tasks }, WriteOptions);

    /// <summary>
    /// Read by hand rather than deserialised, so that each way a line can be wrong gives its
    /// own reason in the log. A refused line is the only trace a misconfigured hook leaves.
    /// </summary>
    public static bool TryParse(string? line, [NotNullWhen(true)] out Signal? signal, out string error)
    {
        signal = null;
        error = "";

        if (string.IsNullOrWhiteSpace(line)) { error = "empty line"; return false; }
        if (line.Length > MaxLineLength) { error = $"line longer than {MaxLineLength} characters"; return false; }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "not a JSON object"; return false; }

            if (!root.TryGetProperty("v", out var v) || !v.TryGetInt32(out var version) || version != Version)
            {
                error = $"not version {Version}";
                return false;
            }

            var source = Text(root, "source");
            if (string.IsNullOrWhiteSpace(source)) { error = "no source"; return false; }

            var ev = Text(root, "event");
            if (ev is null || !Events.Contains(ev)) { error = $"unknown event '{ev}'"; return false; }

            // A count that is not a whole number from 0 up is left out, not refused: the turn
            // it rides on still ended.
            int? tasks = root.TryGetProperty("tasks", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var count) && count >= 0 ? count : null;

            signal = new Signal(source, ev, Text(root, "session"), Text(root, "cwd"), Text(root, "transcript"), Text(root, "icon"), tasks);
            return true;
        }
        catch (JsonException)
        {
            error = "not JSON";
            return false;
        }
        catch (InvalidOperationException)
        {
            // TryGetInt32 on something that is not a number.
            error = $"not version {Version}";
            return false;
        }
    }

    public static string? Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}
