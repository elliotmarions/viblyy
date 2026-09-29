using System.IO.Pipes;
using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The outbox and a reader standing in for the extension's relay, over a real named pipe.
/// </summary>
public sealed class OutboxTests : IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly string _pipe = $"viblyy-test-{Guid.NewGuid():N}-out";
    private readonly CancellationTokenSource _cts = new();
    private Outbox? _outbox;
    private Task? _running;

    public Task InitializeAsync()
    {
        _outbox = new Outbox(_pipe);
        _running = _outbox.RunAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_running is not null) await _running;
        _cts.Dispose();
    }

    private async Task<(NamedPipeClientStream Pipe, StreamReader Reader)> ConnectAsync()
    {
        var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.In, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        await pipe.ConnectAsync((int)Patience.TotalMilliseconds);
        return (pipe, new StreamReader(pipe, new UTF8Encoding(false)));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the outbox never got there");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Every_connected_browser_hears_each_line()
    {
        var (a, readA) = await ConnectAsync();
        var (b, readB) = await ConnectAsync();
        await UntilAsync(() => _outbox!.Readers == 2);

        _outbox!.Send("""{"v":1,"event":"duck","from":"claude-code"}""");
        _outbox.Send("""{"v":1,"event":"restore","from":"claude-code"}""");

        foreach (var read in new[] { readA, readB })
        {
            Assert.Equal("""{"v":1,"event":"duck","from":"claude-code"}""", await read.ReadLineAsync().WaitAsync(Patience));
            Assert.Equal("""{"v":1,"event":"restore","from":"claude-code"}""", await read.ReadLineAsync().WaitAsync(Patience));
        }
        a.Dispose();
        b.Dispose();
    }

    [Fact]
    public async Task A_closed_browser_is_dropped_and_the_others_still_hear()
    {
        var (gone, _) = await ConnectAsync();
        var (stays, read) = await ConnectAsync();
        await UntilAsync(() => _outbox!.Readers == 2);

        gone.Dispose();
        _outbox!.Send("""{"v":1,"event":"duck","from":"claude-desktop"}""");

        Assert.Equal("""{"v":1,"event":"duck","from":"claude-desktop"}""", await read.ReadLineAsync().WaitAsync(Patience));
        await UntilAsync(() => _outbox.Readers == 1);
        stays.Dispose();
    }

    [Fact]
    public async Task A_browser_that_connects_later_is_told_the_state_at_once()
    {
        const string working = """{"v":1,"event":"state","surface":"claude-code","phase":"working","ducked":false,"paused":false}""";
        _outbox!.Publish(working);

        var (pipe, read) = await ConnectAsync();
        Assert.Equal(working, await read.ReadLineAsync().WaitAsync(Patience));
        pipe.Dispose();
    }

    [Fact]
    public async Task The_same_state_is_not_sent_twice()
    {
        var (pipe, read) = await ConnectAsync();
        await UntilAsync(() => _outbox!.Readers == 1);

        const string idle = """{"v":1,"event":"state","surface":null,"phase":null,"ducked":false,"paused":false}""";
        const string down = """{"v":1,"event":"state","surface":"claude-code","phase":"answered","ducked":true,"paused":false}""";
        _outbox!.Publish(idle);
        _outbox.Publish(idle);
        _outbox.Publish(down);

        Assert.Equal(idle, await read.ReadLineAsync().WaitAsync(Patience));
        Assert.Equal(down, await read.ReadLineAsync().WaitAsync(Patience));
        pipe.Dispose();
    }

    [Fact]
    public async Task The_relay_hears_the_app_close()
    {
        var (pipe, read) = await ConnectAsync();
        await UntilAsync(() => _outbox!.Readers == 1);

        await _cts.CancelAsync();
        await _running!;

        // End of stream: the relay's cue to tell the extension the app is gone.
        Assert.Null(await read.ReadLineAsync().WaitAsync(Patience));
        pipe.Dispose();
    }
}

/// <summary>
/// The relay as Chrome runs it — Native Messaging framing on its stdin and stdout — against
/// a real outbox. What the extension would read is what these tests read.
/// </summary>
public sealed class RelayTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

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

    [Fact]
    public async Task Open_with_no_app_running_says_so()
    {
        var pipe = $"viblyy-test-{Guid.NewGuid():N}";
        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"open"}""");
        input.Position = 0;
        using var output = new MemoryStream();

        Assert.Equal(0, WindowsNativeHost.Serve(pipe, input, output));
        output.Position = 0;
        Assert.Equal("""{"ok":false,"error":"not running"}""", await UnframeAsync(output));
    }

    [Fact]
    public async Task Open_rings_the_running_apps_bell()
    {
        var pipe = $"viblyy-test-{Guid.NewGuid():N}";
        var asked = new TaskCompletionSource<OpenRequest.Page>();
        using var listening = OpenRequest.Listen(pipe, page => asked.TrySetResult(page));

        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"open"}""");
        input.Position = 0;
        using var output = new MemoryStream();

        Assert.Equal(0, WindowsNativeHost.Serve(pipe, input, output));
        output.Position = 0;
        Assert.Equal("""{"ok":true}""", await UnframeAsync(output));
        Assert.Equal(OpenRequest.Page.Now, await asked.Task.WaitAsync(Patience));
    }

    [Fact]
    public async Task The_extension_hears_the_app_and_hears_it_go()
    {
        var pipe = $"viblyy-test-{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource();
        var outbox = new Outbox(Outbox.NameFor(pipe));
        var running = outbox.RunAsync(cts.Token);

        // Chrome's side of the relay's stdin and stdout.
        using var toRelay = new AnonymousPipeServerStream(PipeDirection.Out);
        using var relayIn = new AnonymousPipeClientStream(PipeDirection.In, toRelay.ClientSafePipeHandle);
        using var fromRelay = new AnonymousPipeServerStream(PipeDirection.In);
        using var relayOut = new AnonymousPipeClientStream(PipeDirection.Out, fromRelay.ClientSafePipeHandle);
        var relay = Task.Factory.StartNew(() => WindowsNativeHost.Serve(pipe, relayIn, relayOut, listenRetryMs: 50),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Frame(toRelay, """{"v":1,"event":"listen"}""");
        Assert.Equal(NativeHost.Connected, await UnframeAsync(fromRelay));

        var duck = NativeHost.ForExtension(new TurnCommand(CommandKind.Duck, "claude-desktop/chat turn-end", "claude-desktop/chat"))!;
        outbox.Send(duck);
        Assert.Equal(duck, await UnframeAsync(fromRelay));

        await cts.CancelAsync();
        await running;
        Assert.Equal(NativeHost.Gone, await UnframeAsync(fromRelay));

        // Chrome closing the port: stdin ends, and the relay exits.
        toRelay.Dispose();
        Assert.Equal(0, await relay.WaitAsync(Patience));
    }
}
