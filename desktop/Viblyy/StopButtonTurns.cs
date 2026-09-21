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
/// tree catching up, not an answer ending.
///
/// The minimised case gets its end from Claude Desktop's cache instead (D6b,
/// <see cref="AnswerSaved"/>), and from its CPU if the cache says nothing
/// (<see cref="MinimisedAnswer"/>). An end taken from either leaves the stale button standing
/// in the tree when the window comes back, so the catch-up window is quiet in both
/// directions: whatever the tree says in it is adopted, not announced.
/// </summary>
public sealed class StopButtonTurns
{
    /// <summary>Measured catch-up after a restore: 0.6 s. Two is margin, not measurement.</summary>
    public static readonly TimeSpan AfterRestore = TimeSpan.FromSeconds(2);

    private readonly MinimisedAnswer _answer = new();
    private bool _saved;
    private bool _present;
    private bool _minimised;
    private DateTimeOffset? _restoredAt;

    /// <summary>
    /// One look at the window. <paramref name="present"/> is ignored while
    /// <paramref name="minimised"/>, because the tree it comes from is standing still; then
    /// <paramref name="cpu"/>, one second of Claude Desktop's CPU, is what is read instead.
    /// </summary>
    public string? Observe(bool present, bool minimised, DateTimeOffset now, double? cpu = null)
    {
        if (minimised)
        {
            _minimised = true;
            if (!_present) return null;
            // Saved while the window was up and the screen still typing: minimising now
            // leaves nothing to wait for.
            if (!_saved && (cpu is not { } sample || !_answer.Sample(sample, now))) return null;
            End();
            return "turn-end";
        }
        if (_minimised)
        {
            _minimised = false;
            _restoredAt = now;
            _answer.Restored();
        }

        if (present == _present) return null;
        _present = present;
        _answer.Reset();
        _saved = false;

        if (_restoredAt is { } restored && now - restored < AfterRestore) return null;
        return present ? "turn-start" : "turn-end";
    }

    /// <summary>
    /// Claude Desktop saved a finished answer to its cache (<see cref="ChatCache"/>): the
    /// server is done. Minimised, that is the end, exact to half a second. With the window up
    /// the screen is still typing it out, so it is only remembered: the button stays the end
    /// there, and a minimise from here on ends the turn at once.
    /// </summary>
    public string? AnswerSaved()
    {
        if (!_present) return null;
        if (!_minimised)
        {
            _saved = true;
            return null;
        }
        End();
        return "turn-end";
    }

    // An end taken while minimised leaves the stale button in the tree; see the class summary.
    private void End()
    {
        _present = false;
        _saved = false;
        _answer.Reset();
    }

    /// <summary>Whether a turn is open — the one question the caller asks before it measures anything.</summary>
    public bool InTurn => _present;

    /// <summary>The window is gone: Claude Desktop was closed. Whatever turn it had is over, unheard.</summary>
    public void Forget()
    {
        _present = false;
        _minimised = false;
        _restoredAt = null;
        _saved = false;
        _answer.Reset();
    }
}
