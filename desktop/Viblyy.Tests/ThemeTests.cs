namespace Viblyy.Tests;

/// <summary>Settings → Theme: Windows' own mode by default, or light or dark whatever Windows uses.</summary>
public class ThemeTests
{
    [Theory]
    [InlineData(AppTheme.System, false, false)]
    [InlineData(AppTheme.System, true, true)]
    [InlineData(AppTheme.Light, true, false)]
    [InlineData(AppTheme.Dark, false, true)]
    public void The_choice_wins_over_Windows_unless_it_is_System(AppTheme theme, bool windowsDark, bool dark)
    {
        Assert.Equal(dark, Prefs.IsDark(theme, windowsDark));
    }

    [Theory]
    [InlineData(AppTheme.System)]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void The_choice_is_kept_in_words_and_read_back(AppTheme theme)
    {
        Assert.Equal(theme, Prefs.ParseTheme(Prefs.Word(theme)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("purple")]
    public void Anything_unreadable_is_Windows_own_mode(string? word)
    {
        Assert.Equal(AppTheme.System, Prefs.ParseTheme(word));
    }
}
