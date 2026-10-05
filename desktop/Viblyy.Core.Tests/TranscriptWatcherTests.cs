using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The answer read from Claude Code's transcript: the line that ends the turn with text, and
/// nothing else — not an aside before a tool, not a subagent's end, not a line cut in half by
/// a write that has not finished. The lines here are made up in the transcript's shape; a
/// real transcript is someone's conversation and is never a fixture.
/// </summary>
public class TranscriptWatcherTests : IDisposable
{
    private const string Session = "5e55104e-0000-4000-8000-000000000001";
    private readonly string _dir = Directory.CreateTempSubdirectory("viblyy-transcript-").FullName;
    private readonly List<Signal> _posted = [];

    private static string Assistant(string stop, string blocks, bool sidechain = false) =>
        $$$"""{"type":"assistant","isSidechain":{{{(sidechain ? "true" : "false")}}},"message":{"id":"msg_1","role":"assistant","stop_reason":"{{{stop}}}","content":[{{{blocks}}}]}}""";

    private const string Text = """{"type":"text","text":"made up"}""";
    private const string Thinking = """{"type":"thinking","thinking":"made up"}""";
    private const string ToolUse = """{"type":"tool_use","id":"t1","name":"Bash","input":{}}""";

    private static bool IsAnswer(string line) => TranscriptAnswers.IsAnswer(Encoding.UTF8.GetBytes(line));

    [Fact]
    public void Text_that_ends_the_turn_is_the_answer() => Assert.True(IsAnswer(Assistant("end_turn", Text)));

    [Fact]
    public void Text_before_a_tool_is_an_aside() => Assert.False(IsAnswer(Assistant("tool_use", Text)));

    // The quick filter lets any line holding the word through; the structure decides. An aside
    // whose text is the bare word (JSON escapes any quote around it) must not read as the end.
    [Fact]
    public void An_aside_that_mentions_end_turn_is_still_an_aside() =>
        Assert.False(IsAnswer(Assistant("tool_use", """{"type":"text","text":"end_turn"}""")));

    [Fact]
    public void An_end_without_text_is_not_an_answer() => Assert.False(IsAnswer(Assistant("end_turn", Thinking)));

    [Fact]
    public void A_subagents_end_is_not_the_answer() => Assert.False(IsAnswer(Assistant("end_turn", Text, sidechain: true)));

    [Theory]
    [InlineData("""{"type":"user","message":{"role":"user","content":"say \"end_turn\""}}""")]
    [InlineData("""{"type":"assistant","message":{"stop_reason":"end_turn","content":"not an array"}}""")]
    [InlineData("""{"type":"assistant","message":{"stop_reason":"end_turn",""")]
    [InlineData("""not json "end_turn" """)]
    public void Anything_else_is_not(string line) => Assert.False(IsAnswer(line));

    [Fact]
    public void Follows_a_turn_from_its_send_and_posts_the_answer_once()
    {
        var path = Transcript(Assistant("end_turn", Text) + "\n");   // the turn before
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        watcher.Poll();
        Assert.Empty(_posted);   // what was there before the send is not this turn's answer

        Append(path, Assistant("tool_use", Thinking) + "\n" + Assistant("tool_use", Text + "," + ToolUse) + "\n");
        watcher.Poll();
        Assert.Empty(_posted);

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        watcher.Poll();
        Assert.Equal(new Signal(ClaudeCodeHooks.Source, "answer", Session), Assert.Single(_posted));
    }

    [Fact]
    public void A_line_still_being_written_waits_for_its_end()
    {
        var path = Transcript("");
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        var line = Assistant("end_turn", Text);
        Append(path, line[..40]);
        watcher.Poll();
        Assert.Empty(_posted);

        Append(path, line[40..] + "\n");
        watcher.Poll();
        Assert.Single(_posted);
    }

    [Fact]
    public void The_end_of_the_turn_lets_the_session_go()
    {
        var path = Transcript("");
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-end", Session));

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        Assert.Empty(_posted);
    }

    // The race measured 2026-09-23: the answer line and the Stop hook 0.2 s apart, no look between.
    [Fact]
    public void An_end_that_comes_before_the_next_look_still_finds_the_answer()
    {
        var path = Transcript("");
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-end", Session));

        Assert.Equal(new Signal(ClaudeCodeHooks.Source, "answer", Session), Assert.Single(_posted));
        watcher.Poll();
        Assert.Single(_posted);
    }

    [Fact]
    public void An_answer_a_look_already_said_is_not_said_again_at_the_end()
    {
        var path = Transcript("");
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-end", Session));

        Assert.Single(_posted);
    }

    [Fact]
    public void A_transcript_that_does_not_exist_yet_is_read_from_its_start()
    {
        var path = Path.Combine(_dir, "new-session.jsonl");
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));
        watcher.Poll();

        File.WriteAllText(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        Assert.Single(_posted);
    }

    [Fact]
    public void Nothing_is_read_unless_as_it_arrives_is_chosen()
    {
        var path = Transcript("");
        var watcher = new TranscriptWatcher(_posted.Add, _ => { }, follow: () => false);
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        Assert.Empty(_posted);
    }

    // Found by Elliot, 2026-09-27: a switch in the middle of an answer waited for the next message.
    [Fact]
    public void As_it_arrives_chosen_mid_turn_follows_the_turn_already_running()
    {
        var path = Transcript(Assistant("end_turn", Text) + "\n");   // the turn before
        var asItArrives = false;
        var watcher = new TranscriptWatcher(_posted.Add, _ => { }, follow: () => asItArrives);
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        Append(path, Assistant("tool_use", Text + "," + ToolUse) + "\n");
        watcher.Poll();
        Assert.Empty(_posted);

        asItArrives = true;
        watcher.Poll();
        Assert.Empty(_posted);   // neither the turn before nor the aside is this turn's answer

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        Assert.Equal(new Signal(ClaudeCodeHooks.Source, "answer", Session), Assert.Single(_posted));
    }

    [Fact]
    public void As_it_arrives_chosen_after_the_answer_was_written_finds_it()
    {
        var path = Transcript("");
        var asItArrives = false;
        var watcher = new TranscriptWatcher(_posted.Add, _ => { }, follow: () => asItArrives);
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));

        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        Assert.Empty(_posted);

        asItArrives = true;
        watcher.Poll();
        Assert.Single(_posted);
    }

    [Fact]
    public void When_its_done_chosen_mid_turn_stops_reading_at_once()
    {
        var path = Transcript("");
        var asItArrives = true;
        var watcher = new TranscriptWatcher(_posted.Add, _ => { }, follow: () => asItArrives);
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));
        watcher.Poll();

        asItArrives = false;
        Append(path, Assistant("end_turn", Text) + "\n");
        watcher.Poll();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-end", Session));
        Assert.Empty(_posted);
    }

    [Theory]
    [InlineData("relative/path.jsonl")]
    [InlineData("C:\\Windows\\win.ini")]
    public void Only_a_full_path_to_a_jsonl_is_followed(string path)
    {
        var watcher = Watcher();
        watcher.Observe(new Signal(ClaudeCodeHooks.Source, "turn-start", Session, null, path));
        watcher.Poll();
        Assert.Empty(_posted);
    }

    [Fact]
    public void The_transcript_crosses_the_pipe()
    {
        var sent = new Signal(ClaudeCodeHooks.Source, "turn-start", Session, "C:/work", "C:/Users/someone/.claude/projects/x/y.jsonl");
        Assert.True(Signal.TryParse(sent.ToLine(), out var read, out _));
        Assert.Equal(sent, read);
    }

    private TranscriptWatcher Watcher() => new(_posted.Add, _ => { });

    private string Transcript(string content)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid()}.jsonl");
        File.WriteAllText(path, content);
        return path;
    }

    private static void Append(string path, string text) => File.AppendAllText(path, text);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
