using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Viblyy;

/// <summary>
/// A signed-in account as the app keeps it. The refresh token is what keeps the person
/// signed in; the access token lives an hour and is only used for the few calls that act on
/// the account (sign out, delete). <see cref="Verified"/> is the last time Supabase said the
/// account still exists — what the offline allowance is counted from.
/// </summary>
public sealed record AccountSession(
    string UserId,
    string Email,
    string AccessToken,
    DateTimeOffset AccessExpires,
    string RefreshToken,
    DateTimeOffset Verified);

/// <summary>
/// Where the account and a sign-in in progress are kept: two small files next to the log,
/// each encrypted with DPAPI for this Windows user. Another account on the PC, or a copy of
/// the file on another PC, reads nothing.
///
/// <list type="bullet">
/// <item><c>account.dat</c> — the <see cref="AccountSession"/>. Gone at sign-out.</item>
/// <item><c>signin.dat</c> — the PKCE verifier of the sign-in the browser is doing now. Written
/// when "Sign in via browser" is pressed, gone once the code has been exchanged.</item>
/// <item><c>signin-code.txt</c> — the code a second start was handed by the browser, for the
/// running app to pick up (<see cref="SignInLink"/>). Plain, because it is worthless without
/// the verifier, and it lives seconds.</item>
/// </list>
/// </summary>
public sealed class AccountStore(string folder)
{
    public const string SessionFile = "account.dat", VerifierFile = "signin.dat", CodeFile = "signin-code.txt";

    // Mixed into DPAPI, so a blob made by another program for this user is not read as ours.
    private static readonly byte[] Entropy = "Viblyy account v1"u8.ToArray();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Folder { get; } = folder;

    public static AccountStore Default() => new(Packaged.DataFolder);

    /// <summary>Null when there is none, or it cannot be read — which is the same as signed out.</summary>
    public AccountSession? LoadSession()
    {
        var text = ReadProtected(SessionFile);
        if (text is null) return null;
        try { return JsonSerializer.Deserialize<AccountSession>(text, Json); }
        catch (JsonException) { return null; }
    }

    public void SaveSession(AccountSession session) => WriteProtected(SessionFile, JsonSerializer.Serialize(session, Json));

    public void DeleteSession() => Delete(SessionFile);

    public void SaveVerifier(string verifier) => WriteProtected(VerifierFile, verifier);

    public string? LoadVerifier() => ReadProtected(VerifierFile);

    public void DeleteVerifier() => Delete(VerifierFile);

    /// <summary>A second start's code, left for the running app. The last one wins.</summary>
    public void LeaveCode(string code)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, CodeFile), code);
    }

    /// <summary>The code a second start left, taken so it is used once.</summary>
    public string? TakeCode()
    {
        var path = Path.Combine(Folder, CodeFile);
        try
        {
            if (!File.Exists(path)) return null;
            var code = File.ReadAllText(path);
            File.Delete(path);
            return SignInLink.CodeFrom(code);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private string? ReadProtected(string name)
    {
        var path = Path.Combine(Folder, name);
        try
        {
            if (!File.Exists(path)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    // Written beside and moved over, so a crash mid-write leaves the old file rather than half
    // of a new one: a refresh token that rotated is only in the new file, and losing it would
    // sign the person out.
    private void WriteProtected(string name, string text)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        var temp = path + ".new";
        File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Entropy, DataProtectionScope.CurrentUser));
        File.Move(temp, path, overwrite: true);
    }

    private void Delete(string name)
    {
        try { File.Delete(Path.Combine(Folder, name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
