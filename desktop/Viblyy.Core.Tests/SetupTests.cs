namespace Viblyy.Tests;

/// <summary>
/// The first start's order: which steps a person's answers lead through, where Back and Next
/// go, what "Step 2 of 4" counts, and what proves the music went down. The card that draws
/// it needs a desktop; the decisions are made here without one.
/// </summary>
public class SetupTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly SetupUses CodeOnly = new(true, false, false);
    private static readonly SetupUses DesktopOnly = new(false, true, false);

    [Fact]
    public void Claude_Code_is_asked_when_the_music_goes_down()
    {
        Assert.Equal(
            [SetupStep.Welcome, SetupStep.Where, SetupStep.When, SetupStep.What, SetupStep.Connect, SetupStep.Try],
            Setup.Steps(CodeOnly));
    }

    [Fact]
    public void Without_Claude_Code_there_is_no_when_to_choose()
    {
        Assert.DoesNotContain(SetupStep.When, Setup.Steps(DesktopOnly));
        Assert.Equal(SetupStep.What, Setup.Next(SetupStep.Where, DesktopOnly));
        Assert.Equal(SetupStep.Where, Setup.Previous(SetupStep.What, DesktopOnly));
    }

    [Fact]
    public void Claude_in_Chrome_is_asked_too_since_linked_tabs_take_the_choice_over()
    {
        Assert.Contains(SetupStep.When, Setup.Steps(new SetupUses(false, false, true)));
    }

    [Fact]
    public void The_chat_is_named_as_the_one_that_waits_only_to_someone_who_uses_it()
    {
        Assert.Equal("You can change it later in Settings.", WindowText.WhenBody(CodeOnly));
        Assert.StartsWith("This is for Claude Code and Claude in Chrome.", WindowText.WhenBody(SetupUses.Everything));
    }

    [Theory]
    [InlineData(@"C:\Users\a\Documents\vibly\desktop\Viblyy\bin\Debug\net10.0-windows10.0.19041.0\viblyy.exe", true)]
    [InlineData("C:/Users/a/vibly/desktop/Viblyy/bin/Release/viblyy.exe", true)]
    [InlineData(@"C:\Users\a\Viblyy\viblyy.exe", false)]
    [InlineData(@"C:\Program Files\WindowsApps\Viblyy_1.0.1.0_x64__abc\viblyy.exe", false)]
    public void Start_with_Windows_is_never_offered_from_a_build_folder(string exe, bool build)
    {
        Assert.Equal(build, Setup.IsBuildOutput(exe));
    }

    [Fact]
    public void Next_stops_at_the_last_step_and_back_at_the_first()
    {
        Assert.Equal(SetupStep.Try, Setup.Next(SetupStep.Try, CodeOnly));
        Assert.Equal(SetupStep.Welcome, Setup.Previous(SetupStep.Welcome, CodeOnly));
    }

    [Fact]
    public void A_step_that_left_the_list_goes_on_from_where_it_stood()
    {
        Assert.Equal(SetupStep.What, Setup.Next(SetupStep.When, DesktopOnly));
    }

    [Fact]
    public void The_count_leaves_out_the_welcome()
    {
        Assert.Equal((1, 5), Setup.Position(SetupStep.Where, CodeOnly));
        Assert.Equal((5, 5), Setup.Position(SetupStep.Try, CodeOnly));
        Assert.Equal((3, 4), Setup.Position(SetupStep.Connect, DesktopOnly));
    }

    [Fact]
    public void Only_a_dip_that_began_during_the_last_step_proves_it()
    {
        var before = new Dip(T0.AddMinutes(-2), T0.AddMinutes(-1), "a");
        var during = new Dip(T0.AddSeconds(30), null, "a");
        Assert.False(Setup.Tried([before], T0));
        Assert.True(Setup.Tried([before, during], T0));
    }

    [Fact]
    public void The_answers_are_kept_in_words_and_read_back()
    {
        var uses = new SetupUses(true, false, true);
        Assert.Equal("code,browser", uses.Word());
        Assert.Equal(uses, SetupUses.Parse(uses.Word()));
    }

    [Fact]
    public void Nothing_answered_counts_as_everything_and_nothing_ticked_as_nothing()
    {
        Assert.Equal(SetupUses.Everything, SetupUses.Parse(null));
        Assert.Equal(SetupUses.None, SetupUses.Parse(""));
    }

    [Fact]
    public void The_last_step_says_when_in_the_words_of_the_choice()
    {
        Assert.Contains("As the answer starts, the music goes down", WindowText.TryBody(DuckAt.AsItArrives, MusicMode.TurnDown));
        Assert.Contains("When the answer is ready, the music pauses", WindowText.TryBody(DuckAt.WhenDone, MusicMode.Pause));
        Assert.Contains("as the answer starts the music goes down", WindowText.TryLead(DuckAt.AsItArrives, MusicMode.TurnDown));
        Assert.Contains("when the answer is ready the music pauses", WindowText.TryLead(DuckAt.WhenDone, MusicMode.Pause));
    }

    [Fact]
    public void The_last_step_sends_the_message_where_Claude_was_said_to_be_used()
    {
        Assert.Equal("In Claude Code", WindowText.TrySendDetail(CodeOnly));
        Assert.Equal("In Claude Code or Claude Desktop", WindowText.TrySendDetail(new SetupUses(true, true, false)));
        Assert.Equal("In Claude Code, Claude Desktop or Claude in Chrome", WindowText.TrySendDetail(SetupUses.Everything));
        // Nothing ticked is not reached through Next, and still has to read as a sentence.
        Assert.Equal("Wherever you use it", WindowText.TrySendDetail(SetupUses.None));
    }

    [Fact]
    public void The_last_step_names_what_is_playing_before_any_message()
    {
        Assert.Equal("In any app on this PC", WindowText.TryPlayDetail(null));
        Assert.Equal("Spotify is playing", WindowText.TryPlayDetail("Spotify"));
    }

    [Fact]
    public void The_hint_names_Claude_Code_only_when_it_is_used_and_not_connected()
    {
        Assert.Contains("isn't connected", WindowText.TrySlow(CodeOnly, hooksInstalled: false));
        Assert.DoesNotContain("Claude Code", WindowText.TrySlow(CodeOnly, hooksInstalled: true));
        Assert.DoesNotContain("Claude Code", WindowText.TrySlow(DesktopOnly, hooksInstalled: false));
    }
}
