namespace Viblyy.Tests;

/// <summary>
/// The extension's words, as the relay turns them into the pipe's, and what the tracker
/// does with them: the extension has already chosen the moment, so its duck is carried
/// out at once and under either mode.
/// </summary>
public class NativeHostTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 22, 12, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double ms) => T0.AddMilliseconds(ms);

    [Theory]
    [InlineData("duck", "answer")]
    [InlineData("restore", "turn-start")]
    [InlineData("release", "session-end")]
    public void The_extensions_words_become_the_pipes(string said, string heard)
    {
        var signal = NativeHost.ToSignal($$"""{"event":"{{said}}","provider":"claude","host":"claude.ai"}""");
        Assert.Equal(new Signal(NativeHost.Source, heard, "claude", "claude.ai"), signal);
    }

    [Theory]
    [InlineData("""{"event":"turn-end"}""")]
    [InlineData("""{"provider":"claude"}""")]
    [InlineData("""[1,2]""")]
    [InlineData("""not json""")]
    public void Anything_else_is_not_understood(string json) => Assert.Null(NativeHost.ToSignal(json));

    [Fact]
    public void The_manifest_names_the_exe_and_only_the_extensions_ids()
    {
        var alias = @"C:\Users\someone\AppData\Local\Microsoft\WindowsApps\viblyy.exe";
        using var doc = System.Text.Json.JsonDocument.Parse(NativeHost.HostManifest(alias));
        var root = doc.RootElement;

        Assert.Equal(NativeHost.Name, root.GetProperty("name").GetString());
        Assert.Equal(alias, root.GetProperty("path").GetString());
        Assert.Equal("stdio", root.GetProperty("type").GetString());
        // Chrome matches the origin with its trailing slash, or not at all.
        Assert.Equal(
            NativeHost.ExtensionIds.Select(id => $"chrome-extension://{id}/"),
            root.GetProperty("allowed_origins").EnumerateArray().Select(o => o.GetString()));
    }

    // Found in the security review of 2026-10-06: the unpacked extension's id was allowed in
    // the build people install. The Store's package writes this one.
    [Fact]
    public void The_Store_apps_manifest_names_the_stores_extension_alone()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(NativeHost.HostManifest(@"C:\viblyy.exe", unpacked: false));

        var origins = doc.RootElement.GetProperty("allowed_origins").EnumerateArray().Select(o => o.GetString()).ToList();
        Assert.Equal($"chrome-extension://{NativeHost.StoreExtensionId}/", Assert.Single(origins));
    }

    [Fact]
    public void The_tabs_turned_down_are_named_for_the_window()
    {
        var signal = NativeHost.ToSignal("""{"v":1,"event":"music","names":["YouTube"]}""");
        Assert.Equal(new Signal(NativeHost.Source, Signal.Music, NativeHost.TabsSession, "YouTube"), signal);
    }

    [Fact]
    public void Several_tabs_read_as_a_list_without_repeats_or_blanks()
    {
        var signal = NativeHost.ToSignal("""{"event":"music","names":["YouTube","soundcloud.com"," ","youtube",7,"Tidal","Deezer"]}""");
        Assert.Equal("YouTube, soundcloud.com and Tidal", signal?.Cwd);
    }

    [Theory]
    [InlineData("""{"event":"music","names":[]}""")]
    [InlineData("""{"event":"music"}""")]
    public void A_duck_that_found_no_tab_names_nothing(string json)
    {
        var signal = NativeHost.ToSignal(json);
        Assert.Equal(Signal.Music, signal?.Event);
        Assert.Null(signal?.Cwd);
    }

    [Fact]
    public void The_music_word_crosses_the_pipe_with_its_icon()
    {
        var icon = "data:image/png;base64," + Convert.ToBase64String(new byte[2000]);
        var line = new Signal(NativeHost.Source, Signal.Music, NativeHost.TabsSession, "YouTube", Icon: icon).ToLine();
        Assert.True(Signal.TryParse(line, out var back, out _));
        Assert.Equal("YouTube", back.Cwd);
        Assert.Equal(icon, back.Icon);
    }

    [Fact]
    public void A_favicon_comes_along_when_it_is_an_image()
    {
        var signal = NativeHost.ToSignal("""{"event":"music","names":["YouTube"],"icon":"data:image/png;base64,iVBORw0KGgo="}""");
        Assert.Equal("data:image/png;base64,iVBORw0KGgo=", signal?.Icon);
    }

    [Theory]
    [InlineData("https://www.youtube.com/favicon.ico")]
    [InlineData("data:text/html;base64,PGgxPg==")]
    [InlineData("data:image/svg+xml,<svg/>")]
    public void Anything_but_a_small_image_is_left_out(string icon)
    {
        var signal = NativeHost.ToSignal($$"""{"event":"music","names":["YouTube"],"icon":"{{icon}}"}""");
        Assert.Equal("YouTube", signal?.Cwd);
        Assert.Null(signal?.Icon);
    }

    [Fact]
    public void A_favicon_past_the_limit_is_left_out_not_cut()
    {
        var icon = "data:image/png;base64," + new string('A', Signal.MaxIcon);
        var signal = NativeHost.ToSignal($$"""{"event":"music","names":["YouTube"],"icon":"{{icon}}"}""");
        Assert.Null(signal?.Icon);
    }

    [Theory]
    [InlineData(NowPlaying.Side.Programs, NowPlaying.Side.Programs, true, true)]
    [InlineData(NowPlaying.Side.Tabs, NowPlaying.Side.Tabs, true, true)]
    // The app found no program playing: the YouTube the extension named stays.
    [InlineData(NowPlaying.Side.Tabs, NowPlaying.Side.Programs, true, false)]
    // No extension to say it again: the tabs it named once go.
    [InlineData(NowPlaying.Side.Tabs, NowPlaying.Side.Programs, false, true)]
    // The tabs held nothing: Spotify, which the app turned down, stays.
    [InlineData(NowPlaying.Side.Programs, NowPlaying.Side.Tabs, true, false)]
    public void Nothing_named_clears_only_what_the_same_side_named(NowPlaying.Side shown, NowPlaying.Side told, bool linked, bool clears) =>
        Assert.Equal(clears, NowPlaying.Clears(shown, told, linked));

    [Fact]
    public void A_message_without_a_provider_still_has_a_session()
    {
        var signal = NativeHost.ToSignal("""{"event":"duck"}""");
        Assert.Equal("web", signal?.Session);
    }

    [Theory]
    [InlineData(DuckAt.WhenDone)]
    [InlineData(DuckAt.AsItArrives)]
    public void The_extensions_duck_is_carried_out_at_once_under_either_mode(DuckAt mode)
    {
        var tracker = new TurnTracker { DuckAt = mode };
        Assert.Empty(tracker.Handle(new Signal(NativeHost.Source, "turn-start", "claude", "claude.ai"), At(0)));
        Assert.Empty(tracker.Handle(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), At(4000)));

        Assert.Equal(At(4000), tracker.NextDue);
        Assert.Equal(CommandKind.Duck, Assert.Single(tracker.Tick(At(4000))).Kind);
        Assert.Equal("browser/claude", tracker.DuckedFor);
        Assert.Equal(SessionPhase.Answered, Assert.Single(tracker.Sessions).Phase);

        Assert.Equal(CommandKind.Restore, Assert.Single(tracker.Handle(new Signal(NativeHost.Source, "turn-start", "claude", "claude.ai"), At(9000))).Kind);
    }

    [Fact]
    public void A_duck_from_a_tab_viblyy_had_not_heard_of_names_it()
    {
        var tracker = new TurnTracker();
        tracker.Handle(new Signal(NativeHost.Source, "answer", "chatgpt", "chatgpt.com"), At(0));
        tracker.Tick(At(0));

        var session = Assert.Single(tracker.Sessions);
        Assert.Equal("chatgpt.com", TrayText.Name(session));
        Assert.Equal("Browser · through the Viblyy extension", WindowText.Detail(session, tracker.Sessions.ToList()));
    }

    [Fact]
    public void The_extension_switched_off_brings_the_music_back_and_forgets_the_tab()
    {
        var tracker = new TurnTracker();
        tracker.Handle(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), At(0));
        tracker.Tick(At(0));

        Assert.Equal(CommandKind.Restore, Assert.Single(tracker.Handle(new Signal(NativeHost.Source, "session-end", "claude"), At(1000))).Kind);
        Assert.Empty(tracker.Sessions);
    }

    // ---------------------------------------------------------------- the other way

    private static TurnTracker Ducked(Signal end, DateTimeOffset at, out TurnCommand duck)
    {
        var tracker = new TurnTracker();
        tracker.Handle(end, at);
        duck = Assert.Single(tracker.Tick(at.AddMilliseconds(TurnTracker.GraceMs)));
        return tracker;
    }

    [Theory]
    [InlineData("claude-code")]
    [InlineData("claude-desktop")]
    public void What_the_app_decided_for_an_agent_goes_to_the_extension(string source)
    {
        var tracker = Ducked(new Signal(source, "turn-end", "s1"), At(0), out var duck);
        Assert.Equal($$"""{"v":1,"event":"duck","from":"{{source}}"}""", NativeHost.ForExtension(duck));

        var restore = Assert.Single(tracker.Handle(new Signal(source, "turn-start", "s1"), At(5000)));
        Assert.Equal($$"""{"v":1,"event":"restore","from":"{{source}}"}""", NativeHost.ForExtension(restore));
    }

    [Fact]
    public void What_the_browser_caused_is_not_sent_back()
    {
        // Otherwise the extension's duck would come back as the app's, and its restore too.
        var tracker = new TurnTracker();
        tracker.Handle(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), At(0));
        var duck = Assert.Single(tracker.Tick(At(0)));
        Assert.Null(NativeHost.ForExtension(duck));

        var restore = Assert.Single(tracker.Handle(new Signal(NativeHost.Source, "turn-start", "claude", "claude.ai"), At(3000)));
        Assert.Null(NativeHost.ForExtension(restore));
    }

    [Fact]
    public void A_send_elsewhere_brings_the_tabs_back_after_a_browser_duck()
    {
        // The most recent send owns the music: typing in Claude Desktop after claude.ai put
        // the music down brings the tabs back up too.
        var tracker = new TurnTracker();
        tracker.Handle(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), At(0));
        tracker.Tick(At(0));

        var restore = Assert.Single(tracker.Handle(new Signal("claude-desktop", "turn-start", "chat"), At(3000)));
        Assert.Equal("""{"v":1,"event":"restore","from":"claude-desktop"}""", NativeHost.ForExtension(restore));
    }

    [Fact]
    public void A_hand_in_the_tray_reaches_the_tabs_too()
    {
        var tracker = Ducked(new Signal("claude-code", "turn-end", "s1"), At(0), out _);
        var restore = Assert.Single(tracker.Release("the music back up, by hand"));
        Assert.Equal("""{"v":1,"event":"restore","from":"hand"}""", NativeHost.ForExtension(restore));
    }

    [Fact]
    public void A_notice_is_not_sent() =>
        Assert.Null(NativeHost.ForExtension(new TurnCommand(CommandKind.Notice, "no longer locked")));

    [Theory]
    [InlineData("""{"v":1,"event":"duck","from":"claude-code"}""", true)]
    [InlineData("""{"v":1,"event":"restore"}""", true)]
    [InlineData("""{"v":1,"event":"state","surface":"claude-code","phase":"working","ducked":false,"paused":false}""", true)]
    [InlineData("""{"v":1,"event":"gone"}""", false)]
    [InlineData("""{"event":"turn-end"}""", false)]
    [InlineData("""[1]""", false)]
    [InlineData("""not json""", false)]
    public void Only_a_duck_a_restore_or_the_state_is_relayed(string line, bool relayed) =>
        Assert.Equal(relayed, NativeHost.IsForExtension(line));

    // ---------------------------------------------------------------- the state, for the popup

    private static System.Text.Json.JsonElement State(TurnTracker tracker, DateTimeOffset now) =>
        System.Text.Json.JsonDocument.Parse(NativeHost.StateForExtension(TrackerView.Of(tracker), now)).RootElement;

    [Fact]
    public void Nothing_going_on_says_so()
    {
        var state = State(new TurnTracker(), At(0));
        Assert.Equal("state", state.GetProperty("event").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, state.GetProperty("surface").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, state.GetProperty("phase").ValueKind);
        Assert.False(state.GetProperty("ducked").GetBoolean());
        Assert.False(state.GetProperty("paused").GetBoolean());
    }

    [Fact]
    public void Claude_code_working_is_named_by_its_surface_and_nothing_more()
    {
        var tracker = new TurnTracker();
        tracker.Handle(new Signal("claude-code", "turn-start", "s1", @"C:\Users\someone\projekt\secret"), At(0));

        var state = State(tracker, At(0));
        Assert.Equal("claude-code", state.GetProperty("surface").GetString());
        Assert.Equal("working", state.GetProperty("phase").GetString());
        Assert.False(state.GetProperty("ducked").GetBoolean());
        // The folder and the session stay in the app.
        Assert.DoesNotContain("secret", state.GetRawText());
        Assert.DoesNotContain("s1", state.GetRawText());
    }

    [Theory]
    [InlineData("claude-code")]
    [InlineData("claude-desktop")]
    public void The_music_down_for_an_agent_names_the_agent(string source)
    {
        var tracker = Ducked(new Signal(source, "turn-end", "s1"), At(0), out _);

        var state = State(tracker, At(TurnTracker.GraceMs));
        Assert.Equal(source, state.GetProperty("surface").GetString());
        Assert.Equal("answered", state.GetProperty("phase").GetString());
        Assert.True(state.GetProperty("ducked").GetBoolean());
    }

    [Fact]
    public void A_tab_in_the_browser_is_the_extensions_own_and_is_left_out()
    {
        var tracker = new TurnTracker();
        tracker.Handle(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), At(0));
        tracker.Tick(At(0));

        var state = State(tracker, At(0));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, state.GetProperty("surface").ValueKind);
        Assert.False(state.GetProperty("ducked").GetBoolean());
    }

    [Fact]
    public void The_apps_settings_go_with_the_state_in_the_extensions_words()
    {
        var tracker = new TurnTracker { DuckAt = DuckAt.AsItArrives };
        var state = System.Text.Json.JsonDocument.Parse(
            NativeHost.StateForExtension(TrackerView.Of(tracker), At(0), MusicMode.Pause, 25)).RootElement;

        Assert.Equal("pause", state.GetProperty("mode").GetString());
        Assert.Equal(25, state.GetProperty("level").GetInt32());
        Assert.Equal("on-response-start", state.GetProperty("duckAt").GetString());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 60)]
    public void A_level_out_of_range_is_brought_into_it(int saved, int told)
    {
        var state = System.Text.Json.JsonDocument.Parse(
            NativeHost.StateForExtension(TrackerView.Empty, At(0), MusicMode.TurnDown, saved)).RootElement;
        Assert.Equal(told, state.GetProperty("level").GetInt32());
        Assert.Equal("duck", state.GetProperty("mode").GetString());
        Assert.Equal("on-response-end", state.GetProperty("duckAt").GetString());
    }

    [Fact]
    public void A_pause_in_the_app_is_told()
    {
        var tracker = new TurnTracker();
        tracker.Pause(At(60_000), At(0), "paused, by hand");
        Assert.True(State(tracker, At(0)).GetProperty("paused").GetBoolean());
        Assert.False(State(tracker, At(61_000)).GetProperty("paused").GetBoolean());
    }

    [Theory]
    [InlineData("""{"v":1,"event":"open"}""", true)]
    [InlineData("""{"v":1,"event":"listen"}""", false)]
    [InlineData("""not json""", false)]
    public void The_popup_can_ask_for_the_window(string json, bool open) =>
        Assert.Equal(open, NativeHost.IsOpen(json));

    [Fact]
    public void The_port_asks_to_listen() =>
        Assert.True(NativeHost.IsListen("""{"v":1,"event":"listen"}"""));
}
