using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// The Windows store for a person's choices: <c>HKCU\Software\Viblyy</c>, where they have always
/// been. Packaged, it is the real key since the package turned registry virtualization off for
/// Chrome's sake (AppxManifest.xml), so it stays after an uninstall. The kinds are the ones the
/// values were written with before the store existed — an int is a DWORD, a string[] a
/// MULTI_SZ — so every choice made on an earlier version reads the same.
/// </summary>
public sealed class RegistrySettingsStore : ISettingsStore
{
    public const string Key = @"Software\Viblyy";

    public object? Get(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name);
    }

    public IReadOnlyCollection<string> Names()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValueNames() ?? [];
    }

    public void Set(string name, object value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        switch (value)
        {
            case int i: key.SetValue(name, i, RegistryValueKind.DWord); break;
            case string s: key.SetValue(name, s, RegistryValueKind.String); break;
            case string[] a: key.SetValue(name, a, RegistryValueKind.MultiString); break;
            default: throw new ArgumentException($"a setting is a string, an int or a string[], not {value.GetType().Name}");
        }
    }

    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.DeleteValue(name, throwOnMissingValue: false);
    }
}
