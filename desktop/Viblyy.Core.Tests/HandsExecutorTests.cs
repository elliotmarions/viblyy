using System.Collections.Concurrent;

namespace Viblyy.Tests;

/// <summary>
/// The executor against hands that only write down what they were asked, and whose duck
/// finishes when the test says so. What is tested is the order — the one thing the
/// executor adds on top of DuckOrchestrator.
/// </summary>
public class HandsExecutorTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private sealed class RecordingHands : IMusicHands
    {
        public readonly ConcurrentQueue<string> Calls = new();
        public TaskCompletionSource? DuckFinishes;
        public Exception? DuckThrows;

        public Task DuckAsync(CancellationToken ct)
        {
            Calls.Enqueue("duck");
            if (DuckThrows is not null) throw DuckThrows;
            return DuckFinishes?.Task ?? Task.CompletedTask;
        }

        public Task RestoreAsync(CancellationToken ct)
        {
            Calls.Enqueue("restore");
            return Task.CompletedTask;
        }
    }

    private static TurnCommand Duck => new(CommandKind.Duck, "test");
    private static TurnCommand Restore => new(CommandKind.Restore, "test");

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"timed out waiting for {what}");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_restore_does_not_wait_for_a_duck_that_is_still_defending_its_level()
    {
        var hands = new RecordingHands { DuckFinishes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var executor = new HandsExecutor(hands);
        var running = executor.RunAsync(CancellationToken.None);

        executor.Post(Duck);
        executor.Post(Restore);

        // The restore has gone out while the duck is still running.
        await UntilAsync(() => hands.Calls.Count == 2, "the restore");
        Assert.Equal(new[] { "duck", "restore" }, hands.Calls);

        // When the duck finishes, the restore runs once more — for a pause the fallback
        // may have made after the first restore.
        hands.DuckFinishes!.SetResult();
        await UntilAsync(() => hands.Calls.Count == 3, "the second restore");
        Assert.Equal(new[] { "duck", "restore", "restore" }, hands.Calls);

        executor.Complete();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task A_restore_after_a_finished_duck_runs_once()
    {
        var hands = new RecordingHands();
        var executor = new HandsExecutor(hands);

        executor.Post(Duck);
        executor.Post(Restore);
        executor.Complete();
        await executor.RunAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Equal(new[] { "duck", "restore" }, hands.Calls);
    }

    [Fact]
    public async Task The_duck_is_called_before_anything_posted_after_it()
    {
        var hands = new RecordingHands { DuckFinishes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var executor = new HandsExecutor(hands);

        executor.Post(Duck);
        executor.Post(Restore);
        var running = executor.RunAsync(CancellationToken.None);
        await UntilAsync(() => hands.Calls.Count >= 2, "both calls");

        Assert.Equal("duck", hands.Calls.First());

        hands.DuckFinishes!.SetResult();
        executor.Complete();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task A_failing_duck_is_logged_and_the_next_command_still_runs()
    {
        var log = new ConcurrentQueue<string>();
        var hands = new RecordingHands { DuckThrows = new InvalidOperationException("COM said no") };
        var executor = new HandsExecutor(hands, log.Enqueue);

        executor.Post(Duck);
        executor.Post(Restore);
        executor.Complete();
        await executor.RunAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Equal(new[] { "duck", "restore" }, hands.Calls);
        Assert.Contains(log, l => l.Contains("COM said no"));
    }

    [Fact]
    public async Task A_notice_never_reaches_the_hands()
    {
        var hands = new RecordingHands();
        var executor = new HandsExecutor(hands);

        executor.Post(new TurnCommand(CommandKind.Notice, "no longer locked"));
        executor.Complete();
        await executor.RunAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Empty(hands.Calls);
    }
}
