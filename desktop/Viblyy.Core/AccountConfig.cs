namespace Viblyy;

/// <summary>
/// Where the account lives: WorkOS AuthKit, which signs people in, the page on viblyy.com that
/// AuthKit sends the browser back to, and the Worker route that deletes an account. The plan
/// and the steps to set it up are in docs/accounts.md.
///
/// The client id is public by design: AuthKit's own browser and desktop clients ship it, and
/// what protects a sign-in is the PKCE secret that never leaves the app. The API key is the
/// secret one, and it never leaves the Worker.
///
/// Until the WorkOS environment exists the id is a placeholder, and the app runs as it did
/// before accounts: <see cref="IsConfigured"/> is false and nothing asks anyone to sign in.
/// That keeps a build from this repository usable on the day the code lands, and it is the
/// one switch that turns the requirement on.
/// </summary>
public static class AccountConfig
{
    /// <summary>
    /// The WorkOS environment's client id, <c>client_…</c>. A placeholder for 1.0.2 (2026-09-28):
    /// Production does not exist yet, so the Store build ships with the account off, as 1.0.1 did.
    /// To try the sign-in end to end, put back Staging's id, <c>client_01M3ETRZ5M1PR4WAGBWYY4V70J</c>
    /// (2026-09-27); a release that requires the account ships Production's (docs/accounts.md, step 1).
    /// </summary>
    public const string ClientId = "client_01M3ETRZ5M1PR4WAGBWYY4V70J";

    /// <summary>WorkOS's API, where AuthKit's authorize and authenticate endpoints are.</summary>
    public const string Api = "https://api.workos.com";

    /// <summary>
    /// Where AuthKit sends the browser once the person has signed in: the page that shows
    /// "Open Viblyy Desktop" and hands the code back through <c>viblyy://</c>. It has to be on
    /// the environment's list of redirect URIs.
    /// </summary>
    public const string RedirectUri = "https://viblyy.com/signin";

    /// <summary>The Worker route that deletes the signed-in account (worker/index.js).</summary>
    public const string DeleteEndpoint = "https://viblyy.com/api/account/delete";

    /// <summary>
    /// Whether the account is required. Also off by <c>VIBLYY_ACCOUNT=off</c>, for the Store
    /// screenshots and for trying a change without a network, like <c>VIBLYY_SETUP</c>.
    /// </summary>
    public static bool IsConfigured =>
        !ClientId.Contains("REPLACE_", StringComparison.Ordinal)
        && !string.Equals(Environment.GetEnvironmentVariable("VIBLYY_ACCOUNT"), "off", StringComparison.OrdinalIgnoreCase);
}
