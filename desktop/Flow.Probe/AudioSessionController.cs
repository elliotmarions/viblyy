using System.Collections.Concurrent;
using System.Diagnostics;
using NAudio.CoreAudioApi;
// AudioSessionState bor i Interfaces-namnrymden, inte i CoreAudioApi.
using NAudio.CoreAudioApi.Interfaces;

namespace Flow.Probe;

/// <summary>
/// En ljudkälla på maskinen — en process som har en session på någon utenhet.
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

    /// <summary>Sessionens eget namn. Ofta tomt, men Store-appar sätter det ibland.</summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Innehåller normalt hela sökvägen till exe:n. Enda sättet att identifiera en
    /// process vars namn vi inte får läsa — vilket gäller Store-appar i AppContainer.
    /// </summary>
    public required string SessionIdentifier { get; init; }

    public required string State { get; init; }
    public required bool IsSystemSounds { get; init; }

    /// <summary>Kunde processnamnet inte slås upp? Då är namnet härlett, inte läst.</summary>
    public required bool NameResolved { get; init; }

    /// <summary>
    /// Webbläsare mixar allt fliksljud i en gemensam session, så att dämpa dem här
    /// hade träffat videomöten och allt annat i webbläsaren. De styrs i stället
    /// inifrån sidan av extensionen. Vi listar dem men rör dem inte.
    /// </summary>
    public required bool IsBrowser { get; init; }

    /// <summary>Spelar den faktiskt ljud just nu, inte bara "har en öppen session"?</summary>
    public bool IsPlaying => Active && !Muted && !IsSystemSounds && Peak > SilenceThreshold;

    public const float SilenceThreshold = 0.0005f;

    public string Key => $"{ProcessId}:{DeviceName}";
}

public sealed class AudioSessionController : IDisposable
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "librewolf",
    };

    private readonly MMDeviceEnumerator _enumerator = new();

    // Volymen innan VI dämpade, per källa. Nyckeln överlever inte omstart, och det
    // är avsiktligt — vid omstart ska vi inte tro oss äga någon annans dämpning.
    //
    // Concurrent sedan steg 4: LinkServer betjänar flera sensorer, var och en på sin
    // egen task, och de rör alla den här tabellen.
    private readonly ConcurrentDictionary<uint, float> _volumeBeforeDuck = new();

    /// <summary>
    /// Går igenom alla aktiva utenheter, inte bara standardenheten. Musik kan spelas
    /// på ett headset medan systemljudet ligger på högtalarna.
    /// </summary>
    public IReadOnlyList<AudioSource> List(DeviceState deviceStates = DeviceState.Active)
    {
        var result = new List<AudioSource>();

        MMDeviceCollection devices;
        try
        {
            devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, deviceStates);
        }
        catch (Exception ex)
        {
            // Regel 4: aldrig krascha. Ingen ljudenhet är ett giltigt tillstånd.
            Log($"kunde inte räkna upp ljudenheter: {ex.Message}");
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

                        // Tidigare hoppade vi över sessioner vars processnamn inte gick
                        // att slå upp. Det gömde undan Store-appar i AppContainer, alltså
                        // exakt de fall man behöver se. Nu härleds namnet i stället ur
                        // sessionens identifierare, som innehåller sökvägen till exe:n.
                        var resolved = ProcessName(pid);
                        var name = resolved ?? NameFromIdentifier(identifier) ?? $"pid:{pid}";

                        result.Add(new AudioSource
                        {
                            ProcessId = pid,
                            ProcessName = name,
                            DeviceName = device.FriendlyName,
                            Volume = session.SimpleAudioVolume.Volume,
                            Muted = session.SimpleAudioVolume.Mute,
                            Peak = session.AudioMeterInformation.MasterPeakValue,
                            Active = session.State == AudioSessionState.AudioSessionStateActive,
                            DisplayName = Safe(() => session.DisplayName),
                            SessionIdentifier = identifier,
                            State = session.State.ToString().Replace("AudioSessionState", ""),
                            IsSystemSounds = Safe(() => session.IsSystemSoundsSession.ToString()) == "True",
                            NameResolved = resolved is not null,
                            IsBrowser = BrowserProcesses.Contains(name),
                        });
                    }
                    catch (Exception ex)
                    {
                        Log($"hoppade över en session: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"kunde inte läsa enheten {Safe(() => device.FriendlyName)}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Ett enda peak-värde säger ingenting — vågformen passerar noll hela tiden.
    /// Vi samplar under ett kort fönster och tar högsta värdet per källa.
    /// Det här är svaret på regel 2: spelade inget, starta ingenting.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> ListWithPeakAsync(
        int windowMs = 300, int samples = 6, CancellationToken ct = default)
    {
        var peaks = new Dictionary<string, float>();
        IReadOnlyList<AudioSource> last = Array.Empty<AudioSource>();

        for (int i = 0; i < samples; i++)
        {
            last = List();
            foreach (var s in last)
                peaks[s.Key] = Math.Max(peaks.GetValueOrDefault(s.Key), s.Peak);

            if (i < samples - 1)
                await Task.Delay(windowMs / samples, ct).ConfigureAwait(false);
        }

        return last.Select(s => s with { Peak = peaks.GetValueOrDefault(s.Key, s.Peak) }).ToList();
    }

    /// <summary>
    /// Sätter volymen med mjuk ramp. Till skillnad från i webbläsaren finns ingen
    /// timer-strypning här, så en vanlig await-loop räcker.
    /// </summary>
    public async Task FadeAsync(uint processId, float target, int fadeMs, CancellationToken ct = default)
    {
        target = Math.Clamp(target, 0f, 1f);
        const int stepMs = 16;
        int steps = Math.Max(1, fadeMs / stepMs);

        var start = GetVolume(processId);
        if (start is null) return;

        for (int i = 1; i <= steps; i++)
        {
            if (ct.IsCancellationRequested) return;
            float p = (float)i / steps;
            float eased = p * p * (3 - 2 * p);   // smoothstep, samma kurva som i webblagret
            SetVolume(processId, start.Value + (target - start.Value) * eased);
            if (i < steps) await Task.Delay(stepMs, ct).ConfigureAwait(false);
        }
    }

    public async Task DuckAsync(uint processId, float targetVolume, int fadeMs, CancellationToken ct = default)
    {
        var current = GetVolume(processId);
        if (current is null) return;
        if (current.Value <= targetVolume) return;   // dämpa aldrig uppåt

        _volumeBeforeDuck.TryAdd(processId, current.Value);

        await FadeAsync(processId, targetVolume, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Återställer bara källor vi själva dämpat (regel 1A). Har vi ingen sparad
    /// volym för processen rör vi den inte — då var det någon annan som sänkte.
    /// </summary>
    public async Task RestoreAsync(uint processId, int fadeMs, CancellationToken ct = default)
    {
        if (!_volumeBeforeDuck.TryRemove(processId, out var before)) return;

        await FadeAsync(processId, before, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Dämpar allt som faktiskt spelar utanför webbläsaren. Webbläsare hoppas över med
    /// flit: deras fliksljud mixas i en gemensam session, så en dämpning här hade
    /// träffat videomöten också. De styrs inifrån sidan av tillägget.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> DuckPlayingAsync(
        float targetVolume, int fadeMs, CancellationToken ct = default)
    {
        var sources = await ListWithPeakAsync(ct: ct).ConfigureAwait(false);
        var targets = sources.Where(s => s.IsPlaying && !s.IsBrowser).ToList();

        await Task.WhenAll(targets.Select(t => DuckAsync(t.ProcessId, targetVolume, fadeMs, ct)))
            .ConfigureAwait(false);

        return targets;
    }

    /// <summary>Tar tillbaka allt vi dämpat. Returnerar hur många källor det gällde.</summary>
    public async Task<int> RestoreAllAsync(int fadeMs, CancellationToken ct = default)
    {
        var pids = _volumeBeforeDuck.Keys.ToList();
        await Task.WhenAll(pids.Select(pid => RestoreAsync(pid, fadeMs, ct))).ConfigureAwait(false);
        return pids.Count;
    }

    public float? GetVolume(uint processId)
    {
        foreach (var session in SessionsFor(processId))
        {
            try { return session.SimpleAudioVolume.Volume; }
            catch { /* sessionen försvann mellan uppslag och läsning */ }
        }
        return null;
    }

    public void SetVolume(uint processId, float volume)
    {
        volume = Math.Clamp(volume, 0f, 1f);
        foreach (var session in SessionsFor(processId))
        {
            try { session.SimpleAudioVolume.Volume = volume; }
            catch (Exception ex) { Log($"kunde inte sätta volym för pid {processId}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// En process kan ha sessioner på flera utenheter samtidigt. Vi styr alla, annars
    /// blir resultatet beroende av vilken enhet som råkar listas först.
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

    private static string? ProcessName(uint pid)
    {
        if (pid == 0) return null;
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch { return null; }
    }

    /// <summary>
    /// Sessionens identifierare ser ut ungefär så här:
    ///   {0.0.0.00000000}.{guid}|\Device\HarddiskVolume3\...\Spotify.exe%b{guid}
    /// Vi plockar ut filnamnet utan ändelse. Det är det enda vi får när
    /// processuppslaget nekas, vilket händer för Store-appar.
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

    private static void Log(string message) => Console.Error.WriteLine($"[flow/audio] {message}");

    public void Dispose() => _enumerator.Dispose();
}
