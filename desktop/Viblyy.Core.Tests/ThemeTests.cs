namespace Viblyy.Tests;

/// <summary>Settings → Theme: Dark for everyone at first, Light for whoever picks it.</summary>
public class ThemeTests
{
    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void The_choice_is_kept_in_words_and_read_back(AppTheme theme)
    {
        Assert.Equal(theme, Prefs.ParseTheme(Prefs.Word(theme)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("system")]
    [InlineData("purple")]
    public void Nothing_chosen_and_anything_unreadable_is_dark(string? word)
    {
        Assert.Equal(AppTheme.Dark, Prefs.ParseTheme(word));
    }

    [Fact]
    public void Settings_shows_Light_then_Dark()
    {
        Assert.Equal([AppTheme.Light, AppTheme.Dark], Enum.GetValues<AppTheme>());
    }
}
