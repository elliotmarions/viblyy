using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The inbox and the client against each other, over a real named pipe. Each test gets its
/// own pipe name, so they can run in parallel and never reach a viblyy that happens to be
/// running on the machine.
/// </summary>
public sealed class InboxTests : IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly string _pipe = $"viblyy-test-{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<Signal> _received = new();
    private readonly ConcurrentQueue<string> _log = new();
    private readonly SemaphoreSlim _arrived = new(0);
    private Task? _running;

    private void Start()
    {
        var inbox = new Inbox(_pipe, s => { _received.Enqueue(s); _arrived.Release(); }, _log.Enqueue);
        _running = inbox.RunAsync(_cts.Token);
    }

    private async Task WaitForAsync(int count)
    {
        for (var i = 0; i < count; i++)
            Assert.True(await _arrived.WaitAsync(Patience), $"only {i} of {count} signal(s) arrived");
    }

    // The log is written on the connection's own reader, which may finish after a later
    // connection has already delivered. So it is waited for, not assumed.
    private async Task EventuallyLoggedAsync(string fragment)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!_log.Any(l => l.Contains(fragment)))
        {
            Assert.True(DateTime.UtcNow < deadline, $"nothing containing '{fragment}' was logged");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task A_sent_signal_arrives_as_it_was_sent()
    {
        Start();
        var sent = new Signal("claude-code", "turn-end", "session-a", @"C:\work\flow");

        Assert.True(SignalClient.TrySend(_pipe, sent, timeoutMs: 2000));
        await WaitForAsync(1);

        Assert.Equal(sent, Assert.Single(_received));
    }

    [Fact]
    public async Task Signals_from_separate_hooks_all_arrive()
    {
        Start();
        var sent = Enumerable.Range(0, 10)
            .Select(i => new Signal("claude-code", i % 2 == 0 ? "turn-start" : "turn-end", $"session-{i}"))
            .ToList();

        // In parallel, the way two terminals would fire at once. Each sender on a thread of
        // its own, as a hook is a process of its own: ten blocking Connects on the thread pool
        // starved the inbox's own continuations on a two-core CI runner, and two timed out.
        var delivered = await Task.WhenAll(sent.Select(s => Task.Factory.StartNew(
            () => SignalClient.TrySend(_pipe, s, timeoutMs: 2000),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        Assert.All(delivered, d => Assert.True(d));
        await WaitForAsync(sent.Count);

        Assert.Equal(sent.OrderBy(s => s.Session), _received.OrderBy(s => s.Session));
    }

    [Fact]
    public async Task A_bad_line_is_logged_and_the_inbox_keeps_listening()
    {
        Start();

        await using (var raw = new NamedPipeClientStream(".", _pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            await raw.ConnectAsync(2000);
            await raw.WriteAsync(Encoding.UTF8.GetBytes("this is not a signal\n"));
            await raw.FlushAsync();
            raw.WaitForPipeDrain();
        }

        var good = new Signal("claude-code", "waiting", "session-b");
        Assert.True(SignalClient.TrySend(_pipe, good, timeoutMs: 2000));
        await WaitForAsync(1);

        Assert.Equal(good, Assert.Single(_received));
        await EventuallyLoggedAsync("not JSON");
    }

    [Fact]
    public async Task A_handler_that_throws_does_not_take_the_inbox_down()
    {
        // Throws on one event rather than on the first call: connections are read in
        // parallel, so which of the two lines arrives first is not given.
        var inbox = new Inbox(_pipe, s =>
        {
            if (s.Event == "turn-start") throw new InvalidOperationException("boom");
            _received.Enqueue(s);
            _arrived.Release();
        }, _log.Enqueue);
        _running = inbox.RunAsync(_cts.Token);

        Assert.True(SignalClient.TrySend(_pipe, new Signal("claude-code", "turn-start"), timeoutMs: 2000));
        var second = new Signal("claude-code", "turn-end");
        Assert.True(SignalClient.TrySend(_pipe, second, timeoutMs: 2000));
        await WaitForAsync(1);

        Assert.Equal(second, Assert.Single(_received));
        await EventuallyLoggedAsync("boom");
    }

    /// <summary>
    /// What a hook costs when the app is closed. It must give up, say so with a false
    /// rather than an exception, and do it inside the time it was given — with room for a
    /// slow CI machine, but not so much room that a hang would pass.
    /// </summary>
    [Fact]
    public void Nobody_listening_gives_false_within_the_timeout()
    {
        var clock = Stopwatch.StartNew();

        var delivered = SignalClient.TrySend(_pipe, new Signal("claude-code", "turn-end"));

        Assert.False(delivered);
        Assert.InRange(clock.ElapsedMilliseconds, 0, SignalClient.ConnectTimeoutMs + 1000);
    }

    /// <summary>
    /// With no pipe at all the client must not wait out its timeout: the listing says there
    /// is nothing to connect to. The bound is the timeout itself — a client that waited
    /// would land just above it.
    /// </summary>
    [Fact]
    public void Nobody_listening_does_not_wait_out_the_timeout()
    {
        Assert.False(SignalClient.Exists(_pipe));

        var clock = Stopwatch.StartNew();
        Assert.False(SignalClient.TrySend(_pipe, new Signal("claude-code", "turn-end")));

        Assert.InRange(clock.ElapsedMilliseconds, 0, SignalClient.ConnectTimeoutMs - 1);
    }

    [Fact]
    public async Task A_listening_inbox_is_found_by_its_name()
    {
        Start();

        var deadline = DateTime.UtcNow + Patience;
        while (!SignalClient.Exists(_pipe))
        {
            Assert.True(DateTime.UtcNow < deadline, "the pipe never showed up in the listing");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Cancelling_stops_the_inbox()
    {
        Start();
        await _cts.CancelAsync();

        var finished = await Task.WhenAny(_running!, Task.Delay(Patience));
        Assert.Same(_running, finished);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_running is not null) await Task.WhenAny(_running, Task.Delay(Patience));
        _cts.Dispose();
        _arrived.Dispose();
    }
}
