using System.Net;
using System.Net.Http.Json;
using System.Text;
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
/// The four calls the app makes about an account: AuthKit's authenticate endpoint twice (a
/// code for a session, a refresh token for a fresh one), its logout, and the Worker's delete.
/// Nothing else is ever sent. No call carries anything about the music or Claude — the
/// account knows who you are, never what Viblyy did (docs/accounts.md, "What the account knows").
///
/// The app is a public client: it sends its client id and never a secret. PKCE's verifier
/// stands in for the secret at the first exchange, and AuthKit takes a refresh token with the
/// client id alone — the same calls WorkOS's own browser client makes (authkit-js).
///
/// The handler is a parameter so the tests can answer in the server's place.
/// </summary>
public sealed class AccountClient(HttpMessageHandler? handler = null)
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler(), disposeHandler: handler is null)
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static string Authenticate => $"{AccountConfig.Api}/user_management/authenticate";

    /// <summary>The browser's code and this app's verifier, for a first session.</summary>
    public Task<AccountResult> ExchangeAsync(string code, string verifier, DateTimeOffset now, CancellationToken ct = default) =>
        AuthenticateAsync(new JsonObject
        {
            ["client_id"] = AccountConfig.ClientId,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
        }, now, ct);

    /// <summary>
    /// A fresh session for the refresh token. AuthKit rotates it: the old one is spent the
    /// moment this answers, so the caller has to keep the new one before anything else.
    /// </summary>
    public Task<AccountResult> RefreshAsync(string refreshToken, DateTimeOffset now, CancellationToken ct = default) =>
        AuthenticateAsync(new JsonObject
        {
            ["client_id"] = AccountConfig.ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }, now, ct);

    /// <summary>
    /// Ends this session on the server, so the refresh token on disk is worthless even if it
    /// was copied. AuthKit's logout takes the session's id, which is in the access token.
    /// </summary>
    public async Task<AccountReply> SignOutAsync(string accessToken, CancellationToken ct = default)
    {
        if (Claim(accessToken, "sid") is not { } session) return AccountReply.Refused;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{AccountConfig.Api}/user_management/sessions/logout?session_id={Uri.EscapeDataString(session)}");
        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>Deletes the account for good, through the Worker, which holds the key that may.</summary>
    public async Task<AccountReply> DeleteAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AccountConfig.DeleteEndpoint);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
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

    private async Task<AccountResult> AuthenticateAsync(JsonObject body, DateTimeOffset now, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Authenticate) { Content = JsonContent.Create(body) };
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

    // A 4xx is the server's answer about this token; 408 and 429 are about the moment, not
    // the token, and a 5xx is the server's own trouble. Only the first signs anyone out.
    // The same split authkit-js makes (RETRYABLE_REFRESH_STATUS_CODES).
    private static bool IsRefusal(HttpStatusCode status) =>
        (int)status is >= 400 and < 500 && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);

    /// <summary>
    /// AuthKit's authentication answer. Null when a field the app needs is missing. The access
    /// token's lifetime is its own <c>exp</c>; AuthKit's answer carries no <c>expires_in</c>.
    /// </summary>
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
            var expires = long.TryParse(Claim(access, "exp"), out var exp)
                ? DateTimeOffset.FromUnixTimeSeconds(exp)
                : now.AddMinutes(5);
            return new AccountSession(id, email, access, expires, refresh, now);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>
    /// One claim of a JWT, read without checking its signature: the app only reads its own
    /// token's expiry and session id, and the server checks the signature on every use.
    /// </summary>
    public static string? Claim(string jwt, string name)
    {
        var parts = jwt.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var claims = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)))?.AsObject();
            return claims?[name] is JsonValue v ? v.ToString() : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>The server's own sentence for a refusal.</summary>
    public static string ErrorText(string json)
    {
        try
        {
            var o = JsonNode.Parse(json)?.AsObject();
            return o?["error_description"]?.GetValue<string>() ?? o?["message"]?.GetValue<string>()
                ?? o?["error"]?.GetValue<string>() ?? "refused";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return "refused"; }
    }
}
