namespace Viblyy;

public enum SessionPhase { Working, Waiting, Answered }

/// <summary>What the app knows about one agent conversation. <c>Cwd</c> is how a person tells them apart.</summary>
public sealed record SessionInfo(string Key, string Source, string? Session, string? Cwd, SessionPhase Phase, DateTimeOffset LastSeen);

public enum CommandKind { Duck, Restore, Notice }

/// <summary>
/// <c>Cause</c> is the key of the session that moved the music (<see cref="TurnTracker.KeyOf"/>),
/// or null for a hand in the tray. The extension is told only what it did not cause itself;
/// see <see cref="NativeHost.ForExtension"/>.
/// </summary>
public sealed record TurnCommand(CommandKind Kind, string Reason, string? Cause = null);

/// <summary>
/// When the music goes down: the extension's <c>duckAt</c>. <see cref="WhenDone"/> is
/// <c>on-response-end</c> and the default; <see cref="AsItArrives"/> is <c>on-response-start</c>.
/// </summary>
public enum DuckAt { WhenDone, AsItArrives }

/// <summary>
/// What an answer does while Claude Code still has a task running in the background: a
/// build, a watch, a subagent. Claude Code ends the turn there and is woken when the task
/// is done. <see cref="GoDown"/> is the default and what the app always did: the answer is
/// an answer. <see cref="StayUp"/> waits for the answer that comes with nothing left running.
/// </summary>
public enum WhileTasksRun { GoDown, StayUp }

/// <summary>
/// Step 6: when the music goes down and when it comes back, decided from the signals alone.
///
/// Pure on purpose. Signals and a clock go in, commands come out, and nothing here touches
/// audio, a pipe or a timer — the host asks <see cref="NextDue"/> when to call
/// <see cref="Tick"/> again. That is what lets every rule below be tested in CI, which is
/// the only place this compiles.
///
/// The rules are the extension's, with a session where the extension has a tab, so the two
/// products behave alike to someone who has both:
///
/// <list type="bullet">
/// <item>A send restores at once, under either <see cref="DuckAt"/>.</item>
/// <item>An end ducks after <see cref="GraceMs"/>, and a send inside the grace cancels it
/// (rule 3). An agent that ends a turn and starts another at once is one turn, not two.</item>
/// <item>Under <see cref="DuckAt.AsItArrives"/> the music goes down the moment the answer
/// is written to Claude Code's transcript (<c>answer</c>, from <see cref="TranscriptWatcher"/>),
/// and stays down until the next send. No hook fires then. Where the transcript cannot be
/// read, the end ducks as usual.</item>
/// <item>Which sessions count is <see cref="LockedTo"/>: all of them by default, or one.</item>
/// <item>Under <see cref="WhileTasksRun.StayUp"/> an end that says a task is still running
/// in the background is not an end: the session is still at work, and the music waits for
/// the end that says none is (<see cref="Waits"/>).</item>
/// </list>
///
/// The hand (rule 1) is not here. It belongs to the audio layer, which already rebases on a
/// moved slider during the re-duck and again at the restore — the state machine decides
/// <em>whether</em> the music is down, never <em>how loud</em> it is.
/// </summary>
public sealed class TurnTracker
{
    /// <summary>The extension's <c>GRACE_MS</c> (ai-detector.js). Kept equal on purpose.</summary>
    public const int GraceMs = 1200;

    /// <summary>
    /// The grace for a permission prompt. Decided 2026-09-21 after the first live one: the
    /// music went down 1.2 s after the prompt and came back 2.8 s later, when Elliot approved
    /// it while looking at it. An approval inside this changes nothing; someone who is away
    /// still hears the music go down.
    /// </summary>
    public const int WaitingGraceMs = 5000;

    /// <summary>
    /// A session that has said nothing for this long is forgotten. <c>session-end</c> is the
    /// normal way out; this is for the terminal that was closed with the window, where no
    /// hook got to run. Without it the tray would list conversations from last week.
    /// </summary>
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromHours(24);

    /// <summary>
    /// How close a Claude Code hook's <c>turn-start</c> and the Code tab's stop button come for
    /// the two to be one turn. The watcher reads the Code tab for sessions in the cloud, where
    /// no hook runs; a local session in the tab is heard through both. The hooks are the better
    /// source — the folder, the permission prompt, the answer being written — so the tab gives
    /// way. The hook runs at the send, and on claude.ai/code the button showed 0.26-3.6 s after
    /// it (providers.json); the pair has not been measured in Claude Desktop.
    ///
    /// The price: a cloud turn sent within this of a local one is taken for its twin and not
    /// followed. The local session is working then too, so the music is up either way.
    /// </summary>
    public static readonly TimeSpan HookTwin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a local session may say nothing, mid-turn, and still keep the Code tab's
    /// button unheard. The button goes while the turn runs: when someone types the next
    /// message, "Stop" is "Send" until it is sent, and looking at another session takes the
    /// button with it. Found on the Mac, 2026-10-05: each was taken for a cloud turn ending,
    /// and the music went down under the hands of someone still at the keyboard. So the tab
    /// gives way for the whole of its twin's turn, not for one start and one end.
    ///
    /// The limit is for a session that was killed mid-turn, whose hook never said it ended:
    /// without one the tab's cloud sessions would go unheard for as long as it is remembered.
    /// A tool call brings a hook, so an hour of silence is not a turn. Margin, not measurement.
    ///
    /// The price: a cloud turn in the tab while its twin's local session works is not followed.
    /// </summary>
    public static readonly TimeSpan TwinHeld = TimeSpan.FromHours(1);

    private static readonly string CodeTabKey = $"{Sources.ClaudeDesktop}/{Sources.ClaudeDesktopCode}";
    private static readonly string ChatGptKey = $"{CodexRollout.ChatGptSource}/{Sources.ChatGptWindow}";

    /// <summary>
    /// A stop button read from a window, and the better source for the same turns. The Code
    /// tab's button and Claude Code's hooks; the ChatGPT app's button and Codex's session
    /// files, which follow its Work mode in every window state (<see cref="CodexWatcher"/>).
    /// </summary>
    private sealed class Twin(string buttonKey, Func<Signal, bool> isPartner, bool held = false)
    {
        public string ButtonKey { get; } = buttonKey;
        public Func<Signal, bool> IsPartner { get; } = isPartner;

        /// <summary>Whether the button stays unheard for all of its partner's turn (<see cref="TwinHeld"/>).</summary>
        public bool Held { get; } = held;
        public DateTimeOffset? PartnerStartAt { get; set; }

        /// <summary>The session whose send <see cref="PartnerStartAt"/> is.</summary>
        public string? PartnerKey { get; set; }

        /// <summary>The session the button's turn was taken for, while <see cref="Dropping"/>.</summary>
        public string? TwinOf { get; set; }
        public bool Dropping { get; set; }
    }

    private readonly Twin[] _twins =
    [
        new(CodeTabKey, s => s.Source == ClaudeCodeHooks.Source, held: true),
        new(ChatGptKey, s => s.Source == CodexRollout.ChatGptSource && s.Session != Sources.ChatGptWindow),
    ];

    private readonly TimeSpan _grace;
    private readonly TimeSpan _waitingGrace;
    private readonly Dictionary<string, SessionInfo> _sessions = new(StringComparer.Ordinal);
    private DateTimeOffset? _duckDue;
    private string _duckReason = "";
    private string? _duckKey;

    /// <summary>
    /// Sessions whose answer has appeared this turn, under <see cref="DuckAt.AsItArrives"/>.
    /// Their end has nothing to add, and "Music back up now" after the answer must not be
    /// undone by it.
    /// </summary>
    private readonly HashSet<string> _answering = new(StringComparer.Ordinal);

    /// <summary>
    /// The tasks each session is thought to have running in the background: what its last
    /// end counted, and one more for each tool call since that started one. The end is the
    /// only one that knows, so the number is right there and a guess in between.
    ///
    /// It never goes down between two ends. A send can be a task reporting back, and then
    /// there is one fewer, or a person typing, and then there is not; the hook does not say
    /// which. Guessing high makes "As it arrives" wait for the end, a second or two late.
    /// Guessing low would put the music down for an answer and bring it back at its end.
    /// </summary>
    private readonly Dictionary<string, int> _tasks = new(StringComparer.Ordinal);

    public TurnTracker(TimeSpan? grace = null, TimeSpan? waitingGrace = null)
    {
        _grace = grace ?? TimeSpan.FromMilliseconds(GraceMs);
        _waitingGrace = waitingGrace ?? TimeSpan.FromMilliseconds(WaitingGraceMs);
    }

    /// <summary>What the last command said: true after a Duck, false after a Restore.</summary>
    public bool Ducked { get; private set; }

    /// <summary>The session whose end put the music down, while it is down. For the tray to name.</summary>
    public string? DuckedFor { get; private set; }

    /// <summary>When the music went down, while it is down. The window says how long it has been.</summary>
    public DateTimeOffset? DuckedSince { get; private set; }

    /// <summary>
    /// Null is <c>sessions: any</c> — the default. A key is <c>sessions: locked</c>, and then
    /// only that session moves the music.
    ///
    /// Any is the default because three Claude Code sessions in parallel is common, and under
    /// the extension's rule 5 — the most recent send owns the music — two of them would
    /// finish unheard.
    /// </summary>
    public string? LockedTo { get; private set; }

    /// <summary>When <see cref="Tick"/> has something to do, or null for nothing pending.</summary>
    public DateTimeOffset? NextDue => _duckDue;

    public IReadOnlyCollection<SessionInfo> Sessions => _sessions.Values;

    /// <summary>
    /// Set from Settings. A change moves nothing by itself: the music stays where it is until
    /// the next signal, and a duck already pending still happens.
    /// </summary>
    public DuckAt DuckAt { get; set; }

    /// <summary>
    /// Set from Settings. A change moves nothing by itself, like <see cref="DuckAt"/>: music
    /// that is down stays down until the next send, and a session already waiting for its
    /// tasks ducks at its next end.
    ///
    /// The price of <see cref="WhileTasksRun.StayUp"/>: a task that never ends, such as a
    /// server left running, keeps every answer of its session from moving the music. A
    /// permission prompt still does.
    /// </summary>
    public WhileTasksRun WhileTasksRun { get; set; }

    public static string KeyOf(Signal s) => $"{s.Source}/{s.Session ?? ""}";

    /// <summary>
    /// Until when nothing moves the music, set from the window or the menu. Sessions are
    /// still followed while paused, so the window stays true; they just do not count.
    /// </summary>
    public DateTimeOffset? PausedUntil { get; private set; }

    private bool _paused;

    public IReadOnlyList<TurnCommand> Handle(Signal signal, DateTimeOffset now)
    {
        Forget(now);
        _paused = PausedUntil is { } until && now < until;
        if (!_paused) PausedUntil = null;

        var key = KeyOf(signal);
        foreach (var twin in _twins)
            if (key == twin.ButtonKey && IsTwin(twin, signal.Event, now)) return [];
        if (signal.Event == "turn-start")
            foreach (var twin in _twins)
                if (twin.IsPartner(signal)) DropTwin(twin, key, now);
        var reason = $"{key} {signal.Event}";
        _sessions.TryGetValue(key, out var known);

        switch (signal.Event)
        {
            case "turn-start":
                _answering.Remove(key);
                Remember(signal, key, SessionPhase.Working, now);
                return Counts(key) ? Present(reason, key) : [];

            case "turn-end":
            {
                // The end knows how many tasks are left; one that does not say has none.
                if (signal.Tasks is > 0) _tasks[key] = signal.Tasks.Value;
                else _tasks.Remove(key);
                if (Waits(key))
                {
                    Remember(signal, key, SessionPhase.Working, now);
                    return Counts(key) ? StillAtWork(key, $"{reason}, {signal.Tasks} still running") : [];
                }

                Remember(signal, key, SessionPhase.Answered, now);
                // Under AsItArrives, an answer that had begun already put the music down, or
                // someone brought it back by hand since. Either way the end has nothing to add.
                var begun = DuckAt == DuckAt.AsItArrives && !_answering.Add(key);
                return Counts(key) && !begun ? Away(key, reason, now, _grace) : [];
            }

            // Claude Code waiting for approval is a turn that has stopped on you, the same
            // as a finished answer — with a longer grace, so an approval given at once moves
            // nothing.
            case "waiting":
                Remember(signal, key, SessionPhase.Waiting, now);
                return Counts(key) ? Away(key, reason, now, _waitingGrace) : [];

            // Arrives after every tool call. Only a session that was waiting has anything to
            // take back: the tool ran, so the approval was given. Approving is not a prompt,
            // so without this no turn-start would come and the music would stay down through
            // the rest of the turn.
            case "resumed":
                if (signal.Tasks is > 0) _tasks[key] = _tasks.GetValueOrDefault(key) + signal.Tasks.Value;
                if (known?.Phase != SessionPhase.Waiting)
                {
                    // A session not heard from before is at work: Viblyy started mid-turn.
                    if (known is not null) _sessions[key] = known with { LastSeen = now };
                    else Remember(signal, key, SessionPhase.Working, now);
                    return [];
                }
                Remember(signal, key, SessionPhase.Working, now);
                return Counts(key) ? Present(reason, key) : [];

            // The answer was written to the session's transcript. No grace — the grace is for
            // an end followed at once by a send, and an answer being there is not an end.
            case "answer":
            {
                // From the extension, a duck it has already decided: its own duckAt and
                // grace chose the moment, so it is carried out at once, under either mode.
                if (signal.Source == Sources.Browser)
                {
                    Remember(signal, key, SessionPhase.Answered, now);
                    _answering.Add(key);
                    return Counts(key) ? Away(key, reason, now, TimeSpan.Zero) : [];
                }
                // Only for a session whose send was heard: the transcript is followed from it.
                if (DuckAt != DuckAt.AsItArrives || signal.Session is null || known is null) return [];
                // Written while a task runs: the end that follows says whether it is the answer.
                if (Waits(key)) return [];
                if (!_answering.Add(key)) return [];
                return Counts(key) ? Away(key, reason, now, TimeSpan.Zero) : [];
            }

            // The conversation was closed, cleared or exited. Someone did that at the
            // keyboard, so it counts as a send: they are here.
            case "session-end":
            {
                _sessions.Remove(key);
                _answering.Remove(key);
                _tasks.Remove(key);
                var counted = Counts(key);
                var commands = new List<TurnCommand>();
                if (LockedTo == key)
                {
                    // A lock on a session that no longer exists would be a Viblyy that has
                    // silently stopped working. Fall back, and say so.
                    LockedTo = null;
                    commands.Add(new TurnCommand(CommandKind.Notice, $"{key} ended - no longer locked, every session counts again"));
                }
                if (counted) commands.AddRange(Present(reason, key));
                return commands;
            }

            default:
                return [];
        }
    }

    /// <summary>Carries out a duck whose grace has run out. Call it at <see cref="NextDue"/>.</summary>
    public IReadOnlyList<TurnCommand> Tick(DateTimeOffset now)
    {
        if (_duckDue is null || now < _duckDue) return [];

        _duckDue = null;
        Ducked = true;
        DuckedFor = _duckKey;
        DuckedSince = now;
        return [new TurnCommand(CommandKind.Duck, _duckReason, _duckKey)];
    }

    /// <summary>
    /// Only a session the app has heard from can be locked to. Locking moves nothing by
    /// itself: the music stays where it is until the locked session next says something.
    /// </summary>
    public bool Lock(string key)
    {
        if (!_sessions.ContainsKey(key)) return false;
        LockedTo = key;
        return true;
    }

    public void Unlock() => LockedTo = null;

    /// <summary>
    /// After a lock: music held down for a session that no longer counts comes back, and a
    /// duck still pending for one is dropped. Otherwise a lock taken while the music was down
    /// for another session is a dead end — that session's sends no longer count, and only
    /// the locked one's next send can bring it back. Found 2026-09-23: locked to claude.ai
    /// while the Code tab had it down, and the sends in the Code tab raised nothing.
    /// </summary>
    public IReadOnlyList<TurnCommand> LetGoOfOthers(string reason)
    {
        if (LockedTo is null) return [];
        if (_duckDue is not null && _duckKey != LockedTo) _duckDue = null;
        return Ducked && DuckedFor != LockedTo ? Present(reason) : [];
    }

    /// <summary>
    /// The music back up now, from the window or the menu: a hand that overrules the answer.
    /// It is a send without a send, so a pending duck is dropped too. The next answer puts
    /// the music down again as usual.
    /// </summary>
    public IReadOnlyList<TurnCommand> Release(string reason) => Present(reason);

    /// <summary>
    /// Viblyy stands aside until <paramref name="until"/>: the music comes back up if it was
    /// down, and no answer puts it down again before then. Background tasks in the
    /// notification area must be able to be suspended (Windows' guidelines), and a meeting
    /// or a video is when someone wants it.
    /// </summary>
    public IReadOnlyList<TurnCommand> Pause(DateTimeOffset until, DateTimeOffset now, string reason)
    {
        PausedUntil = until;
        _paused = now < until;
        return Present(reason);
    }

    public void Resume()
    {
        PausedUntil = null;
        _paused = false;
    }

    /// <summary>
    /// A stop button's turn, when the better source said the same moments ago: ignored, and
    /// its end with it. See <see cref="HookTwin"/>. A held button is ignored for as long as
    /// that turn lasts, however often it goes and shows (<see cref="TwinHeld"/>).
    /// </summary>
    private bool IsTwin(Twin twin, string ev, DateTimeOffset now)
    {
        switch (ev)
        {
            case "turn-start":
                if (twin.Dropping && StillWorking(twin, now)) return true;
                twin.Dropping = twin.PartnerStartAt is { } at && now - at <= HookTwin;
                twin.TwinOf = twin.Dropping ? twin.PartnerKey : null;
                return twin.Dropping;
            case "turn-end":
                if (!twin.Dropping) return false;
                if (!StillWorking(twin, now)) twin.Dropping = false;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether the session a held button was taken for is still in its turn, and heard from lately.</summary>
    private bool StillWorking(Twin twin, DateTimeOffset now) =>
        twin.Held
        && twin.TwinOf is { } key
        && _sessions.TryGetValue(key, out var partner)
        && partner.Phase != SessionPhase.Answered
        && now - partner.LastSeen <= TwinHeld;

    /// <summary>The better source's send just after the button's: the button's turn was this one, heard first.</summary>
    private void DropTwin(Twin twin, string partnerKey, DateTimeOffset now)
    {
        twin.PartnerStartAt = now;
        twin.PartnerKey = partnerKey;
        if (!_sessions.TryGetValue(twin.ButtonKey, out var button) || button.Phase != SessionPhase.Working || now - button.LastSeen > HookTwin) return;
        _sessions.Remove(twin.ButtonKey);
        twin.Dropping = true;
        twin.TwinOf = partnerKey;
    }

    private bool Counts(string key) => !_paused && (LockedTo is null || LockedTo == key);

    /// <summary>Whether this session's answers wait: <see cref="WhileTasksRun.StayUp"/> is chosen and it has a task running.</summary>
    private bool Waits(string key) => WhileTasksRun == WhileTasksRun.StayUp && _tasks.ContainsKey(key);

    /// <summary>
    /// An end that was not one, because a task still runs. Nothing goes down for it. If the
    /// music already did — "As it arrives" put it down for the answer, before any hook said
    /// a task had started — it comes back up: the session is at work.
    /// </summary>
    private IReadOnlyList<TurnCommand> StillAtWork(string key, string reason)
    {
        _answering.Remove(key);
        if (_duckDue is not null && _duckKey == key) _duckDue = null;
        return Ducked && DuckedFor == key ? Present(reason, key) : [];
    }

    private IReadOnlyList<TurnCommand> Present(string reason, string? cause = null)
    {
        _duckDue = null;
        if (!Ducked) return [];
        Ducked = false;
        DuckedFor = null;
        DuckedSince = null;
        return [new TurnCommand(CommandKind.Restore, reason, cause)];
    }

    private IReadOnlyList<TurnCommand> Away(string key, string reason, DateTimeOffset now, TimeSpan grace)
    {
        // A second end inside the grace does not push the duck further out: the first one
        // already said that something is waiting. It can bring it closer — an answer that
        // ends while a permission prompt waits out its longer grace ducks on its own.
        if (Ducked) return [];
        var due = now + grace;
        if (_duckDue is { } pending && pending <= due) return [];
        _duckDue = due;
        _duckReason = reason;
        _duckKey = key;
        return [];
    }

    private void Remember(Signal s, string key, SessionPhase phase, DateTimeOffset now)
    {
        _sessions.TryGetValue(key, out var known);
        _sessions[key] = new SessionInfo(key, s.Source, s.Session, s.Cwd ?? known?.Cwd, phase, now);
    }

    private void Forget(DateTimeOffset now)
    {
        foreach (var stale in _sessions.Values.Where(s => now - s.LastSeen > ForgetAfter && s.Key != LockedTo).ToList())
        {
            _sessions.Remove(stale.Key);
            _answering.Remove(stale.Key);
            _tasks.Remove(stale.Key);
        }
    }
}
