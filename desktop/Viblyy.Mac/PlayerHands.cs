using Viblyy.Audio;

namespace Viblyy.Mac;

/// <summary>
/// The macOS hands: the Windows app's DuckOrchestrator, for players that take AppleScript.
///
/// A duck finds every listed player that is running and playing, and turns it down to the
/// chosen share of its own volume over the extension's 900 ms — or pauses it, under Pause. A
/// restore puts back what this duck did and nothing else, the rule the whole product keeps:
///
/// - A volume is put back only if it is still where Viblyy left it. A person who moved it while
///   the music was down has the last word (rule 1), and the level they chose stays.
/// - A player is played again only if Viblyy paused it and it is still paused.
///
/// Every duck is written to the journal before the ramp and taken off it after the restore, so
/// a crash or a power cut with the music down is put right at the next start
/// (<see cref="RecoverAsync"/>), as the Windows app does with its own.
/// </summary>
public sealed class PlayerHands(
    IPlayerScripts scripts,
    DuckJournal journal,
    Func<int> level,
    Func<MusicMode> mode,
    Action<string> log,
    TimeProvider? clock = null) : IMusicHands
{
    public const int DuckFadeMs = 900;
    public const int RestoreFadeMs = 800;

    /// <summary>
    /// How far a volume may be from where Viblyy set it and still be Viblyy's. Spotify rounds a
    /// volume it is given and reads back one lower now and then; a hand moves it further.
    /// </summary>
    public const int Tolerance = 2;

    private sealed record Held(Player Player, int Before, int Target, bool Paused);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Held> _held = [];
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// After a duck that found the music: the player it turned down or paused first, or null
    /// when nothing was playing. For the window's player card, as the Windows hands' outcome.
    /// </summary>
    public event Action<Player?>? Ducked;

    /// <summary>Who is down now, for the menu.</summary>
    public IReadOnlyList<string> Holding { get { lock (_held) return [.. _held.Select(h => h.Player.Name)]; } }

    /// <summary>
    /// The first listed player that is running and playing, before anything is turned down:
    /// for the setup's last step, which says the music is heard before any answer has moved
    /// it. It only asks; nothing is held or written down. A player that did not answer —
    /// not allowed under Automation, or busy — is not playing as far as Viblyy can tell.
    /// </summary>
    public async Task<Player?> PlayingAsync(CancellationToken ct)
    {
        foreach (var player in Player.All.Where(scripts.IsRunning))
            if (await scripts.ReadAsync(player, ct).ConfigureAwait(false) is { Playing: true }) return player;
        return null;
    }

    public async Task DuckAsync(CancellationToken ct)
    {
        var say = false;
        Player? first = null;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            /*
              A player that is held is already down, and a second answer does not take it
              lower. Asked of each player, not of the list as a whole: until 2026-10-07 this
              was "anything held? then return", and a player that quit while down stays held
              for its next start (RestoreAsync), so it kept every other player up, at every
              answer, until it was started again or Viblyy was.
            */
            List<Held> already;
            lock (_held) already = [.. _held];
            var share = Math.Clamp(level(), Prefs.MinDuckLevel, Prefs.MaxDuckLevel);
            var pause = mode() == MusicMode.Pause;

            var took = 0;
            foreach (var player in Player.All.Where(scripts.IsRunning))
            {
                if (already.Any(h => h.Player == player)) continue;
                if (await scripts.ReadAsync(player, ct).ConfigureAwait(false) is not { Playing: true } state) continue;

                if (pause)
                {
                    if (await scripts.PauseAsync(player, ct).ConfigureAwait(false))
                    {
                        Hold(new Held(player, state.Volume, state.Volume, Paused: true));
                        log($"paused {player.Name}");
                        if (took++ == 0) first = player;
                    }
                    continue;
                }

                var target = Math.Max(1, (int)Math.Round(state.Volume * share / 100.0));
                if (target >= state.Volume) continue;
                // Written down first: a crash in the middle of the ramp still leaves a record.
                Hold(new Held(player, state.Volume, target, Paused: false));
                if (took++ == 0) first = player;
                if (await scripts.RampAsync(player, state.Volume, target, DuckFadeMs, CancellationToken.None).ConfigureAwait(false))
                    log($"turned {player.Name} down {state.Volume} -> {target}");
                else
                    log($"could not turn {player.Name} down");
            }
            // The player this duck took, or nothing found with nothing held. A duck that
            // only met players already down has nothing new to say.
            say = took > 0 || already.Count == 0;
        }
        finally
        {
            _gate.Release();
        }
        if (say) Ducked?.Invoke(first);
    }

    public async Task RestoreAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<Held> held;
            lock (_held) held = [.. _held];
            foreach (var h in held)
            {
                if (!scripts.IsRunning(h.Player))
                {
                    log($"{h.Player.Name} quit while down; kept for its next start");
                    continue;
                }
                var now = await scripts.ReadAsync(h.Player, ct).ConfigureAwait(false);
                if (h.Paused)
                {
                    if (now is { Paused: true } && await scripts.PlayAsync(h.Player, ct).ConfigureAwait(false)) log($"played {h.Player.Name} again");
                    else log($"{h.Player.Name} was not where Viblyy paused it; left as it is");
                }
                else if (now is { } state && Math.Abs(state.Volume - h.Target) <= Tolerance)
                {
                    await scripts.RampAsync(h.Player, state.Volume, h.Before, RestoreFadeMs, CancellationToken.None).ConfigureAwait(false);
                    var landed = await LandAsync(h.Player, h.Before).ConfigureAwait(false);
                    log(landed == h.Before
                        ? $"brought {h.Player.Name} back {state.Volume} -> {h.Before}"
                        : $"brought {h.Player.Name} back {state.Volume} -> {h.Before}, and it reads {landed}");
                }
                else
                {
                    log(now is null
                        ? $"{h.Player.Name} did not answer; its volume is left as it is"
                        : $"{h.Player.Name} was moved by hand to {now.Volume}; left there");
                }
                Release(h);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// What a run that crashed left down, put back at the start. Recovery's rule, shared with
    /// Windows: only a level that is still Viblyy's, only for a month, and a player that is not
    /// running yet keeps its record for the next start.
    /// </summary>
    public async Task RecoverAsync(CancellationToken ct)
    {
        var records = journal.Load();
        if (records.Count == 0) return;
        var keep = new List<DuckRecord>();
        foreach (var record in records)
        {
            var player = Player.Named(record.Process);
            if (player is null) continue;
            var state = scripts.IsRunning(player) ? await scripts.ReadAsync(player, ct).ConfigureAwait(false) : null;
            switch (Recovery.Judge(record, state is null ? null : state.Volume / 100f, _clock.GetUtcNow()))
            {
                case RecoveryVerdict.Restore when state is not null:
                    var before = (int)Math.Round(record.Before * 100);
                    await scripts.RampAsync(player, state.Volume, before, RestoreFadeMs, ct).ConfigureAwait(false);
                    await LandAsync(player, before).ConfigureAwait(false);
                    log($"put {player.Name} back to {before} after a run that ended with it down");
                    break;
                case RecoveryVerdict.Wait:
                    keep.Add(record);
                    break;
            }
        }
        journal.Save(keep);
    }

    /// <summary>
    /// Makes a volume that was put back read what it read before. Spotify reads one lower
    /// than it is given at most levels: measured on a Mac, 2026-10-04, given 48, 49, 50, 51
    /// and 52 it read 47, 48, 49, 50 and 51, and only at a few (40, 60, 100) what it was
    /// given. Putting back the number that was read therefore lost one at every answer: 52,
    /// 51, 50, 49 over three. A level that reads one short is given one more, which is the
    /// number that reads as wanted. What it reads in the end is returned, for the log.
    /// </summary>
    private async Task<int> LandAsync(Player player, int wanted)
    {
        if (await scripts.ReadAsync(player, CancellationToken.None).ConfigureAwait(false) is not { } state) return wanted;
        if (state.Volume != wanted - 1 || wanted >= 100) return state.Volume;
        await scripts.RampAsync(player, state.Volume, wanted + 1, 0, CancellationToken.None).ConfigureAwait(false);
        return await scripts.ReadAsync(player, CancellationToken.None).ConfigureAwait(false) is { } after ? after.Volume : wanted;
    }

    private void Hold(Held h)
    {
        lock (_held) _held.Add(h);
        Save();
    }

    private void Release(Held h)
    {
        lock (_held) _held.Remove(h);
        Save();
    }

    // A pause is not written down: a crash leaves the player paused, which is audible and
    // one click to undo, where a volume left at 8 % is neither.
    private void Save()
    {
        List<DuckRecord> records;
        lock (_held)
            records = [.. _held.Where(h => !h.Paused).Select(h =>
                new DuckRecord($"applescript/{h.Player.Process}", h.Player.Process, h.Before / 100f, h.Target / 100f, _clock.GetUtcNow()))];
        journal.Save(records);
    }
}
