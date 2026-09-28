using System.Threading.Channels;

namespace Viblyy;

/// <summary>What the tray shows: a copy of the tracker's state, safe to read from any thread.</summary>
public sealed record TrackerView(
    bool Ducked, string? DuckedFor, string? LockedTo, IReadOnlyList<SessionInfo> Sessions, DateTimeOffset? DuckedSince = null,
    DateTimeOffset? PausedUntil = null, DuckAt DuckAt = DuckAt.WhenDone)
{
    public static readonly TrackerView Empty = new(false, null, null, []);

    public static TrackerView Of(TurnTracker t) =>
        new(t.Ducked, t.DuckedFor, t.LockedTo, t.Sessions.OrderByDescending(s => s.LastSeen).ToList(), t.DuckedSince, t.PausedUntil, t.DuckAt);

    public bool IsPaused(DateTimeOffset now) => PausedUntil is { } until && now < until;
}

/// <summary>
/// Where the inbox, the clock and the state machine meet. One reader, so
/// <see cref="TurnTracker"/> is only ever touched from here and needs no lock.
///
/// The inbox reads each connection on its own task and would otherwise call into the
/// tracker from several threads at once; <see cref="Post(Signal)"/> is the one thing it may
/// call. The tray's menu runs on the UI thread and reaches the tracker the same way, through
/// <see cref="Post(Action{TurnTracker})"/>.
/// </summary>
public sealed class TurnLoop(
    TurnTracker tracker,
    Action<TurnCommand> onCommand,
    TimeProvider? time = null,
    Action<TrackerView>? onChanged = null)
{
    private readonly Channel<Func<DateTimeOffset, IReadOnlyList<TurnCommand>>> _work =
        Channel.CreateUnbounded<Func<DateTimeOffset, IReadOnlyList<TurnCommand>>>(new() { SingleReader = true });
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public void Post(Signal signal) => _work.Writer.TryWrite(now => tracker.Handle(signal, now));

    /// <summary>A change made from outside the signals — the tray's lock. Runs on the loop, like a signal.</summary>
    public void Post(Action<TurnTracker> change) => _work.Writer.TryWrite(_ =>
    {
        change(tracker);
        return [];
    });

    /// <summary>A change from outside the signals that decides something: the music back up now.</summary>
    public void Decide(Func<TurnTracker, IReadOnlyList<TurnCommand>> change) => _work.Writer.TryWrite(_ => change(tracker));

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            onChanged?.Invoke(TrackerView.Of(tracker));
            while (true)
            {
                await WaitForWorkAsync(ct).ConfigureAwait(false);

                var now = _time.GetUtcNow();
                while (_work.Reader.TryRead(out var work))
                    foreach (var command in work(now)) onCommand(command);

                foreach (var command in tracker.Tick(now)) onCommand(command);

                onChanged?.Invoke(TrackerView.Of(tracker));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>Until a signal arrives or the pending duck is due, whichever is first.</summary>
    private async Task WaitForWorkAsync(CancellationToken ct)
    {
        var due = tracker.NextDue;
        if (due is null)
        {
            await _work.Reader.WaitToReadAsync(ct).ConfigureAwait(false);
            return;
        }

        var wait = due.Value - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero) return;

        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var signal = _work.Reader.WaitToReadAsync(either.Token).AsTask();
        var timer = Task.Delay(wait, _time, either.Token);
        await Task.WhenAny(signal, timer).ConfigureAwait(false);
        await either.CancelAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }
}
