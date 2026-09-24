namespace Viblyy.Tests;

public class PauseModeTests
{
    [Fact]
    public void Turned_down_the_card_says_the_level() =>
        Assert.Equal("15 %", WindowText.Level(ducked: true, MusicMode.TurnDown, 15));

    [Fact]
    public void Paused_the_card_says_paused_and_nothing_after_it()
    {
        Assert.Equal("Paused", WindowText.Level(ducked: true, MusicMode.Pause, 15));
        Assert.Equal("", WindowText.LevelSuffix(ducked: true, MusicMode.Pause));
    }

    [Theory]
    [InlineData(MusicMode.TurnDown)]
    [InlineData(MusicMode.Pause)]
    public void Playing_is_full_volume_in_either_mode(MusicMode mode)
    {
        Assert.Equal("100 %", WindowText.Level(ducked: false, mode, 15));
        Assert.Equal("of its volume", WindowText.LevelSuffix(ducked: false, mode));
    }

    [Fact]
    public void The_title_says_what_was_done()
    {
        Assert.Equal("Music down", WindowText.MusicDown(MusicMode.TurnDown));
        Assert.Equal("Music paused", WindowText.MusicDown(MusicMode.Pause));
    }

    [Fact]
    public void The_hint_says_what_happens_to_a_pause_of_ones_own() =>
        Assert.Contains("you paused yourself stays paused", WindowText.ModeHint(MusicMode.Pause));

    [Theory]
    [InlineData(MusicMode.Pause, "pause")]
    [InlineData(MusicMode.TurnDown, "duck")]
    public void The_apps_choice_rides_on_its_duck_to_the_tabs(MusicMode mode, string word)
    {
        var duck = new TurnCommand(CommandKind.Duck, "claude-code/s1 turn-end", "claude-code/s1");

        Assert.Equal($$"""{"v":1,"event":"duck","from":"claude-code","mode":"{{word}}"}""", NativeHost.ForExtension(duck, mode));
        Assert.True(NativeHost.IsForExtension(NativeHost.ForExtension(duck, mode)!));
    }

    [Fact]
    public void A_restore_carries_no_mode()
    {
        var restore = new TurnCommand(CommandKind.Restore, "claude-code/s1 turn-start", "claude-code/s1");

        Assert.Equal("""{"v":1,"event":"restore","from":"claude-code"}""", NativeHost.ForExtension(restore, MusicMode.Pause));
    }

    [Theory]
    [InlineData(MusicMode.TurnDown, "duck")]
    [InlineData(MusicMode.Pause, "pause")]
    public void The_registry_holds_the_extensions_words(MusicMode mode, string word) =>
        Assert.Equal(word, Prefs.Word(mode));
}
