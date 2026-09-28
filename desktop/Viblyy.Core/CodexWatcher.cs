using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Viblyy;

/// <summary>
/// What one line of a Codex session file says, read by structure only.
///
/// Codex writes every conversation to a JSONL file of its own under
/// <c>%USERPROFILE%\.codex\sessions\YYYY\MM\DD\rollout-&lt;time&gt;-&lt;id&gt;.jsonl</c>. The
/// ChatGPT app for Windows is Codex (package <c>OpenAI.Codex</c>) and writes the same files as
/// the Codex CLI. Measured 2026-09-28 over three turns in the app, in front, covered and
/// minimised (docs/architecture.md, "The ChatGPT app for Windows"): each turn wrote an
/// <c>event_msg</c> whose payload is <c>task_started</c> when it began and
/// <c>task_complete</c> when it ended, in every window state, 0.6 s after the final message.
///
/// The first line, <c>session_meta</c>, says which program wrote the file
/// (<c>originator</c>), the folder it runs in, and whether the conversation is the person's
/// own or a subagent's. Only those fields and the lines' types are read. The conversation's
/// text is in the same file and is never looked at, and a line is parsed at all only when it
/// holds one of the four words below.
/// </summary>
public static class CodexRollout
{
    /// <summary>The ChatGPT app for Windows. It has no folder to show; it is named after the app.</summary>
    public const string ChatGptSource = "chatgpt";

    /// <summary>Codex anywhere else: the CLI or an editor. Named after its folder, like Claude Code.</summary>
    public const string CodexSource = "codex";

    public enum Kind { None, Meta, Start, End }

    /// <summary>One line: its kind, and for the first line who wrote the file and where.</summary>
    public readonly record struct Line(Kind Kind, string? Cwd = null, string? Originator = null, bool Subagent = false)
    {
        public static readonly Line Nothing = new(CodexRollout.Kind.None);
    }

    private static readonly byte[] SessionMeta = Encoding.UTF8.GetBytes("\"session_meta\"");
    private static readonly byte[] TaskStarted = Encoding.UTF8.GetBytes("\"task_started\"");
    private static readonly byte[] TaskComplete = Encoding.UTF8.GetBytes("\"task_complete\"");
    private static readonly byte[] TurnAborted = Encoding.UTF8.GetBytes("\"turn_aborted\"");

    /// <summary>
    /// The folder Codex keeps its sessions in: <c>CODEX_HOME</c> if it is set, as the CLI
    /// reads it, and otherwise <c>.codex</c> in the user's profile. Whether the app reads
    /// <c>CODEX_HOME</c> too is not measured.
    /// </summary>
    public static string SessionsFolder(string? codexHome = null, string? profile = null)
    {
        codexHome ??= Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrWhiteSpace(codexHome) && Path.IsPathFullyQualified(codexHome))
            return Path.Combine(codexHome, "sessions");
        profile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, ".codex", "sessions");
    }

    /// <summary>
    /// The app's originator was <c>codex_work_desktop</c> in the measured run. The CLI's and
    /// the editors' are not measured; anything that names the desktop is taken for the app.
    /// </summary>
    public static string SourceOf(string? originator) =>
        originator is not null && originator.Contains("desktop", StringComparison.OrdinalIgnoreCase) ? ChatGptSource : CodexSource;

    private static readonly Regex IdAtEnd = new(
        @"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.jsonl$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The conversation's id, from the end of the file's name; the name itself if it has none.</summary>
    public static string SessionOf(string path)
    {
        var name = Path.GetFileName(path);
        var match = IdAtEnd.Match(name);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : Path.GetFileNameWithoutExtension(name);
    }

    public static bool IsRollout(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("rollout-", StringComparison.OrdinalIgnoreCase) &&
               name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);
    }

    public static Line Read(ReadOnlySpan<byte> line)
    {
        if (line.IndexOf(SessionMeta) < 0 && line.IndexOf(TaskStarted) < 0 &&
            line.IndexOf(TaskComplete) < 0 && line.IndexOf(TurnAborted) < 0)
            return Line.Nothing;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Line.Nothing;
            if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return Line.Nothing;

            switch (Signal.Text(root, "type"))
            {
                case "session_meta":
                    return new Line(Kind.Meta, Signal.Text(payload, "cwd"), Signal.Text(payload, "originator"), IsSubagent(payload));
                case "event_msg":
                    return Signal.Text(payload, "type") switch
                    {
                        "task_started" => new Line(Kind.Start),
                        // A stop ends the wait for the answer as an answer does: the music goes
                        // down on it (architecture.md, "A stop is not the end of an answer").
                        "task_complete" or "turn_aborted" => new Line(Kind.End),
                        _ => Line.Nothing,
                    };
                default:
                    return Line.Nothing;
            }
        }
        catch (JsonException)
        {
            return Line.Nothing;
        }
    }

    /// <summary>
    /// A subagent's turns run inside the person's own, and their ends are not the answer. The
    /// measured file said <c>"thread_source":"user"</c>; a <c>source</c> that is an object
    /// (Codex's <c>{"subagent": …}</c>) or any other thread source is not the person's.
    /// </summary>
    private static bool IsSubagent(JsonElement payload)
    {
        if (payload.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object) return true;
        var thread = Signal.Text(payload, "thread_source");
        return thread is not null && thread != "user";
    }
}

/// <summary>
/// Follows Codex's session files, for the ChatGPT app for Windows and the Codex CLI: a
/// <c>task_started</c> is a send and a <c>task_complete</c> the end, the same two words the
/// hooks give for Claude Code. It works minimised, where the app's "Stoppa" button stands
/// still as Claude Desktop's does, and in every language, where the button's name follows
/// the app's.
///
/// **Which files.** The files of the last <see cref="Recent"/> days, looked for every
/// <see cref="Scan"/> in their day folders, and any file a <see cref="FileSystemWatcher"/>
/// reports written. A new file is read from its start, so its first send is heard; one
/// that was there already is read from its end, so turns from before Viblyy started are
/// not replayed. The watcher alone is not enough: Windows updates an open file's size in
/// its folder late, and Codex keeps the file open, so a file's length is taken from the
/// file itself, as <see cref="TranscriptWatcher"/> does.
///
/// **How often.** Up to <see cref="FewFiles"/> files are all read every <see cref="Look"/>.
/// Beyond that, a file that has grown in the last <see cref="Busy"/> is read every
/// <see cref="Look"/>, the others at each scan. A send starts a turn that runs for seconds
/// at least, and its end ducks after the grace anyway.
///
/// It needs no hook and no setting: with no <c>.codex</c> folder it looks again once a scan
/// and reads nothing.
/// </summary>
public sealed class CodexWatcher(Action<Signal> post, Action<string> log, string? folder = null) : IDisposable
{
    public static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan Scan = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Busy = TimeSpan.FromMinutes(10);
    public const int Recent = 2;

    /// <summary>Up to this many followed files, every one is read at every look.</summary>
    public const int FewFiles = 32;

    /// <summary>A file made this recently is read from its start: it is a new conversation.</summary>
    public static readonly TimeSpan New = TimeSpan.FromSeconds(30);

    /// <summary>A line longer than this is a tool's output or the instructions, never a turn's word; it is skipped.</summary>
    public const int MaxLine = TranscriptWatcher.MaxLine;

    private readonly string _folder = folder ?? CodexRollout.SessionsFolder();
    private readonly object _gate = new();
    private readonly Dictionary<string, Tail> _tails = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _written = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private bool _said;

    private sealed class Tail(string path, long offset)
    {
        public string Path { get; } = path;
        public long Offset { get; set; } = offset;
        public List<byte> Partial { get; } = [];
        public bool Skipping { get; set; }
        public string Session { get; } = CodexRollout.SessionOf(path);
        public string Source { get; set; } = CodexRollout.CodexSource;
        public string? Cwd { get; set; }
        public bool Subagent { get; set; }
        public DateTimeOffset Grew { get; set; }
    }

    public Task RunAsync(CancellationToken ct) => Task.Run(async () =>
    {
        var nextScan = DateTimeOffset.MinValue;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var now = DateTimeOffset.Now;
                var full = now >= nextScan;
                if (full)
                {
                    ScanFolders(now);
                    nextScan = now + Scan;
                }
                Poll(now, full);
                await Task.Delay(Look, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Dispose();
        }
    }, ct);

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    /// <summary>Finds the files to follow: the recent day folders, and what the watcher saw written. Public for the tests.</summary>
    public void ScanFolders(DateTimeOffset now)
    {
        if (!Directory.Exists(_folder))
        {
            if (_watcher is not null) { _watcher.Dispose(); _watcher = null; }
            return;
        }
        if (_watcher is null) Watch();
        if (!_said)
        {
            _said = true;
            log($"following Codex's sessions in {_folder}");
        }

        for (var day = 0; day <= Recent; day++)
        {
            var date = now.AddDays(-day);
            var dir = Path.Combine(_folder, date.ToString("yyyy"), date.ToString("MM"), date.ToString("dd"));
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var path in Directory.EnumerateFiles(dir, "rollout-*.jsonl")) Follow(path, now);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        List<string> written;
        lock (_gate)
        {
            written = [.. _written];
            _written.Clear();
        }
        foreach (var path in written) Follow(path, now, written: true);

        // Let go of what has not grown for longer than the scan looks back.
        lock (_gate)
            foreach (var stale in _tails.Values.Where(t => now - t.Grew > TimeSpan.FromDays(Recent + 1)).ToList())
                _tails.Remove(stale.Path);
    }

    /// <summary>One read of the files that are due. Public for the tests.</summary>
    public void Poll(DateTimeOffset now, bool all = true)
    {
        List<Tail> tails;
        lock (_gate) tails = [.. _tails.Values];
        // A few files are all read at every look. The folder's date of an open file stands
        // still (see the class), so a conversation taken up again after a while looked idle,
        // and its first send was heard only at the next scan: 4.6 s late, live 2026-09-28.
        var few = tails.Count <= FewFiles;
        foreach (var tail in tails)
        {
            if (!all && !few && now - tail.Grew > Busy) continue;
            foreach (var line in Read(tail, now)) Say(tail, line);
        }
    }

    private void Watch()
    {
        try
        {
            var w = new FileSystemWatcher(_folder, "rollout-*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler seen = (_, e) => { lock (_gate) _written.Add(e.FullPath); };
            w.Created += seen;
            w.Changed += seen;
            w.Renamed += (_, e) => { lock (_gate) _written.Add(e.FullPath); };
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The scans still find the recent files.
            log($"cannot watch {_folder}: {e.Message}");
        }
    }

    /// <summary>
    /// <paramref name="written"/>: the watcher saw it written, so it is in use now, whatever
    /// its folder's date says. An older conversation taken up again writes to its old file.
    /// </summary>
    private void Follow(string path, DateTimeOffset now, bool written = false)
    {
        if (!CodexRollout.IsRollout(path)) return;
        lock (_gate)
            if (_tails.ContainsKey(path)) return;

        var info = new FileInfo(path);
        if (!info.Exists) return;
        var fresh = now - new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero) <= New;
        var grew = fresh || written ? now : new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        var tail = new Tail(path, fresh ? 0 : LengthOf(path)) { Grew = grew };

        // Who wrote it, from its first line. A new file's first line is read with the rest.
        if (!fresh) Describe(tail, FirstLine(path));

        lock (_gate) _tails.TryAdd(path, tail);
    }

    private void Say(Tail tail, CodexRollout.Line line)
    {
        switch (line.Kind)
        {
            case CodexRollout.Kind.Meta:
                Describe(tail, line);
                return;
            case CodexRollout.Kind.Start or CodexRollout.Kind.End when !tail.Subagent:
                var ev = line.Kind == CodexRollout.Kind.Start ? "turn-start" : "turn-end";
                log($"{ev} ({tail.Source} {TrayText.Short(tail.Session)})");
                post(new Signal(tail.Source, ev, tail.Session, tail.Cwd));
                return;
        }
    }

    private static void Describe(Tail tail, CodexRollout.Line meta)
    {
        if (meta.Kind != CodexRollout.Kind.Meta) return;
        tail.Source = CodexRollout.SourceOf(meta.Originator);
        tail.Subagent = meta.Subagent;
        // The app makes a folder per conversation and names it after the prompt; it is not
        // shown. The CLI's folder is where someone works, and names the session as Claude Code's does.
        tail.Cwd = tail.Source == CodexRollout.CodexSource && Path.IsPathFullyQualified(meta.Cwd ?? "") ? meta.Cwd : null;
    }

    /// <summary>What was appended since the last read, a line at a time.</summary>
    private static List<CodexRollout.Line> Read(Tail tail, DateTimeOffset now)
    {
        var lines = new List<CodexRollout.Line>();
        lock (tail)
        {
            try
            {
                using var file = new FileStream(tail.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // Shorter than before: rewritten under us. Start again from where it is now.
                if (file.Length < tail.Offset)
                {
                    tail.Offset = file.Length;
                    tail.Partial.Clear();
                    return lines;
                }
                if (file.Length == tail.Offset) return lines;

                tail.Grew = now;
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

                        if (!tail.Skipping)
                        {
                            var line = CodexRollout.Read(CollectionsMarshal.AsSpan(tail.Partial));
                            if (line.Kind != CodexRollout.Kind.None) lines.Add(line);
                        }
                        tail.Partial.Clear();
                        tail.Skipping = false;
                        chunk = chunk[(newline + 1)..];
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return lines;
    }

    /// <summary>The first line, if it is the session's description and not longer than <see cref="MaxLine"/>.</summary>
    private static CodexRollout.Line FirstLine(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var line = new List<byte>();
            var buffer = new byte[64 * 1024];
            int n;
            while ((n = file.Read(buffer, 0, buffer.Length)) > 0)
            {
                var chunk = buffer.AsSpan(0, n);
                var newline = chunk.IndexOf((byte)'\n');
                if (line.Count + (newline < 0 ? n : newline) > MaxLine) return CodexRollout.Line.Nothing;
                line.AddRange(newline < 0 ? chunk : chunk[..newline]);
                if (newline >= 0) break;
            }
            return CodexRollout.Read(CollectionsMarshal.AsSpan(line));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CodexRollout.Line.Nothing;
        }
    }

    private static long LengthOf(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
