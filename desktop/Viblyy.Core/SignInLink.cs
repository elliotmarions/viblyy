using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Viblyy;

/// <summary>
/// The two halves of a sign-in that starts in the app and finishes in the browser: the
/// secret the app keeps (the PKCE verifier) and the code the browser hands back.
///
/// PKCE (RFC 7636) is what makes a code in a URL safe to pass around. The app sends only
/// the SHA-256 of its secret to the browser; WorkOS gives a session for the code only to
/// someone who shows the secret itself. A code that is copied, logged or read by another program
/// on the machine is useless on its own — the secret never left this app.
/// </summary>
public static partial class SignInLink
{
    /// <summary>The scheme the web page opens, declared in the package and, unpackaged, in HKCU (<see cref="Protocol"/>).</summary>
    public const string Scheme = "viblyy";

    /// <summary>32 random bytes, base64url: 43 characters, the RFC's recommended length.</summary>
    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The S256 challenge: base64url of the verifier's SHA-256.</summary>
    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));

    /// <summary>
    /// The <c>state</c> of the sign-in a verifier began: what the link has to bring back to be
    /// taken for this app's own. It is a hash of the verifier under a label of its own, so
    /// there is nothing more to keep, and it tells nobody the verifier or its challenge.
    /// </summary>
    public static string State(string verifier) =>
        Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("viblyy state " + verifier)));

    /// <summary>
    /// AuthKit's sign-in, which the browser opens: its own page with Google, Microsoft and a
    /// code by email, carrying the challenge. It sends the browser back to
    /// <see cref="AccountConfig.RedirectUri"/> with the code, and with the state as it was sent.
    /// </summary>
    public static string AuthorizeUrl(string challenge, string state) =>
        $"{AccountConfig.Api}/user_management/authorize"
        + $"?client_id={Uri.EscapeDataString(AccountConfig.ClientId)}"
        + $"&redirect_uri={Uri.EscapeDataString(AccountConfig.RedirectUri)}"
        + "&response_type=code&provider=authkit"
        + $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256"
        + $"&state={Uri.EscapeDataString(state)}";

    /// <summary>
    /// The code from what the web page handed over: the whole link, <c>viblyy://signin?code=…</c>,
    /// or the code alone, as its "Copy code" button puts it on the clipboard. WorkOS's codes are
    /// one word of letters and digits; anything else is refused rather than sent, so a clipboard
    /// holding some unrelated text is never posted to the token endpoint.
    /// </summary>
    public static string? CodeFrom(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase))
            return InLink(text, "code") is { } code ? Valid(code) : null;
        return Valid(text);
    }

    /// <summary>
    /// The code from a link that opened the app, and only from one that carries the state of
    /// the sign-in this app began (<paramref name="verifier"/>, null when none is under way).
    ///
    /// Any web page can open <c>viblyy://signin?code=…</c>. PKCE keeps such a link from signing
    /// anyone in, but until 2026-10-13 its code was still sent, refused, and the refusal ended
    /// the sign-in the person was in the middle of and brought the window up (security review,
    /// 2026-10-06). A link without the state is now nothing at all. A pasted code needs none:
    /// pasting is the person's own doing, in the app.
    /// </summary>
    public static string? CodeFromLink(string? link, string? verifier)
    {
        if (verifier is null || link is null || InLink(link.Trim(), "state") is not { } state) return null;
        var same = CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(state), System.Text.Encoding.UTF8.GetBytes(State(verifier)));
        return same ? CodeFrom(link) : null;
    }

    /// <summary>One value from the link's query, or null: not our link, no query, or no such name.</summary>
    private static string? InLink(string link, string name)
    {
        if (!link.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase)) return null;
        var query = link.IndexOf('?');
        if (query < 0) return null;
        foreach (var pair in link[(query + 1)..].Split('&'))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0 && pair[..eq] == name) return Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }

    /// <summary>The link among a start's arguments, as Windows passes it to a protocol activation.</summary>
    public static string? Find(IEnumerable<string> args) =>
        args.FirstOrDefault(a => a.TrimStart('"').StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase))?.Trim('"');

    private static string? Valid(string code) => Code().IsMatch(code) ? code : null;

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^[A-Za-z0-9_-]{8,256}$")]
    private static partial Regex Code();
}
