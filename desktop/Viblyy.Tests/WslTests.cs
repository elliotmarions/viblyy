using System.Text.Json.Nodes;

namespace Viblyy.Tests;

/// <summary>
/// Claude Code in WSL: the paths between Windows and Linux, the default user's home, the
/// hooks as a Linux shell runs them, and what Settings says. The files are made up in the
/// shape WSL writes them; no distribution is started here.
/// </summary>
public class WslTests
{
    private const string Alias = @"C:\Users\ellio\AppData\Local\Microsoft\WindowsApps\viblyy.exe";

    private const string Passwd = """
        root:x:0:0:root:/root:/bin/bash
        daemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin
        elliot:x:1000:1000:,,,:/home/elliot:/bin/bash
        """;

    [Fact]
    public void A_Windows_path_is_under_the_mount_root_with_the_drive_in_lower_case() =>
        Assert.Equal("/mnt/c/Users/ellio/AppData/Local/Microsoft/WindowsApps/viblyy.exe", Wsl.ToLinux(Alias));

    [Fact]
    public void A_mount_root_moved_by_wsl_conf_moves_the_path() =>
        Assert.Equal("/c/Users/ellio/AppData/Local/Microsoft/WindowsApps/viblyy.exe", Wsl.ToLinux(Alias, Wsl.MountRootIn("[automount]\nroot = /\n")));

    [Theory]
    [InlineData(null, "/mnt/")]
    [InlineData("", "/mnt/")]
    [InlineData("[automount]\nroot=/win", "/win/")]
    [InlineData("[automount]\r\n# a comment\r\nroot = \"/drives/\"\r\n", "/drives/")]
    [InlineData("[boot]\nroot = /elsewhere\n", "/mnt/")]
    public void The_mount_root_is_read_from_its_own_section_only(string? conf, string root) =>
        Assert.Equal(root, Wsl.MountRootIn(conf));

    [Fact]
    public void The_default_user_named_in_wsl_conf_wins_over_the_uid()
    {
        var user = Wsl.DefaultUser("[boot]\nsystemd=true\n\n[user]\ndefault = elliot\n");

        Assert.Equal("elliot", user);
        Assert.Equal("/home/elliot", Wsl.HomeOf(Passwd, user, 0));
    }

    [Fact]
    public void Without_a_name_the_uid_from_the_registry_finds_the_home()
    {
        Assert.Null(Wsl.DefaultUser("[automount]\nroot=/mnt/\n"));
        Assert.Equal("/home/elliot", Wsl.HomeOf(Passwd, null, 1000));
        Assert.Equal("/root", Wsl.HomeOf(Passwd, null, 0));
    }

    [Fact]
    public void A_user_who_is_not_there_has_no_home() =>
        Assert.Null(Wsl.HomeOf(Passwd, "someone", 1000));

    [Fact]
    public void The_transcript_is_read_from_Windows_through_wsl() =>
        Assert.Equal(@"\\wsl$\Ubuntu\home\elliot\.claude\projects\-home-elliot-app\a1.jsonl",
            Wsl.ToWindows("/home/elliot/.claude/projects/-home-elliot-app/a1.jsonl", "Ubuntu"));

    [Theory]
    [InlineData("Ubuntu", true)]
    [InlineData("Debian", true)]
    [InlineData("docker-desktop", false)]
    [InlineData("docker-desktop-data", false)]
    [InlineData("rancher-desktop", false)]
    public void Only_distributions_people_use_are_offered(string name, bool offered) =>
        Assert.Equal(offered, Wsl.IsForPeople(name));

    [Fact]
    public void A_hook_in_WSL_calls_Viblyy_by_its_Linux_path_and_never_fails_the_shell()
    {
        var command = ClaudeCodeHooks.Command(Wsl.ToLinux(Alias), "turn-end", "Ubuntu");

        Assert.Equal("\"/mnt/c/Users/ellio/AppData/Local/Microsoft/WindowsApps/viblyy.exe\" signal turn-end --source claude-code --wsl \"Ubuntu\" || true", command);
        Assert.True(HooksStatus.IsOurs(command));
    }

    [Fact]
    public void Connecting_a_distribution_writes_the_six_hooks_and_disconnecting_takes_them_out()
    {
        const string before = """{ "model": "opus" }""";
        var merged = ClaudeCodeHooks.Merge(before, Wsl.ToLinux(Alias), out var problem, "Ubuntu");
        Assert.Null(problem);
        var hooks = JsonNode.Parse(merged!)!["hooks"]!.AsObject();

        Assert.Equal(ClaudeCodeHooks.Map.Select(m => m.Hook).Order(), hooks.Select(p => p.Key).Order());
        Assert.All(hooks, h => Assert.Contains("--wsl \"Ubuntu\"", h.Value![0]!["hooks"]![0]!["command"]!.GetValue<string>()));
        Assert.True(HooksStatus.HasViblyy(merged!));

        var after = ClaudeCodeHooks.Remove(merged!, out problem);
        Assert.Null(problem);
        Assert.Equal("opus", JsonNode.Parse(after!)!["model"]!.GetValue<string>());
        Assert.False(HooksStatus.HasViblyy(after!));
    }

    [Theory]
    [InlineData(new[] { "Ubuntu" }, new string[0], false, "Not connected · found Ubuntu")]
    [InlineData(new[] { "Ubuntu", "Debian" }, new[] { "Ubuntu", "Debian" }, false, "Connected in Ubuntu and Debian")]
    [InlineData(new[] { "Debian", "Kali", "Ubuntu" }, new[] { "Ubuntu" }, false, "Connected in Ubuntu · not in Debian and Kali")]
    [InlineData(new[] { "Ubuntu" }, new string[0], true, "Connecting… starting WSL can take a few seconds")]
    public void Settings_says_where_the_hooks_are(string[] distros, string[] connected, bool busy, string said) =>
        Assert.Equal(said, WindowText.Wsl(distros, connected, busy));

    [Fact]
    public void Codex_in_WSL_gets_its_own_hooks_beside_its_own_and_Claude_Codes_are_left_alone()
    {
        // Someone's own hook stays; a Claude Code hook of Viblyy's is not Codex's to take out.
        var claudeCommand = ClaudeCodeHooks.Command(Wsl.ToLinux(Alias), "turn-end", "Ubuntu");
        var before = $$"""{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "notify-send done" } ] }, { "hooks": [ { "type": "command", "command": "{{claudeCommand.Replace("\"", "\\\"")}}" } ] } ] } }""";

        var merged = CodexHooks.Merge(before, Wsl.ToLinux(Alias), out var problem, "Ubuntu");
        Assert.Null(problem);
        var hooks = JsonNode.Parse(merged!)!["hooks"]!.AsObject();
        Assert.Equal(CodexHooks.Map.Select(m => m.Hook).Order(), hooks.Select(p => p.Key).Order());

        var stop = hooks["Stop"]!.AsArray().Select(e => e!["hooks"]![0]!["command"]!.GetValue<string>()).ToList();
        Assert.Equal(3, stop.Count);
        Assert.Equal("notify-send done", stop[0]);
        Assert.Equal(claudeCommand, stop[1]);
        Assert.Equal("\"/mnt/c/Users/ellio/AppData/Local/Microsoft/WindowsApps/viblyy.exe\" signal turn-end --source codex --wsl \"Ubuntu\" || true", stop[2]);
        Assert.Contains("signal turn-end --source codex", hooks["Interrupt"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());

        // Connecting again replaces rather than adds.
        var again = CodexHooks.Merge(merged, Wsl.ToLinux(Alias), out _, "Ubuntu");
        Assert.Equal(3, JsonNode.Parse(again!)!["hooks"]!["Stop"]!.AsArray().Count);

        var after = CodexHooks.Remove(again!, out problem);
        Assert.Null(problem);
        var left = JsonNode.Parse(after!)!["hooks"]!.AsObject();
        Assert.Equal(new[] { "Stop" }, left.Select(p => p.Key));
        Assert.Equal(2, left["Stop"]!.AsArray().Count);
    }

    [Fact]
    public void A_connect_says_that_Codex_needs_its_hooks_trusted() =>
        Assert.Equal("Claude Code in Ubuntu is connected. It picks the hooks up from its next message. Codex in Ubuntu too: trust Viblyy's hooks once with /hooks in Codex.",
            WindowText.WslConnected(["Ubuntu"], [], ["Ubuntu"]));

    [Fact]
    public void What_a_connect_says_names_where_it_failed_too() =>
        Assert.Equal("Claude Code in Ubuntu is connected. It picks the hooks up from its next message. Not in Debian: Viblyy could not find its home folder.",
            WindowText.WslConnected(["Ubuntu"], [("Debian", "Viblyy could not find its home folder.")]));
}
