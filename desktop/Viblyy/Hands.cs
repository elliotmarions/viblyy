using System.Threading.Channels;
using Viblyy.Audio;

namespace Viblyy;

/// <summary>What the state machine's commands are carried out with. An interface so the ordering can be tested without audio.</summary>
public interface IMusicHands
{
    Task DuckAsync(CancellationToken ct);
    Task RestoreAsync(CancellationToken ct);
}

/// <summary>
/// The real hands: <see cref="DuckOrchestrator"/>, with the extension's numbers. How far down
/// is asked at every duck (<paramref name="level"/>, in percent), and whether to turn down or
/// pause (<paramref name="mode"/>), so what is chosen in Settings holds from the next answer on.
/// A restore is the same for both: it brings up what went down and plays what was paused.
/// </summary>
public sealed class OrchestratorHands(
    DuckOrchestrator orchestrator,
    Action<DuckOutcome>? ducked = null,
    Func<int>? level = null,
    Func<MusicMode>? mode = null) : IMusicHands
{
    /// <summary>The extension's defaults (background/index.js): 900 ms down, 800 ms up.</summary>
    public const int DuckFadeMs = 900;
    public const int RestoreFadeMs = 800;

    /// <summary>What was turned down is told onward, so the window can name the player.</summary>
    public async Task DuckAsync(CancellationToken ct)
    {
        var factor = (level?.Invoke() ?? Prefs.DefaultDuckLevel) / 100f;
        var outcome = mode?.Invoke() == MusicMode.Pause
            ? await orchestrator.PauseOrDuckAsync(factor, DuckFadeMs, ct).ConfigureAwait(false)
            : await orchestrator.DuckAsync(factor, DuckFadeMs, ct).ConfigureAwait(false);
        ducked?.Invoke(outcome);
    }

    public Task RestoreAsync(CancellationToken ct) => orchestrator.RestoreAsync(RestoreFadeMs, ct);
}

/// <summary>
/// Carries out the commands in the order they were given, on its own queue so the state
/// machine never waits on audio.
///
/// A duck is started and not awaited. <see cref="DuckOrchestrator.DuckAsync"/> is a ramp
/// followed by a second or more of defending the level against a player that writes its
/// own value back, and a send in that window must not wait it out. The two are kept in
/// order by the orchestrator's own semaphore: the duck is <em>called</em> first, so it takes
/// the semaphore — or queues for it — before the restore can.
///
/// The duck is never cancelled. The level before the duck is recorded before the ramp
/// starts, so a ramp stopped half-way leaves a volume that is neither the old one nor the
/// target — and the restore reads exactly that as a hand on the slider and raises the
/// baseline above where the music started.
///
/// What the semaphore does not cover is the fallback. A player that would not stay down is
/// paused after the defence gives up, outside the semaphore, and that can land after a
/// restore that has already been. So a restore that overtook a running duck waits for it
/// to finish and restores once more: the volume is already back, and the second pass takes
/// back only the pause.
/// </summary>
public sealed class HandsExecutor(IMusicHands hands, Action<string>? log = null)
{
    private readonly Channel<TurnCommand> _queue = Channel.CreateUnbounded<TurnCommand>(new() { SingleReader = true });
    private readonly Action<string> _log = log ?? (_ => { });
    private Task? _duck;

    public void Post(TurnCommand command)
    {
        if (command.Kind != CommandKind.Notice) _queue.Writer.TryWrite(command);
    }

    /// <summary>No more commands. <see cref="RunAsync"/> finishes what is queued and returns.</summary>
    public void Complete() => _queue.Writer.TryComplete();

    public async Task RunAsync(CancellationToken ct)
    {
        await foreach (var command in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            await ExecuteAsync(command, ct).ConfigureAwait(false);

        if (_duck is not null) await _duck.ConfigureAwait(false);
    }

    internal async Task ExecuteAsync(TurnCommand command, CancellationToken ct)
    {
        switch (command.Kind)
        {
            case CommandKind.Duck:
                _duck = GuardAsync(() => hands.DuckAsync(ct), "duck");
                break;

            case CommandKind.Restore:
                await GuardAsync(() => hands.RestoreAsync(ct), "restore").ConfigureAwait(false);
                if (_duck is { IsCompleted: false } running)
                {
                    await running.ConfigureAwait(false);
                    await GuardAsync(() => hands.RestoreAsync(ct), "restore after the duck finished").ConfigureAwait(false);
                }
                _duck = null;
                break;
        }
    }

    // A failure in the audio layer is logged and survived. The next turn deserves its try,
    // and a queue that died on one COM error would leave the music where it last was.
    private async Task GuardAsync(Func<Task> action, string what)
    {
        try { await action().ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e) { _log($"{what} failed: {e.Message}"); }
    }
}
