using System.Text;
using System.Text.Json;

namespace Viblyy;

/// <summary>
/// "As it arrives" for Claude Code, from the transcript it writes: the moment the answer is
/// written, whatever shows it — the Code tab in front, behind another window or minimised,
/// a terminal, an editor. It replaced reading the Code tab through UI Automation, which
/// needed the window uncovered, guessed at asides by their height, and was later than the
/// transcript in 12 turns of 14 (docs/desktop.md).
///
/// Claude Code writes each assistant message to the session's JSONL as it completes, with
/// the message's <c>stop_reason</c>. The answer is the one that ends the turn: a text block
/// with <c>end_turn</c>. An aside before a tool is text with <c>tool_use</c>, so the two
/// are told apart exactly — no heights, no thresholds, and a one-line answer counts too.
/// Measured 2026-09-23 over nine turns: the answer line was written 0.25–1.64 s (median
/// 1.13 s) before the <c>Stop</c> hook, about the moment the Code tab shows it.
///
/// Only the structure is read — the line's type, whether it is a subagent's, the stop
/// reason and the kinds of its blocks. The text is never looked at, and a line is parsed
/// at all only when it holds the word <c>end_turn</c>.
/// </summary>
public static class TranscriptAnswers
{
    private static readonly byte[] EndTurn = Encoding.UTF8.GetBytes("\"end_turn\"");

    /// <summary>Whether one line of the transcript is the answer that ends the turn.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> line)
    {
        if (line.IndexOf(EndTurn) < 0) return false;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Signal.Text(root, "type") != "assistant") return false;
            // A subagent's turn ends inside the main one; its end is not the answer.
            if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) return false;
            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return false;
            if (Signal.Text(message, "stop_reason") != "end_turn") return false;
            if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return false;
            foreach (var block in content.EnumerateArray())
                if (block.ValueKind == JsonValueKind.Object && Signal.Text(block, "type") == "text") return true;
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>
/// Follows the transcript of each Claude Code session between its send and its answer. The
/// hooks' <c>turn-start</c> names the file (<see cref="Signal.Transcript"/>); from then on
/// only what is appended is read, four times a second, and the session is let go when the
/// answer is seen or the turn ends. Nothing is read while no turn is running, and nothing
/// at all unless <paramref name="follow"/> says so — "As it arrives" is chosen, which is
/// what the privacy policy promises.
///
/// **The choice is asked at every look, not at the send.** Every turn is kept track of by
/// its path and the file's length at the send, which reads nothing in it; a look reads only
/// while "As it arrives" is on. Asked only at the send, a switch to "As it arrives" in the
/// middle of an answer did nothing until the next message: the turn running then was not
/// followed, and its end ducked after the grace as under "When it's done". Found by Elliot,
/// 2026-09-27.
/// </summary>
public sealed class TranscriptWatcher(Action<Signal> post, Action<string> log, Func<bool>? follow = null)
{
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);

    /// <summary>A line longer than this is a tool's output, never the end of a turn; it is skipped, not buffered.</summary>
    public const int MaxLine = 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<string, Tail> _tails = new(StringComparer.Ordinal);

    private sealed class Tail(string path, long offset)
    {
        public string Path { get; } = path;
        public long Offset { get; set; } = offset;
        public List<byte> Partial { get; } = [];
        public bool Skipping { get; set; }
        /// <summary>The answer line has been read. Set under the tail's own lock.</summary>
        public bool Seen { get; set; }
    }

    /// <summary>
    /// Every signal from the hooks passes here, before the tracker sees it: a send starts
    /// following, an end stops.
    ///
    /// **The end takes one last look first.** Claude Code writes the answer line and runs the
    /// <c>Stop</c> hook as little as 0.2 s apart (measured 2026-09-23: the line lands 0.13 s
    /// after its own timestamp, and the hook can follow at once). A look every 250 ms loses
    /// that race about half the time, and the end then ducks after its grace, 1.2 s later.
    /// Read here, the answer reaches the tracker ahead of the end it came with.
    /// </summary>
    public void Observe(Signal s)
    {
        if (s.Source != ClaudeCodeHooks.Source || s.Session is null) return;
        Tail? ended = null;
        lock (_gate)
        {
            switch (s.Event)
            {
                case "turn-start" when IsTranscript(s.Transcript):
                    _tails[s.Session] = new Tail(s.Transcript!, LengthOf(s.Transcript!));
                    break;
                case "turn-end" when _tails.Remove(s.Session, out var tail):
                    ended = tail;
                    break;
                case "session-end":
                    _tails.Remove(s.Session);
                    break;
            }
        }

        // Seen by a look that then found the session let go: it is ours to say.
        if (ended is not null && Following && (ended.Seen || Answered(ended)))
        {
            log($"answer written ({Short(s.Session)}), read at the end");
            post(new Signal(ClaudeCodeHooks.Source, "answer", s.Session));
        }
    }

    public Task RunAsync(CancellationToken ct) => Task.Run(async () =>
    {
        while (!ct.IsCancellationRequested)
        {
            Poll();
            await Task.Delay(Look, ct).ConfigureAwait(false);
        }
    }, ct);

    /// <summary>One look at every followed transcript. Public for the tests.</summary>
    public void Poll()
    {
        if (!Following) return;
        List<KeyValuePair<string, Tail>> tails;
        lock (_gate) tails = [.. _tails];

        foreach (var (session, tail) in tails)
        {
            if (!Answered(tail)) continue;
            lock (_gate)
            {
                // Let go only if the same turn is still followed: a send in between started a new one.
                if (!_tails.TryGetValue(session, out var now) || now != tail) continue;
                _tails.Remove(session);
            }
            log($"answer written ({Short(session)})");
            post(new Signal(ClaudeCodeHooks.Source, "answer", session));
        }
    }

    /// <summary>"As it arrives" is chosen now: the one gate before any transcript is read.</summary>
    private bool Following => follow?.Invoke() ?? true;

    /// <summary>Reads what was appended since the last look, a line at a time, and says whether the answer is among it.</summary>
    private bool Answered(Tail tail)
    {
        lock (tail) return tail.Seen = tail.Seen || Read(tail);
    }

    private static bool Read(Tail tail)
    {
        try
        {
            using var file = new FileStream(tail.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // Shorter than before: rewritten under us. Start again from where it is now.
            if (file.Length < tail.Offset)
            {
                tail.Offset = file.Length;
                tail.Partial.Clear();
                return false;
            }
            if (file.Length == tail.Offset) return false;

            file.Seek(tail.Offset, SeekOrigin.Begin);
            var buffer = new byte[64 * 1024];
            int n;
            while ((n = file.Read(buffer, 0, buffer.Length)) > 0)
            {
                tail.Offset += n;
                var chunk = buffer.AsSpan(0, n);
                while (chunk.Length > 0)
                {
                    var newline = chunk.IndexOf((byte)'\n');
                    var piece = newline < 0 ? chunk : chunk[..newline];
                    if (!tail.Skipping)
                    {
                        if (tail.Partial.Count + piece.Length > MaxLine)
                        {
                            tail.Skipping = true;
                            tail.Partial.Clear();
                        }
                        else tail.Partial.AddRange(piece);
                    }
                    if (newline < 0) break;

                    var answered = !tail.Skipping && TranscriptAnswers.IsAnswer(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tail.Partial));
                    tail.Partial.Clear();
                    tail.Skipping = false;
                    if (answered) return true;
                    chunk = chunk[(newline + 1)..];
                }
            }
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A path handed over the pipe is only ever opened for reading, and only if it looks like a transcript.</summary>
    private static bool IsTranscript(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);

    private static long LengthOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string Short(string session) => session.Length > 8 ? session[..8] : session;
}
