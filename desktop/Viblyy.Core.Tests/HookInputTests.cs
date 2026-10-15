namespace Viblyy.Tests;

/// <summary>
/// What <c>viblyy signal</c> takes from the JSON a hook hands it: the session, the folder,
/// the transcript's path, and a count of the tasks running in the background. The shapes are
/// those of Claude Code's hooks reference, read 2026-10-12; no real hook input is a fixture.
/// </summary>
public class HookInputTests
{
    [Fact]
    public void A_stop_with_a_task_in_flight_counts_it_and_reads_nothing_else_of_it()
    {
        var read = SignalCommand.ParseHookInput("""
            {"session_id":"abc123","transcript_path":"C:\\Users\\someone\\.claude\\projects\\p\\abc123.jsonl","cwd":"C:\\projekt\\flow",
             "hook_event_name":"Stop","stop_hook_active":false,"last_assistant_message":"Started the build.",
             "background_tasks":[{"id":"task-001","type":"shell","status":"running","description":"build","command":"npm run build"}],
             "session_crons":[]}
            """);

        Assert.Equal(("abc123", @"C:\projekt\flow", @"C:\Users\someone\.claude\projects\p\abc123.jsonl", 1), read);
    }

    [Fact]
    public void A_stop_with_nothing_in_flight_says_none()
    {
        var read = SignalCommand.ParseHookInput("""{"session_id":"abc123","hook_event_name":"Stop","background_tasks":[],"session_crons":[]}""");

        Assert.Equal(0, read.Tasks);
    }

    [Fact]
    public void A_stop_from_a_Claude_Code_that_sends_no_list_says_nothing_of_tasks()
    {
        var read = SignalCommand.ParseHookInput("""{"session_id":"abc123","hook_event_name":"Stop","stop_hook_active":false}""");

        Assert.Equal("abc123", read.Session);
        Assert.Null(read.Tasks);
    }

    [Theory]
    [InlineData("""{"tool_name":"Bash","tool_input":{"command":"npm run build","run_in_background":true},"tool_response":{"stdout":""}}""")]
    [InlineData("""{"tool_name":"Bash","tool_input":{"command":"npm run build"},"tool_response":{"stdout":"","backgroundTaskId":"bi5zx55fr"}}""")]
    [InlineData("""{"tool_name":"Agent","tool_input":{"prompt":"look"},"tool_response":{"status":"async_launched","agentId":"a1"}}""")]
    public void A_tool_call_that_started_a_task_counts_one(string input)
    {
        Assert.Equal(1, SignalCommand.ParseHookInput(input).Tasks);
    }

    [Theory]
    [InlineData("""{"tool_name":"Bash","tool_input":{"command":"dir","run_in_background":false},"tool_response":{"stdout":"a"}}""")]
    [InlineData("""{"tool_name":"Agent","tool_input":{"prompt":"look"},"tool_response":{"status":"completed"}}""")]
    [InlineData("""{"tool_name":"Read","tool_input":{"file_path":"a.txt"},"tool_response":"text"}""")]
    public void A_tool_call_that_ran_to_its_end_says_nothing_of_tasks(string input)
    {
        Assert.Null(SignalCommand.ParseHookInput(input).Tasks);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void What_is_not_a_hooks_input_gives_nothing(string input)
    {
        Assert.Equal((null, null, null, null), SignalCommand.ParseHookInput(input));
    }
}
