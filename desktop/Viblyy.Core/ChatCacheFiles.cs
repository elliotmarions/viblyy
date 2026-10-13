namespace Viblyy;

/// <summary>
/// Every new file in Claude Desktop's cache folder, read as it lands, into the finished
/// answers it holds (<see cref="ChatCache"/>). The first is the newest file already there,
/// so an answer saved before anything moved is not taken for a new one. A file that cannot
/// be read — gone before it was, or not the format — is skipped, and said once.
///
/// Shared by the Windows and the macOS watcher: the folder differs
/// (<see cref="ChatCache.Folder"/>), the files are Chromium's on both.
/// </summary>
public sealed class ChatCacheFiles : IDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<IReadOnlySet<string>> _read = new();
    private readonly Action<string> _log;
    private readonly FileSystemWatcher? _watcher;
    private int _failed;

    public ChatCacheFiles(Action<string> log, string? folder = null)
    {
        _log = log;
        folder ??= ChatCache.Folder;
        if (!Directory.Exists(folder))
        {
            log($"no chat cache at {folder}; minimised answers end on the CPU alone");
            return;
        }
        var newest = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        if (newest is not null) Read(newest.FullName);

        _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
        _watcher.Created += (_, e) => Read(e.FullPath);
        _watcher.EnableRaisingEvents = true;
    }

    public IReadOnlySet<string>? Next() => _read.TryDequeue(out var finished) ? finished : null;

    /// <summary>
    /// Watching, and the last file read was in the format. One that was not, and the CPU
    /// goes back to ending answers on its own.
    /// </summary>
    public bool Working => _watcher is not null && _lastRead;

    private volatile bool _lastRead;

    // On the watcher's thread. Chromium writes the file in a few pieces; it is read once
    // its size has held for 50 ms.
    private void Read(string path)
    {
        try
        {
            long last = -1;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                var info = new FileInfo(path);
                if (!info.Exists || (info.Attributes & FileAttributes.Directory) != 0) return;
                var size = info.Length;
                if (size > 0 && size == last)
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                    if (ChatCache.FinishedAnswers(bytes) is { } finished)
                    {
                        _lastRead = true;
                        _read.Enqueue(finished);
                    }
                    else
                    {
                        NotTheFormat();
                    }
                    return;
                }
                last = size;
                Thread.Sleep(50);
            }
        }
        catch (IOException) { }                 // replaced before it was read
        catch (UnauthorizedAccessException) { }
        // The format is nobody's published one, and this is the watcher's thread, where
        // anything uncaught ends the app: whatever a file does to the reader, it is a file
        // that was not read (security review, 2026-10-06).
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or OutOfMemoryException)
        {
            NotTheFormat();
        }
    }

    private void NotTheFormat()
    {
        _lastRead = false;
        if (Interlocked.Exchange(ref _failed, 1) == 0) _log("a chat cache file was not in the expected format");
    }

    public void Dispose() => _watcher?.Dispose();
}
