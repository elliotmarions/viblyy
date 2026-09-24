using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Viblyy;

/// <summary>
/// Whether this exe was started from inside another app's package, and the way out.
///
/// A loose exe started by a packaged app runs in that app's container. Claude Desktop is
/// one: ask Claude Code in it to start Viblyy, and Viblyy's writes to HKCU and %LOCALAPPDATA%
/// land in Claude's private copies (Packages\Claude_…\LocalCache). Everything works from
/// inside — the key reads back, the manifest is there, a ping answers — but Chrome reads the
/// real registry, finds no host and the extension says Viblyy Desktop was not found. Seen
/// 2026-09-25, and it took a long look to see, because every check from inside passed.
///
/// There is no package identity to ask for (GetCurrentPackageFullName says "no package"
/// there), so the question goes to the file system: a file opened in %LOCALAPPDATA%\Viblyy
/// has a final path, and in a container it is the package's copy.
///
/// The way out is Explorer. It hands the start to the shell, which is outside every
/// container, so the exe starts again as if it had been double-clicked. Measured the same
/// day from Claude Code: a file written by a start through explorer.exe was the real one.
/// </summary>
public static class Container
{
    /// <summary>How long a start through Explorer counts as just tried, so a start that is still inside does not loop.</summary>
    public static readonly TimeSpan TriedWithin = TimeSpan.FromMinutes(1);

    private const string TriedFile = "left-container.txt";

    /// <summary>
    /// The app whose container this runs in ("Claude"), or null when it runs on its own —
    /// and always null for the packaged Viblyy, whose writes are redirected into its own
    /// package by design.
    /// </summary>
    public static string? Detect()
    {
        if (Packaged.IsPackaged) return null;
        try
        {
            var folder = Folder();
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "where.tmp");
            string? final;
            using (var probe = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                final = FinalPath(probe.SafeFileHandle);
            // Deleted by hand: FileOptions.DeleteOnClose leaves the file standing inside a
            // container (measured in Claude's, 2026-09-25).
            File.Delete(path);
            return final is null ? null : AppOf(final);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not knowing is not a reason to stop the app from starting.
            return null;
        }
    }

    /// <summary>
    /// The app a path was redirected into: the package folder's name up to its publisher
    /// hash (<c>…\Packages\Claude_pzs8sxrjxfjjc\LocalCache\…</c> is "Claude"). Null for a
    /// path that is not a package's copy.
    /// </summary>
    public static string? AppOf(string finalPath)
    {
        var parts = finalPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 2 < parts.Length; i++)
        {
            if (!parts[i].Equals("Packages", StringComparison.OrdinalIgnoreCase)) continue;
            if (!parts[i + 2].Equals("LocalCache", StringComparison.OrdinalIgnoreCase)) continue;
            var package = parts[i + 1];
            var hash = package.LastIndexOf('_');
            var name = hash > 0 ? package[..hash] : package;
            // A family name is Publisher.App at times; the last part is what a person knows.
            var dot = name.LastIndexOf('.');
            return dot >= 0 && dot < name.Length - 1 && !char.IsDigit(name[dot + 1]) ? name[(dot + 1)..] : name;
        }
        return null;
    }

    /// <summary>
    /// Starts this exe again through Explorer, outside the container. False when that was
    /// already tried a moment ago — the start that came back is still inside, and a second
    /// try would only go round — or when Explorer could not be started.
    /// </summary>
    public static bool Leave(string exePath, DateTimeOffset now)
    {
        var tried = Path.Combine(Folder(), TriedFile);
        try
        {
            if (JustTried(File.Exists(tried) ? File.ReadAllText(tried) : null, now)) return false;
            // Written in the container's copy, which is where a start that is still inside
            // will look. A start that got out never sees it.
            File.WriteAllText(tried, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var explorer = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                $"\"{exePath}\"") { UseShellExecute = false });
            return explorer is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Whether the marker says a start through Explorer was made less than <see cref="TriedWithin"/> ago.</summary>
    public static bool JustTried(string? written, DateTimeOffset now)
    {
        if (!long.TryParse(written?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var at))
            return false;
        // Compared as seconds, so a marker with any number in it cannot throw on the way.
        var since = now.ToUnixTimeSeconds() - at;
        return since >= 0 && since < (long)TriedWithin.TotalSeconds;
    }

    private static string Folder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Viblyy");

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        return length == 0 || length >= buffer.Capacity ? null : buffer.ToString();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint length, uint flags);
}
