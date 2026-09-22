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

    public static void WriteDuckAt(DuckAt mode)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(DuckAtValue, Word(mode), RegistryValueKind.String);
    }
}
