using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// The packaged app's choices: a JSON file in the package's LocalState, which Windows deletes
/// with the package. Not <c>HKCU\Software\Viblyy</c>: the package turns registry write
/// virtualization off so that Chrome can read the one key it needs (AppxManifest.xml,
/// <see cref="WindowsNativeHost.Register"/>), and every other key it wrote would then be the
/// real one too, and stay after an uninstall. Changed 2026-10-01, when the Store asked what
/// an uninstall leaves behind: now that key is the only thing outside the package.
///
/// The first packaged start copies whatever an earlier build left under the key, so a choice
/// made there, or the WSL distributions holding hooks, is not lost. The key itself is left
/// alone: a loose viblyy.exe on the same PC reads it.
/// </summary>
public static class PackagedSettings
{
    public const string FileName = "settings.json";

    public static JsonSettingsStore Open(string folder)
    {
        var store = new JsonSettingsStore(Path.Combine(folder, FileName));
        if (!File.Exists(store.Path)) Import(store, RegistrySettingsStore.Key);
        return store;
    }

    /// <summary>Copies the values under <paramref name="keyPath"/> in HKCU, read only. Testable with any key.</summary>
    public static void Import(ISettingsStore into, string keyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                var value = key.GetValue(name);
                if (value is string or int or string[]) into.Set(name, value);
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Nothing to copy, then: every reader falls back to its default.
        }
    }
}
