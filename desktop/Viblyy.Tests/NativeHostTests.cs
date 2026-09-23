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
}
