using System.Collections.Concurrent;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Viblyy.Audio;

/// <summary>
/// What a player says it is playing, for the window: the title, the artist, and the cover as
/// the bytes of an image when the player gives one. Shown and forgotten; nothing writes it down.
/// </summary>
public sealed record PlayingTrack(string Title, string Artist, byte[]? Cover);

/// <summary>
/// One SMTC session - what Windows shows in the media popup by the volume key.
///
/// SMTC and WASAPI see the same player from two directions and share no identity.
/// WASAPI gives a process ID; SMTC gives <c>SourceAppUserModelId</c>, which for a
/// desktop app is usually the exe name and for a Store app a package family name.
///
/// Measured 2026-07-31: for Spotify's desktop app the name suffices - `Spotify.exe`
/// without the extension is exactly WASAPI's process name. Measured 2026-08-01: for the
/// same app from the Microsoft Store it does not suffice at all. There it is called
/// `Spotify` in WASAPI and `SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify` in SMTC,
/// without a single character in common. The bridge is the package family, which can be
/// read out of the WASAPI session's path - see <see cref="AudioSource.PackageFamily"/>.
/// </summary>
public sealed record MediaSession
{
    public required string AppId { get; init; }
    public required string Status { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }

    /// <summary>Can it be paused, and can it be played? The fallback is worthless without.</summary>
    public required bool CanPause { get; init; }
    public required bool CanPlay { get; init; }

    /// <summary>The session Windows itself considers the current one.</summary>
    public required bool IsCurrent { get; init; }

    /// <summary>
    /// The guess at which process it is: AppId without .exe, the way the WASAPI side
    /// names its sources. A guess, not fact - which is why it is printed beside the
    /// AppId instead of replacing it.
    /// </summary>
    public string ProcessGuess => GuessProcess(AppId);

    internal static string GuessProcess(string appId) =>
        appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appId[..^4] : appId;

    /// <summary>
    /// Does the session belong to a browser? Then we do not touch it: it is controlled
    /// from inside the page by the extension, and two layers on the same player is what
    /// the exclusion exists for.
    ///
    /// The process name does not suffice. A web app installed from Chrome gets an AppId
    /// that, measured in full 2026-08-15, reads <c>Chrome._crx_pjibgdaldikeohf.UserData.Profile1</c>
    /// - Spotify, installed in `Profile 1`. No `.exe`, no process name, and therefore
    /// invisible to the simple comparison.
    ///
    /// Two things in that string are not what they look like. The profile is part of it, so
    /// the AppId differs between profiles for the same app. And `pjibgdaldikeohf` is not
    /// the extension's id: the folder is called `_crx_pjibgclleladliembfgfagdaldikeohf`, and
    /// Chrome shortens each part in the middle - five characters from the start, ten from
    /// the end - to keep the AppUserModelId under the Windows length limit. Looking up a
    /// specific web app by comparing the id is therefore impossible, and that is worth
    /// knowing before anyone tries.
    ///
    /// `_crx_` catches the measured form, but `Chrome.` would have sufficed on its own -
    /// the branches overlap here. The difference lives in the plain tab: it gives the AppId
    /// exactly `Chrome`, without a dot, and is caught only by the process name (measured
    /// 2026-08-13). `_crx_` therefore carries no measured case of its own; it stays for the
    /// form `Chromium._crx_...` and its relatives, which nobody has measured.
    /// </summary>
    public bool IsBrowserHosted => IsBrowserHostedId(AppId);

    /// <summary>
    /// Is this the session belonging to a given audio source?
    ///
    /// Two paths, for the two kinds of app that exist. A desktop installation is called the
    /// same thing in both layers except for <c>.exe</c>. A Store app shares nothing at all -
    /// there the package family is the only bridge, and SMTC writes it before the
    /// exclamation mark in its AppId.
    /// </summary>
    internal static bool MatchesSource(string appId, string processName, string? packageFamily) =>
        string.Equals(GuessProcess(appId), processName, StringComparison.OrdinalIgnoreCase)
        || (packageFamily is not null
            && appId.StartsWith(packageFamily + "!", StringComparison.OrdinalIgnoreCase));

    public bool MatchesSource(AudioSource source) =>
        MatchesSource(AppId, source.ProcessName, source.PackageFamily);

    /// <summary>
    /// Does the session belong to a call program (<see cref="AudioSessionController.IsVoiceProcess"/>)?
    /// Pause mode must not pause a call any more than the volume may turn it down. Installed
    /// programs often carry an AppId of their installer's making (Squirrel's
    /// <c>com.squirrel.Discord.Discord</c>, the new Teams' <c>MSTeams_…!MSTeams</c>), so every
    /// part of it is tried, not only the exe.
    /// </summary>
    public static bool IsVoiceId(string appId) =>
        AudioSessionController.IsVoiceProcess(GuessProcess(appId))
        || appId.Split('.', '!', '_').Any(part =>
            AudioSessionController.IsVoiceProcess(part) || part.Equals("MSTeams", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Is this a browser's session, and that browser's? For the one case a browser is asked
    /// what it plays (<see cref="MediaControls.TrackAsync"/>): a plain tab's AppId is the
    /// browser's own (<c>Chrome</c>, <c>MSEdge</c>), a web app installed from it starts with
    /// it and a dot. Firefox's is a hash of its install path, and matches nothing here.
    /// </summary>
    public static bool IsBrowserSessionOf(string appId, string processName) =>
        processName.Length > 0
        && IsBrowserHostedId(appId)
        && (string.Equals(GuessProcess(appId), processName, StringComparison.OrdinalIgnoreCase)
            || appId.StartsWith(processName + ".", StringComparison.OrdinalIgnoreCase));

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
/// Step 3: pause mode on the desktop. Blunter than volume, but it never fails - a
/// player that writes its own volume value back can still be paused.
/// </summary>
public sealed class MediaControls
{
    /// <summary>
    /// What *we* paused, per AppId. Rule 2 in a table: `resume` never starts anything that
    /// stood still when we arrived. Does not survive a restart, exactly like the
    /// volume-before-duck - after a restart we own nobody else's pause.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _pausedByUs = new();

    /// <summary>Enumerates everything Windows knows about. For `vibly-probe smtc`.</summary>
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
                var appId = session.SourceAppUserModelId ?? "(unknown)";
                var info = session.GetPlaybackInfo();

                // The metadata is the only part that needs a call across the process
                // boundary and the only one that tends to fail. A session without a title
                // is still a session we can pause.
                string title = "", artist = "";
                try
                {
                    var props = await session.TryGetMediaPropertiesAsync().AsTask(ct).ConfigureAwait(false);
                    title = props?.Title ?? "";
                    artist = props?.Artist ?? "";
                }
                catch (Exception ex)
                {
                    Log($"{appId}: could not read the metadata: {ex.Message}");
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
                Log($"skipped a session: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Pauses what is actually playing. Browsers are skipped for the same reason as in the
    /// audio layer: their media sessions belong to tabs, and tabs are controlled from
    /// inside the page by the extension.
    ///
    /// Asking SMTC about the state is better than measuring peak: `PlaybackStatus` is the
    /// player's own answer, not a guess from the waveform, and it costs nothing.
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

                if (MediaSession.IsBrowserHostedId(appId) || MediaSession.IsVoiceId(appId)) continue;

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
                    Log($"{appId}: the pause was rejected by the player");
                }
            }
            catch (Exception ex)
            {
                Log($"could not pause a session: {ex.Message}");
            }
        }

        return paused;
    }

    /// <summary>
    /// Pauses a single player, identified by WASAPI's process name.
    ///
    /// The fallback for when the duck does not bite. A player that writes its own volume
    /// back cannot be lowered, but it can be paused - that is the whole reason SMTC sits
    /// below volume in the fallback chain, blunter but never failing.
    ///
    /// The link between the layers is either the process name or the package family - see
    /// <see cref="MatchesSource(string, string, string?)"/>. If neither matches, the source
    /// gets no fallback at all; better that than pausing the wrong player.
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
                    // The same bookkeeping as PauseAsync: ResumeAsync takes it back, and
                    // only it. The fallback must not become a pause nobody cleans up.
                    _pausedByUs[appId] = 0;
                    return true;
                }

                Log($"{appId}: the pause was rejected by the player");
            }
            catch (Exception ex)
            {
                Log($"could not pause {source.ProcessName}: {ex.Message}");
            }
        }

        return false;
    }

    /// <summary>
    /// Takes back what we paused ourselves, and only that.
    ///
    /// If you started the music by hand in the meantime the session is already running and
    /// `IsPlayEnabled` is false - then we do not touch it. That is rule 1 without us having
    /// to write any logic of its own for it: the user always wins.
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
                Log($"could not resume a session: {ex.Message}");
            }
        }

        // Cleared whatever the outcome. A player that has been closed, or that the user has
        // already started, must not linger as a debt we try to pay forever.
        _pausedByUs.Clear();
        return resumed;
    }

    /// <summary>A cover larger than this is not a cover; nothing that size is read into memory.</summary>
    private const ulong LargestCover = 8 * 1024 * 1024;

    /// <summary>
    /// What the player behind an audio source says it is playing. Null when SMTC knows no
    /// such session, or the session names no title. A browser's session is left alone for
    /// every program, as everywhere else, and read only when the source asked about is that
    /// browser: the window names a browser nobody has linked (TrayApp, 2026-10-13), and
    /// Windows knows the title where it cannot know the site.
    /// </summary>
    public static async Task<PlayingTrack?> TrackAsync(AudioSource source, CancellationToken ct = default)
    {
        var manager = await ManagerAsync(ct).ConfigureAwait(false);
        if (manager is null) return null;

        foreach (var session in Sessions(manager))
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "";
                if (source.IsBrowser)
                {
                    if (!MediaSession.IsBrowserSessionOf(appId, source.ProcessName)) continue;
                }
                else
                {
                    if (MediaSession.IsBrowserHostedId(appId)) continue;
                    if (!MediaSession.MatchesSource(appId, source.ProcessName, source.PackageFamily)) continue;
                }

                var props = await session.TryGetMediaPropertiesAsync().AsTask(ct).ConfigureAwait(false);
                var title = props?.Title ?? "";
                if (props is null || title.Trim().Length == 0) return null;
                var cover = await CoverAsync(props.Thumbnail, ct).ConfigureAwait(false);
                return new PlayingTrack(title, props.Artist ?? "", cover);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log($"could not read what is playing: {ex.Message}");
            }
        }
        return null;
    }

    private static async Task<byte[]?> CoverAsync(IRandomAccessStreamReference? thumbnail, CancellationToken ct)
    {
        if (thumbnail is null) return null;
        try
        {
            using var stream = await thumbnail.OpenReadAsync().AsTask(ct).ConfigureAwait(false);
            if (stream.Size == 0 || stream.Size > LargestCover) return null;
            var size = (uint)stream.Size;
            using var reader = new DataReader(stream);
            await reader.LoadAsync(size).AsTask(ct).ConfigureAwait(false);
            var bytes = new byte[size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A title without its picture is still a title.
            Log($"could not read the cover: {ex.Message}");
            return null;
        }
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
            // Rule 4: never crash. No SMTC is a valid state - then only the volume path
            // exists, and that works as before.
            Log($"could not reach SMTC: {ex.Message}");
            return null;
        }
    }

    private static IReadOnlyList<GlobalSystemMediaTransportControlsSession> Sessions(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        try { return manager.GetSessions().ToList(); }
        catch (Exception ex)
        {
            Log($"could not enumerate sessions: {ex.Message}");
            return Array.Empty<GlobalSystemMediaTransportControlsSession>();
        }
    }

    private static T? Safe<T>(Func<T?> f)
    {
        try { return f(); } catch { return default; }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[vibly/smtc] {message}");
}
