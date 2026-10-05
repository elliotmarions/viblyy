using System.Text.Json;

namespace Viblyy;

/// <summary>A version on viblyy.com, and the page it is downloaded from.</summary>
public sealed record Release(Version Version, string Url);

/// <summary>
/// Whether a newer Viblyy is out, for the Mac app, which is a download and never updates
/// itself; the Windows app comes from the Microsoft Store, which updates it. Only told, never
/// installed: the person downloads it from the page, as they did the first time.
///
/// The question is one GET of a small file on viblyy.com (<see cref="MacFeed"/>), with no
/// cookie, no id and no version in it, once at the start and once a day while the app runs.
/// What viblyy.com learns is what any page view gives it: an address, at a time. It can be
/// turned off in Settings (<see cref="Prefs.ReadCheckUpdates"/>).
///
/// The handler is a parameter so the tests can answer in the server's place.
/// </summary>
public sealed class Updates(Version current, string feedUrl, Action<string> log, HttpMessageHandler? handler = null)
{
    /// <summary>The Mac app's file: <c>site/mac/latest.json</c> in the repository.</summary>
    public const string MacFeed = "https://viblyy.com/mac/latest.json";

    /// <summary>Where a release may send the person: nowhere but Viblyy's own site.</summary>
    public const string Site = "https://viblyy.com/";

    public static readonly TimeSpan Every = TimeSpan.FromHours(24);

    private readonly HttpClient _http = new(handler ?? new HttpClientHandler(), disposeHandler: handler is null)
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    /// <summary>A newer version than this one, once a check has found it.</summary>
    public Release? Available { get; private set; }

    /// <summary>Raised when <see cref="Available"/> changes, on the checking thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// Asks once. A network that is down or a file that cannot be read changes nothing and is
    /// only logged: the next day asks again, and a failed check must never say "up to date".
    /// </summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        string json;
        try
        {
            json = await _http.GetStringAsync(feedUrl, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log($"[viblyy/updates] could not ask: {e.Message}");
            return;
        }

        if (Parse(json) is not { } release)
        {
            log("[viblyy/updates] the file on viblyy.com could not be read");
            return;
        }
        var newer = release.Version > current ? release : null;
        if (newer == Available) return;
        Available = newer;
        log(newer is null ? $"[viblyy/updates] {current} is the latest" : $"[viblyy/updates] {newer.Version} is out");
        Changed?.Invoke();
    }

    /// <summary>At once, then every <see cref="Every"/>, while <see cref="Prefs.ReadCheckUpdates"/> says to.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (Prefs.ReadCheckUpdates()) await CheckAsync(ct).ConfigureAwait(false);
                await Task.Delay(Every, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// The file: <c>{"version":"1.2.3","url":"https://viblyy.com/mac"}</c>. Null for anything
    /// else, and for a link off Viblyy's own site: a file that was tampered with must not be
    /// able to send the person somewhere else to download from.
    /// </summary>
    public static Release? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Signal.Text(root, "version") is not { } text || Signal.Text(root, "url") is not { } url) return null;
            if (text.Split('.').Length != 3 || !Version.TryParse(text, out var version)) return null;
            if (!url.StartsWith(Site, StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out _)) return null;
            return new Release(version, url);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A version as the app shows it: three parts, as the file writes it.</summary>
    public static string Show(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
}
