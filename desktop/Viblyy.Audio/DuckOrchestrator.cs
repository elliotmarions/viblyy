namespace Viblyy.Audio;

/// <summary>What a duck actually managed: what went down, and what had to be paused instead.</summary>
public sealed record DuckOutcome(IReadOnlyList<AudioSource> Ducked, IReadOnlyList<string> PausedInstead)
{
    /// <summary>In pause mode: what was playing and is paused now, so the window can name it.</summary>
    public IReadOnlyList<AudioSource> Paused { get; init; } = [];
}

/// <summary>The counterpart: what came back up, and what was unpaused because it never went down.</summary>
public sealed record RestoreOutcome(int Restored, IReadOnlyList<string> Resumed);

/// <summary>
/// Ducking everything that plays, and taking it back.
///
/// This is the chain rather than the single call. <see cref="AudioSessionController.DuckAsync"/>
/// lowers one process and is done; here a duck is three things that have to happen in
/// order — lower what is playing, defend the level against a player that writes its own
/// value back, and pause whatever refuses to stay down. A restore has to undo all three,
/// including the pause, because a paused player has the right volume and still is not
/// playing.
///
/// It lived in <c>LinkServer.cs</c> until 2026-09-03, in the switch that answered the
/// browser extension. The transport went when the extension was scoped to the browser;
/// this did not, because it is the app's own behaviour and not the wire it arrived on.
/// It is what step 6 — the full state machine — grows from.
/// </summary>
public sealed class DuckOrchestrator : IDisposable
{
    private readonly AudioSessionController _audio;
    private readonly MediaControls _media;

    // Fades must not interleave. Two simultaneous ramps against the same process give a
    // stuttering result and a lost original volume, and the bookkeeping that remembers
    // what to restore to is written by whichever finishes last.
    private readonly SemaphoreSlim _gate = new(1, 1);

    // What the slider's preview turned down, and nothing else did. Touched under the gate only.
    private readonly HashSet<uint> _previewing = [];

    public DuckOrchestrator(AudioSessionController audio, MediaControls media)
    {
        _audio = audio;
        _media = media;
    }

    /// <param name="duckFactor">
    /// A PROPORTION of each process's current volume, not a level to lower to. With the
    /// player at 40 %, 0.15 gives 6 %.
    /// </param>
    public async Task<DuckOutcome> DuckAsync(float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        IReadOnlyList<AudioSource> ducked;
        try
        {
            // An answer during a preview: what the preview holds down is the turn's now, and
            // the end of the preview must not bring it back up.
            _previewing.Clear();
            ducked = await _audio.DuckPlayingAsync(duckFactor, fadeMs, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }

        Log($"ducked {ducked.Count} source(s) to {duckFactor:P0} of their own volume");

        // The check takes its own semaphore each round — see ReassertAsync. It must not sit
        // in the block above: a restore that comes in meanwhile should go first, not wait it
        // out. The level to defend is not passed along: it is per process since duckFactor
        // became a proportion, and the check reads it from the bookkeeping the duck wrote.
        var unsupported = await _audio.ReassertAsync(ducked, _gate, ct).ConfigureAwait(false);

        var pausedInstead = new List<string>();
        foreach (var source in unsupported)
        {
            if (await _media.PauseSourceAsync(source, ct).ConfigureAwait(false))
            {
                pausedInstead.Add(source.ProcessName);
                Log($"{source.ProcessName}: could not be ducked - paused instead");
            }
            else
            {
                // No SMTC session with that name, or one that cannot be paused. Then the
                // source is out of reach, and that must show.
                Log($"{source.ProcessName}: could neither be ducked nor paused");
            }
        }

        return new DuckOutcome(ducked, pausedInstead);
    }

    public async Task<RestoreOutcome> RestoreAsync(int fadeMs, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        int restored;
        try
        {
            _previewing.Clear();
            restored = await _audio.RestoreAllAsync(fadeMs, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }

        // The fallback in DuckAsync may have paused a source instead of ducking it. The
        // volume ramp above never reaches it — a paused player has the right volume and
        // still is not playing. ResumeAsync only takes back what we paused ourselves, so
        // this line is inert when the fallback has not fired.
        var resumed = await _media.ResumeAsync(ct).ConfigureAwait(false);

        Log($"restored {restored} source(s)" + (resumed.Count > 0 ? $" and resumed {resumed.Count} paused" : ""));
        return new RestoreOutcome(restored, resumed);
    }

    /// <summary>
    /// The level heard while the slider in Settings is dragged, as in the extension's popup:
    /// the number is a proportion, and a proportion is only understood by ear. Music already
    /// held down by a turn moves to the new level and stays there; music that plays is turned
    /// down for the preview alone and comes back at <see cref="EndPreviewAsync"/>. A duck or a
    /// restore in between takes over what the preview held (see <see cref="DuckAsync"/>).
    /// </summary>
    public async Task PreviewAsync(float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var held = _audio.DuckedProcesses;
            await Task.WhenAll(held.Select(pid => _audio.RelevelAsync(pid, duckFactor, fadeMs, ct))).ConfigureAwait(false);

            var sources = _audio.Warmed ?? await _audio.ListWithPeakAsync(ct: ct).ConfigureAwait(false);
            var fresh = sources.Where(s => s.IsPlaying && !s.IsBrowser && !held.Contains(s.ProcessId)).ToList();
            foreach (var source in fresh) _previewing.Add(source.ProcessId);
            await Task.WhenAll(fresh.Select(s => _audio.DuckAsync(s.ProcessId, duckFactor, fadeMs, ct))).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>The slider let go: what only the preview held down comes back up; what a turn holds stays at the new level.</summary>
    public async Task EndPreviewAsync(int fadeMs, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var pids = _previewing.ToList();
            _previewing.Clear();
            await Task.WhenAll(pids.Select(pid => _audio.RestoreAsync(pid, fadeMs, ct))).ConfigureAwait(false);
            if (pids.Count > 0) Log($"preview over: {pids.Count} source(s) back up");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Pause mode. No fade and no volume to keep track of, but the same semaphore: a pause
    /// in the middle of a running ramp would leave the volume halfway down with the
    /// bookkeeping in an uncertain state.
    /// </summary>
    public async Task<IReadOnlyList<string>> PauseAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        IReadOnlyList<string> paused;
        try { paused = await _media.PauseAsync(ct).ConfigureAwait(false); }
        finally { _gate.Release(); }

        Log($"paused {paused.Count} players");
        return paused;
    }

    /// <summary>
    /// Pause mode as the app runs it (Settings → What to do → Pause). Every player with media
    /// controls is paused the way its own button would; what has none to pause with — a game,
    /// a player without them — is turned down instead, so nothing that plays is left at full
    /// volume while the window says the music is paused. <see cref="RestoreAsync"/> takes
    /// both back: it resumes what was paused here, and only that, and brings up the rest.
    ///
    /// What was playing is read before the pause, since a paused player's peak falls to
    /// nothing and it could no longer be told from one that never played.
    /// </summary>
    public async Task<DuckOutcome> PauseOrDuckAsync(float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        IReadOnlyList<string> paused;
        List<AudioSource> pausedSources, rest;
        try
        {
            _previewing.Clear();
            var playing = (_audio.Warmed ?? await _audio.ListWithPeakAsync(ct: ct).ConfigureAwait(false))
                .Where(s => s.IsPlaying && !s.IsBrowser).ToList();
            paused = await _media.PauseAsync(ct).ConfigureAwait(false);
            bool WasPaused(AudioSource s) =>
                paused.Any(appId => MediaSession.MatchesSource(appId, s.ProcessName, s.PackageFamily));
            pausedSources = playing.Where(WasPaused).ToList();
            rest = playing.Where(s => !WasPaused(s)).ToList();
            await Task.WhenAll(rest.Select(s => _audio.DuckAsync(s.ProcessId, duckFactor, fadeMs, ct))).ConfigureAwait(false);
        }
        finally { _gate.Release(); }

        Log($"paused {paused.Count} player(s)" + (rest.Count > 0 ? $", turned down {rest.Count} without media controls" : ""));
        return new DuckOutcome(rest, []) { Paused = pausedSources };
    }

    public async Task<IReadOnlyList<string>> ResumeAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        IReadOnlyList<string> resumed;
        try { resumed = await _media.ResumeAsync(ct).ConfigureAwait(false); }
        finally { _gate.Release(); }

        Log($"resumed {resumed.Count} players");
        return resumed;
    }

    /// <summary>
    /// Everything the app can see, browsers included. They come along even though ducking
    /// them is refused: tab audio is mixed into one shared session, so lowering it would
    /// hit every other tab too. Knowing they are there is what lets a caller say "the music
    /// is playing in a tab" instead of "no music found".
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> SnapshotAsync(CancellationToken ct = default) =>
        _audio.Warmed ?? await _audio.ListWithPeakAsync(ct: ct).ConfigureAwait(false);

    public void Dispose() => _gate.Dispose();

    private static void Log(string message) => Console.Error.WriteLine($"[vibly/duck] {message}");
}
