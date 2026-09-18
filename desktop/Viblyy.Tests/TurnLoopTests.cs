using System.Collections.Concurrent;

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
        var commands = new ConcurrentQueue<TurnCommand>();
        using var cts = new CancellationTokenSource();
        var loop = new TurnLoop(new TurnTracker(TimeSpan.FromMilliseconds(400)), commands.Enqueue);
        var running = loop.RunAsync(cts.Token);

        loop.Post(new Signal("claude-code", "turn-end", "a"));
        await Task.Delay(100);
        loop.Post(new Signal("claude-code", "turn-start", "a"));

        // Well past the grace: had the send not been read, the duck would be here.
        await Task.Delay(800);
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
