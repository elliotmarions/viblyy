namespace Viblyy.Mac.Tests;

/// <summary>The menu from the icon in the menu bar: the Windows flyout's few things, as lines.</summary>
public sealed class MenuBarMenuTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 5, 10, 30, 0, TimeSpan.Zero);

    private static SessionInfo Session(string id, string folder, SessionPhase phase) =>
        new($"claude-code/{id}", "claude-code", id, $"/Users/e/code/{folder}", phase, Now);

    private static IReadOnlyList<MenuLine> Build(TrackerView view, string? player = null, bool signIn = false, string? newer = null) =>
        MenuBarMenu.Build(view, Now, player, signIn, AccountStatus.SignedOut, newer);

    [Fact]
    public void Down_it_says_who_answered_the_player_and_the_hand_that_brings_it_back()
    {
        var viblyy = Session("a", "viblyy", SessionPhase.Answered);
        var lines = Build(new TrackerView(true, viblyy.Key, null, [viblyy], Now.AddSeconds(-8)), player: "Spotify");

        Assert.Equal(WindowText.Title(new TrackerView(true, viblyy.Key, null, [viblyy]), Now), lines[0].Text);
        Assert.False(lines[0].Enabled);
        Assert.Equal("viblyy answered in Claude Code.", lines[1].Text);
        Assert.StartsWith("Spotify at ", lines[2].Text);
        Assert.Contains(lines, l => l.Do == MenuDo.BringBack);
        Assert.Contains(lines, l => l.Text == "viblyy — Answered");
        Assert.Equal(MenuDo.Quit, lines[^1].Do);
    }

    [Fact]
    public void Up_there_is_no_hand_but_a_pause_with_three_choices()
    {
        var lines = Build(TrackerView.Empty);

        Assert.DoesNotContain(lines, l => l.Do == MenuDo.BringBack);
        var pause = Assert.Single(lines, l => l.Text == "Pause Viblyy");
        Assert.Equal(3, pause.Under!.Count);
        Assert.Contains(lines, l => l.Text == "No session yet" && !l.Enabled);
        Assert.DoesNotContain(lines, l => l.Text == "Follow");
    }

    [Fact]
    public void Paused_it_offers_only_to_resume()
    {
        var view = TrackerView.Empty with { PausedUntil = Now.AddHours(1) };
        var lines = Build(view);

        Assert.Contains(lines, l => l.Do == MenuDo.Resume);
        Assert.DoesNotContain(lines, l => l.Text == "Pause Viblyy");
    }

    [Fact]
    public void Four_sessions_are_listed_and_every_one_can_be_followed_alone()
    {
        var sessions = Enumerable.Range(1, 6).Select(i => Session($"s{i}", $"p{i}", SessionPhase.Working)).ToList();
        var lines = Build(new TrackerView(false, null, sessions[1].Key, sessions));

        Assert.Equal(4, lines.Count(l => l.Text.EndsWith("— Working", StringComparison.Ordinal)));
        Assert.Contains(lines, l => l.Text == "and 2 more");
        var follow = Assert.Single(lines, l => l.Text == "Follow").Under!;
        Assert.False(follow[0].Checked);
        Assert.Equal(6, follow.Count(l => l.Do == MenuDo.FollowOnly));
        Assert.True(follow.Single(l => l.Key == sessions[1].Key).Checked);
    }

    [Fact]
    public void Signed_out_and_with_a_newer_version_it_says_both()
    {
        var lines = Build(TrackerView.Empty, signIn: true, newer: "Viblyy 1.2.0");

        Assert.Contains(lines, l => l.Do == MenuDo.SignIn && l.Text == WindowText.AccountTitle(AccountStatus.SignedOut));
        Assert.Contains(lines, l => l.Do == MenuDo.Download && l.Text == "Viblyy 1.2.0 is out: download…");
    }
}
