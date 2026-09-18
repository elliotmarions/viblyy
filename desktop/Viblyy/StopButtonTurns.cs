namespace Viblyy;

/// <summary>
/// Turns a stop button seen from outside into turn-start and turn-end — step D6a, for AI in
/// its own program, where no hook runs. Pure, like <see cref="TurnTracker"/>: what was seen
/// and a clock in, a word out.
///
/// The button appearing is the start and its going away is the end, with one exception
/// measured on 2026-09-19 (architecture.md, "Claude Desktop's chat, read from outside"). A
/// minimised Claude Desktop does not update its accessibility tree. The button stood in it
/// for two minutes after the answer had finished and went away within 0.6 s of the window
/// being shown again. Read as an end, that would put the music down just as you come back,
/// which is worse than no signal at all. So nothing counts while the window is minimised, and
/// a button that goes away within <see cref="AfterRestore"/> of the window coming back is the
/// tree catching up, not an answer ending. The minimised case gets its end from Claude's own
/// notification instead (D6b).
/// </summary>
public sealed class StopButtonTurns
{
    /// <summary>Measured catch-up after a restore: 0.6 s. Two is margin, not measurement.</summary>
    public static readonly TimeSpan AfterRestore = TimeSpan.FromSeconds(2);

    private bool _present;
    private bool _minimised;
    private DateTimeOffset? _restoredAt;

    /// <summary>
    /// One look at the window. <paramref name="present"/> is ignored while
    /// <paramref name="minimised"/>, because the tree it comes from is standing still.
    /// </summary>
    public string? Observe(bool present, bool minimised, DateTimeOffset now)
    {
        if (minimised)
        {
            _minimised = true;
            return null;
        }
        if (_minimised)
        {
            _minimised = false;
            _restoredAt = now;
        }

        if (present == _present) return null;
        _present = present;

        if (present) return "turn-start";
        return _restoredAt is { } restored && now - restored < AfterRestore ? null : "turn-end";
    }

    /// <summary>The window is gone: Claude Desktop was closed. Whatever turn it had is over, unheard.</summary>
    public void Forget()
    {
        _present = false;
        _minimised = false;
        _restoredAt = null;
    }
}
