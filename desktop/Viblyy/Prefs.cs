using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// What a person chose in Settings, kept in <c>HKCU\Software\Viblyy</c> next to the welcome
/// card's flag. Packaged, the key is redirected into the package, and that is fine: only
/// Viblyy reads it.
/// </summary>
public static class Prefs
{
    public const string Key = @"Software\Viblyy";
    private const string DuckAtValue = "DuckAt";
    private const string DuckLevelValue = "DuckLevel";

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

    public static void WriteDuckAt(DuckAt mode)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(DuckAtValue, Word(mode), RegistryValueKind.String);
    }
}
