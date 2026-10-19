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

    /// <summary>
    /// How long after the send button went off a minimise still counts as "sent, then
    /// minimised". Measured 2026-09-21: the stop button came 0.34 s after the send; a clear
    /// that is not a send never brings it.
    /// </summary>
    public static readonly TimeSpan SendThenMinimise = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Enter and a minimise inside one look (0.15 s while typing): the last look still had text
    /// in the box, and the look at the minimise itself failed as the tree went away.
    /// </summary>
    public static readonly TimeSpan TextThenMinimise = TimeSpan.FromSeconds(1);

    private readonly MinimisedAnswer _answer;
    private readonly MinimisedAnswer _coveredAnswer;
    private bool _saved;
    private bool _covered;
    private bool _endedCovered;

    /// <param name="shape">How this app's CPU looks, minimised, while it streams and idles; Claude Desktop's by default.</param>
    /// <param name="covered">
    /// How it looks behind another window, if that differs. The ChatGPT app's does: covered,
    /// its tree is still read, and serving the reads costs it a few percent.
    /// </param>
    /// <param name="draftHidesStop">
    /// For a window whose stop button gives its place to the send button while the next
    /// message is typed: Claude Desktop's Code tab and its chat (<see cref="DraftHidesStop"/>).
    /// </param>
    public StopButtonTurns(MinimisedAnswer.Shape? shape = null, MinimisedAnswer.Shape? covered = null, bool draftHidesStop = false)
    {
        _answer = new MinimisedAnswer(shape);
        _coveredAnswer = new MinimisedAnswer(covered ?? shape);
        DraftHidesStop = draftHidesStop;
    }

    /// <summary>
    /// In the Code tab "Stop" is "Send" for as long as there is text in the box, turn or no
    /// turn. Measured on a Mac, 2026-10-05, in a session in the cloud, where no hook says
    /// otherwise: the stop button went 1.8 s after the send, as the first word was typed, and
    /// the music went down under the hands typing it. So a stop button that goes with the
    /// send button on in its place has not gone: the turn is behind a draft, and stays open
    /// until the stop button is back or the draft is gone without it.
    ///
    /// The chat does the same: on a Mac, 2026-10-05, a long answer with a word typed in the
    /// box mid-answer put the music down under the typing.
    ///
    /// The price: an answer that ends while a draft is in the box is not heard. Sent, the
    /// draft is the next turn and the music was up for both; taken out, the end is said
    /// <see cref="DraftThenStop"/> later. Whoever wrote the draft is at the keyboard.
    /// </summary>
    public bool DraftHidesStop { get; }

    /// <summary>
    /// How long a draft may be gone, with no stop button, before the turn behind it counts
    /// as ended. A draft sent brings the stop button; on claude.ai/code that took 0.26–3.6 s
    /// (providers.json), and an end said in that gap would put the music down at the send.
    /// </summary>
    public static readonly TimeSpan DraftThenStop = TimeSpan.FromSeconds(4);

    private bool _behindDraft;
    private DateTimeOffset? _draftGoneAt;
    private bool _sendReady;
    private DateTimeOffset? _sentAt;
    private DateTimeOffset? _lastShownLook;
    private bool _present;
    private bool _minimised;
    private DateTimeOffset? _restoredAt;

    /// <summary>Whether a button that shows in the catch-up is the old one: after a restore, or after a covered end.</summary>
    private bool _quietStart;

    /// <summary>
    /// One look at the window. <paramref name="present"/> is ignored while
    /// <paramref name="minimised"/>, because the tree it comes from is standing still; then
    /// <paramref name="cpu"/>, one second of Claude Desktop's CPU, is what is read instead.
    ///
    /// <paramref name="covered"/> is for an app whose tree may stand still behind another
    /// window too, as the ChatGPT app's did (2026-09-28): Chromium stops drawing a window
    /// that is fully covered. The button is still read, since a tree that moves is right, and
    /// <paramref name="cpu"/> can end the turn as when minimised. An end taken that way leaves
    /// the stale button standing, so it is not read again until the window is in front, and
    /// the catch-up then is quiet, as after a restore.
    /// </summary>
    public string? Observe(bool present, bool minimised, DateTimeOffset now, double? cpu = null, bool sendReady = false, bool covered = false)
    {
        if (!minimised && _covered != covered)
        {
            if (!covered)
            {
                // In front again: what the tree says for a moment is catch-up. A button that
                // shows then is new unless the CPU ended the turn and left the old one standing.
                // Someone who clicks the window forward and sends within a second is common:
                // live 2026-09-28, a send 1.0 s after the window came forward was taken for
                // catch-up, and the music, down from the last answer, stayed down.
                _restoredAt = now;
                _quietStart = _endedCovered;
                _endedCovered = false;
                _coveredAnswer.Restored();
            }
            _covered = covered;
        }
        // In front, a CPU given only says the answer was seen streaming, for a window covered
        // after it (MinimisedAnswer.SeenInFront). The Mac ChatGPT watcher gives one; the others
        // give none in front, and nothing changes for them.
        if (!minimised && !covered && _present && cpu is { } front) _coveredAnswer.SeenInFront(front);

        if (!minimised && covered && _present)
        {
            if (cpu is { } sample && _coveredAnswer.Sample(sample, now))
            {
                End();
                _endedCovered = true;
                return "turn-end";
            }
        }
        if (!minimised && covered && _endedCovered) return null;

        if (minimised)
        {
            var justMinimised = !_minimised;
            var hadText = _sendReady && _lastShownLook is { } look && now - look <= TextThenMinimise;
            _minimised = true;
            _sendReady = false;   // what the box held is unknown until the window is back
            if (!_present)
            {
                // Sent and minimised before the stop button showed: the tree stops there, and
                // the button never will. The send button going off is the send; when Enter and
                // the minimise fall between two looks, text in the box at the last look is
                // taken for one too. That also takes a draft left and minimised for a send, and
                // then the music comes up as you leave Claude, and the turn closes quietly
                // when the window is back — the cheaper mistake of the two.
                var sent = _sentAt is { } at && now - at <= SendThenMinimise;
                if (!justMinimised || !(sent || hadText)) return null;
                _sentAt = null;
                _present = true;
                _saved = false;
                _answer.Reset();
                _coveredAnswer.Reset();
                return "turn-start";
            }
            // Saved while the window was up and the screen still typing: minimising now
            // leaves nothing to wait for.
            var quiet = CacheIsRead ? MinimisedAnswer.QuietBehindCache : _answer.QuietSeconds;
            if (!_saved && (cpu is not { } sample || !_answer.Sample(sample, now, quiet))) return null;
            End();
            return "turn-end";
        }
        if (_minimised)
        {
            _minimised = false;
            _restoredAt = now;
            _quietStart = true;
            _answer.Restored();
        }

        _lastShownLook = now;

        // The send button on (text in the box) and then off, with no stop button: a send, or
        // the text cleared by hand. Only a minimise soon after tells which it was.
        if (_sendReady && !sendReady && !present) _sentAt = now;
        if (present || sendReady) _sentAt = null;
        _sendReady = sendReady;

        if (DraftHidesStop)
        {
            if (_present && !present && sendReady) _behindDraft = true;
            if (_behindDraft)
            {
                if (present)
                {
                    // The stop button is back: the same turn, or the draft sent as the next.
                    _behindDraft = false;
                    _draftGoneAt = null;
                }
                else if (sendReady)
                {
                    _draftGoneAt = null;
                    return null;   // still typed at: the turn stands
                }
                else
                {
                    // Neither button. The draft was sent and the stop button is on its way,
                    // or it was taken out after an answer that ended behind it.
                    _draftGoneAt ??= now;
                    if (now - _draftGoneAt < DraftThenStop) return null;
                    _behindDraft = false;
                    _draftGoneAt = null;
                }
            }
        }

        if (present == _present) return null;
        _present = present;
        if (!present) _goneAt = now;
        _answer.Reset();
        _coveredAnswer.Reset();
        _saved = false;

        if (_restoredAt is { } restored && now - restored < AfterRestore && (!present || _quietStart)) return null;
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

    /// <summary>
    /// How long after the button went a count of finished turns is still that turn's own.
    /// Measured 2026-10-02: the Code tab's session file said so 1.2 s and 1.9 s after the
    /// button went (<see cref="CodeSessionFiles"/>). Five is margin, not measurement.
    /// </summary>
    public static readonly TimeSpan CountedAfterGone = TimeSpan.FromSeconds(5);

    private DateTimeOffset? _goneAt;

    /// <summary>
    /// The app counted a turn as finished somewhere the window's state does not reach: the
    /// Code tab's session file. Minimised with a turn open, that is the end. With the window
    /// up the button says it sooner, and nothing is remembered: a count is not tied to a
    /// turn, and one kept for later could end the wrong one.
    ///
    /// A count that comes within <see cref="CountedAfterGone"/> of the button going is the
    /// turn the button already ended, told late. Someone who sends again and minimises
    /// inside that time is then left without an end, as before this existed.
    /// </summary>
    public string? CountedDone(DateTimeOffset now)
    {
        if (!_present || !_minimised) return null;
        if (_goneAt is { } gone && now - gone < CountedAfterGone) return null;
        End();
        return "turn-end";
    }

    // An end taken while minimised leaves the stale button in the tree; see the class summary.
    private void End()
    {
        _present = false;
        _behindDraft = false;
        _draftGoneAt = null;
        _saved = false;
        _answer.Reset();
        _coveredAnswer.Reset();
    }

    /// <summary>Whether a turn is open — the one question the caller asks before it measures anything.</summary>
    public bool InTurn => _present;

    /// <summary>The window is gone: Claude Desktop was closed. Whatever turn it had is over, unheard.</summary>
    public void Forget()
    {
        _present = false;
        _behindDraft = false;
        _draftGoneAt = null;
        _minimised = false;
        _restoredAt = null;
        _saved = false;
        _sendReady = false;
        _sentAt = null;
        _lastShownLook = null;
        _goneAt = null;
        _covered = false;
        _endedCovered = false;
        _answer.Reset();
        _coveredAnswer.Reset();
    }

    /// <summary>
    /// Whether Claude Desktop's cache is being read. Then a minimised answer ends when it is
    /// saved, and the CPU waits long enough not to get there first.
    /// </summary>
    public bool CacheIsRead { get; set; }

    /// <summary>Whether someone is typing to Claude: the watcher then looks more often, so a send is not missed.</summary>
    public bool Typing => _sendReady;
}
