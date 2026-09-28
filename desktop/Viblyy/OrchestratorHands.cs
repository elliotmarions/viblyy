using Viblyy.Audio;

namespace Viblyy;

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
