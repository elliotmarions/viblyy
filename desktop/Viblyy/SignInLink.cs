using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Viblyy;

/// <summary>
/// The two halves of a sign-in that starts in the app and finishes in the browser: the
/// secret the app keeps (the PKCE verifier) and the code the browser hands back.
///
/// PKCE (RFC 7636) is what makes a code in a URL safe to pass around. The app sends only
/// the SHA-256 of its secret to the browser; Supabase gives the code back only to someone
/// who shows the secret itself. A code that is copied, logged or read by another program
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

    /// <summary>The page the browser opens, carrying the challenge and nothing else.</summary>
    public static string PageUrl(string challenge) =>
        $"{AccountConfig.SignInPage}?challenge={Uri.EscapeDataString(challenge)}";

    /// <summary>
    /// The code from what the web page handed over: the whole link, <c>viblyy://signin?code=…</c>,
    /// or the code alone, as its "Copy code" button puts it on the clipboard. Supabase's codes
    /// are UUIDs; anything else is refused rather than sent, so a clipboard holding some
    /// unrelated text is never posted to the token endpoint.
    /// </summary>
    public static string? CodeFrom(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase))
        {
            var query = text.IndexOf('?');
            if (query < 0) return null;
            foreach (var pair in text[(query + 1)..].Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && pair[..eq] == "code") return Valid(Uri.UnescapeDataString(pair[(eq + 1)..]));
            }
            return null;
        }
        return Valid(text);
    }

    /// <summary>The link among a start's arguments, as Windows passes it to a protocol activation.</summary>
    public static string? Find(IEnumerable<string> args) =>
        args.FirstOrDefault(a => a.TrimStart('"').StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase))?.Trim('"');

    private static string? Valid(string code) => Code().IsMatch(code) ? code : null;

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^[A-Za-z0-9-]{8,128}$")]
    private static partial Regex Code();
}
