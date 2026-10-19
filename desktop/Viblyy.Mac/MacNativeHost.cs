namespace Viblyy.Mac;

/// <summary>
/// The Mac half of <see cref="NativeHost"/>: the relay reaches the app over its two sockets,
/// and each browser finds the relay through a manifest file of its own.
///
/// On Windows one registry key serves Chrome, Edge and Brave alike. On the Mac every browser
/// reads only its own folder, so the manifest is written into each one that is installed, and
/// into no other: a folder made for a browser that is not there would be litter.
/// </summary>
public static class MacNativeHost
{
    /// <summary>
    /// The browsers' own folders under <c>~/Library/Application Support</c>, each of which
    /// reads a <c>NativeMessagingHosts</c> folder inside it. Chrome's channels are separate
    /// browsers here.
    /// </summary>
    public static readonly IReadOnlyList<string> BrowserFolders =
    [
        "Google/Chrome",
        "Google/Chrome Beta",
        "Google/Chrome Dev",
        "Google/Chrome Canary",
        "Chromium",
        "Microsoft Edge",
        "BraveSoftware/Brave-Browser",
        "Vivaldi",
        "Arc/User Data",
    ];

    /// <summary>The app's second socket, beside the inbox's.</summary>
    public static string OutboxPath => Path.Combine(MacPlatform.Folder, "outbox.sock");

    /// <summary>The relay, on the browser's stdin and stdout.</summary>
    public static int Serve()
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return NativeHost.Serve(new SocketTarget(MacPlatform.SocketPath, OutboxPath), input, output);
    }

    /// <summary>The app behind its inbox and outbox sockets.</summary>
    public sealed class SocketTarget(string inboxPath, string outboxPath) : IRelayTarget
    {
        public bool IsRunning() => SocketSignalClient.IsListening(inboxPath);

        public bool Open() => SocketSignalClient.TrySendControl(inboxPath, MenuBarApp.OpenSettings);

        public bool Send(Signal signal) => SocketSignalClient.TrySend(inboxPath, signal);

        public TextReader? ConnectOutbox() => SocketOutbox.Connect(outboxPath);
    }

    /// <summary>
    /// How often a browser installed after the start is looked for: a look is one
    /// <c>Directory.Exists</c> for each of <see cref="BrowserFolders"/>. Chrome makes its folder at
    /// its first start, before the extension can be added to it, so the manifest is there by the
    /// time the extension asks for the app. Until 2026-10-19 the manifests were written at the
    /// start only, and a Chrome installed while the app ran was not linked until the app was
    /// started again (macos.md, Measured on a Mac).
    /// </summary>
    public static readonly TimeSpan LookAgainEvery = TimeSpan.FromSeconds(10);

    /// <summary>The browsers whose folder is there, in the order of <see cref="BrowserFolders"/>.</summary>
    public static IReadOnlyList<string> Installed(string? applicationSupport = null)
    {
        applicationSupport ??= Path.GetDirectoryName(MacPlatform.Folder)!;
        return BrowserFolders.Where(b => Directory.Exists(Root(applicationSupport, b))).ToList();
    }

    /// <summary>
    /// <see cref="Register"/> at the start, and again whenever a browser is there that was not at
    /// the last look, until <paramref name="ct"/> is cancelled. The log says the start and each
    /// browser that came, and nothing on the looks in between.
    /// </summary>
    public static async Task KeepRegisteredAsync(string exePath, Action<string> log, CancellationToken ct,
        string? applicationSupport = null, TimeSpan? every = null)
    {
        var known = Installed(applicationSupport);
        Register(exePath, log, applicationSupport);
        using var timer = new PeriodicTimer(every ?? LookAgainEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                var now = Installed(applicationSupport);
                if (now.Except(known).Any()) Register(exePath, log, applicationSupport);
                known = now;
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Tells each installed browser where the host is. Written at every start, so an app that
    /// was moved (to Applications, from Downloads) is found again. Returns the manifests
    /// written or already right.
    /// </summary>
    public static IReadOnlyList<string> Register(string exePath, Action<string> log, string? applicationSupport = null)
    {
        applicationSupport ??= Path.GetDirectoryName(MacPlatform.Folder)!;
        var text = NativeHost.HostManifest(exePath);
        var done = new List<string>();
        var names = new List<string>();
        foreach (var browser in BrowserFolders)
        {
            var root = Root(applicationSupport, browser);
            if (!Directory.Exists(root)) continue;
            var manifest = Path.Combine(root, "NativeMessagingHosts", NativeHost.Name + ".json");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
                if (!File.Exists(manifest) || File.ReadAllText(manifest) != text) File.WriteAllText(manifest, text);
                done.Add(manifest);
                names.Add(browser);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log($"[viblyy/browser] could not register with {browser}: {e.Message}");
            }
        }
        log(names.Count == 0
            ? "[viblyy/browser] no Chromium browser found to register with"
            : $"[viblyy/browser] registered with {string.Join(", ", names)}");
        return done;
    }

    private static string Root(string applicationSupport, string browser) =>
        Path.Combine([applicationSupport, .. browser.Split('/')]);
}
