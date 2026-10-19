using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;

namespace Viblyy.Mac.Tests;

/// <summary>
/// The extension's relay on the Mac: the words through the app's inbox socket, the app's
/// decisions back through its outbox socket, and the manifests each browser reads. Unix
/// sockets work on Windows too, so these run on both CI runners.
/// </summary>
public sealed class MacNativeHostTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    // Short on purpose: a socket's path is limited to about a hundred bytes.
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vb-" + Guid.NewGuid().ToString("N")[..8]);
    private string Inbox => Path.Combine(_folder, "inbox.sock");
    private string Outbox => Path.Combine(_folder, "outbox.sock");

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public async Task The_extensions_duck_reaches_the_app_and_the_apps_duck_reaches_the_tabs()
    {
        var got = new TaskCompletionSource<Signal>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var inbox = new SocketInbox(Inbox, s => got.TrySetResult(s));
        var outbox = new SocketOutbox(Outbox);
        var running = Task.WhenAll(inbox.RunAsync(cts.Token), outbox.RunAsync(cts.Token));
        await UntilAsync(() => File.Exists(Inbox) && File.Exists(Outbox));

        // Chrome's side of the relay's stdin and stdout.
        using var toRelay = new AnonymousPipeServerStream(PipeDirection.Out);
        using var relayIn = new AnonymousPipeClientStream(PipeDirection.In, toRelay.ClientSafePipeHandle);
        using var fromRelay = new AnonymousPipeServerStream(PipeDirection.In);
        using var relayOut = new AnonymousPipeClientStream(PipeDirection.Out, fromRelay.ClientSafePipeHandle);
        var relay = Task.Factory.StartNew(
            () => NativeHost.Serve(new MacNativeHost.SocketTarget(Inbox, Outbox), relayIn, relayOut, listenRetryMs: 50),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Frame(toRelay, """{"v":1,"event":"ping"}""");
        Assert.Equal("""{"ok":true}""", await UnframeAsync(fromRelay));

        Frame(toRelay, """{"v":1,"event":"duck","provider":"claude","host":"claude.ai"}""");
        Assert.Equal("""{"ok":true}""", await UnframeAsync(fromRelay));
        Assert.Equal(new Signal(NativeHost.Source, "answer", "claude", "claude.ai"), await got.Task.WaitAsync(Patience));

        Frame(toRelay, """{"v":1,"event":"listen"}""");
        Assert.Equal(NativeHost.Connected, await UnframeAsync(fromRelay));
        await UntilAsync(() => outbox.Readers == 1);

        var duck = NativeHost.ForExtension(new TurnCommand(CommandKind.Duck, "claude-code/abc turn-end", "claude-code/abc"))!;
        outbox.Send(duck);
        Assert.Equal(duck, await UnframeAsync(fromRelay));

        // The app quitting: the tabs hear it go, so a duck it decided is not left standing.
        await cts.CancelAsync();
        await running;
        Assert.Equal(NativeHost.Gone, await UnframeAsync(fromRelay));

        toRelay.Dispose();
        Assert.Equal(0, await relay.WaitAsync(Patience));
    }

    [Fact]
    public async Task With_no_app_running_the_extension_is_told_so()
    {
        Directory.CreateDirectory(_folder);
        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"ping"}""");
        Frame(input, """{"v":1,"event":"duck","provider":"claude"}""");
        Frame(input, """{"v":1,"event":"open"}""");
        input.Position = 0;
        using var output = new MemoryStream();

        Assert.Equal(0, NativeHost.Serve(new MacNativeHost.SocketTarget(Inbox, Outbox), input, output));
        output.Position = 0;
        for (var i = 0; i < 3; i++)
            Assert.Equal("""{"ok":false,"error":"not running"}""", await UnframeAsync(output));
    }

    [Fact]
    public async Task A_state_published_before_the_relay_came_is_told_when_it_does()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var outbox = new SocketOutbox(Outbox);
        var running = outbox.RunAsync(cts.Token);
        await UntilAsync(() => File.Exists(Outbox));

        outbox.Publish("""{"v":1,"event":"state","phase":"working"}""");
        using var reader = SocketOutbox.Connect(Outbox)!;
        Assert.Equal("""{"v":1,"event":"state","phase":"working"}""", await reader.ReadLineAsync().WaitAsync(Patience));

        await cts.CancelAsync();
        await running;
        Assert.False(File.Exists(Outbox));
    }

    [Fact]
    public void No_outbox_is_answered_at_once() => Assert.Null(SocketOutbox.Connect(Outbox));

    [Fact]
    public void Only_the_installed_browsers_get_a_manifest_naming_the_app()
    {
        var support = Path.Combine(_folder, "Application Support");
        Directory.CreateDirectory(Path.Combine(support, "Google", "Chrome"));
        Directory.CreateDirectory(Path.Combine(support, "Microsoft Edge"));
        var exe = "/Applications/Viblyy.app/Contents/MacOS/viblyy";
        var logged = new List<string>();

        var written = MacNativeHost.Register(exe, logged.Add, support);

        Assert.Equal(
            [
                Path.Combine(support, "Google", "Chrome", "NativeMessagingHosts", "com.viblyy.desktop.json"),
                Path.Combine(support, "Microsoft Edge", "NativeMessagingHosts", "com.viblyy.desktop.json"),
            ],
            written);
        foreach (var manifest in written)
            Assert.Equal(NativeHost.HostManifest(exe), File.ReadAllText(manifest));
        // A browser that is not installed gets nothing, not even its folder.
        Assert.False(Directory.Exists(Path.Combine(support, "BraveSoftware")));
        Assert.False(Directory.Exists(Path.Combine(support, "Arc")));
        Assert.Equal(["[viblyy/browser] registered with Google/Chrome, Microsoft Edge"], logged);
    }

    [Fact]
    public void A_moved_app_is_written_in_again()
    {
        var support = Path.Combine(_folder, "Application Support");
        Directory.CreateDirectory(Path.Combine(support, "Google", "Chrome"));
        MacNativeHost.Register("/Users/me/Downloads/Viblyy.app/Contents/MacOS/viblyy", _ => { }, support);

        var written = MacNativeHost.Register("/Applications/Viblyy.app/Contents/MacOS/viblyy", _ => { }, support);

        Assert.Contains("/Applications/Viblyy.app", File.ReadAllText(Assert.Single(written)));
    }

    [Fact]
    public async Task A_browser_installed_while_the_app_runs_is_registered_without_a_new_start()
    {
        var support = Path.Combine(_folder, "Application Support");
        Directory.CreateDirectory(support);
        var exe = "/Applications/Viblyy.app/Contents/MacOS/viblyy";
        var logged = new ConcurrentQueue<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        var keeping = MacNativeHost.KeepRegisteredAsync(exe, logged.Enqueue, cts.Token, support, TimeSpan.FromMilliseconds(20));
        Assert.Equal(["[viblyy/browser] no Chromium browser found to register with"], logged.ToList());

        // Chrome's first start, after the app's.
        Directory.CreateDirectory(Path.Combine(support, "Google", "Chrome"));
        await UntilAsync(() => logged.Count == 2);
        var manifest = Path.Combine(support, "Google", "Chrome", "NativeMessagingHosts", "com.viblyy.desktop.json");
        Assert.Equal(NativeHost.HostManifest(exe), File.ReadAllText(manifest));

        // Looked for again and again, and said once.
        await Task.Delay(200);
        await cts.CancelAsync();
        await keeping.WaitAsync(Patience);
        Assert.Equal(
            ["[viblyy/browser] no Chromium browser found to register with", "[viblyy/browser] registered with Google/Chrome"],
            logged.ToList());
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "never got there");
            await Task.Delay(20);
        }
    }

    private static void Frame(Stream to, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        to.Write(BitConverter.GetBytes(body.Length));
        to.Write(body);
        to.Flush();
    }

    private static async Task<string> UnframeAsync(Stream from)
    {
        var header = new byte[4];
        await from.ReadExactlyAsync(header).AsTask().WaitAsync(Patience);
        var body = new byte[BitConverter.ToInt32(header)];
        await from.ReadExactlyAsync(body).AsTask().WaitAsync(Patience);
        return Encoding.UTF8.GetString(body);
    }
}
