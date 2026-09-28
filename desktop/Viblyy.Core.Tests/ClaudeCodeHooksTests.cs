using System.Text.Json;

namespace Viblyy.Tests;

public class ClaudeCodeHooksTests
{
    private const string Exe = @"C:\Program Files\Viblyy\viblyy.exe";

    private static JsonElement Hooks() =>
        JsonDocument.Parse(ClaudeCodeHooks.Settings(Exe)).RootElement.GetProperty("hooks");

    private static string CommandOf(JsonElement hooks, string hook) =>
        hooks.GetProperty(hook)[0].GetProperty("hooks")[0].GetProperty("command").GetString()!;

    [Fact]
    public void The_block_has_the_six_hooks_the_plan_names()
    {
        var names = Hooks().EnumerateObject().Select(p => p.Name).Order();

        Assert.Equal(new[] { "Notification", "PermissionRequest", "PostToolUse", "SessionEnd", "Stop", "UserPromptSubmit" }, names);
    }

    [Theory]
    [InlineData("UserPromptSubmit", "turn-start")]
    [InlineData("Stop", "turn-end")]
    [InlineData("PermissionRequest", "waiting")]
    [InlineData("Notification", "waiting")]
    [InlineData("PostToolUse", "resumed")]
    [InlineData("SessionEnd", "session-end")]
    public void Each_hook_sends_its_word(string hook, string ev) =>
        Assert.Equal($"\"C:/Program Files/Viblyy/viblyy.exe\" signal {ev} --source claude-code", CommandOf(Hooks(), hook));

    [Fact]
    public void Every_word_the_hooks_send_is_one_the_inbox_accepts() =>
        Assert.All(ClaudeCodeHooks.Map, m => Assert.Contains(m.Event, Signal.Events));

    [Fact]
    public void Only_the_permission_prompt_counts_as_waiting()
    {
        var hooks = Hooks();

        Assert.Equal("permission_prompt", hooks.GetProperty("Notification")[0].GetProperty("matcher").GetString());
        Assert.False(hooks.GetProperty("Stop")[0].TryGetProperty("matcher", out _));
    }

    /// <summary>
    /// Git Bash reads a backslash as an escape, so <c>C:\Tools\viblyy.exe</c> would arrive as
    /// <c>C:Toolsviblyy.exe</c> and every hook would fail without a word.
    /// </summary>
    [Fact]
    public void The_path_has_no_backslash_for_a_shell_to_eat() =>
        Assert.DoesNotContain('\\', ClaudeCodeHooks.Command(@"C:\Tools\viblyy.exe", "turn-end"));

    [Fact]
    public void A_path_with_spaces_is_quoted() =>
        Assert.StartsWith("\"C:/Program Files/", ClaudeCodeHooks.Command(Exe, "turn-end"));
}
