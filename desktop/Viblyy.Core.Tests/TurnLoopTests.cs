using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace Viblyy.Tests;

/// <summary>
/// The loop with the real clock and a short grace. The rules themselves are in
/// TurnTrackerTests; what is tested here is that the loop wakes for the grace and for a
/// signal, whichever comes first.
/// </summary>
public class TurnLoopTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShortGrace = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task The_loop_wakes_up_for_the_duck_on_its_own()
    {
        var commands = new ConcurrentQueue<TurnCommand>();
        var ducked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var loop = new TurnLoop(new TurnTracker(ShortGrace), c => { commands.Enqueue(c); ducked.TrySetResult(); });
        var running = loop.RunAsync(cts.Token);

        loop.Post(new Signal("claude-code", "turn-end", "a"));

        await ducked.Task.WaitAsync(Patience);
        Assert.Equal(CommandKind.Duck, Assert.Single(commands).Kind);

        await cts.CancelAsync();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task A_send_that_arrives_during_the_grace_wakes_the_loop_and_cancels_the_duck()
    {
        // A clock that moves only when told. With the real one, the 100 ms below could outlast
        // the whole 400 ms grace on a busy machine — it did, on every full run of the suite on
        // a laptop, 2026-09-19 — and the test failed the right behaviour. The loop reports
        // each pass through onChanged, which is how the test knows a signal has been read.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var commands = new ConcurrentQueue<TurnCommand>();
        var passes = new SemaphoreSlim(0);
        using var cts = new CancellationTokenSource();
        var loop = new TurnLoop(new TurnTracker(TimeSpan.FromMilliseconds(400)), commands.Enqueue, clock, _ => passes.Release());
        var running = loop.RunAsync(cts.Token);
        await passes.WaitAsync(Patience); // the view it starts with

        loop.Post(new Signal("claude-code", "turn-end", "a"));
        await passes.WaitAsync(Patience);
        clock.Advance(TimeSpan.FromMilliseconds(100));

        // Inside the grace, so only the signal can wake the loop. Had it slept through it,
        // this wait would time out.
        loop.Post(new Signal("claude-code", "turn-start", "a"));
        await passes.WaitAsync(Patience);

        // Well past the grace: had the send not cancelled it, the duck would be here.
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(await passes.WaitAsync(TimeSpan.FromMilliseconds(200)), "the loop woke for a duck that should be gone");
        Assert.Empty(commands);

        await cts.CancelAsync();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task Cancelling_stops_the_loop_even_with_a_duck_pending()
    {
        using var cts = new CancellationTokenSource();
        var loop = new TurnLoop(new TurnTracker(TimeSpan.FromMinutes(1)), _ => { });
        var running = loop.RunAsync(cts.Token);

        loop.Post(new Signal("claude-code", "turn-end", "a"));
        await Task.Delay(50);
        await cts.CancelAsync();

        await running.WaitAsync(Patience);
    }
}
