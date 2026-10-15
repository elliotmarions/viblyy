namespace Viblyy;

/// <summary>
/// What the tray app saw and decided, in a file: %LOCALAPPDATA%\Viblyy\viblyy.log, or the
/// package's LocalState folder for the Microsoft Store build. The tray
/// has no console, and without this a live test says only that the music did or did not
/// move, never why. At <see cref="Limit"/> the file becomes viblyy.old.log and a new one
/// starts, so the two together never pass twice that.
///
/// Writing never throws: a full disk or a locked file costs the log, not the music.
/// </summary>
public sealed class LogFile
{
    public const long Limit = 1024 * 1024;

    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _old;

    public LogFile(string? folder = null)
    {
        // Packaged, writes to %LOCALAPPDATA% are redirected into the package anyway; the
        // package's own folder is where they land, said outright so "Open the log" finds it.
        folder ??= AppPlatform.DataFolder;
        _path = Path.Combine(folder, "viblyy.log");
        _old = Path.Combine(folder, "viblyy.old.log");
    }

    public string FilePath => _path;

    public void Write(string line)
    {
        var stamped = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var info = new FileInfo(_path);
                if (info.Exists && info.Length + stamped.Length > Limit)
                    File.Move(_path, _old, overwrite: true);
                File.AppendAllText(_path, stamped);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// A signal as <c>viblyy run</c> prints it, without the time the log adds. The count of
    /// background tasks is added when the hook gave one, so an end that waited for them can be
    /// told from one whose hook named an older exe that sends none.
    /// </summary>
    public static string Line(Signal s) =>
        $"{s.Source,-14} {TrayText.Short(s.Session),-8}  {TrayText.Folder(s.Cwd),-24} {s.Event}" +
        (s.Tasks is { } tasks ? $"  tasks={tasks}" : "");

    /// <summary>A decision as <c>viblyy run</c> prints it, without the time the log adds.</summary>
    public static string Line(TurnCommand c) =>
        $"-> {c.Kind.ToString().ToLowerInvariant()} ({c.Reason})";
}
