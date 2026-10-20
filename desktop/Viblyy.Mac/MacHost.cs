using Viblyy.Audio;

namespace Viblyy.Mac;

/// <summary>
/// The macOS app without its window: the inbox and the transcripts feed the state machine,
/// which ducks and restores through <see cref="PlayerHands"/>. The Windows AppHost, minus what
/// macOS does not have — sound from any app. Claude Desktop's window and the ChatGPT app's
/// are read through the Accessibility API (<see cref="ClaudeDesktopWatcher"/>,
/// <see cref="ChatGptWatcher"/>), once macOS allows it. The extension is linked as on
/// Windows: its relay brings the browser's words in through the inbox, and the app's decisions
/// go out to the tabs through <see cref="SocketOutbox"/>.
/// <c>viblyy run</c> puts it in a terminal and the menu bar app around it.
/// </summary>
public sealed class MacHost(
    Action<string> log,
    Action<Signal>? onSignal = null,
    Action<TurnCommand>? onCommand = null,
    Action<TrackerView>? onChanged = null,
    Action<string>? onControl = null,
    Func<bool>? mayDuck = null,
    Action<Player?>? onDucked = null)
{
    public const string DuckJournalFile = "ducks.json";

    private TurnLoop? _loop;

    public PlayerHands? Hands { get; private set; }

    private sealed record Heard(string? Name, DateTimeOffset At);

    private Heard? _heard;
    private int _looking;

    /// <summary>How long a look at the players stands: a little over the two seconds between looks.</summary>
    private static readonly TimeSpan HeardFor = TimeSpan.FromSeconds(6);

    /// <summary>
    /// The player that was playing at the last look (<see cref="LookForMusic"/>), by the name
    /// the window uses, or null: nothing was, or nobody has looked for a while.
    /// </summary>
    public string? Playing => _heard is { Name: { } name } heard && DateTimeOffset.Now - heard.At < HeardFor ? name : null;

    /// <summary>
    /// Asks the players whether one is playing, for the setup's last step, which calls this
    /// while it is open and at no other time: a script to each running player is a process
    /// each, and nothing else needs to know before an answer. One look at a time; the first to
    /// a player is also what makes macOS ask whether Viblyy may control it, and that question
    /// can stand for as long as the person leaves it.
    /// </summary>
    public void LookForMusic()
    {
        if (Hands is not { } hands || Interlocked.Exchange(ref _looking, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var player = await hands.PlayingAsync(CancellationToken.None).ConfigureAwait(false);
                _heard = new Heard(player is null ? null : MacText.PlayerName(player.Name), DateTimeOffset.Now);
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                log($"[viblyy/players] could not ask what is playing: {e.Message}");
            }
            finally
            {
                Volatile.Write(ref _looking, 0);
            }
        });
    }

    /// <summary>
    /// Whether the ChatGPT app's chat is read from its window. Off from 2026-10-05, when none of
    /// the Windows names was found; on again from 2026-10-19, when the app turned out to be
    /// Chromium, whose tree had not been asked for (<see cref="ChatGptWatcher"/>).
    /// </summary>
    public const bool FollowChatGptChat = true;

    /// <summary>The ChatGPT app's window, for Settings to say when its buttons are not found. Null while its chat is not followed.</summary>
    public ChatGptWatcher? ChatGpt { get; private set; }

    /// <summary>The extension's way in, for Settings to say whether a browser is linked.</summary>
    public SocketOutbox? Outbox { get; private set; }

    private readonly BrowserSwitches _switches = new();

    /// <summary>The browsers linked with the extension switched on, as the Windows AppHost counts them (<see cref="BrowserSwitches"/>).</summary>
    public int BrowserListeners => Math.Max(0, (Outbox?.Readers ?? 0) - _switches.OffCount);

    /// <summary>Linked, and every extension on the outbox switched off: Settings says "Off in Chrome".</summary>
    public bool BrowserOff => BrowserSwitches.Link(Outbox?.Readers ?? 0, _switches.OffCount).Off;

    /// <summary>
    /// Only this session moves the music from now on: "Follow only this" on the Now page.
    /// Posted to the loop like a signal, as in the Windows AppHost. A session that ended in the
    /// meantime is not locked to; the next view shows that.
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

    public void Unlock() => _loop?.Post(t => { t.Unlock(); log("[viblyy] every session moves the music again, by hand"); });

    /// <summary>Nothing moves the music until then; the music comes back up now if it was down.</summary>
    public void Pause(DateTimeOffset until) => _loop?.Decide(t => t.Pause(until, DateTimeOffset.Now, "paused, by hand"));

    public void Resume() => _loop?.Post(t => { t.Resume(); log("[viblyy] resumed, by hand"); });

    /// <summary>The music back up now, whatever the turn: for a sign-out while it is down, as on Windows.</summary>
    public void BringMusicBack() => _loop?.Decide(t => t.Release("the music back up, by hand"));

    public void SetDuckAt(DuckAt mode)
    {
        Prefs.WriteDuckAt(mode);
        log($"[viblyy] duck at: {Prefs.Word(mode)}");
        _loop?.Post(t => t.DuckAt = mode);
    }

    public void SetWhileTasksRun(WhileTasksRun choice)
    {
        Prefs.WriteWhileTasksRun(choice);
        log($"[viblyy] while tasks run: {Prefs.Word(choice)}");
        _loop?.Post(t => t.WhileTasksRun = choice);
    }

    /// <summary>Until <paramref name="ct"/> is cancelled, and then the music is put back.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var journal = new DuckJournal(Path.Combine(AppPlatform.DataFolder, DuckJournalFile), m => log($"[viblyy/journal] {m}"));
        var hands = new PlayerHands(new OsascriptPlayers(m => log($"[viblyy/players] {m}")), journal,
            Prefs.ReadDuckLevel, Prefs.ReadMode, m => log($"[viblyy/hands] {m}"));
        Hands = hands;
        if (onDucked is not null) hands.Ducked += onDucked;
        await hands.RecoverAsync(ct).ConfigureAwait(false);
        var executor = new HandsExecutor(hands, m => log($"[viblyy/hands] {m}"));

        // Said once, for whoever reads the log of Viblyy for Intel on Apple silicon (Rosetta).
        if (Rosetta.Line(Rosetta.Translated, Rosetta.CpuScale) is { } intel) log($"[viblyy] {intel}");

        // The extension finds the relay through each browser's manifest; see MacNativeHost.
        // Written now, and for a browser installed later when it is there. Not from a disk
        // image or a translocated copy: the manifest would name a path that is gone at the
        // next start (RunsFrom).
        var registering = Task.CompletedTask;
        if (RunsFrom.Line(RunsFrom.Here) is { } moveFirst) log($"[viblyy] {moveFirst}");
        else registering = MacNativeHost.KeepRegisteredAsync(Environment.ProcessPath ?? "viblyy", log, ct);
        // The music in the browser's tabs, through the extension's relay. What the browser
        // caused itself is not sent back; NativeHost.ForExtension leaves it out.
        var outbox = new SocketOutbox(MacNativeHost.OutboxPath, m => log($"[viblyy/browser] {m}"));
        Outbox = outbox;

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

        // Signed out, the signals are heard and logged but move nothing (Account.MayDuck), the
        // one gate for every source, as in the Windows AppHost. Said once each way in the log.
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

        // Claude Code's transcript, for "As it arrives" and for an answer in a terminal: the
        // same watcher as on Windows, following a session from the hooks' send.
        var transcripts = new TranscriptWatcher(s => { onSignal?.Invoke(s); Take(s); },
            m => log($"[viblyy/transcript] {m}"),
            follow: () => Prefs.ReadDuckAt() == DuckAt.AsItArrives);
        var watchingTranscripts = transcripts.RunAsync(ct);

        var inbox = new SocketInbox(MacPlatform.SocketPath, s =>
        {
            onSignal?.Invoke(s);
            if (s.Event == Signal.Music) return;
            if (s.Event == Signal.Switch) { _switches.Observe(s); return; }
            transcripts.Observe(s);
            Take(s);
        }, onControl, m => log($"[viblyy/inbox] {m}"));

        // The Codex CLI and the ChatGPT app's Work mode, through the session files Codex writes
        // in ~/.codex/sessions on macOS as on Windows.
        var codex = new CodexWatcher(s => { onSignal?.Invoke(s); Take(s); }, m => log($"[viblyy/codex] {m}"));
        var watchingCodex = codex.RunAsync(ct);

        // Claude Desktop's chat and Code tab, which no hook reaches: the stop button in its
        // window, as on Windows. It waits by itself until Accessibility is allowed.
        var claudeDesktop = new ClaudeDesktopWatcher(s => { onSignal?.Invoke(s); Take(s); },
            m => log($"[viblyy/claude-desktop] {m}"));
        var watchingClaudeDesktop = claudeDesktop.RunAsync(ct);

        // The ChatGPT app's Chat mode, which writes no session file: its stop button, under
        // the same permission. Not started from 2026-10-05 to 2026-10-19: none of the Windows
        // app's button names was found, because the tree of a Chromium app had not been asked
        // for (macos.md). Work mode is followed through Codex's files either way.
        var watchingChatGpt = FollowChatGptChat
            ? (ChatGpt = new ChatGptWatcher(s => { onSignal?.Invoke(s); Take(s); }, m => log($"[viblyy/chatgpt] {m}"))).RunAsync(ct)
            : Task.CompletedTask;

        var carrying = executor.RunAsync(CancellationToken.None);
        try
        {
            await Task.WhenAll(inbox.RunAsync(ct), outbox.RunAsync(ct), loop.RunAsync(ct)).ConfigureAwait(false);
        }
        finally
        {
            await Settle(watchingTranscripts, "transcript").ConfigureAwait(false);
            await Settle(watchingCodex, "codex").ConfigureAwait(false);
            await Settle(watchingClaudeDesktop, "claude-desktop").ConfigureAwait(false);
            await Settle(watchingChatGpt, "chatgpt").ConfigureAwait(false);
            await Settle(registering, "browser").ConfigureAwait(false);
            // Stopping must not leave the music down: a closed app is the one state from which
            // nothing will ever bring it back.
            executor.Complete();
            await carrying.ConfigureAwait(false);
            await hands.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task Settle(Task task, string what)
    {
        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e) { log($"[viblyy/{what}] had stopped with an error: {e.GetType().Name}: {e.Message}"); }
    }
}
