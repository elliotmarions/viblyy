using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// Start with Windows, through the current user's Run key. No administrator is needed and
/// nothing is installed: the value is one command line, and removing it is the whole undo.
///
/// The value names this exe by its path. An exe that has been moved since is therefore not
/// "on" — the old value would start nothing — and ticking the box again writes the new path.
/// </summary>
public static class Autostart
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Viblyy";

    /// <summary><c>--autostart</c> tells the tray it was not started by a person, so it starts without a greeting.</summary>
    public static string CommandFor(string exePath) => $"\"{exePath}\" tray --autostart";

    public static bool IsOn(string exePath, string keyPath = RunKey)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(ValueName) is string value
            && string.Equals(value, CommandFor(exePath), StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool on, string exePath, string keyPath = RunKey)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        if (on) key.SetValue(ValueName, CommandFor(exePath), RegistryValueKind.String);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
