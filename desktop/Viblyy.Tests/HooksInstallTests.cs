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
}
