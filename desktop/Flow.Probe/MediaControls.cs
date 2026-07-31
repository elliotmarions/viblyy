using Windows.Media.Control;

namespace Flow.Probe;

/// <summary>
/// En SMTC-session — det Windows visar i mediapopupen vid volymknappen.
///
/// SMTC och WASAPI ser samma spelare från två håll och delar ingen identitet.
/// WASAPI ger process-ID; SMTC ger <c>SourceAppUserModelId</c>, som för en
/// skrivbordsapp brukar vara exe-namnet och för en Store-app ett paketfamiljenamn.
/// Att para ihop dem är hela svårigheten i steg 3, och det här kommandot finns för
/// att kunna se hur de faktiskt ser ut innan något byggs mot dem.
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
    public string ProcessGuess =>
        AppId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? AppId[..^4] : AppId;
}

public static class MediaControls
{
    /// <summary>
    /// Räknar upp allt Windows känner till. Regel 4 gäller här som överallt: saknas
    /// SMTC, eller vägrar en enskild session svara, blir det en tom lista eller en
    /// session mindre — aldrig ett kastat undantag upp i anroparen.
    /// </summary>
    public static async Task<IReadOnlyList<MediaSession>> ListAsync(CancellationToken ct = default)
    {
        var result = new List<MediaSession>();

        GlobalSystemMediaTransportControlsSessionManager manager;
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log($"kunde inte nå SMTC: {ex.Message}");
            return result;
        }

        var current = Safe(() => manager.GetCurrentSession()?.SourceAppUserModelId) ?? "";

        foreach (var session in manager.GetSessions())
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

    private static T? Safe<T>(Func<T?> f)
    {
        try { return f(); } catch { return default; }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[flow/smtc] {message}");
}
