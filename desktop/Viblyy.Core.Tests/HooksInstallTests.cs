using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy.Tests;

public class HooksInstallTests
{
    private const string Exe = @"C:\Users\a\Viblyy\viblyy.exe";
    private const string Moved = @"D:\Tools\viblyy.exe";

    private static JsonObject Merged(string? before, string exe = Exe)
    {
        var after = ClaudeCodeHooks.Merge(before, exe, out var problem);
        Assert.Null(problem);
        Assert.NotNull(after);
        return JsonNode.Parse(after)!.AsObject();
    }

    private static List<string> Commands(JsonObject settings, string hook) =>
        settings["hooks"]![hook]!.AsArray()
            .SelectMany(e => e!["hooks"]!.AsArray())
            .Select(c => c!["command"]!.GetValue<string>())
            .ToList();

    [Fact]
    public void No_file_yet_gets_the_six_hooks()
    {
        var settings = Merged(null);

        Assert.Equal(ClaudeCodeHooks.Map.Select(m => m.Hook).Order(), settings["hooks"]!.AsObject().Select(p => p.Key).Order());
        Assert.True(HooksStatus.HasViblyy(settings.ToJsonString()));
    }

    [Fact]
    public void Other_settings_stay_as_they_were()
    {
        var settings = Merged("""{ "agentPushNotifEnabled": true, "model": "opus", "permissions": { "allow": ["Bash(ls)"] } }""");

        Assert.True(settings["agentPushNotifEnabled"]!.GetValue<bool>());
        Assert.Equal("opus", settings["model"]!.GetValue<string>());
        Assert.Equal("Bash(ls)", settings["permissions"]!["allow"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Someone_elses_hook_on_the_same_event_stays_and_comes_first()
    {
        var settings = Merged("""
            { "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ] } }
            """);

        var stop = Commands(settings, "Stop");
        Assert.Equal(2, stop.Count);
        Assert.Equal("say done", stop[0]);
        Assert.Contains("signal turn-end --source claude-code", stop[1]);
    }

    [Fact]
    public void Connecting_twice_leaves_one_set()
    {
        var once = Merged(null);
        var twice = Merged(once.ToJsonString());

        Assert.All(ClaudeCodeHooks.Map, m => Assert.Single(Commands(twice, m.Hook)));
    }

    [Fact]
    public void Connecting_again_after_a_move_points_at_the_new_place()
    {
        var before = Merged(null).ToJsonString();
        var after = Merged(before, Moved);

        var stop = Assert.Single(Commands(after, "Stop"));
        Assert.StartsWith("\"D:/Tools/viblyy.exe\"", stop);
    }

    [Fact]
    public void An_entry_that_mixes_ours_and_someone_elses_keeps_theirs()
    {
        var ours = ClaudeCodeHooks.Command(Exe, "turn-end");
        var settings = Merged($$"""
            { "hooks": { "Stop": [ { "hooks": [
                { "type": "command", "command": "say done" },
                { "type": "command", "command": {{JsonSerializer.Serialize(ours)}} } ] } ] } }
            """);

        var stop = Commands(settings, "Stop");
        Assert.Equal(new[] { "say done", ours }, stop);
        Assert.Equal(2, settings["hooks"]!["Stop"]!.AsArray().Count);
    }

    [Fact]
    public void The_matcher_is_written_for_the_permission_prompt()
    {
        var settings = Merged(null);

        Assert.Equal("permission_prompt", settings["hooks"]!["Notification"]![0]!["matcher"]!.GetValue<string>());
    }

    [Fact]
    public void Quotes_are_written_as_quotes()
    {
        var after = ClaudeCodeHooks.Merge(null, Exe, out _)!;

        Assert.DoesNotContain("\\u0022", after);
        Assert.Contains("\\\"C:/Users/a/Viblyy/viblyy.exe\\\" signal", after);
    }

    [Theory]
    [InlineData("{ \"model\": \"opus\" // mine\n}")]
    [InlineData("""{ "model": "opus", }""")]
    [InlineData("not json")]
    [InlineData("""[1, 2]""")]
    [InlineData("""{ "hooks": [] }""")]
    [InlineData("""{ "hooks": { "Stop": {} } }""")]
    public void A_file_it_cannot_write_back_whole_is_left_alone(string before)
    {
        Assert.Null(ClaudeCodeHooks.Merge(before, Exe, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Fact]
    public void Install_keeps_the_first_version_beside_it_and_never_overwrites_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, """{ "model": "opus" }""");

            Assert.True(ClaudeCodeHooks.Install(path, Exe).Ok);
            Assert.True(ClaudeCodeHooks.Install(path, Moved).Ok);

            Assert.Equal("""{ "model": "opus" }""", File.ReadAllText(path + ".before-viblyy"));
            Assert.True(HooksStatus.IsInstalled(path));
            Assert.False(File.Exists(path + ".viblyy.tmp"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Install_leaves_a_file_it_cannot_read_untouched()
    {
        var folder = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "settings.json");
            const string before = "{ \"model\": \"opus\", // mine\n}";
            File.WriteAllText(path, before);

            Assert.False(ClaudeCodeHooks.Install(path, Exe).Ok);

            Assert.Equal(before, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".before-viblyy"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Install_makes_the_folder_when_Claude_Code_has_never_run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, ".claude", "settings.json");

            Assert.True(ClaudeCodeHooks.Install(path, Exe).Ok);
            Assert.True(HooksStatus.IsInstalled(path));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // ---------------------------------------------------------------- disconnecting
    // An uninstall cannot reach Claude Code's settings, so the hooks stayed behind calling an
    // exe that was gone. Disconnect takes them out while Viblyy is still there to do it.

    private static string Removed(string before)
    {
        var after = ClaudeCodeHooks.Remove(before, out var problem);
        Assert.Null(problem);
        Assert.NotNull(after);
        return after;
    }

    [Fact]
    public void Disconnecting_what_connecting_added_leaves_no_hooks_at_all()
    {
        var connected = ClaudeCodeHooks.Merge(null, Exe, out _)!;
        var after = JsonNode.Parse(Removed(connected))!.AsObject();

        Assert.False(HooksStatus.HasViblyy(after.ToJsonString()));
        Assert.Null(after["hooks"]);
    }

    [Fact]
    public void Disconnecting_leaves_everything_else_as_it_was()
    {
        var before = """
            { "model": "opus",
              "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ],
                         "PreToolUse": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "check.sh" } ] } ] } }
            """;
        var connected = ClaudeCodeHooks.Merge(before, Exe, out _)!;
        var after = JsonNode.Parse(Removed(connected))!.AsObject();

        Assert.Equal("opus", after["model"]!.GetValue<string>());
        Assert.Equal(new[] { "say done" }, Commands(after, "Stop"));
        Assert.Equal(new[] { "check.sh" }, Commands(after, "PreToolUse"));
        Assert.False(HooksStatus.HasViblyy(after.ToJsonString()));
        // Only the events Viblyy emptied are gone.
        Assert.Equal(new[] { "PreToolUse", "Stop" }, after["hooks"]!.AsObject().Select(p => p.Key).Order());
    }

    [Fact]
    public void A_command_of_someone_else_beside_ours_in_one_entry_stays()
    {
        var before = $$"""
            { "hooks": { "Stop": [ { "hooks": [
                { "type": "command", "command": "say done" },
                { "type": "command", "command": "{{ClaudeCodeHooks.Command(Exe, "turn-end").Replace("\"", "\\\"")}}" } ] } ] } }
            """;
        var after = JsonNode.Parse(Removed(before))!.AsObject();
        Assert.Equal(new[] { "say done" }, Commands(after, "Stop"));
    }

    [Fact]
    public void An_older_viblyys_hook_on_an_event_the_map_no_longer_has_goes_too()
    {
        var before = $$"""
            { "hooks": { "SubagentStop": [ { "hooks": [ { "type": "command", "command": "{{ClaudeCodeHooks.Command(Moved, "turn-end").Replace("\"", "\\\"")}}" } ] } ] } }
            """;
        Assert.False(HooksStatus.HasViblyy(Removed(before)));
    }

    [Fact]
    public void An_empty_event_someone_left_is_not_taken_out()
    {
        var before = """{ "hooks": { "Stop": [] } }""";
        Assert.Equal(before, Removed(before));
    }

    [Fact]
    public void A_file_with_none_of_ours_comes_back_exactly_as_it_was()
    {
        const string before = """{ "model": "opus",   "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ] } }""";
        Assert.Equal(before, Removed(before));
    }

    [Fact]
    public void A_file_that_is_not_plain_JSON_is_left_alone_for_disconnecting_too()
    {
        Assert.Null(ClaudeCodeHooks.Remove("{ // comment\n }", out var problem));
        Assert.Contains("left it alone", problem ?? "");
    }

    [Fact]
    public void Uninstall_writes_the_file_without_ours_and_says_so()
    {
        var folder = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, ".claude", "settings.json");
            Assert.True(ClaudeCodeHooks.Install(path, Exe).Ok);

            var outcome = ClaudeCodeHooks.Uninstall(path);

            Assert.True(outcome.Ok);
            Assert.Contains("disconnected", outcome.Message);
            Assert.False(HooksStatus.IsInstalled(path));
            Assert.False(File.Exists(path + ".viblyy.tmp"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Uninstall_with_no_settings_file_has_nothing_to_do()
    {
        var path = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"), "settings.json");
        var outcome = ClaudeCodeHooks.Uninstall(path);
        Assert.True(outcome.Ok);
        Assert.False(File.Exists(path));
    }
}
