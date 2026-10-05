namespace Viblyy;

/// <summary>
/// Where Claude Desktop keeps its own files: the chat's cache (<see cref="ChatCache"/>), its
/// language (<see cref="ClaudeLanguage"/>) and the Code tab's sessions
/// (<see cref="CodeSessionFiles"/>).
///
/// On Windows that is <c>%APPDATA%\Claude</c> for the Claude Desktop that is installed with
/// its own installer. The one from the Microsoft Store is a package, and Windows keeps a
/// package's roaming files inside the package:
/// <c>%LOCALAPPDATA%\Packages\Claude_…\LocalCache\Roaming\Claude</c>. Seen 2026-10-02 on
/// Elliot's PC, where <c>%APPDATA%\Claude</c> did not exist at all: the log said "no chat
/// cache" at every start, and the language was read as never set. Only a program inside the
/// package sees the files at the plain path.
///
/// The folder written to last is the one in use. Someone who moved from the installer to
/// the Store has both, and the old one stands still.
/// </summary>
public static class ClaudeDesktopData
{
    public static string Folder
    {
        get
        {
            var plain = Path.Combine(ChatCache.AppData, "Claude");
            return OperatingSystem.IsWindows() ? Newest(Packaged().Prepend(plain)) ?? plain : plain;
        }
    }

    /// <summary>The Store package's copies, if there are any. The package's name ends in its publisher's hash.</summary>
    private static IEnumerable<string> Packaged()
    {
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        try
        {
            if (!Directory.Exists(packages)) return [];
            return Directory.EnumerateDirectories(packages, "Claude_*")
                .Select(package => Path.Combine(package, "LocalCache", "Roaming", "Claude"))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The folder among <paramref name="candidates"/> that exists and was written to last, or null when none exists.</summary>
    public static string? Newest(IEnumerable<string> candidates)
    {
        string? newest = null;
        var at = DateTime.MinValue;
        foreach (var folder in candidates)
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                var written = Directory.GetLastWriteTimeUtc(folder);
                if (newest is not null && written <= at) continue;
                newest = folder;
                at = written;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return newest;
    }
}
