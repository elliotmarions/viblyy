using System.Collections.Concurrent;
using System.Diagnostics;
using NAudio.CoreAudioApi;
// AudioSessionState lives in the Interfaces namespace, not in CoreAudioApi.
using NAudio.CoreAudioApi.Interfaces;

namespace Viblyy.Audio;

/// <summary>
/// An audio source on the machine - a process that has a session on some output device.
/// </summary>
public sealed record AudioSource
{
    public required uint ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required string DeviceName { get; init; }
    public required float Volume { get; init; }
    public required bool Muted { get; init; }
    public required float Peak { get; init; }
    public required bool Active { get; init; }

    /// <summary>The session's own name. Often empty, but Store apps sometimes set it.</summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Normally contains the whole path to the exe. The only way to identify a process
    /// whose name we are not allowed to read - which is the case for Store apps in an
    /// AppContainer.
    /// </summary>
    public required string SessionIdentifier { get; init; }

    public required string State { get; init; }
    public required bool IsSystemSounds { get; init; }

    /// <summary>Could the process name not be looked up? Then the name is derived, not read.</summary>
    public required bool NameResolved { get; init; }

    /// <summary>
    /// Browsers mix all tab audio into a shared session, so ducking them here would have
    /// hit video calls and everything else in the browser. They are controlled from inside
    /// the page by the extension instead. We list them but do not touch them.
    /// </summary>
    public required bool IsBrowser { get; init; }

    /// <summary>
    /// A call: Discord, Teams, Zoom and the like (<see cref="AudioSessionController.IsVoiceProcess"/>).
    /// The voices in it are people talking to you, not music, and are never turned down.
    /// </summary>
    public bool IsVoice => AudioSessionController.IsVoiceProcess(ProcessName);

    /// <summary>Is it actually playing audio right now, not just "has an open session"?</summary>
    public bool IsPlaying => Active && !Muted && !IsSystemSounds && Peak > SilenceThreshold;

    /// <summary>
    /// Playing, and ours to turn down: not a browser, which the extension handles from inside
    /// the page, and not a call.
    /// </summary>
    public bool IsDuckable => IsPlaying && !IsBrowser && !IsVoice;

    /// <summary>
    /// The loudest of what is playing and Viblyy could turn down: the music, to the window
    /// that says so before any answer has moved it. A browser counts only while the
    /// extension is linked (<paramref name="tabs"/>), since only then are its tabs ours to
    /// turn down; a call never does. Null for nothing playing and for a list not known yet.
    /// </summary>
    public static AudioSource? Loudest(IReadOnlyList<AudioSource>? sources, bool tabs) =>
        sources?.Where(s => s.IsDuckable || (tabs && s.IsPlaying && s.IsBrowser && !s.IsVoice)).MaxBy(s => s.Peak);

    /// <summary>
    /// The package family name, for apps installed from the Microsoft Store - otherwise null.
    ///
    /// It is the only link to SMTC for a Store app. The process name will not do: measured
    /// 2026-08-01, Spotify from the Store is called <c>Spotify</c> in WASAPI and
    /// <c>SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify</c> in SMTC, and the two have not a
    /// single character in common to compare on. The desktop installation of the same app is
    /// called <c>Spotify.exe</c> in both, which is why name matching looked sufficient.
    /// </summary>
    public string? PackageFamily => PackageFamilyFromIdentifier(SessionIdentifier);

    /// <summary>
    /// Picks the package family out of the session identifier:
    ///
    /// <code>
    /// ...\WindowsApps\SpotifyAB.SpotifyMusic_1.2.63.394_x64__zpdnekdrzrea0\Spotify.exe
    ///                 └─ name ──────────────┘              └─ publisher ┘
    /// </code>
    ///
    /// The folder name is <c>Name_Version_Architecture__PublisherId</c>, and the package
    /// family is <c>Name_PublisherId</c>. The shape is Windows' own and stable; it is the
    /// same string SMTC puts before the exclamation mark in its AppId.
    /// </summary>
    internal static string? PackageFamilyFromIdentifier(string identifier)
    {
        const string marker = @"\WindowsApps\";
        if (string.IsNullOrEmpty(identifier)) return null;

        var at = identifier.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;

        var start = at + marker.Length;
        var end = identifier.IndexOf('\\', start);
        if (end < 0) return null;

        var folder = identifier[start..end];
        var split = folder.IndexOf("__", StringComparison.Ordinal);
        var underscore = folder.IndexOf('_');
        if (split < 0 || underscore < 0 || underscore > split) return null;

        var name = folder[..underscore];
        var publisher = folder[(split + 2)..];
        return name.Length == 0 || publisher.Length == 0 ? null : $"{name}_{publisher}";
    }

    public const float SilenceThreshold = 0.0005f;

    public string Key => $"{ProcessId}:{DeviceName}";
}

public sealed class AudioSessionController : IDisposable
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "librewolf",
    };

    /// <summary>
    /// The same exclusion applies on the SMTC side: a browser's media session belongs to a
    /// tab, and tabs are controlled from inside the page by the extension. One truth, not two.
    /// </summary>
    internal static bool IsBrowserProcess(string name) => BrowserProcesses.Contains(name);

    /// <summary>
    /// Programs for talking to people. Until 2026-09-27 everything playing outside a browser
    /// was turned down, and a Discord call went down with the music: Elliot's friends were
    /// suddenly quiet whenever Claude answered. A call's voices are left alone, the whole
    /// program's, since its session mixes the call with anything else it plays.
    ///
    /// By process name, as WASAPI gives it (no <c>.exe</c>). The new Teams is <c>ms-teams</c>,
    /// the classic one <c>Teams</c>; Discord's test builds have names of their own.
    /// </summary>
    private static readonly HashSet<string> VoiceProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment",
        "ms-teams", "Teams", "Zoom", "Skype", "Slack", "WhatsApp", "WhatsApp.Root", "Telegram", "Signal",
        "CiscoCollabHost", "webexmta", "Webex", "TeamSpeak", "ts3client_win64", "ts3client_win32",
        "mumble", "Element", "Guilded", "RingCentral", "GoTo", "g2mcomm", "PhoneExperienceHost",
    };

    public static bool IsVoiceProcess(string name) => VoiceProcesses.Contains(name);

    private readonly MMDeviceEnumerator _enumerator = new();

    // The volume before WE ducked, per source. The key does not survive a restart, and that
    // is deliberate - after a restart we must not believe we own somebody else's duck.
    //
    // Concurrent since step 4, when several clients each ran on their own task, and
    // they all touch this table.
    private readonly ConcurrentDictionary<uint, float> _volumeBeforeDuck = new();

    // The level we ducked TO, per source. Without it a reading cannot be interpreted: a
    // number alone does not say whether the source is where we left it or whether someone
    // moved it, and that difference is the whole basis for the rebase below.
    //
    // Kept in step with _volumeBeforeDuck. Rewritten only by Rebase, which moves both
    // numbers in the same breath - otherwise the next reading would scale on the same
    // movement one more time.
    private readonly ConcurrentDictionary<uint, float> _duckTarget = new();

    /*
      THE DUCK SURVIVES THE PROCESS, since 2026-09-25.

      The two tables above are memory, and "the key does not survive a restart" is right for
      them. But Windows keeps each program's volume between runs, so a duck standing when
      Viblyy crashed, was ended in Task Manager or lost the machine's power came back at 15 %
      with the player, and nothing was left to say it was ours: rule 1 made sure no later
      run would touch it. Found in the launch review; the extension has had the same guard
      since the reload recovery.

      So each duck is also written down (DuckJournal), under the session's identifier — the
      device and the exe, which is what Windows keeps the volume under — and a record left
      by the last run is put back when its player is next seen at exactly the level we left
      (Recovery.Judge). Anywhere else, a hand moved it and it is not ours.
    */
    private readonly DuckJournal? _journal;

    /// <summary>The sessions and process name of each duck we hold, for the journal.</summary>
    private readonly ConcurrentDictionary<uint, (string[] Sessions, string Process, DateTimeOffset At)> _held = new();

    /// <summary>Ducks the last run left standing, by session, until their player is seen.</summary>
    private readonly ConcurrentDictionary<string, DuckRecord> _leftOver = new(StringComparer.Ordinal);

    private readonly object _writing = new();

    /// <summary>How fast a duck the last run left is put back: the restore's own pace.</summary>
    public const int RecoveryFadeMs = 800;

    public AudioSessionController(DuckJournal? journal = null)
    {
        _journal = journal;
        if (journal is null) return;
        foreach (var record in journal.Load()) _leftOver[record.Session] = record;
        if (!_leftOver.IsEmpty)
            Log($"{_leftOver.Count} duck(s) left standing by the last run — put back when their player is seen at that level");
    }

    /// <summary>The ducks the last run left that have not been settled yet. For the log and the tests.</summary>
    public IReadOnlyCollection<DuckRecord> LeftOver => [.. _leftOver.Values];

    /// <summary>
    /// How close to the old volume a value has to be to count as the player's own restore.
    /// The volume goes over COM and does not always come back exactly as it was set, so a
    /// strict equality would have missed most of the cases.
    /// </summary>
    private const float VolumeEpsilon = 0.02f;

    /// <summary>
    /// The same number as the web layer's <c>MAX_REASSERTS</c>, but since 2026-08-03 no
    /// longer the same rule: there, only corrections closer together than a second count
    /// towards the cap, so a player that fights slowly is corrected indefinitely. The
    /// difference exists because the web layer met a player that puts back its own value
    /// instead of ours - see architecture.md. This side still does the value-based test
    /// below and still has the same blind spot.
    /// </summary>
    public const int MaxReasserts = 3;

    /// <summary>
    /// Time between attempts. Short enough that the whole check fits well inside the
    /// sensor's five-second timeout, long enough that a player synchronising its state has
    /// time to do so before we read.
    /// </summary>
    private const int ReassertDelayMs = 400;

    /// <summary>The latest pass from <see cref="WatchAsync"/>. Read by the duck.</summary>
    private volatile Warm? _warm;

    private sealed record Warm(IReadOnlyList<AudioSource> Sources, long At, int CycleMs);

    /// <summary>
    /// Floor for how old the warm list is allowed to be. The ceiling is set by the
    /// watchdog's own cadence - see <see cref="Warmed"/>.
    /// </summary>
    public const int WarmMinFreshMs = 5000;

    /// <summary>
    /// The warm list, if the watchdog has had time to measure and the measurement still
    /// holds. `null` means "don't know" - never "nothing is playing". That difference is
    /// rule 2.
    ///
    /// What "fresh" means cannot be a constant. One pass cost 2.4 s on the development
    /// machine and the watchdog rests twice as long, so the list is normally up to ~7 s
    /// old. A fixed five-second limit would have rejected it roughly every third time - and
    /// then re-measured for fourteen seconds, which is exactly the delay the watchdog exists
    /// to remove. The limit therefore follows the cadence: two cycles, which leaves room for
    /// a pass that was skipped.
    ///
    /// Ducking on a picture a few seconds old is a small risk. The worst that happens is
    /// that we lower something that just went quiet, and that is inaudible.
    /// </summary>
    public IReadOnlyList<AudioSource>? Warmed
    {
        get
        {
            var warm = _warm;
            if (warm is null) return null;

            var limit = Math.Max(WarmMinFreshMs, warm.CycleMs * 2);
            return Environment.TickCount64 - warm.At <= limit ? warm.Sources : null;
        }
    }

    /// <summary>
    /// Goes through every active output device, not just the default one. Music can play on
    /// a headset while the system sounds sit on the speakers.
    /// </summary>
    public IReadOnlyList<AudioSource> List(DeviceState deviceStates = DeviceState.Active) =>
        ListWithMeters(deviceStates).Select(p => p.Source).ToList();

    /// <summary>
    /// The same pass as <see cref="List"/>, but keeps the session object per source.
    ///
    /// That is the whole difference between an expensive and a cheap peak window: peak is
    /// the only thing that changes during the window, and the meter can be re-read without
    /// going through the devices again. See <see cref="ListWithPeakAsync"/>.
    ///
    /// It is the session that is kept and not the meter, even though only
    /// <c>MasterPeakValue</c> is read. The reason is lifetime: NAudio's
    /// <c>AudioSessionControl</c> cleans up its interfaces in its finalizer, and a meter
    /// whose session was collected during the window is a question I would rather design
    /// away than test - it would have shown up as occasional zeros in peak, i.e. "nothing
    /// playing" for a source that is playing. Holding the session costs one reference and
    /// closes the question.
    /// </summary>
    private List<(AudioSource Source, AudioSessionControl Session)> ListWithMeters(
        DeviceState deviceStates = DeviceState.Active)
    {
        var result = new List<(AudioSource, AudioSessionControl)>();

        MMDeviceCollection devices;
        try
        {
            devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, deviceStates);
        }
        catch (Exception ex)
        {
            // Rule 4: never crash. No audio device is a valid state.
            Log($"could not enumerate audio devices: {ex.Message}");
            return result;
        }

        foreach (var device in devices)
        {
            try
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;

                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try
                    {
                        var pid = session.GetProcessID;
                        var identifier = Safe(() => session.GetSessionIdentifier);

                        // We used to skip sessions whose process name could not be looked
                        // up. That hid Store apps in an AppContainer, i.e. exactly the
                        // cases you need to see. The name is now derived instead from the
                        // session identifier, which contains the path to the exe.
                        var resolved = ProcessName(pid);
                        var name = resolved ?? NameFromIdentifier(identifier) ?? $"pid:{pid}";
                        var meter = session.AudioMeterInformation;

                        result.Add((new AudioSource
                        {
                            ProcessId = pid,
                            ProcessName = name,
                            DeviceName = device.FriendlyName,
                            Volume = session.SimpleAudioVolume.Volume,
                            Muted = session.SimpleAudioVolume.Mute,
                            Peak = meter.MasterPeakValue,
                            Active = session.State == AudioSessionState.AudioSessionStateActive,
                            DisplayName = Safe(() => session.DisplayName),
                            SessionIdentifier = identifier,
                            State = session.State.ToString().Replace("AudioSessionState", ""),
                            IsSystemSounds = Safe(() => session.IsSystemSoundsSession.ToString()) == "True",
                            NameResolved = resolved is not null,
                            IsBrowser = BrowserProcesses.Contains(name),
                        }, session));
                    }
                    catch (Exception ex)
                    {
                        Log($"skipped a session: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"could not read the device {Safe(() => device.FriendlyName)}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// A single peak value says nothing - the waveform passes zero all the time. We sample
    /// over a short window and take the highest value per source.
    /// This is the answer to rule 2: if nothing was playing, start nothing.
    ///
    /// Until 2026-08-13 this enumerated the devices once per sample, i.e. six times, even
    /// though the only thing that changes during the window is the meter value. The
    /// enumeration costs ~0.3-0.4 s per active output device and reading a sample almost
    /// nothing, so the price lay entirely in what did not need redoing: 14.7 s became ~2.5 s
    /// on a machine with six devices. Now one pass is made, and then the meter is re-read on
    /// the sessions that pass already holds.
    ///
    /// The consequence to know about: everything but peak - volume, `Muted`, `State` - now
    /// comes from the start of the pass instead of its end, i.e. up to one window old. That
    /// is harmless for the three callers that read the list. The watchdog runs again every
    /// second, `Warmed` is by definition already a second old, and `DuckAsync` reads the
    /// volume fresh with <see cref="GetVolume"/> at the very moment it ducks - the list
    /// picks who, never which value.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> ListWithPeakAsync(
        int windowMs = 300, int samples = 6, CancellationToken ct = default)
    {
        var pass = ListWithMeters();
        if (pass.Count == 0) return Array.Empty<AudioSource>();

        var peaks = new Dictionary<string, float>();
        foreach (var (source, _) in pass)
            peaks[source.Key] = Math.Max(peaks.GetValueOrDefault(source.Key), source.Peak);

        for (int i = 1; i < samples; i++)
        {
            await Task.Delay(windowMs / samples, ct).ConfigureAwait(false);

            foreach (var (source, session) in pass)
            {
                try
                {
                    var peak = session.AudioMeterInformation.MasterPeakValue;
                    peaks[source.Key] = Math.Max(peaks.GetValueOrDefault(source.Key), peak);
                }
                catch
                {
                    // Rule 4: a session that disappears mid-window is a valid state - the
                    // player was closed, the device was unplugged. What we have already
                    // seen stands, and the other sources are measured to the end. Throwing
                    // here would have made the whole pass worthless for a source that was
                    // no longer there to report anyway.
                }
            }
        }

        return pass
            .Select(p => p.Source with { Peak = peaks.GetValueOrDefault(p.Source.Key, p.Source.Peak) })
            .ToList();
    }

    /// <summary>
    /// Keeps the list warm, so a duck can go straight out.
    ///
    /// The reason was measured 2026-07-31: one enumeration pass cost ~2.4 s on a machine
    /// with six output devices, and <see cref="ListWithPeakAsync"/> does six - 14.7 s.
    /// Measuring first and ducking after therefore pushed the duck ~15 s later, which is
    /// precisely the delay tier 2 exists to avoid. Now the watchdog measures in the
    /// background and the duck uses what is already known.
    ///
    /// The rest time scales with how expensive the pass was: never more than a third of the
    /// time spent enumerating, however slow the machine is. A background app that
    /// enumerates audio devices non-stop would be a worse trade than a late duck.
    /// </summary>
    public async Task WatchAsync(int intervalMs = 1000, CancellationToken ct = default)
    {
        var previous = new Dictionary<string, float>();

        while (!ct.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var pass = List();
                var passMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

                // The same reason as in ListWithPeakAsync: a single peak value says
                // nothing, the waveform passes zero. Here the window is two passes
                // instead - the previous one and this one - which covers several seconds.
                var merged = pass
                    .Select(s => s with { Peak = Math.Max(s.Peak, previous.GetValueOrDefault(s.Key)) })
                    .ToList();

                previous.Clear();
                foreach (var s in pass) previous[s.Key] = s.Peak;

                // What the last run left down, against what is here now. Nothing to do on
                // almost every pass: the list is empty once each record is settled.
                if (!_leftOver.IsEmpty) await RecoverAsync(pass, ct).ConfigureAwait(false);

                // The cadence is measured from the first pass, not guessed. The rest time
                // below is max(intervalMs, passMs * 2), so the cycle is the sum of the two.
                _warm = new Warm(merged, Environment.TickCount64,
                    passMs + Math.Max(intervalMs, passMs * 2));
            }
            catch (Exception ex)
            {
                // Rule 4: never crash. A watchdog that dies quietly would have made the
                // duck slow again, with nothing to see but the seconds.
                Log($"the watchdog skipped a pass: {ex.Message}");
            }

            var elapsed = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            try { await Task.Delay(Math.Max(intervalMs, elapsed * 2), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// -80 dB. Below that level nobody hears a difference, and it gives the exponential
    /// curve a floor to work against instead of heading for minus infinity.
    /// </summary>
    private const float MinGain = 0.0001f;

    /// <summary>
    /// Sets the volume with a smooth ramp. Unlike in the browser there is no timer
    /// throttling here, so an ordinary await loop suffices.
    ///
    /// Interpolates in dB and not in amplitude, for the same reason as <c>gainAt</c> in
    /// media-tap.js: ISimpleAudioVolume takes amplitude, but the ear hears logarithmically.
    /// Straight in amplitude puts almost the whole perceived change in the ramp's first
    /// moment - which is most audible on the way up, where the music seems to switch on and
    /// then merely creep the last bit. This stayed behind after the web layer changed curve,
    /// so the same fade sounded different depending on whether the music played in a tab or
    /// in an app.
    /// </summary>
    public async Task FadeAsync(uint processId, float target, int fadeMs, CancellationToken ct = default)
    {
        target = Math.Clamp(target, 0f, 1f);
        const int stepMs = 16;
        int steps = Math.Max(1, fadeMs / stepMs);

        var start = GetVolume(processId);
        if (start is null) return;

        float a = Math.Max(start.Value, MinGain);
        float b = Math.Max(target, MinGain);

        for (int i = 1; i <= steps; i++)
        {
            if (ct.IsCancellationRequested) return;
            float p = (float)i / steps;
            float eased = p * p * (3 - 2 * p);   // smoothstep, the same curve as in the web layer

            // If the target is silence, the last step must be true silence, not -80 dB.
            float v = (i == steps && target <= MinGain) ? 0f : a * MathF.Pow(b / a, eased);
            SetVolume(processId, v);
            if (i < steps) await Task.Delay(stepMs, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <paramref name="duckFactor"/> is a PROPORTION of what is playing, not a level to
    /// lower to. 0.15 means "duck to 15 % of the process's current volume".
    ///
    /// Was an absolute floor until 2026-08-14, long after the web layer changed shape
    /// 2026-08-12 - so the same number over the protocol meant two different things
    /// depending on whether the music played in a tab or in an app. Against a turned-down
    /// desktop player the floor also gave exactly the silent no-op the web layer had: with
    /// Spotify at 10 % and the floor at 15 % we returned without action, and a duck that
    /// never took place was reported as successful. The quieter the music already was, the
    /// more certainly the duck failed to happen.
    ///
    /// As a factor the shape carries its own protection: it is never above 1, so the duck
    /// cannot go upwards and no comparison is needed to keep that promise.
    /// </summary>
    public async Task DuckAsync(uint processId, float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        // Already ours: the baseline is measured and the ramp done. With a floor a second
        // duck was harmless - the same number, the same level - but a proportion is computed
        // on what is playing, so it would have multiplied by itself and shrunk the music one
        // more step per message. The web layer has the same guard in `if (s.duckedByUs)`.
        if (_volumeBeforeDuck.ContainsKey(processId)) return;

        var current = GetVolume(processId);
        if (current is null) return;

        // Still down from a run that died: the baseline is the one written down then, not
        // the 15 % the player came back at — measured on that, the duck would go to 15 % of
        // 15 %, and the restore would bring it back to the crash's level.
        var sessions = SessionIdentifiersFor(processId);
        var baseline = current.Value;
        if (TakeLeftOver(sessions, current.Value) is { } left)
        {
            baseline = left.Before;
            Log($"pid {processId}: still down from the last run — its volume before that was {baseline:P0}");
        }

        duckFactor = Math.Clamp(duckFactor, 0f, 1f);
        var target = baseline * duckFactor;

        _volumeBeforeDuck[processId] = baseline;
        _duckTarget[processId] = target;
        _held[processId] = (sessions, ProcessName(processId) ?? sessions.Select(NameFromIdentifier).FirstOrDefault(n => n is not null) ?? $"pid:{processId}", DateTimeOffset.Now);
        WriteJournal();

        await FadeAsync(processId, target, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A record from the last run for one of these sessions, if the level is still the one it
    /// left. Taken off the list either way once seen: a level that has moved is not ours.
    /// </summary>
    private DuckRecord? TakeLeftOver(IEnumerable<string> sessions, float now)
    {
        DuckRecord? found = null;
        foreach (var session in sessions)
        {
            if (!_leftOver.TryRemove(session, out var record)) continue;
            if (Recovery.Judge(record, now, DateTimeOffset.Now) == RecoveryVerdict.Restore) found ??= record;
        }
        return found;
    }

    private string[] SessionIdentifiersFor(uint processId)
    {
        var ids = new List<string>();
        foreach (var session in SessionsFor(processId))
        {
            var id = Safe(() => session.GetSessionIdentifier);
            if (Recovery.Usable(id)) ids.Add(id);
        }
        return [.. ids];
    }

    /// <summary>
    /// The journal, rewritten from the tables: every duck held now, and every one the last
    /// run left that has not been seen yet. Nothing standing deletes the file.
    /// </summary>
    private void WriteJournal()
    {
        if (_journal is null) return;
        lock (_writing)
        {
            var records = new List<DuckRecord>();
            foreach (var (pid, held) in _held)
            {
                if (!_volumeBeforeDuck.TryGetValue(pid, out var before) || !_duckTarget.TryGetValue(pid, out var target)) continue;
                records.AddRange(held.Sessions.Select(s => new DuckRecord(s, held.Process, before, target, held.At)));
            }
            var live = records.Select(r => r.Session).ToHashSet(StringComparer.Ordinal);
            records.AddRange(_leftOver.Values.Where(r => !live.Contains(r.Session)));
            _journal.Save(records);
        }
    }

    /// <summary>A duck we let go of, off the journal too.</summary>
    private void Forget(uint processId)
    {
        _volumeBeforeDuck.TryRemove(processId, out _);
        _duckTarget.TryRemove(processId, out _);
        _held.TryRemove(processId, out _);
        WriteJournal();
    }

    /// <summary>
    /// The ducks the last run left, against what plays now: put back what is still at our
    /// level, drop what a hand moved or what is too old, wait for the rest. Called by the
    /// watchdog on each pass while any are left; a session we hold down again in this run is
    /// the duck's business (<see cref="TakeLeftOver"/>), not this.
    /// </summary>
    private async Task RecoverAsync(IReadOnlyList<AudioSource> pass, CancellationToken ct)
    {
        var now = DateTimeOffset.Now;
        var changed = false;
        foreach (var record in _leftOver.Values.ToList())
        {
            var source = pass.FirstOrDefault(s => string.Equals(s.SessionIdentifier, record.Session, StringComparison.Ordinal));
            if (source is not null && _volumeBeforeDuck.ContainsKey(source.ProcessId)) continue;

            switch (Recovery.Judge(record, source?.Volume, now))
            {
                case RecoveryVerdict.Wait:
                    continue;
                case RecoveryVerdict.Drop:
                    if (!_leftOver.TryRemove(record.Session, out _)) continue;
                    changed = true;
                    Log(source is null
                        ? $"{record.Process}: left down by a run {Recovery.Keep.TotalDays:0} days ago and not seen since — forgotten"
                        : $"{record.Process}: left down by the last run, but now at {source.Volume:P0}, not {record.Target:P0} — somebody else's, left alone");
                    break;
                case RecoveryVerdict.Restore:
                    if (!_leftOver.TryRemove(record.Session, out _)) continue;
                    changed = true;
                    Log($"{record.Process}: left at {source!.Volume:P0} by the last run — back to {record.Before:P0}");
                    await FadeAsync(source.ProcessId, record.Before, RecoveryFadeMs, ct).ConfigureAwait(false);
                    break;
            }
        }
        if (changed) WriteJournal();
    }

    /// <summary>
    /// The hand moved the ducked level: the ratio between ducked and unducked stands, the
    /// baseline moves with it. Raising a source that sits at 9 % of its baseline to 18 %
    /// says the baseline should be twice as high - and that the next duck should compute its
    /// percentage on the new baseline.
    ///
    /// We never write anything back here. The level is the user's; the only thing that
    /// changes is what we believe it means.
    ///
    /// Both numbers are moved, otherwise the next reading scales on the same movement again
    /// - first in the re-duck loop, then once more in <see cref="RestoreAsync"/>.
    /// </summary>
    private float Rebase(uint processId, float before, float target, float now)
    {
        var rebased = Math.Min(1f, before * (now / target));
        _volumeBeforeDuck[processId] = rebased;
        _duckTarget[processId] = now;
        WriteJournal();
        return rebased;
    }

    /// <summary>The processes we hold down now, whoever asked.</summary>
    public IReadOnlyList<uint> DuckedProcesses => [.. _volumeBeforeDuck.Keys];

    /// <summary>
    /// A new level for a source we already hold down: the same baseline, a new proportion of
    /// it. The target moves first, so the re-duck loop and the restore read the new level as
    /// ours and not as a hand. Nothing happens to a source we are not holding.
    /// </summary>
    public Task RelevelAsync(uint processId, float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        if (!_volumeBeforeDuck.TryGetValue(processId, out var before)) return Task.CompletedTask;
        var target = before * Math.Clamp(duckFactor, 0f, 1f);
        _duckTarget[processId] = target;
        WriteJournal();
        return FadeAsync(processId, target, fadeMs, ct);
    }

    /// <summary>
    /// Restores only sources we ducked ourselves (rule 1A). If we have no saved volume for
    /// the process we do not touch it - then it was somebody else who lowered it.
    ///
    /// Where we go back to is decided at the reading, not by the number we measured at the
    /// duck: if the source is anywhere other than where we left it, someone has touched the
    /// slider, and then the baseline moves with the movement.
    /// </summary>
    public async Task RestoreAsync(uint processId, int fadeMs, CancellationToken ct = default)
    {
        if (!_volumeBeforeDuck.TryRemove(processId, out var before)) return;
        _duckTarget.TryRemove(processId, out var target);
        // Off the journal before the fade, with the tables. A crash inside the fade's 800 ms
        // leaves the music part of the way up; a record kept for it could not be used anyway,
        // since the level would no longer be the one it names.
        _held.TryRemove(processId, out _);
        WriteJournal();

        // If someone touched the slider while the turn was running, it is that movement that
        // says where we go back to, not the number we measured before. The app has no volume
        // events to listen to - only the re-duck loop looks, and it is over after a little
        // over a second - so this is the only place a raise in the middle of a long turn is
        // seen at all. Without the reading we fade back to a volume the user has just raised
        // away from.
        //
        // Staying at its OWN baseline, on the other hand, is not a hand. A player that
        // writes its old value back lands by definition far from `target`, and until
        // 2026-08-15 that was enough to be read as a movement: measured three times out of
        // three with `vibly-probe fight`, which wrote back 60 % while the duck sat at 9 % and
        // gave `back to 100 % instead` without anyone touching a slider. The ramp therefore
        // went towards a volume HIGHER than the music started at - the direction that makes
        // the fault audible instead of merely wrong.
        //
        // The re-duck loop already tells the two cases apart in exactly this way, but it
        // runs out while the player is still fighting. The same comparison here is therefore
        // not a duplicate; it is the same rule in the only place left once the loop is over.
        // If the hand happens to move to precisely `before` the rebase is skipped - and then
        // `before` is already the answer.
        var now = GetVolume(processId);
        if (now is not null && target > 0
            && Math.Abs(now.Value - target) > VolumeEpsilon
            && Math.Abs(now.Value - before) > VolumeEpsilon)
        {
            before = Math.Min(1f, before * (now.Value / target));
            Log($"pid {processId}: level moved during the turn — back to {before:P0} instead");
        }

        await FadeAsync(processId, before, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Ducks everything actually playing outside the browser and calls. Browsers are skipped on
    /// purpose: their tab audio is mixed into a shared session, so a duck here would have
    /// hit video calls too. They are controlled from inside the page by the extension. Call
    /// programs are skipped for the same reason, the other way round (<see cref="IsVoiceProcess"/>).
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> DuckPlayingAsync(
        float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        // Watchdog running and fresh: duck on what it has already measured. Otherwise it is
        // measured here and now, as before - slow, but better late than on the wrong process.
        var sources = Warmed ?? await ListWithPeakAsync(ct: ct).ConfigureAwait(false);

        var targets = sources.Where(s => s.IsDuckable).ToList();

        await Task.WhenAll(targets.Select(t => DuckAsync(t.ProcessId, duckFactor, fadeMs, ct)))
            .ConfigureAwait(false);

        return targets;
    }

    /// <summary>
    /// Did the duck hold? Some players write their own volume back as soon as anyone else
    /// touches it, and then the volume path is closed for that source.
    ///
    /// We put the value back a couple of times before giving up - a player that synchronises
    /// its state once must not cost us the fallback. The same cap as in the web layer: three
    /// attempts, after that the duck is not the way there.
    ///
    /// **Only the player's own value counts.** If the volume is anywhere other than where it
    /// was before we ducked, it was the user's hand. Missing that distinction would mean
    /// pulling the volume down again at the very moment someone tries to raise it.
    ///
    /// Since 2026-08-14 we do not release the source in that state, we rebase it: we stop
    /// defending the level, but keep the ratio between ducked and unducked and move the
    /// baseline to where the hand points. See <see cref="Rebase"/>. Rule 1 still holds - we
    /// never write over the hand - but "the user won" no longer means the duck is over for
    /// the rest of the turn.
    ///
    /// The semaphore is taken per round, not for the whole loop. The loop takes a little
    /// over a second, and holding it locked that long would have delayed a `restore` that
    /// comes in mid-way - i.e. the music back a second too late, which is precisely the
    /// fault the whole DOM sensor exists to avoid. Between rounds `restore` can therefore go
    /// first, and the source then falls out by itself: its volume-before-duck is gone.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> ReassertAsync(
        IReadOnlyList<AudioSource> ducked,
        SemaphoreSlim? gate = null, CancellationToken ct = default)
    {
        var lost = new List<AudioSource>();
        if (ducked.Count == 0) return lost;

        var attempts = new Dictionary<uint, int>();
        var fighting = ducked.ToList();

        while (fighting.Count > 0)
        {
            try { await Task.Delay(ReassertDelayMs, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return lost; }

            if (gate is not null) await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var still = new List<AudioSource>();
                foreach (var source in fighting)
                {
                    // No saved volume any more: someone got to restore the source first.
                    // Then there is no duck left to defend.
                    if (!_volumeBeforeDuck.TryGetValue(source.ProcessId, out var before)) continue;

                    // The level is per process since the duck became a proportion: two
                    // players at different volumes are ducked to different numbers from the
                    // same factor. A shared number here would have defended the wrong level
                    // on all but one.
                    if (!_duckTarget.TryGetValue(source.ProcessId, out var target)) continue;

                    var now = GetVolume(source.ProcessId);
                    if (now is null) continue;                        // the source vanished
                    if (now.Value <= target + VolumeEpsilon) continue; // the duck is holding

                    if (Math.Abs(now.Value - before) > VolumeEpsilon)
                    {
                        // The hand on the slider. We stop defending the level - it is theirs
                        // now - but the bookkeeping stays, rebased: the ratio between ducked
                        // and unducked is the same, the baseline moves with it. Until
                        // 2026-08-14 the source was released instead, and then there was no
                        // duck left for the rest of the turn and no way back to a baseline.
                        if (target <= 0)
                        {
                            // Ducked to silence: no proportion to preserve, nothing to work
                            // backwards from. Then the old rule applies - the source is not ours.
                            Forget(source.ProcessId);
                            Log($"{source.ProcessName}: the volume is at {now.Value:P0} — somebody else's hand, we let it go");
                            continue;
                        }

                        var rebased = Rebase(source.ProcessId, before, target, now.Value);
                        Log($"{source.ProcessName}: the volume is at {now.Value:P0} — somebody else's hand, the baseline moves to {rebased:P0}");
                        continue;
                    }

                    var attempt = attempts.GetValueOrDefault(source.ProcessId) + 1;
                    attempts[source.ProcessId] = attempt;

                    if (attempt > MaxReasserts)
                    {
                        // We no longer own it: it sits at its old volume and stays there. The
                        // bookkeeping goes, otherwise a later `restore` would fade it towards
                        // a value it already sits at.
                        Forget(source.ProcessId);
                        Log($"{source.ProcessName}: the duck does not bite after {MaxReasserts} attempts");
                        lost.Add(source);
                        continue;
                    }

                    SetVolume(source.ProcessId, target);
                    Log($"{source.ProcessName}: wrote its volume back (attempt {attempt}/{MaxReasserts})");
                    still.Add(source);
                }
                fighting = still;
            }
            finally
            {
                gate?.Release();
            }
        }

        return lost;
    }

    /// <summary>Takes back everything we ducked. Returns how many sources that was.</summary>
    public async Task<int> RestoreAllAsync(int fadeMs, CancellationToken ct = default)
    {
        var pids = _volumeBeforeDuck.Keys.ToList();
        await Task.WhenAll(pids.Select(pid => RestoreAsync(pid, fadeMs, ct))).ConfigureAwait(false);
        return pids.Count;
    }

    /// <summary>
    /// Test harness: holds a process at a given volume by rewriting the value in a tight
    /// loop. Imitates a player that restores its own volume as soon as anyone else touches
    /// it - the behaviour the whole fallback exists for.
    ///
    /// No player on the development machine does that spontaneously, and a fallback that has
    /// never fired is a fallback you know nothing about. This is the only way to see it all
    /// the way through without waiting for the right player to turn up.
    ///
    /// The sessions are looked up once and kept. The lookup costs a COM enumeration, and a
    /// loop that redid it for every write would have been slower than what it is meant to
    /// imitate - then the duck has time to see its own value still standing and the test
    /// proves nothing.
    /// </summary>
    public async Task<int> HoldVolumeAsync(uint processId, float volume, int seconds,
        CancellationToken ct = default)
    {
        var sessions = SessionsFor(processId).ToList();
        if (sessions.Count == 0) return 0;

        var until = Environment.TickCount64 + seconds * 1000L;
        var writes = 0;

        while (Environment.TickCount64 < until && !ct.IsCancellationRequested)
        {
            foreach (var session in sessions)
            {
                try
                {
                    if (Math.Abs(session.SimpleAudioVolume.Volume - volume) > 0.005f)
                    {
                        session.SimpleAudioVolume.Volume = volume;
                        writes++;
                    }
                }
                catch { /* the session vanished meanwhile */ }
            }

            try { await Task.Delay(50, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        return writes;
    }

    public float? GetVolume(uint processId)
    {
        foreach (var session in SessionsFor(processId))
        {
            try { return session.SimpleAudioVolume.Volume; }
            catch { /* the session vanished between lookup and read */ }
        }
        return null;
    }

    public void SetVolume(uint processId, float volume)
    {
        volume = Math.Clamp(volume, 0f, 1f);
        foreach (var session in SessionsFor(processId))
        {
            try { session.SimpleAudioVolume.Volume = volume; }
            catch (Exception ex) { Log($"could not set the volume for pid {processId}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// A process can have sessions on several output devices at once. We control all of
    /// them, otherwise the outcome depends on which device happens to be listed first.
    /// </summary>
    private IEnumerable<AudioSessionControl> SessionsFor(uint processId)
    {
        MMDeviceCollection devices;
        try { devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active); }
        catch { yield break; }

        foreach (var device in devices)
        {
            SessionCollection sessions;
            try
            {
                device.AudioSessionManager.RefreshSessions();
                sessions = device.AudioSessionManager.Sessions;
            }
            catch { continue; }

            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionControl session;
                uint pid;
                try
                {
                    session = sessions[i];
                    pid = session.GetProcessID;
                }
                catch { continue; }

                if (pid == processId) yield return session;
            }
        }
    }

    // Cached once on the suspicion that the lookup dominated the cost of a pass. The
    // measurement said nothing: 14.6 s against 14.7 s. The cost lies in the COM enumeration,
    // not here, so the cache was removed again.
    private static string? ProcessName(uint pid)
    {
        if (pid == 0) return null;
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch { return null; }
    }

    /// <summary>
    /// The session identifier looks roughly like this:
    ///   {0.0.0.00000000}.{guid}|\Device\HarddiskVolume3\...\Spotify.exe%b{guid}
    /// We pick out the file name without the extension. It is all we get when the process
    /// lookup is denied, which happens for Store apps.
    /// </summary>
    private static string? NameFromIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier)) return null;

        var end = identifier.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (end < 0) return null;

        var start = identifier.LastIndexOf('\\', end);
        if (start < 0) start = -1;

        var name = identifier[(start + 1)..end];
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string Safe(Func<string> f)
    {
        try { return f(); } catch { return "?"; }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[vibly/audio] {message}");

    public void Dispose() => _enumerator.Dispose();
}
