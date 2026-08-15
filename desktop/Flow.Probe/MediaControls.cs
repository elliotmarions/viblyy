using System.Collections.Concurrent;
using Windows.Media.Control;

namespace Flow.Probe;

/// <summary>
/// En SMTC-session — det Windows visar i mediapopupen vid volymknappen.
///
/// SMTC och WASAPI ser samma spelare från två håll och delar ingen identitet.
/// WASAPI ger process-ID; SMTC ger <c>SourceAppUserModelId</c>, som för en
/// skrivbordsapp brukar vara exe-namnet och för en Store-app ett paketfamiljenamn.
///
/// Uppmätt 2026-07-31: för Spotifys skrivbordsapp räcker namnet — `Spotify.exe` utan
/// ändelse är precis WASAPI:s processnamn. Uppmätt 2026-08-01: för samma app från
/// Microsoft Store räcker det inte alls. Där heter den `Spotify` i WASAPI och
/// `SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify` i SMTC, utan ett gemensamt tecken.
/// Bryggan är paketfamiljen, som går att läsa ur WASAPI-sessionens sökväg — se
/// <see cref="AudioSource.PackageFamily"/>.
/// </summary>
public sealed record MediaSession
{
    public required string AppId { get; init; }
    public required string Status { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }

    /// <summary>Går den att pausa respektive spela? Fallbacken är värdelös utan.</summary>
    public required bool CanPause { get; init; }
    public required bool CanPlay { get; init; }

    /// <summary>Den session Windows självt anser vara den aktuella.</summary>
    public required bool IsCurrent { get; init; }

    /// <summary>
    /// Gissningen på vilken process det är: AppId utan .exe, som WASAPI-sidan
    /// namnger sina källor. Gissning, inte fakta — därför skrivs den ut bredvid
    /// AppId i stället för att ersätta det.
    /// </summary>
    public string ProcessGuess => GuessProcess(AppId);

    internal static string GuessProcess(string appId) =>
        appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appId[..^4] : appId;

    /// <summary>
    /// Tillhör sessionen en webbläsare? Då rör vi den inte: den styrs inifrån sidan
    /// av tillägget, och två lager på samma spelare är det uteslutningen finns för.
    ///
    /// Processnamnet räcker inte. En webbapp installerad från Chrome får ett AppId
    /// som helt uppmätt 2026-08-15 lyder <c>Chrome._crx_pjibgdaldikeohf.UserData.Profile1</c>
    /// — Spotify, installerad i `Profile 1`. Ingen `.exe`, inget processnamn, och
    /// därmed osynlig för den enkla jämförelsen.
    ///
    /// Två saker i den strängen är inte vad de ser ut att vara. Profilen står med, så
    /// AppId:t skiljer sig mellan profiler för samma app. Och `pjibgdaldikeohf` är inte
    /// tilläggets id: mappen heter `_crx_pjibgclleladliembfgfagdaldikeohf`, och Chrome
    /// kortar varje led i mitten — fem tecken från början, tio från slutet — för att
    /// hålla AppUserModelId under Windows längdgräns. Att slå upp en utpekad webbapp
    /// genom att jämföra id:t går alltså inte, och det är värt att veta innan någon
    /// försöker.
    ///
    /// `_crx_` fäller den mätta formen, men `Chrome.` hade räckt ensam — grenarna
    /// överlappar här. Skillnaden lever i den plain fliken: den ger AppId exakt
    /// `Chrome`, utan punkt, och fångas bara av processnamnet (uppmätt 2026-08-13).
    /// `_crx_` bär alltså inget mätt fall för sig själv; den står kvar för formen
    /// `Chromium._crx_…` och sina släktingar, som ingen mätt.
    /// </summary>
    public bool IsBrowserHosted => IsBrowserHostedId(AppId);

    /// <summary>
    /// Är det här sessionen som hör till en viss ljudkälla?
    ///
    /// Två vägar, för de två sorters app som finns. En skrivbordsinstallation heter
    /// samma sak i båda lagren så när som på <c>.exe</c>. En Store-app delar ingenting
    /// alls — där är paketfamiljen enda bryggan, och SMTC skriver den före
    /// utropstecknet i sitt AppId.
    /// </summary>
    internal static bool MatchesSource(string appId, string processName, string? packageFamily) =>
        string.Equals(GuessProcess(appId), processName, StringComparison.OrdinalIgnoreCase)
        || (packageFamily is not null
            && appId.StartsWith(packageFamily + "!", StringComparison.OrdinalIgnoreCase));

    internal bool MatchesSource(AudioSource source) =>
        MatchesSource(AppId, source.ProcessName, source.PackageFamily);

    internal static bool IsBrowserHostedId(string appId)
    {
        var guess = GuessProcess(appId);
        return AudioSessionController.IsBrowserProcess(guess)
            || appId.Contains("_crx_", StringComparison.OrdinalIgnoreCase)
            || appId.StartsWith("Chrome.", StringComparison.OrdinalIgnoreCase)
            || appId.StartsWith("MSEdge.", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Steg 3: pausläget på desktop. Trubbigare än volym, men det sviker aldrig — en
/// spelare som skriver tillbaka sitt eget volymvärde kan ändå pausas.
/// </summary>
public sealed class MediaControls
{
    /// <summary>
    /// Vad *vi* pausade, per AppId. Regel 2 i en tabell: `resume` startar aldrig
    /// något som stod stilla när vi kom. Överlever inte omstart, precis som
    /// volymen-innan-dämpning — vid omstart äger vi ingen annans paus.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _pausedByUs = new();

    /// <summary>Räknar upp allt Windows känner till. För `flow-probe smtc`.</summary>
    public async Task<IReadOnlyList<MediaSession>> ListAsync(CancellationToken ct = default)
    {
        var result = new List<MediaSession>();

        var manager = await ManagerAsync(ct).ConfigureAwait(false);
        if (manager is null) return result;

        var current = Safe(() => manager.GetCurrentSession()?.SourceAppUserModelId) ?? "";

        foreach (var session in Sessions(manager))
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "(okänt)";
                var info = session.GetPlaybackInfo();

                // Metadatan är den enda delen som kräver ett anrop över processgränsen
                // och den enda som brukar svika. En session utan titel är fortfarande
                // en session vi kan pausa.
                string title = "", artist = "";
                try
                {
                    var props = await session.TryGetMediaPropertiesAsync().AsTask(ct).ConfigureAwait(false);
                    title = props?.Title ?? "";
                    artist = props?.Artist ?? "";
                }
                catch (Exception ex)
                {
                    Log($"{appId}: metadata gick inte att läsa: {ex.Message}");
                }

                result.Add(new MediaSession
                {
                    AppId = appId,
                    Status = info.PlaybackStatus.ToString(),
                    Title = title,
                    Artist = artist,
                    CanPause = info.Controls.IsPauseEnabled,
                    CanPlay = info.Controls.IsPlayEnabled,
                    IsCurrent = appId == current,
                });
            }
            catch (Exception ex)
            {
                Log($"hoppade över en session: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Pausar det som faktiskt spelar. Webbläsare hoppas över av samma skäl som i
    /// ljudlagret: deras mediasessioner tillhör flikar, och flikar styrs inifrån
    /// sidan av tillägget.
    ///
    /// Att fråga SMTC om läget är bättre än att mäta peak: `PlaybackStatus` är
    /// spelarens eget svar, inte en gissning ur vågformen, och den kostar inget.
    /// </summary>
    public async Task<IReadOnlyList<string>> PauseAsync(CancellationToken ct = default)
    {
        var paused = new List<string>();

        var manager = await ManagerAsync(ct).ConfigureAwait(false);
        if (manager is null) return paused;

        foreach (var session in Sessions(manager))
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "";
                if (appId.Length == 0) continue;

                if (MediaSession.IsBrowserHostedId(appId)) continue;

                var info = session.GetPlaybackInfo();
                if (info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                if (!info.Controls.IsPauseEnabled) continue;

                if (await session.TryPauseAsync().AsTask(ct).ConfigureAwait(false))
                {
                    _pausedByUs[appId] = 0;
                    paused.Add(appId);
                }
                else
                {
                    Log($"{appId}: pausen avvisades av spelaren");
                }
            }
            catch (Exception ex)
            {
                Log($"kunde inte pausa en session: {ex.Message}");
            }
        }

        return paused;
    }

    /// <summary>
    /// Pausar en enskild spelare, utpekad med WASAPI:s processnamn.
    ///
    /// Fallbacken när dämpningen inte biter. En spelare som skriver tillbaka sin egen
    /// volym går inte att sänka, men den går att pausa — det är hela skälet till att
    /// SMTC ligger under volymen i fallback-kedjan, trubbigare men aldrig sviktande.
    ///
    /// Kopplingen mellan lagren är antingen processnamnet eller paketfamiljen — se
    /// <see cref="MatchesSource(string, string, string?)"/>. Träffar ingen av dem får
    /// källan ingen fallback alls; hellre det än att pausa fel spelare.
    /// </summary>
    public async Task<bool> PauseSourceAsync(AudioSource source, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(source.ProcessName)) return false;

        var manager = await ManagerAsync(ct).ConfigureAwait(false);
        if (manager is null) return false;

        foreach (var session in Sessions(manager))
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "";
                if (appId.Length == 0) continue;
                if (MediaSession.IsBrowserHostedId(appId)) continue;
                if (!MediaSession.MatchesSource(appId, source.ProcessName, source.PackageFamily)) continue;

                var info = session.GetPlaybackInfo();
                if (info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    continue;
                if (!info.Controls.IsPauseEnabled) continue;

                if (await session.TryPauseAsync().AsTask(ct).ConfigureAwait(false))
                {
                    // Samma bokföring som PauseAsync: ResumeAsync tar tillbaka den, och
                    // bara den. Fallbacken får inte bli en paus ingen städar undan.
                    _pausedByUs[appId] = 0;
                    return true;
                }

                Log($"{appId}: pausen avvisades av spelaren");
            }
            catch (Exception ex)
            {
                Log($"kunde inte pausa {source.ProcessName}: {ex.Message}");
            }
        }

        return false;
    }

    /// <summary>
    /// Tar tillbaka det vi själva pausade, och bara det.
    ///
    /// Har du startat musiken för hand under tiden är sessionen redan igång och
    /// `IsPlayEnabled` falsk — då rör vi den inte. Det är regel 1 utan att vi behöver
    /// skriva någon egen logik för den: användaren vinner alltid.
    /// </summary>
    public async Task<IReadOnlyList<string>> ResumeAsync(CancellationToken ct = default)
    {
        var resumed = new List<string>();
        if (_pausedByUs.IsEmpty) return resumed;

        var manager = await ManagerAsync(ct).ConfigureAwait(false);
        if (manager is null) return resumed;

        foreach (var session in Sessions(manager))
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "";
                if (!_pausedByUs.ContainsKey(appId)) continue;

                var info = session.GetPlaybackInfo();
                if (info.Controls.IsPlayEnabled &&
                    await session.TryPlayAsync().AsTask(ct).ConfigureAwait(false))
                {
                    resumed.Add(appId);
                }
            }
            catch (Exception ex)
            {
                Log($"kunde inte återuppta en session: {ex.Message}");
            }
        }

        // Rensas oavsett utfall. En spelare som stängts eller som användaren redan
        // startat ska inte ligga kvar som en skuld vi försöker betala i all evighet.
        _pausedByUs.Clear();
        return resumed;
    }

    private static async Task<GlobalSystemMediaTransportControlsSessionManager?> ManagerAsync(CancellationToken ct)
    {
        try
        {
            return await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Regel 4: aldrig krascha. Ingen SMTC är ett giltigt tillstånd — då finns
            // bara volymvägen, och den fungerar som förut.
            Log($"kunde inte nå SMTC: {ex.Message}");
            return null;
        }
    }

    private static IReadOnlyList<GlobalSystemMediaTransportControlsSession> Sessions(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        try { return manager.GetSessions().ToList(); }
        catch (Exception ex)
        {
            Log($"kunde inte räkna upp sessioner: {ex.Message}");
            return Array.Empty<GlobalSystemMediaTransportControlsSession>();
        }
    }

    private static T? Safe<T>(Func<T?> f)
    {
        try { return f(); } catch { return default; }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[flow/smtc] {message}");
}
