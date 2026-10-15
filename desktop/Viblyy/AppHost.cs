using Viblyy.Audio;

namespace Viblyy;

/// <summary>
/// The app without a face: the inbox feeds the state machine, which ducks and restores
/// through <see cref="DuckOrchestrator"/>. <c>viblyy run</c> puts it in a console and the
/// tray puts it behind an icon; both run exactly this.
/// </summary>
public sealed class AppHost(
    Action<string> log,
    Action<Signal>? onSignal = null,
    Action<TurnCommand>? onCommand = null,
    Action<TrackerView>? onChanged = null,
    Action<DuckOutcome>? onDucked = null,
    Func<bool>? mayDuck = null)
{
    private TurnLoop? _loop;
    private DuckOrchestrator? _orchestrator;
    private AudioSessionController? _audio;
    private Outbox? _outbox;

    private readonly BrowserSwitches _switches = new();

    /// <summary>
    /// How many browser profiles have the extension linked and switched on right now: each
    /// keeps a relay on the outbox for as long as the link's switch is on, and one whose
    /// extension is off in its popup does not count (<see cref="BrowserSwitches"/>). What the
    /// window shows as "Linked".
    /// </summary>
    public int BrowserListeners => Math.Max(0, (_outbox?.Readers ?? 0) - _switches.OffCount);

    /// <summary>Linked, and every extension on the outbox switched off: the window says "Off in Chrome".</summary>
    public bool BrowserOff => BrowserSwitches.Link(_outbox?.Readers ?? 0, _switches.OffCount).Off;

    /// <summary>
    /// What is playing right now, before anything was turned down: the loudest in the
    /// watchdog's list (<see cref="AudioSessionController.Warmed"/>), which costs nothing to
    /// read and is a second or a few old. A tab's music counts while the extension is linked.
    /// </summary>
    public AudioSource? Playing => AudioSource.Loudest(_audio?.Warmed, tabs: BrowserListeners > 0);

    /// <summary>
    /// A browser that is the loudest thing playing while no extension is linked: heard, and
    /// out of the app's reach. The window names it and says so, where it used to say nothing
    /// was playing. Null once an extension links: its tabs are then <see cref="Playing"/>.
    /// </summary>
    public AudioSource? Unlinked =>
        BrowserListeners == 0 && AudioSource.Loudest(_audio?.Warmed, tabs: true) is { IsBrowser: true } browser ? browser : null;

    /// <summary>The ChatGPT app is open in a language the watcher's labels do not know (<see cref="ChatGptWatcher.Unrecognised"/>).</summary>
    public bool ChatGptUnrecognised => _chatGpt?.Unrecognised ?? false;

    private ChatGptWatcher? _chatGpt;

    /// <summary>The ducks standing now, beside the log. Gone when nothing stands.</summary>
    public const string DuckJournalFile = "ducks.json";

    /// <summary>How long a preview step takes: short, so the sound keeps up with the hand.</summary>
    public const int PreviewFadeMs = 120;

    /// <summary>
    /// Only this session moves the music from now on. Posted to the loop like a signal, so
    /// the tracker is still touched from one place. A session that ended in the meantime is
    /// not locked to; the next view shows that.
    /// </summary>
    public void Lock(string key) => _loop?.Decide(t =>
    {
        if (!t.Lock(key))
        {
            log($"[viblyy] could not lock to {key}: gone");
            return [];
        }
        log($"[viblyy] only {key} moves the music, by hand");
        return t.LetGoOfOthers($"locked to {key}, by hand");
    });

    // Logged, like the lock: a locked or paused Viblyy ignores sends and answers, and without
    // these lines that reads in the log as a send that did nothing.
    public void Unlock() => _loop?.Post(t => { t.Unlock(); log("[viblyy] every session moves the music again, by hand"); });

    /// <summary>The music back up now, whoever put it down. The next answer ducks as usual.</summary>
    public void BringMusicBack() => _loop?.Decide(t => t.Release("the music back up, by hand"));

    /// <summary>Nothing moves the music until then; the music comes back up now if it was down.</summary>
    public void Pause(DateTimeOffset until) => _loop?.Decide(t => t.Pause(until, DateTimeOffset.Now, "paused, by hand"));

    public void Resume() => _loop?.Post(t => { t.Resume(); log("[viblyy] resumed, by hand"); });

    /// <summary>When the music goes down, from Settings. Kept for the next start, then handed to the loop.</summary>
    public void SetDuckAt(DuckAt mode)
    {
        Prefs.WriteDuckAt(mode);
        log($"[viblyy] duckAt: {Prefs.Word(mode)}");
        _loop?.Post(t => t.DuckAt = mode);
    }

    /// <summary>Whether an answer waits for Claude Code's background tasks, from Settings. Kept for the next start, then handed to the loop.</summary>
    public void SetWhileTasksRun(WhileTasksRun choice)
    {
        Prefs.WriteWhileTasksRun(choice);
        log($"[viblyy] while tasks run: {Prefs.Word(choice)}");
        _loop?.Post(t => t.WhileTasksRun = choice);
    }

    /// <summary>How far the music goes down, from Settings, in percent. Holds from the next duck.</summary>
    public void SetDuckLevel(int percent)
    {
        Prefs.WriteDuckLevel(percent);
        log($"[viblyy] duck level: {Prefs.ClampDuckLevel(percent)} %");
        Retell();
    }

    /// <summary>Turn down or pause, from Settings. Holds from the next answer; music already down stays as it is until then.</summary>
    public void SetMode(MusicMode mode)
    {
        Prefs.WriteMode(mode);
        log($"[viblyy] mode: {Prefs.Word(mode)}");
        Retell();
    }

    /// <summary>
    /// A step of the loop that changes nothing, so the state goes out again with the new
    /// Settings in it: the extension's popup shows them, and takes them for its tabs.
    /// </summary>
    private void Retell() => _loop?.Post(_ => { });

    /// <summary>The level heard while the slider moves. See <see cref="DuckOrchestrator.PreviewAsync"/>.</summary>
    public Task PreviewDuckLevel(int percent) =>
        _orchestrator?.PreviewAsync(Prefs.ClampDuckLevel(percent) / 100f, PreviewFadeMs) ?? Task.CompletedTask;

    public Task EndPreview() =>
        _orchestrator?.EndPreviewAsync(OrchestratorHands.RestoreFadeMs) ?? Task.CompletedTask;

    /// <summary>Until <paramref name="ct"/> is cancelled, and then the music is put back.</summary>
    public async Task RunAsync(string pipeName, CancellationToken ct)
    {
        // The extension finds this exe through Chrome's registry key; see NativeHost.
        WindowsNativeHost.Register(Environment.ProcessPath ?? "viblyy.exe", log);

        // The journal lets a duck outlive a crash: what this run leaves standing, the next one
        // puts back (AudioSessionController, "The duck survives the process").
        using var audio = new AudioSessionController(new DuckJournal(
            Path.Combine(Packaged.DataFolder, DuckJournalFile), message => log($"[viblyy/journal] {message}")));
        _audio = audio;
        using var orchestrator = new DuckOrchestrator(audio, new MediaControls());
        _orchestrator = orchestrator;
        var hands = new OrchestratorHands(orchestrator, onDucked, Prefs.ReadDuckLevel, Prefs.ReadMode);
        var executor = new HandsExecutor(hands, message => log($"[viblyy/hands] {message}"));

        // The music in the browser's tabs, through the extension's relay — see Outbox. What
        // the browser caused itself is not sent back; NativeHost.ForExtension leaves it out.
        var outbox = new Outbox(Outbox.NameFor(pipeName), message => log($"[viblyy/browser] {message}"));
        _outbox = outbox;

        var loop = new TurnLoop(new TurnTracker { DuckAt = Prefs.ReadDuckAt(), WhileTasksRun = Prefs.ReadWhileTasksRun() }, decided =>
        {
            onCommand?.Invoke(decided);
            executor.Post(decided);
            if (NativeHost.ForExtension(decided, Prefs.ReadMode()) is { } line) outbox.Send(line);
        }, onChanged: view =>
        {
            onChanged?.Invoke(view);
            outbox.Publish(NativeHost.StateForExtension(view, DateTimeOffset.Now, Prefs.ReadMode(), Prefs.ReadDuckLevel()));
        });
        _loop = loop;

        // Claude Code's transcript, for the one moment its hooks cannot give: the answer
        // being written, which "As it arrives" ducks on — in any window state and in a
        // terminal too. It follows a session from the hooks' send to its answer, so every
        // signal from the inbox passes by it.
        // Signed out, the signals are heard and logged but move nothing (Account.MayDuck): the
        // one gate for Claude Code, Claude Desktop, Codex and the linked tabs alike, since all
        // arrive here. Said once each way in the log, not at every signal.
        var gateOpen = true;
        void Take(Signal s)
        {
            var open = mayDuck?.Invoke() ?? true;
            if (open != gateOpen)
            {
                gateOpen = open;
                log(open ? "[viblyy] signed in: the music follows the answers again" : "[viblyy] not signed in: the music stays where it is");
            }
            if (open) loop.Post(s);
        }

        var transcripts = new TranscriptWatcher(s => { onSignal?.Invoke(s); Take(s); },
            message => log($"[viblyy/transcript] {message}"),
            follow: () => Prefs.ReadDuckAt() == DuckAt.AsItArrives);
        var watchingTranscripts = transcripts.RunAsync(ct);

        // The extension's word for what it turned down in its tabs is for the window alone: it
        // is no turn, and to the tracker it would be a session named "tabs". Its switch is
        // the window's too.
        var inbox = new Inbox(pipeName, s =>
        {
            onSignal?.Invoke(s);
            if (s.Event == Signal.Music) return;
            if (s.Event == Signal.Switch) { _switches.Observe(s); return; }
            transcripts.Observe(s);
            Take(s);
        }, message => log($"[viblyy/inbox] {message}"));

        // Claude Desktop's chat, which no hook reaches (D6a). It posts into the same loop as
        // the inbox, so to the tracker it is one more session.
        var claudeDesktop = new ClaudeDesktopWatcher(s => { onSignal?.Invoke(s); Take(s); },
            message => log($"[viblyy/claude-desktop] {message}"));
        var watching = claudeDesktop.RunAsync(ct);

        // The ChatGPT app for Windows and the Codex CLI, through the session files Codex
        // writes: a send and an end for each conversation, minimised too. No hook, no setting.
        var codex = new CodexWatcher(s => { onSignal?.Invoke(s); Take(s); },
            message => log($"[viblyy/codex] {message}"));
        var watchingCodex = codex.RunAsync(ct);

        // The ChatGPT app's Chat mode, which writes no session file: its stop button, and its
        // CPU while hidden. A Work mode turn shows the same button; the tracker keeps the file's.
        var chatGpt = new ChatGptWatcher(s => { onSignal?.Invoke(s); Take(s); },
            message => log($"[viblyy/chatgpt] {message}"));
        _chatGpt = chatGpt;
        var watchingChatGpt = chatGpt.RunAsync(ct);

        // The watchdog keeps a list of what is playing, so a duck goes straight out instead of
        // first spending seconds enumerating devices. See AudioSessionController.WatchAsync.
        var watch = audio.WatchAsync(ct: ct);
        var carrying = executor.RunAsync(CancellationToken.None);
        // Closing the outbox is how the extension hears the app is gone: its relay says so,
        // and a duck the app decided in the tabs comes back up with the rest of the music.
        try
        {
            await Task.WhenAll(inbox.RunAsync(ct), loop.RunAsync(ct), outbox.RunAsync(ct)).ConfigureAwait(false);
        }
        finally
        {
            // A watcher that failed is said here and nothing more: on 2026-09-28 the ChatGPT
            // watcher's fault was rethrown at this point, and the restore below never ran.
            await Settle(watching, "claude-desktop").ConfigureAwait(false);
            await Settle(watchingTranscripts, "transcript").ConfigureAwait(false);
            await Settle(watchingCodex, "codex").ConfigureAwait(false);
            await Settle(watchingChatGpt, "chatgpt").ConfigureAwait(false);

            // Stopping must not leave the music down. The extension once did exactly that — turning
            // Viblyy off left the duck standing — and a closed app is the one state from which
            // nothing will ever bring it back. RestoreAsync is inert when nothing was ducked.
            executor.Complete();
            await carrying.ConfigureAwait(false);
            await hands.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            await Settle(watch, "audio").ConfigureAwait(false);
        }
    }

    private async Task Settle(Task task, string what)
    {
        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e) { log($"[viblyy/{what}] had stopped with an error: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>
    /// One app per user. A second one would add instances to the same pipe, and every hook
    /// would reach one of the two at random — each with half a picture of the turns. Null
    /// when another one already runs; the caller keeps the mutex for as long as it runs.
    /// </summary>
    public static Mutex? TryBeTheOnlyOne(string pipeName)
    {
        var single = new Mutex(initiallyOwned: true, $@"Local\{pipeName}", out var first);
        if (first) return single;
        single.Dispose();
        return null;
    }
}
