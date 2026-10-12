namespace Viblyy;

/// <summary>
/// What an answer does to the music: the extension's "What to do". Turning down keeps it
/// playing quietly; pausing stops the player the way its own pause button would, and plays
/// it again when you send — only what Viblyy paused, never a pause of your own.
/// </summary>
public enum MusicMode { TurnDown, Pause }

/// <summary>
/// How the window and the flyout look. Dark for everyone at first, Elliot's choice
/// (2026-09-26); Light for whoever picks it. In the order Settings shows them.
/// </summary>
public enum AppTheme { Light, Dark }

/// <summary>
/// What a person chose in Settings, kept next to the setup's flags (Setup) in the
/// platform's <see cref="SettingsStore"/>: the registry on Windows, a file on macOS.
/// </summary>
public static class Prefs
{
    private const string DuckAtValue = "DuckAt";
    private const string WhileTasksRunValue = "WhileTasksRun";
    private const string DuckLevelValue = "DuckLevel";
    private const string ModeValue = "Mode";
    private const string ThemeValue = "Theme";
    private const string WslHooksValue = "WslHooks";
    private const string CheckUpdatesValue = "CheckUpdates";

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
            return SettingsStore.Current.Get(DuckAtValue) as string == Word(DuckAt.AsItArrives) ? DuckAt.AsItArrives : DuckAt.WhenDone;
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
            return (_duckLevel = SettingsStore.Current.Get(DuckLevelValue) is int level ? ClampDuckLevel(level) : DefaultDuckLevel).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return DefaultDuckLevel;
        }
    }

    public static void WriteDuckLevel(int percent)
    {
        var level = ClampDuckLevel(percent);
        SettingsStore.Current.Set(DuckLevelValue, level);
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
            return (_mode = SettingsStore.Current.Get(ModeValue) as string == Word(MusicMode.Pause) ? MusicMode.Pause : MusicMode.TurnDown).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return MusicMode.TurnDown;
        }
    }

    public static void WriteMode(MusicMode mode)
    {
        SettingsStore.Current.Set(ModeValue, Word(mode));
        _mode = mode;
    }

    public static string Word(AppTheme theme) => theme == AppTheme.Light ? "light" : "dark";

    /// <summary>Only a chosen Light is light: nothing chosen, and anything unreadable, is the default, Dark.</summary>
    public static AppTheme ParseTheme(string? word) => word == "light" ? AppTheme.Light : AppTheme.Dark;

    // Read once and kept, like the mode: every paint of the flyout asks for its palette.
    private static AppTheme? _theme;

    /// <summary>Anything unreadable is Dark, the default.</summary>
    public static AppTheme ReadTheme()
    {
        if (_theme is { } known) return known;
        try
        {
            return (_theme = ParseTheme(SettingsStore.Current.Get(ThemeValue) as string)).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return AppTheme.Dark;
        }
    }

    public static void WriteTheme(AppTheme theme)
    {
        SettingsStore.Current.Set(ThemeValue, Word(theme));
        _theme = theme;
    }

    public static void WriteDuckAt(DuckAt mode)
    {
        SettingsStore.Current.Set(DuckAtValue, Word(mode));
    }

    public static string Word(WhileTasksRun choice) => choice == WhileTasksRun.StayUp ? "stay-up" : "go-down";

    // Read once and kept, like the mode: the window asks at every refresh.
    private static WhileTasksRun? _whileTasksRun;

    /// <summary>Only a chosen StayUp waits: nothing chosen, and anything unreadable, is what the app always did.</summary>
    public static WhileTasksRun ReadWhileTasksRun()
    {
        if (_whileTasksRun is { } known) return known;
        try
        {
            return (_whileTasksRun = SettingsStore.Current.Get(WhileTasksRunValue) as string == Word(WhileTasksRun.StayUp) ? WhileTasksRun.StayUp : WhileTasksRun.GoDown).Value;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return WhileTasksRun.GoDown;
        }
    }

    public static void WriteWhileTasksRun(WhileTasksRun choice)
    {
        SettingsStore.Current.Set(WhileTasksRunValue, Word(choice));
        _whileTasksRun = choice;
    }

    /// <summary>
    /// Whether the Mac app asks viblyy.com once a day for a newer version (Updates). On until
    /// turned off; anything unreadable is on, so a broken file never leaves someone on an old
    /// version without knowing.
    /// </summary>
    public static bool ReadCheckUpdates()
    {
        try
        {
            return SettingsStore.Current.Get(CheckUpdatesValue) as string != "off";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    public static void WriteCheckUpdates(bool on) => SettingsStore.Current.Set(CheckUpdatesValue, on ? "on" : "off");

    /// <summary>
    /// The WSL distributions Viblyy's hooks were written into (<see cref="Wsl"/>). Kept here
    /// rather than read from each one's settings, because reading them starts the Linux
    /// behind it, and the window asks every few seconds.
    /// </summary>
    public static IReadOnlyList<string> ReadWslHooks()
    {
        try
        {
            return SettingsStore.Current.Get(WslHooksValue) is string[] names ? names : [];
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    public static void WriteWslHooks(IEnumerable<string> distros)
    {
        var names = distros.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) SettingsStore.Current.Delete(WslHooksValue);
        else SettingsStore.Current.Set(WslHooksValue, names);
    }
}
