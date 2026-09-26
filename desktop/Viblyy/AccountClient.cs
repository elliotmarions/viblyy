using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy;

/// <summary>What a call to the account's server came to.</summary>
public enum AccountReply
{
    /// <summary>Done.</summary>
    Ok,
    /// <summary>The server answered no: the code or the refresh token is spent, or the account is gone. Signed out.</summary>
    Refused,
    /// <summary>No answer, or a broken one: offline, a timeout, a 5xx. Nothing is known, so nothing changes.</summary>
    Unreachable,
}

/// <summary>A reply, the session it brought (when it brings one), and the server's words when it refused.</summary>
public sealed record AccountResult(AccountReply Reply, AccountSession? Session = null, string? Message = null)
{
    public static AccountResult Unreachable(string message) => new(AccountReply.Unreachable, null, message);
}

/// <summary>
/// The four calls the app makes about an account: Supabase's token endpoint twice (a code
/// for a session, a refresh token for a fresh one), its logout, and the Worker's delete.
/// Nothing else is ever sent. No call carries anything about the music or Claude — the
/// account knows who you are, never what Viblyy did (docs/accounts.md, "What the account knows").
///
/// The handler is a parameter so the tests can answer in the server's place.
/// </summary>
public sealed class AccountClient(HttpMessageHandler? handler = null)
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler(), disposeHandler: handler is null)
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    /// <summary>The browser's code and this app's verifier, for a first session.</summary>
    public Task<AccountResult> ExchangeAsync(string code, string verifier, DateTimeOffset now, CancellationToken ct = default) =>
        TokenAsync("pkce", new JsonObject { ["auth_code"] = code, ["code_verifier"] = verifier }, now, ct);

    /// <summary>
    /// A fresh session for the refresh token. Supabase rotates it: the old one is spent the
    /// moment this answers, so the caller has to keep the new one before anything else.
    /// </summary>
    public Task<AccountResult> RefreshAsync(string refreshToken, DateTimeOffset now, CancellationToken ct = default) =>
        TokenAsync("refresh_token", new JsonObject { ["refresh_token"] = refreshToken }, now, ct);

    /// <summary>Ends this session on the server, so the refresh token on disk is worthless even if it was copied.</summary>
    public async Task<AccountReply> SignOutAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = Request(HttpMethod.Post, $"{AccountConfig.SupabaseUrl}/auth/v1/logout?scope=local", accessToken);
        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>Deletes the account for good, through the Worker, which holds the key that may.</summary>
    public async Task<AccountReply> DeleteAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = Request(HttpMethod.Post, AccountConfig.DeleteEndpoint, accessToken);
        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    private async Task<AccountReply> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return AccountReply.Ok;
            return IsRefusal(response.StatusCode) ? AccountReply.Refused : AccountReply.Unreachable;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return AccountReply.Unreachable; }
    }

    private async Task<AccountResult> TokenAsync(string grant, JsonObject body, DateTimeOffset now, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, $"{AccountConfig.SupabaseUrl}/auth/v1/token?grant_type={grant}", bearer: null);
        request.Content = JsonContent.Create(body);
        try
        {
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return ParseSession(text, now) is { } session
                    ? new AccountResult(AccountReply.Ok, session)
                    : AccountResult.Unreachable("the server's answer could not be read");
            return IsRefusal(response.StatusCode)
                ? new AccountResult(AccountReply.Refused, null, ErrorText(text))
                : AccountResult.Unreachable($"the server answered {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return AccountResult.Unreachable(e.Message);
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? bearer)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("apikey", AccountConfig.AnonKey);
        // Only a person's own token goes in Authorization. The token endpoint needs the apikey
        // alone, and leaving the key out of Authorization works with Supabase's legacy anon key
        // and its newer publishable key alike.
        if (bearer is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        return request;
    }

    // A 4xx is the server's answer about this token; 408 and 429 are about the moment, not
    // the token, and a 5xx is the server's own trouble. Only the first signs anyone out.
    private static bool IsRefusal(HttpStatusCode status) =>
        (int)status is >= 400 and < 500 && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);

    /// <summary>Supabase's session JSON, as its token endpoint answers it. Null when a field the app needs is missing.</summary>
    public static AccountSession? ParseSession(string json, DateTimeOffset now)
    {
        try
        {
            var o = JsonNode.Parse(json)?.AsObject();
            var access = o?["access_token"]?.GetValue<string>();
            var refresh = o?["refresh_token"]?.GetValue<string>();
            var user = o?["user"]?.AsObject();
            var id = user?["id"]?.GetValue<string>();
            if (access is null || refresh is null || id is null) return null;
            var email = user?["email"]?.GetValue<string>() ?? "";
            var expiresIn = o?["expires_in"]?.GetValue<int>() ?? 3600;
            return new AccountSession(id, email, access, now.AddSeconds(expiresIn), refresh, now);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>The server's own sentence for a refusal, whichever of its two error shapes it used.</summary>
    public static string ErrorText(string json)
    {
        try
        {
            var o = JsonNode.Parse(json)?.AsObject();
            return o?["msg"]?.GetValue<string>() ?? o?["error_description"]?.GetValue<string>()
                ?? o?["error"]?.GetValue<string>() ?? "refused";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return "refused"; }
    }
}
