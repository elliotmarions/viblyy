using System.Threading.Channels;

namespace Viblyy;

/// <summary>
/// Where the inbox, the clock and the state machine meet. One reader, so
/// <see cref="TurnTracker"/> is only ever touched from here and needs no lock.
///
/// The inbox reads each connection on its own task and would otherwise call into the
/// tracker from several threads at once; <see cref="Post"/> is the one thing it may call.
/// </summary>
public sealed class TurnLoop(TurnTracker tracker, Action<TurnCommand> onCommand, TimeProvider? time = null)
{
    private readonly Channel<Signal> _signals = Channel.CreateUnbounded<Signal>(new() { SingleReader = true });
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public void Post(Signal signal) => _signals.Writer.TryWrite(signal);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await WaitForWorkAsync(ct).ConfigureAwait(false);

                var now = _time.GetUtcNow();
                while (_signals.Reader.TryRead(out var signal))
                    foreach (var command in tracker.Handle(signal, now)) onCommand(command);

                foreach (var command in tracker.Tick(now)) onCommand(command);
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
            await _signals.Reader.WaitToReadAsync(ct).ConfigureAwait(false);
            return;
        }

        var wait = due.Value - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero) return;

        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var signal = _signals.Reader.WaitToReadAsync(either.Token).AsTask();
        var timer = Task.Delay(wait, _time, either.Token);
        await Task.WhenAny(signal, timer).ConfigureAwait(false);
        await either.CancelAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }
}
