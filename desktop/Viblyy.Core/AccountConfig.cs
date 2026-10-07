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
/// With a placeholder for the id the app runs as it did before accounts:
/// <see cref="IsConfigured"/> is false and nothing asks anyone to sign in. That kept a build
/// from this repository usable while there was no WorkOS environment to sign in to, and it is
/// the one switch that turns the requirement on. It has been on since 2026-10-08.
/// </summary>
public static class AccountConfig
{
    /// <summary>
    /// The WorkOS environment's client id, <c>client_…</c>: Production's, since 2026-10-08. It is
    /// the one the Worker answers for (<c>WORKOS_CLIENT_ID</c> in wrangler.jsonc), and the two
    /// move together: the Worker deletes an account only for a token issued to its own client,
    /// so with another id here "Delete account" answers 401. 1.0.2 and 1.0.1 shipped a
    /// placeholder, <c>client_REPLACE_WITH_PRODUCTION</c>, and so without the account; 1.0.3 on
    /// Windows and 0.1.0 on the Mac are the first that require it. Staging's id is
    /// <c>client_01M3ETRZ5M1PR4WAGBWYY4V70J</c>, and nothing answers it now (docs/accounts.md,
    /// "Where Production stands").
    /// </summary>
    public const string ClientId = "client_01M3ETRZS60VN8GG1BEEK8FWK1";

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
    /// Whether the account is required: the client id above, and nothing else. Until 2026-10-06
    /// <c>VIBLYY_ACCOUNT=off</c> turned it off too, for the Store screenshots. Found in the
    /// security review before the launch: every build is a release build, so the switch was in
    /// the one people install, and one environment variable took the gate away. Nothing a
    /// person can set on their own machine may answer this; a screenshot is taken signed in.
    /// </summary>
    public static bool IsConfigured => !ClientId.Contains("REPLACE_", StringComparison.Ordinal);
}
