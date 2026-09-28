using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// Codex's session files, for the ChatGPT app and the Codex CLI: a send and an end read from
/// the lines' types, who wrote the file read from its first line, and nothing else. The
/// lines here are made up in the files' shape (measured 2026-09-28); a real session file is
/// someone's conversation and is never a fixture.
/// </summary>
public class CodexWatcherTests : IDisposable
{
    private const string Id = "01a0e7b0-a727-7311-a6b4-e63d38c661cb";
    private readonly string _dir = Directory.CreateTempSubdirectory("viblyy-codex-").FullName;
    private readonly List<Signal> _posted = [];

    // A working folder as the system writes one: the CLI's folder is only kept when it is a
    // full path on the system the app runs on (CodexWatcher.Describe).
    private static readonly string Work = OperatingSystem.IsWindows() ? "C:/work/site" : "/work/site";

    private static string Meta(string originator, string? cwd = null, string source = "\"cli\"", string thread = "user") =>
        $$$"""{"timestamp":"2026-09-28T11:05:14.689Z","type":"session_meta","payload":{"id":"{{{Id}}}","cwd":"{{{cwd ?? Work}}}","originator":"{{{originator}}}","source":{{{source}}},"thread_source":"{{{thread}}}"}}""";

    private static string Event(string type) =>
        $$$"""{"timestamp":"2026-09-28T11:05:14.691Z","type":"event_msg","payload":{"type":"{{{type}}}","turn_id":"t1"}}""";

    private const string Message =
        """{"type":"response_item","payload":{"type":"message","role":"assistant","content":[{"type":"output_text","text":"made up"}]}}""";

    private static CodexRollout.Line Read(string line) => CodexRollout.Read(Encoding.UTF8.GetBytes(line));

    [Fact]
    public void A_task_started_is_a_send_and_a_task_complete_the_end()
    {
        Assert.Equal(CodexRollout.Kind.Start, Read(Event("task_started")).Kind);
        Assert.Equal(CodexRollout.Kind.End, Read(Event("task_complete")).Kind);
    }

    [Fact]
    public void A_stop_is_an_end() => Assert.Equal(CodexRollout.Kind.End, Read(Event("turn_aborted")).Kind);

    [Fact]
    public void The_first_line_says_who_wrote_the_file_and_where()
    {
        var meta = Read(Meta("codex_work_desktop"));
        Assert.Equal(CodexRollout.Kind.Meta, meta.Kind);
        Assert.Equal("codex_work_desktop", meta.Originator);
        Assert.Equal(Work, meta.Cwd);
        Assert.False(meta.Subagent);
    }

    [Theory]
    [InlineData("""{"subagent":"review"}""", "user")]
    [InlineData("\"cli\"", "subagent")]
    public void A_subagents_file_is_said_to_be_one(string source, string thread) =>
        Assert.True(Read(Meta("codex_cli_rs", source: source, thread: thread)).Subagent);

    [Theory]
    [InlineData(Message)]
    // The quick filter lets any line holding the word through; the structure decides.
    [InlineData("""{"type":"response_item","payload":{"type":"message","content":[{"type":"output_text","text":"\"task_complete\""}]}}""")]
    [InlineData("""{"type":"event_msg","payload":{"type":"token_count"}}""")]
    [InlineData("""{"type":"event_msg","payload":"task_complete"}""")]
    [InlineData("""not json "task_started" """)]
    [InlineData("""{"type":"event_msg","payload":{"type":"task_complete",""")]
    public void Anything_else_is_nothing(string line) => Assert.Equal(CodexRollout.Kind.None, Read(line).Kind);

    [Theory]
    [InlineData("codex_work_desktop", CodexRollout.ChatGptSource)]
    [InlineData("codex_cli_rs", CodexRollout.CodexSource)]
    [InlineData("codex_vscode", CodexRollout.CodexSource)]
    [InlineData(null, CodexRollout.CodexSource)]
    public void The_app_is_told_from_the_CLI_by_its_originator(string? originator, string source) =>
        Assert.Equal(source, CodexRollout.SourceOf(originator));

    [Fact]
    public void The_session_is_the_id_at_the_end_of_the_files_name() =>
        Assert.Equal(Id, CodexRollout.SessionOf($@"C:\x\rollout-2026-09-28T13-05-09-{Id}.jsonl"));

    [Fact]
    public void The_folder_is_CODEX_HOME_or_the_profiles()
    {
        var (home, profile) = OperatingSystem.IsWindows() ? (@"D:\codex", @"C:\Users\you") : ("/codex", "/Users/you");
        Assert.Equal(Path.Combine(home, "sessions"), CodexRollout.SessionsFolder(home, profile));
        Assert.Equal(Path.Combine(profile, ".codex", "sessions"), CodexRollout.SessionsFolder(" ", profile));
    }

    [Fact]
    public void A_new_conversation_in_the_app_is_followed_from_its_first_send_to_its_end()
    {
        var path = Rollout(Meta("codex_work_desktop") + "\n" + Event("task_started") + "\n");
        using var watcher = Watcher();
        var now = DateTimeOffset.Now;

        watcher.ScanFolders(now);
        watcher.Poll(now);
        var start = Assert.Single(_posted);
        Assert.Equal(new Signal(CodexRollout.ChatGptSource, "turn-start", Id), start);   // no folder for the app

        File.AppendAllText(path, Message + "\n" + Event("task_complete") + "\n");
        watcher.Poll(now, all: false);
        Assert.Equal(new Signal(CodexRollout.ChatGptSource, "turn-end", Id), _posted[1]);
        Assert.Equal(2, _posted.Count);

        watcher.Poll(now);
        Assert.Equal(2, _posted.Count);   // each line once
    }

    [Fact]
    public void A_file_that_was_there_before_is_not_replayed_but_its_next_turn_is_heard()
    {
        var path = Rollout(Meta("codex_cli_rs") + "\n" + Event("task_started") + "\n" + Event("task_complete") + "\n");
        File.SetCreationTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        using var watcher = Watcher();
        var now = DateTimeOffset.Now;

        watcher.ScanFolders(now);
        watcher.Poll(now);
        Assert.Empty(_posted);

        File.AppendAllText(path, Event("task_started") + "\n");
        watcher.Poll(now);
        // Who wrote it came from the first line, read on its own.
        Assert.Equal(new Signal(CodexRollout.CodexSource, "turn-start", Id, Work), Assert.Single(_posted));
    }

    [Fact]
    public void A_line_is_read_only_once_it_is_whole()
    {
        var path = Rollout(Meta("codex_cli_rs") + "\n");
        using var watcher = Watcher();
        var now = DateTimeOffset.Now;
        watcher.ScanFolders(now);

        var line = Event("task_started");
        File.AppendAllText(path, line[..20]);
        watcher.Poll(now);
        Assert.Empty(_posted);

        File.AppendAllText(path, line[20..] + "\n");
        watcher.Poll(now);
        Assert.Equal("turn-start", Assert.Single(_posted).Event);
    }

    [Fact]
    public void A_subagents_turns_are_not_heard()
    {
        Rollout(Meta("codex_cli_rs", thread: "subagent") + "\n" + Event("task_started") + "\n" + Event("task_complete") + "\n");
        using var watcher = Watcher();
        var now = DateTimeOffset.Now;
        watcher.ScanFolders(now);
        watcher.Poll(now);
        Assert.Empty(_posted);
    }

    [Fact]
    public void Without_a_sessions_folder_nothing_is_read()
    {
        using var watcher = new CodexWatcher(_posted.Add, _ => { }, Path.Combine(_dir, "missing"));
        var now = DateTimeOffset.Now;
        watcher.ScanFolders(now);
        watcher.Poll(now);
        Assert.Empty(_posted);
    }

    private CodexWatcher Watcher() => new(_posted.Add, _ => { }, _dir);

    /// <summary>A session file in today's folder, where Codex puts one.</summary>
    private string Rollout(string content)
    {
        var now = DateTimeOffset.Now;
        var day = Path.Combine(_dir, now.ToString("yyyy"), now.ToString("MM"), now.ToString("dd"));
        Directory.CreateDirectory(day);
        var path = Path.Combine(day, $"rollout-2026-09-28T13-05-09-{Id}.jsonl");
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
