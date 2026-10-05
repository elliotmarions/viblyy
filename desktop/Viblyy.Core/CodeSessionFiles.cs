using System.Text.Json;

namespace Viblyy;

/// <summary>
/// The end of a turn in Claude Desktop's Code tab, read from the file Claude Desktop keeps
/// for each session: <c>claude-code-sessions\…\local_&lt;id&gt;.json</c> under
/// <see cref="ClaudeDesktopData.Folder"/>. It is for the one case the stop button cannot
/// give: the window minimised, where the tree stands still (<see cref="StopButtonTurns"/>).
///
/// Measured 2026-10-02 on Elliot's PC, a local session in the Code tab, the file read every
/// 0.25 s beside Viblyy's own log:
///
/// <list type="bullet">
/// <item><c>completedTurns</c> went up by one at the end of each turn: 1.2 s and 1.9 s
/// after the stop button went, with the window shown.</item>
/// <item>Minimised at 11:14:25 and shown again at 11:14:50, it went from 16 to 17 at
/// 11:14:36, with the file's own <c>lastActivityAt</c> at 11:14:33. The button stood in the
/// tree the whole time.</item>
/// <item><c>latestUserFrameAt</c> changed about 3 s after a send, and not for a turn that a
/// background task started.</item>
/// </list>
///
/// Three turns, one of them minimised, on one machine. Not measured: a session that runs in
/// the cloud (whether it has a file at all), and two sessions working at once. On a Mac the
/// folder is <c>~/Library/Application Support/Claude/claude-code-sessions</c>, and one
/// minimised turn there (2026-10-04) was counted 3.2 s after the hook's turn-end.
///
/// Nothing is kept but the two numbers. The file also holds the session's title and folder;
/// they are parsed past and never looked at.
/// </summary>
public sealed class CodeSessionFiles : IDisposable
{
    private readonly FileSystemWatcher? _watcher;
    private readonly CodeSessionCounts _counts = new();
    private readonly object _gate = new();
    private int _ended;

    public CodeSessionFiles(Action<string> log, string? folder = null)
    {
        folder ??= Path.Combine(ClaudeDesktopData.Folder, "claude-code-sessions");
        if (!Directory.Exists(folder))
        {
            log($"no Code tab sessions at {folder}; a turn that ends minimised is left until the window is back");
            return;
        }

        _watcher = new FileSystemWatcher(folder, "local_*.json") { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
        _watcher.Created += (_, e) => Read(e.FullPath);
        _watcher.Changed += (_, e) => Read(e.FullPath);
        // A file written beside the old one and moved over it arrives as a rename.
        _watcher.Renamed += (_, e) => Read(e.FullPath);
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>Whether a session has finished a turn since the last call; one true for each.</summary>
    public bool Next()
    {
        lock (_gate)
        {
            if (_ended == 0) return false;
            _ended--;
            return true;
        }
    }

    // On the watcher's thread. A file caught half written is not JSON yet; the write that
    // finishes it raises the event again, and the few tries here cover the one that does not.
    private void Read(string path)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                byte[] bytes;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                }
                if (CodeSessionCounts.In(bytes) is { } read)
                {
                    lock (_gate)
                    {
                        if (_counts.Observe(path, read.Turns, read.SentAt)) _ended++;
                    }
                    return;
                }
            }
            catch (IOException) { }                 // replaced or locked just now
            catch (UnauthorizedAccessException) { }
            Thread.Sleep(50);
        }
    }

    public void Dispose() => _watcher?.Dispose();
}

/// <summary>
/// What the session files say, as they are read: pure, a file's two numbers in and "a turn
/// ended" out.
///
/// A count that went up is a turn that ended, with two exceptions:
///
/// <list type="bullet">
/// <item>The first look at a file says nothing. What it held before is not known.</item>
/// <item>A count that went up in the same write as a new send is the turn before, written
/// late: the file is saved a second or three after what it tells of, and a send can come
/// in between. The turn that was just sent has not ended.</item>
/// </list>
///
/// And only for the session sent to last. Claude Desktop can run several, the window shows
/// the stop button of one, and another one finishing behind it is not the end being waited
/// for. Which session the window shows is not in the files, so the latest send stands in
/// for it.
/// </summary>
public sealed class CodeSessionCounts
{
    private readonly Dictionary<string, (int Turns, long SentAt)> _seen = new(StringComparer.OrdinalIgnoreCase);

    public bool Observe(string file, int turns, long sentAt)
    {
        var known = _seen.TryGetValue(file, out var was);
        _seen[file] = (turns, sentAt);
        if (!known || turns <= was.Turns || sentAt != was.SentAt) return false;
        return _seen.Values.All(other => other.SentAt <= sentAt);
    }

    /// <summary>
    /// <c>completedTurns</c> and <c>latestUserFrameAt</c> at the top of a session file, or null
    /// when it is not one. A session nobody has sent to yet has no <c>latestUserFrameAt</c>,
    /// and it is 0 here.
    /// </summary>
    public static (int Turns, long SentAt)? In(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith("﻿"u8)) json = json[3..];
        int? turns = null;
        long sentAt = 0;
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isTurns = reader.ValueTextEquals("completedTurns"u8);
                var isSent = reader.ValueTextEquals("latestUserFrameAt"u8);
                if (!reader.Read()) return null;
                if (isTurns && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var count)) turns = count;
                else if (isSent && reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var at)) sentAt = at;
                else reader.Skip();
            }
            // Half a file ends before its closing brace, and what was read so far may be old.
            if (reader.TokenType != JsonTokenType.EndObject) return null;
        }
        catch (JsonException)
        {
            return null;
        }
        return turns is { } found ? (found, sentAt) : null;
    }
}
