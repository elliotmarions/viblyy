namespace Viblyy;

/// <summary>
/// A second start asking the running app to open its window. One named event per page,
/// in the session's own namespace like the mutex that makes the app single. An event carries
/// nothing but "now", which is all there is to say — no pipe message, so the inbox stays the
/// five words of the signal protocol and nothing else.
/// </summary>
public static class OpenRequest
{
    /// <summary>
    /// What a second start asks for. Quit is the same as Quit Viblyy in the menu: the music goes
    /// back up first. SignIn is the browser's <c>viblyy://</c> link: the code is in a file beside
    /// the log (<see cref="Protocol"/>), and this says it is there.
    /// </summary>
    public enum Page { Now, Settings, Flyout, Quit, SignIn }

    private static string Name(string pipeName, Page page) => $@"Local\{pipeName}-open-{page.ToString().ToLowerInvariant()}";

    /// <summary>Signals the running app. False when there is none to hear it.</summary>
    public static bool Send(string pipeName, Page page)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(pipeName, page), out var handle)) return false;
        using (handle) handle.Set();
        return true;
    }

    /// <summary>Calls <paramref name="open"/> on a pool thread each time a second start asks. Dispose to stop.</summary>
    public static IDisposable Listen(string pipeName, Action<Page> open)
    {
        var handles = new List<(EventWaitHandle Event, RegisteredWaitHandle Wait)>();
        foreach (var page in Enum.GetValues<Page>())
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Name(pipeName, page));
            var wait = ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => open(page), null, Timeout.Infinite, executeOnlyOnce: false);
            handles.Add((ev, wait));
        }
        return new Listening(handles);
    }

    private sealed class Listening(List<(EventWaitHandle Event, RegisteredWaitHandle Wait)> handles) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (ev, wait) in handles)
            {
                wait.Unregister(null);
                ev.Dispose();
            }
        }
    }
}
