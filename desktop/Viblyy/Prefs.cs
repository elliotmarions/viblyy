using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// What an answer does to the music: the extension's "What to do". Turning down keeps it
/// playing quietly; pausing stops the player the way its own pause button would, and plays
/// it again when you send — only what Viblyy paused, never a pause of your own.
/// </summary>
public enum MusicMode { TurnDown, Pause }

/// <summary>
/// How the window and the flyout look: after Windows' own app mode, as they always did, or
/// light or dark whatever Windows uses. Windows' mode is the default, since it is what every
/// other app on the machine follows.
/// </summary>
public enum AppTheme { System, Light, Dark }

/// <summary>
/// What a person chose in Settings, kept in <c>HKCU\Software\Viblyy</c> next to the welcome
/// card's flag. Packaged, it is the real key since the package turned registry
/// virtualization off for Chrome's sake (AppxManifest.xml), so it stays after an uninstall.
/// </summary>
public static class Prefs
{
    public const string Key = @"Software\Viblyy";
    private const string DuckAtValue = "DuckAt";
    private const string DuckLevelValue = "DuckLevel";
    private const string ModeValue = "Mode";
    private const string ThemeValue = "Theme";

    /// <summary>
    /// How far the music goes down, in percent of what is playing: the extension's
    /// "Turn down to", with its range and its default. Never 0 — at 0 a player reads as
    /// stopped, and the extension floors it at 1 for the same reason.
    /// </summary>
    public const int MinDuckLevel = 1, MaxDuckLevel = 60, DefaultDuckLevel = 15;

    /// <summary>The extension's words, so the log and the registry read the same in both products.</summary>
    public static string Word(DuckAt mode) => mode == DuckAt.AsItArrives ? "on-response-start" : "on-response-end";

    /// <summary>Anything unreadable is the default: a broken value must not stop the music moving.</summary>
    public static DuckAt ReadDuckAt()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(DuckAtValue) as string == Word(DuckAt.AsItArrives) ? DuckAt.AsItArrives : DuckAt.WhenDone;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return DuckAt.WhenDone;
        }
    }

    // Read once and kept: the window paints the level several times a second.
    private static int? _duckLevel;

    /// <summary>Anything unreadable is the default, and anything out of range is brought into it.</summary>
    public static int ReadDuckLevel()
    {
        if (_duckLevel is { } known) return known;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return (_duckLevel = key?.GetValue(DuckLevelValue) is int level ? ClampDuckLevel(level) : DefaultDuckLevel).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return DefaultDuckLevel;
        }
    }

    public static void WriteDuckLevel(int percent)
    {
        var level = ClampDuckLevel(percent);
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(DuckLevelValue, level, RegistryValueKind.DWord);
        _duckLevel = level;
    }

    public static int ClampDuckLevel(int percent) => Math.Clamp(percent, MinDuckLevel, MaxDuckLevel);

    /// <summary>The extension's words for its "What to do" (background/index.js, <c>mode</c>).</summary>
    public static string Word(MusicMode mode) => mode == MusicMode.Pause ? "pause" : "duck";

    // Read once and kept, like the level: every text that says "down" or "paused" asks.
    private static MusicMode? _mode;

    /// <summary>Anything unreadable is turning down, the extension's default too.</summary>
    public static MusicMode ReadMode()
    {
        if (_mode is { } known) return known;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return (_mode = key?.GetValue(ModeValue) as string == Word(MusicMode.Pause) ? MusicMode.Pause : MusicMode.TurnDown).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return MusicMode.TurnDown;
        }
    }

    public static void WriteMode(MusicMode mode)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(ModeValue, Word(mode), RegistryValueKind.String);
        _mode = mode;
    }

    public static string Word(AppTheme theme) => theme switch
    {
        AppTheme.Light => "light",
        AppTheme.Dark => "dark",
        _ => "system",
    };

    public static AppTheme ParseTheme(string? word) => word switch
    {
        "light" => AppTheme.Light,
        "dark" => AppTheme.Dark,
        _ => AppTheme.System,
    };

    /// <summary>Dark or not, from the choice and Windows' own setting for apps.</summary>
    public static bool IsDark(AppTheme theme, bool windowsDark) => theme switch
    {
        AppTheme.Light => false,
        AppTheme.Dark => true,
        _ => windowsDark,
    };

    // Read once and kept, like the mode: every paint of the flyout asks for its palette.
    private static AppTheme? _theme;

    /// <summary>Anything unreadable is Windows' own mode.</summary>
    public static AppTheme ReadTheme()
    {
        if (_theme is { } known) return known;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return (_theme = ParseTheme(key?.GetValue(ThemeValue) as string)).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return AppTheme.System;
        }
    }

    public static void WriteTheme(AppTheme theme)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(ThemeValue, Word(theme), RegistryValueKind.String);
        _theme = theme;
    }

    public static void WriteDuckAt(DuckAt mode)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(DuckAtValue, Word(mode), RegistryValueKind.String);
    }
}
