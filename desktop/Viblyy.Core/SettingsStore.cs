using System.Text.Json;

namespace Viblyy;

/// <summary>
/// Where a person's choices are kept: the duck level, the mode, the theme, the setup's flags,
/// the closed tips. On Windows that is <c>HKCU\Software\Viblyy</c> (RegistrySettingsStore, in
/// the Windows app); on macOS a JSON file in Application Support (<see cref="JsonSettingsStore"/>).
/// The readers — Prefs, Setup, Tips, ClaudeLanguage — only ever see names and values, so the
/// same code decides what a missing or broken value means on both systems.
///
/// Values are a <see cref="string"/>, an <see cref="int"/> or a <see cref="string"/>[], the three
/// kinds the registry held them as. A store may throw
/// <see cref="System.Security.SecurityException"/>, <see cref="UnauthorizedAccessException"/> or
/// <see cref="IOException"/>, as the registry did, and the readers catch exactly those.
/// </summary>
public interface ISettingsStore
{
    object? Get(string name);
    IReadOnlyCollection<string> Names();
    void Set(string name, object value);
    void Delete(string name);
}

/// <summary>
/// The store the app was started with. Program sets it before anything reads a setting; until
/// then, and in the tests, choices live in memory and are gone at exit, which is never what a
/// person's machine should see but is exactly what a test wants.
/// </summary>
public static class SettingsStore
{
    public static ISettingsStore Current { get; set; } = new MemorySettingsStore();
}

public sealed class MemorySettingsStore : ISettingsStore
{
    private readonly Dictionary<string, object> _values = [];
    private readonly object _lock = new();

    public object? Get(string name) { lock (_lock) return _values.GetValueOrDefault(name); }
    public IReadOnlyCollection<string> Names() { lock (_lock) return [.. _values.Keys]; }
    public void Set(string name, object value) { lock (_lock) _values[name] = Check(value); }
    public void Delete(string name) { lock (_lock) _values.Remove(name); }

    internal static object Check(object value) => value is string or int or string[]
        ? value
        : throw new ArgumentException($"a setting is a string, an int or a string[], not {value.GetType().Name}");
}

/// <summary>
/// One JSON object in a file, read at every Get so that two processes — the app and a hook
/// that asks — see the same thing, and written whole through a temporary file so that a crash
/// mid-write leaves the previous choices rather than half a file. A file that cannot be parsed
/// reads as empty, the same as a registry key nobody has written yet: every reader already
/// falls back to its default.
/// </summary>
public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private readonly object _lock = new();

    public string Path => path;

    public object? Get(string name)
    {
        lock (_lock) return Read().TryGetValue(name, out var v) ? v : null;
    }

    public IReadOnlyCollection<string> Names()
    {
        lock (_lock) return [.. Read().Keys];
    }

    public void Set(string name, object value)
    {
        lock (_lock)
        {
            var all = Read();
            all[name] = MemorySettingsStore.Check(value);
            Write(all);
        }
    }

    public void Delete(string name)
    {
        lock (_lock)
        {
            var all = Read();
            if (all.Remove(name)) Write(all);
        }
    }

    private Dictionary<string, object> Read()
    {
        if (!File.Exists(path)) return [];
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
            var all = new Dictionary<string, object>();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                object? v = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number when p.Value.TryGetInt32(out var i) => i,
                    JsonValueKind.Array when p.Value.EnumerateArray().All(e => e.ValueKind == JsonValueKind.String) =>
                        p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray(),
                    _ => null,
                };
                if (v is not null) all[p.Name] = v;
            }
            return all;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Write(Dictionary<string, object> all)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }
}
