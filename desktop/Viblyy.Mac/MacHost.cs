using Viblyy.Audio;

namespace Viblyy.Mac;

/// <summary>
/// The macOS app without its window: the inbox and the transcripts feed the state machine,
/// which ducks and restores through <see cref="PlayerHands"/>. The Windows AppHost, minus what
/// macOS does not have yet — the Claude Desktop and ChatGPT windows (read through UIA there,
/// to be measured through the Accessibility API here) and the link to the extension.
/// <c>viblyy run</c> puts it in a terminal and the menu bar app around it.
/// </summary>
public sealed class MacHost(
    Action<string> log,
    Action<Signal>? onSignal = null,
    Action<TurnCommand>? onCommand = null,
    Action<TrackerView>? onChanged = null,
    Action<string>? onControl = null)
{
    public const string DuckJournalFile = "ducks.json";

    private TurnLoop? _loop;

    public PlayerHands? Hands { get; private set; }

    public void SetDuckAt(DuckAt mode)
    {
        Prefs.WriteDuckAt(mode);
        log($"[viblyy] duck at: {Prefs.Word(mode)}");
        _loop?.Post(t => t.DuckAt = mode);
    }

    /// <summary>Until <paramref name="ct"/> is cancelled, and then the music is put back.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var journal = new DuckJournal(Path.Combine(AppPlatform.DataFolder, DuckJournalFile), m => log($"[viblyy/journal] {m}"));
        var hands = new PlayerHands(new OsascriptPlayers(m => log($"[viblyy/players] {m}")), journal,
            Prefs.ReadDuckLevel, Prefs.ReadMode, m => log($"[viblyy/hands] {m}"));
        Hands = hands;
        await hands.RecoverAsync(ct).ConfigureAwait(false);
        var executor = new HandsExecutor(hands, m => log($"[viblyy/hands] {m}"));

        var loop = new TurnLoop(new TurnTracker { DuckAt = Prefs.ReadDuckAt() }, decided =>
        {
            onCommand?.Invoke(decided);
            executor.Post(decided);
        }, onChanged: view => onChanged?.Invoke(view));
        _loop = loop;

        // Claude Code's transcript, for "As it arrives" and for an answer in a terminal: the
        // same watcher as on Windows, following a session from the hooks' send.
        var transcripts = new TranscriptWatcher(s => { onSignal?.Invoke(s); loop.Post(s); },
            m => log($"[viblyy/transcript] {m}"),
            follow: () => Prefs.ReadDuckAt() == DuckAt.AsItArrives);
        var watchingTranscripts = transcripts.RunAsync(ct);

        var inbox = new SocketInbox(MacPlatform.SocketPath, s =>
        {
            onSignal?.Invoke(s);
            if (s.Event == Signal.Music) return;
            transcripts.Observe(s);
            loop.Post(s);
        }, onControl, m => log($"[viblyy/inbox] {m}"));

        // The Codex CLI and the ChatGPT app's Work mode, through the session files Codex writes
        // in ~/.codex/sessions on macOS as on Windows.
        var codex = new CodexWatcher(s => { onSignal?.Invoke(s); loop.Post(s); }, m => log($"[viblyy/codex] {m}"));
        var watchingCodex = codex.RunAsync(ct);

        var carrying = executor.RunAsync(CancellationToken.None);
        try
        {
            await Task.WhenAll(inbox.RunAsync(ct), loop.RunAsync(ct)).ConfigureAwait(false);
        }
        finally
        {
            await Settle(watchingTranscripts, "transcript").ConfigureAwait(false);
            await Settle(watchingCodex, "codex").ConfigureAwait(false);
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
