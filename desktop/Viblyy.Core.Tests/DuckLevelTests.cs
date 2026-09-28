namespace Viblyy.Tests;

/// <summary>
/// "Turn down to", as in the extension's popup: 1 to 60 % of what is playing, 15 by default,
/// never 0. The registry is not touched here; what is tested is the range and the words.
/// </summary>
public class DuckLevelTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(15, 15)]
    [InlineData(60, 60)]
    [InlineData(100, 60)]
    public void The_level_stays_in_the_extensions_range(int asked, int kept) =>
        Assert.Equal(kept, Prefs.ClampDuckLevel(asked));

    [Fact]
    public void The_default_is_the_extensions() => Assert.Equal(15, Prefs.DefaultDuckLevel);

    [Fact]
    public void The_floor_says_why_it_stops_there() =>
        Assert.Contains("the lowest", WindowText.DuckLevelHint(Prefs.MinDuckLevel));

    [Fact]
    public void Above_the_floor_the_hint_names_the_level() =>
        Assert.StartsWith("25 %", WindowText.DuckLevelHint(25));

    [Fact]
    public void Music_that_plays_is_at_full_volume() => Assert.Equal("100 %", WindowText.Level(ducked: false));
}
