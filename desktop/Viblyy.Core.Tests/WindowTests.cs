namespace Viblyy.Tests;

/// <summary>
/// The window's words, its curve and today's line, and the hand that brings the music back.
/// The window itself needs a desktop; everything it shows is decided here without one.
/// </summary>
public class WindowTests
{
    // The window shows a folder with the separator of the system it runs on.
    private static readonly char Sep = Path.DirectorySeparatorChar;

    private static readonly DateTimeOffset T0 = new(2026, 9, 21, 12, 0, 0, TimeSpan.Zero);

    private static SessionInfo Code(string id, string cwd, SessionPhase phase) =>
        new($"claude-code/{id}", "claude-code", id, cwd, phase, T0);

    private static TrackerView Down(SessionInfo who, DateTimeOffset since) =>
        new(true, who.Key, null, [who], since);

    private static TrackerView Up(params SessionInfo[] sessions) => new(false, null, null, sessions);

    [Fact]
    public void The_tracker_says_since_when_the_music_is_down_and_forgets_it_on_the_way_up()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0);
        tracker.Tick(T0.AddSeconds(2));
        Assert.Equal(T0.AddSeconds(2), TrackerView.Of(tracker).DuckedSince);

        tracker.Handle(new Signal("claude-code", "turn-start", "a", "C:/w/a"), T0.AddSeconds(9));
        Assert.Null(TrackerView.Of(tracker).DuckedSince);
    }

    [Fact]
    public void Music_back_up_by_hand_restores_and_drops_a_pending_duck()
    {
        var tracker = new TurnTracker(TimeSpan.FromSeconds(1));
        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0);
        tracker.Tick(T0.AddSeconds(1));
        Assert.True(tracker.Ducked);

        var commands = tracker.Release("by hand");
        Assert.Equal([CommandKind.Restore], commands.Select(c => c.Kind));
        Assert.False(tracker.Ducked);

        // A second session ends, and the hand comes before its grace is out: nothing ducks.
        tracker.Handle(new Signal("claude-code", "turn-end", "b", "C:/w/b"), T0.AddSeconds(2));
        Assert.Empty(tracker.Release("by hand"));
        Assert.Empty(tracker.Tick(T0.AddSeconds(5)));
        Assert.False(tracker.Ducked);
    }

    [Fact]
    public void Music_back_up_when_it_is_already_up_does_nothing()
    {
        Assert.Empty(new TurnTracker().Release("by hand"));
    }

    [Fact]
    public void The_short_sentence_says_who_and_leaves_out_what_brings_the_music_back()
    {
        var a = Code("a", @"C:\w\vibly", SessionPhase.Answered);
        var why = WindowText.WhyShort(Down(a, T0));
        Assert.Equal("vibly", why.Bold);
        Assert.Equal(" answered in Claude Code.", why.Rest);

        var working = Code("b", @"C:\w\other", SessionPhase.Working);
        Assert.Equal(" is working in Claude Code.", WindowText.WhyShort(Up(working)).Rest);

        // Music playing and nobody working: nothing to say.
        Assert.Equal("", WindowText.WhyShort(Up(a)).Rest);
        Assert.Null(WindowText.WhyShort(Up(a)).Bold);

        // No session seen yet: the one sentence that says what Viblyy does stays whole.
        Assert.Equal(WindowText.Why(TrackerView.Empty), WindowText.WhyShort(TrackerView.Empty));
    }

    [Fact]
    public void Settings_say_how_each_page_stands()
    {
        Assert.Equal("20 % · When it's done", WindowText.MusicSummary(MusicMode.TurnDown, 20, DuckAt.WhenDone));
        Assert.Equal("Pause · As it arrives", WindowText.MusicSummary(MusicMode.Pause, 20, DuckAt.AsItArrives));
        Assert.Equal("All connected", WindowText.ConnectionsSummary(0));
        Assert.Equal("1 not connected", WindowText.ConnectionsSummary(1));
        Assert.Equal("2 not connected", WindowText.ConnectionsSummary(2));
        Assert.Equal("Dark theme", WindowText.GeneralSummary(AppTheme.Dark));
        Assert.Equal("Light theme", WindowText.GeneralSummary(AppTheme.Light));
        Assert.Equal("Last signal 12 s ago", WindowText.HooksSignal(true, T0.AddSeconds(-12), T0));
        Assert.Equal("No signal yet since Viblyy started", WindowText.HooksSignal(true, null, T0));
        Assert.Equal(WindowText.ConnectHint, WindowText.HooksSignal(false, null, T0));
        Assert.Equal("and 1 more", WindowText.More(1));
        Assert.Equal("and 3 more", WindowText.More(3));
    }

    [Fact]
    public void The_title_follows_the_music()
    {
        var a = Code("a", @"C:\w\vibly", SessionPhase.Answered);
        Assert.Equal("Music down", WindowText.Title(Down(a, T0)));
        Assert.Equal("Music playing", WindowText.Title(Up(a)));
        Assert.Equal("Waiting for Claude", WindowText.Title(TrackerView.Empty));
    }

    [Fact]
    public void The_sentence_names_who_answered_and_what_brings_the_music_back()
    {
        var a = Code("a", @"C:\Users\you\Documents\vibly", SessionPhase.Answered);
        var why = WindowText.Why(Down(a, T0));
        Assert.Equal("vibly", why.Bold);
        Assert.Equal(" answered in Claude Code. The music comes back when you send your next message.", why.Rest);

        var waiting = a with { Phase = SessionPhase.Waiting };
        Assert.Equal(" is waiting for your approval in Claude Code. The music comes back when you answer it.",
            WindowText.Why(Down(waiting, T0)).Rest);
    }

    [Fact]
    public void The_chat_is_named_without_a_folder()
    {
        var chat = new SessionInfo("claude-desktop/chat", Sources.ClaudeDesktop, "chat", null, SessionPhase.Answered, T0);
        var why = WindowText.Why(Down(chat, T0));
        Assert.Equal("Claude Desktop", why.Bold);
        Assert.Equal(" answered. The music comes back when you send your next message.", why.Rest);
        Assert.Equal("Chat window", WindowText.Detail(chat, [chat]));
    }

    [Fact]
    public void The_Code_tab_is_named_as_Claude_Desktop_in_its_Code_tab()
    {
        var code = new SessionInfo("claude-desktop/code", Sources.ClaudeDesktop, Sources.ClaudeDesktopCode, null, SessionPhase.Answered, T0);
        Assert.Equal("Claude Desktop", WindowText.Why(Down(code, T0)).Bold);
        Assert.Equal("Code tab", WindowText.Detail(code, [code]));
    }

    [Fact]
    public void The_ChatGPT_app_is_named_after_the_app_and_Codex_after_its_folder()
    {
        var app = new SessionInfo("chatgpt/a", CodexRollout.ChatGptSource, "a1b2c3d4e5", null, SessionPhase.Answered, T0);
        var why = WindowText.Why(Down(app, T0));
        Assert.Equal("ChatGPT", why.Bold);
        Assert.Equal(" answered. The music comes back when you send your next message.", why.Rest);
        Assert.Equal("ChatGPT app · Work", WindowText.Detail(app, [app]));

        var cli = new SessionInfo("codex/b", CodexRollout.CodexSource, "f6e5d4c3b2", @"C:\Users\you\Documents\site", SessionPhase.Answered, T0);
        why = WindowText.Why(Down(cli, T0));
        Assert.Equal("site", why.Bold);
        Assert.Equal(" answered in Codex. The music comes back when you send your next message.", why.Rest);
        Assert.Equal($"Codex · Documents{Sep}site", WindowText.Detail(cli, [app, cli]));
    }

    [Fact]
    public void While_the_music_plays_the_sentence_names_who_is_working()
    {
        var a = Code("a", "C:/w/registry", SessionPhase.Working);
        var why = WindowText.Why(Up(a, Code("b", "C:/w/other", SessionPhase.Answered)));
        Assert.Equal("registry", why.Bold);
        Assert.Equal(" is working in Claude Code. The music goes down when the answer is ready.", why.Rest);
    }

    [Fact]
    public void A_session_row_shows_the_last_two_folders_and_an_id_only_for_twins()
    {
        var a = Code("a1b2c3d4e5", @"C:\Users\you\Documents\vibly", SessionPhase.Working);
        var b = Code("f6e5d4c3b2", @"C:\Users\you\Documents\vibly\", SessionPhase.Answered);
        var c = Code("0000000000", "C:/Users/you/Documents/site", SessionPhase.Answered);

        Assert.Equal($"Claude Code · Documents{Sep}site", WindowText.Detail(c, [a, b, c]));
        Assert.Equal($"Claude Code · Documents{Sep}vibly · a1b2c3d4", WindowText.Detail(a, [a, b, c]));

        // Two users' folders that end alike read alike, so they are twins too.
        var d = Code("dddd0000ee", @"D:\Other\Documents\vibly", SessionPhase.Answered);
        Assert.Equal($"Claude Code · Documents{Sep}vibly · dddd0000", WindowText.Detail(d, [c, d, a]));
    }

    [Theory]
    [InlineData(38, "for 38 s")]
    [InlineData(4 * 60 + 10, "for 4 min")]
    [InlineData(65 * 60, "for 1 h 5 min")]
    [InlineData(2 * 3600, "for 2 h")]
    public void Since_reads_like_a_person_would_say_it(int seconds, string expected)
    {
        Assert.Equal(expected, WindowText.Since(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void The_curve_keeps_a_dip_from_the_duck_to_the_restore()
    {
        var history = new LevelHistory();
        var a = Code("a", "C:/w/vibly", SessionPhase.Answered);

        history.Observe(Up(a), T0);
        history.Observe(Down(a, T0.AddSeconds(10)), T0.AddSeconds(10));
        history.Observe(Down(a, T0.AddSeconds(10)), T0.AddSeconds(20));
        history.Observe(Up(a), T0.AddSeconds(70));

        var dip = Assert.Single(history.Recent(T0.AddSeconds(71)));
        Assert.Equal(new Dip(T0.AddSeconds(10), T0.AddSeconds(70), "vibly"), dip);
    }

    [Fact]
    public void A_dip_older_than_the_window_leaves_the_curve()
    {
        var history = new LevelHistory();
        var a = Code("a", "C:/w/vibly", SessionPhase.Answered);
        history.Observe(Down(a, T0), T0);
        history.Observe(Up(a), T0.AddMinutes(1));

        Assert.Single(history.Recent(T0.AddMinutes(10)));
        Assert.Empty(history.Recent(T0.AddMinutes(17)));
    }

    [Fact]
    public void The_hooks_line_says_when_the_last_signal_came()
    {
        Assert.Equal("Not connected", WindowText.Hooks(false, null, T0));
        Assert.Equal("Connected · last signal 38 s ago", WindowText.Hooks(true, T0, T0.AddSeconds(38)));
        Assert.Equal("Connected · no signal yet since Viblyy started", WindowText.Hooks(true, null, T0));
    }

    [Fact]
    public void The_player_is_named_by_its_own_description_first()
    {
        Assert.Equal("Spotify", WindowText.PlayerName("Spotify", "", "Spotify"));
        Assert.Equal("Music", WindowText.PlayerName(null, "Music", "ApplicationFrameHost"));
        Assert.Equal("Foobar2000", WindowText.PlayerName(null, "@%SystemRoot%\\x.dll,-1", "foobar2000"));
    }

    [Fact]
    public void A_pause_brings_the_music_back_and_keeps_answers_from_moving_it()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0);
        tracker.Tick(T0);
        Assert.True(tracker.Ducked);

        Assert.Equal([CommandKind.Restore], tracker.Pause(T0.AddHours(1), T0, "paused").Select(c => c.Kind));

        // Still followed, so the window stays true; it just does not count.
        tracker.Handle(new Signal("claude-code", "turn-end", "b", "C:/w/b"), T0.AddMinutes(5));
        Assert.Empty(tracker.Tick(T0.AddMinutes(6)));
        Assert.Contains(tracker.Sessions, s => s.Key == "claude-code/b" && s.Phase == SessionPhase.Answered);
        Assert.True(TrackerView.Of(tracker).IsPaused(T0.AddMinutes(6)));
    }

    [Fact]
    public void A_pause_runs_out_on_its_own()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Pause(T0.AddHours(1), T0, "paused");

        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0.AddHours(2));
        Assert.Equal([CommandKind.Duck], tracker.Tick(T0.AddHours(2)).Select(c => c.Kind));
        Assert.Null(tracker.PausedUntil);
    }

    [Fact]
    public void Resume_lets_the_next_answer_through()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Pause(DateTimeOffset.MaxValue, T0, "paused");
        tracker.Resume();

        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0);
        Assert.Equal([CommandKind.Duck], tracker.Tick(T0).Select(c => c.Kind));
    }

    [Fact]
    public void The_pause_choices_end_when_they_say()
    {
        var zone = TimeZoneInfo.Utc;
        var evening = new DateTimeOffset(2026, 9, 21, 21, 14, 0, TimeSpan.Zero);
        Assert.Equal(evening.AddHours(1), WindowText.PauseUntil(WindowText.PauseChoice.OneHour, evening, zone));
        Assert.Equal(new DateTimeOffset(2026, 9, 22, 0, 0, 0, TimeSpan.Zero), WindowText.PauseUntil(WindowText.PauseChoice.UntilTomorrow, evening, zone));
        Assert.Equal(DateTimeOffset.MaxValue, WindowText.PauseUntil(WindowText.PauseChoice.UntilResumed, evening, zone));

        Assert.Equal("until 22:14", WindowText.PausedFor(evening.AddHours(1), evening, zone));
        Assert.Equal("until tomorrow", WindowText.PausedFor(new DateTimeOffset(2026, 9, 22, 0, 0, 0, TimeSpan.Zero), evening, zone));
        Assert.Equal("until you resume it", WindowText.PausedFor(DateTimeOffset.MaxValue, evening, zone));
    }

    [Fact]
    public void While_paused_the_window_says_so()
    {
        var view = new TrackerView(false, null, null, [], PausedUntil: T0.AddHours(1));
        Assert.Equal("Paused", WindowText.Title(view, T0));
        Assert.Equal("Waiting for Claude", WindowText.Title(view, T0.AddHours(2)));
        Assert.StartsWith("Viblyy is paused until ", WindowText.Why(view, T0, TimeZoneInfo.Utc).Rest);
    }

    [Fact]
    public void Our_hooks_are_found_among_other_hooks()
    {
        var ours = ClaudeCodeHooks.Settings(@"C:\Program Files\Viblyy\viblyy.exe");
        Assert.True(HooksStatus.HasViblyy(ours));

        const string theirs = """
            { "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ] } }
            """;
        Assert.False(HooksStatus.HasViblyy(theirs));
        Assert.False(HooksStatus.HasViblyy("{ not json"));
        Assert.False(HooksStatus.HasViblyy("""{ "model": "opus" }"""));
    }
}
