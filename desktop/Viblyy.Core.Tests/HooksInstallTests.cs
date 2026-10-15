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

    // Found in the security review of 2026-10-06. The command's double quotes carry a space,
    // and Bash still runs what a $( ) or a pair of backticks holds between them.
    [Theory]
    [InlineData(@"C:\Tools\$(calc)\viblyy.exe", null)]
    [InlineData(@"C:\Tools\`calc`\viblyy.exe", null)]
    [InlineData("/mnt/c/Tools/a\"b/viblyy.exe", "Ubuntu")]
    [InlineData("/mnt/c/Tools/viblyy.exe", "Ubuntu$(calc)")]
    public void A_path_a_shell_would_run_gets_no_hooks(string exe, string? wsl)
    {
        Assert.Null(ClaudeCodeHooks.Merge(null, exe, out var problem, wsl));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    // A $ alone runs nothing, and an archive program's temporary folder has one (Gone, below).
    [Fact]
    public void A_dollar_on_its_own_is_only_a_letter_in_a_name()
    {
        Assert.True(ClaudeCodeHooks.CanBeQuoted(@"C:\Users\a\AppData\Local\Temp\Rar$EXa21628.23500\viblyy.exe"));
        Assert.True(ClaudeCodeHooks.CanBeQuoted(Exe));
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

    // ---- hooks that run an exe that is gone (2026-10-02)

    private const string Gone = "C:/Users/a/AppData/Local/Temp/Rar$EXa21628.23500/viblyy.exe";

    /// <summary>A settings path in a folder of its own, and the file as it was left, or "" for none.</summary>
    private static string InFolder(Action<string> with)
    {
        var folder = Path.Combine(Path.GetTempPath(), "viblyy-hooks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, ".claude", "settings.json");
            with(path);
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Hooks_that_run_an_exe_that_is_gone_are_pointed_at_this_one()
    {
        var after = InFolder(path =>
        {
            Assert.True(ClaudeCodeHooks.Install(path, Gone).Ok);

            var outcome = ClaudeCodeHooks.Repair(path, Moved, out var gone, exists: _ => false);

            Assert.NotNull(outcome);
            Assert.True(outcome.Ok);
            Assert.Equal(Gone, gone);
        });

        Assert.DoesNotContain("Rar$EXa", after);
        Assert.Equal(new[] { "D:/Tools/viblyy.exe" }, HooksStatus.Programs(after));
    }

    [Fact]
    public void Hooks_that_run_another_exe_that_is_still_there_are_left_alone()
    {
        InFolder(path =>
        {
            Assert.True(ClaudeCodeHooks.Install(path, Exe).Ok);
            var before = File.ReadAllText(path);

            Assert.Null(ClaudeCodeHooks.Repair(path, Moved, out var gone, exists: _ => true));

            Assert.Null(gone);
            Assert.Equal(before, File.ReadAllText(path));
        });
    }

    [Fact]
    public void Hooks_that_already_run_this_exe_are_not_written_again()
    {
        InFolder(path =>
        {
            Assert.True(ClaudeCodeHooks.Install(path, Exe).Ok);
            var before = File.ReadAllText(path);

            // Whatever the file system says of it: the same line again would mend nothing.
            Assert.Null(ClaudeCodeHooks.Repair(path, Exe, out _, exists: _ => false));

            Assert.Equal(before, File.ReadAllText(path));
        });
    }

    [Fact]
    public void A_file_with_no_hooks_of_ours_is_not_given_any()
    {
        InFolder(path =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            const string theirs = """{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ] } }""";
            File.WriteAllText(path, theirs);

            Assert.Null(ClaudeCodeHooks.Repair(path, Moved, out _, exists: _ => false));

            Assert.Equal(theirs, File.ReadAllText(path));
        });
    }

    [Fact]
    public void No_settings_file_is_nothing_to_mend()
    {
        var after = InFolder(path => Assert.Null(ClaudeCodeHooks.Repair(path, Moved, out _, exists: _ => false)));
        Assert.Equal("", after);
    }

    [Fact]
    public void The_hooks_written_for_WSL_are_not_asked_about()
    {
        // Their path is the one Linux sees; Windows has no answer for it.
        var settings = ClaudeCodeHooks.Merge(null, "/mnt/c/Users/a/Viblyy/viblyy.exe", out _, wsl: "Ubuntu")!;
        Assert.Empty(HooksStatus.Programs(settings));
    }

    [Fact]
    public void A_command_pasted_without_quotes_is_read_to_its_first_space()
    {
        const string byHand = """{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "C:/Tools/viblyy.exe signal turn-end --source claude-code" } ] } ] } }""";
        Assert.Equal(new[] { "C:/Tools/viblyy.exe" }, HooksStatus.Programs(byHand));
    }
}
