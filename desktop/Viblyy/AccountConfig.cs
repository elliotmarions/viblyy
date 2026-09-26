namespace Viblyy;

/// <summary>
/// Where the account lives: the Supabase project that signs people in, the page on
/// viblyy.com that the browser opens, and the Worker route that deletes an account. The plan
/// and the steps to set the project up are in docs/accounts.md.
///
/// The URL and the anon key are public by design — Supabase's own apps ship them, and the
/// project's row-level rules are what protect anything behind them. The service-role key is
/// the secret one, and it never leaves the Worker.
///
/// Until the project exists these hold placeholders, and the app runs as it did before
/// accounts: <see cref="IsConfigured"/> is false and nothing asks anyone to sign in. That
/// keeps a build from this repository usable on the day the code lands, before the project
/// is made, and it is the one switch that turns the requirement on.
/// </summary>
public static class AccountConfig
{
    /// <summary>The Supabase project, <c>https://&lt;ref&gt;.supabase.co</c>.</summary>
    public const string SupabaseUrl = "https://REPLACE_WITH_PROJECT_REF.supabase.co";

    /// <summary>The project's anon (publishable) key, sent as <c>apikey</c> on every call.</summary>
    public const string AnonKey = "REPLACE_WITH_ANON_KEY";

    /// <summary>The page the browser opens: the sign-in buttons, and the way back to the app.</summary>
    public const string SignInPage = "https://viblyy.com/signin";

    /// <summary>The Worker route that deletes the signed-in account (worker/index.js).</summary>
    public const string DeleteEndpoint = "https://viblyy.com/api/account/delete";

    /// <summary>
    /// Whether the account is required. Also off by <c>VIBLYY_ACCOUNT=off</c>, for the Store
    /// screenshots and for trying a change without a network, like <c>VIBLYY_SETUP</c>.
    /// </summary>
    public static bool IsConfigured =>
        !SupabaseUrl.Contains("REPLACE_", StringComparison.Ordinal)
        && !AnonKey.Contains("REPLACE_", StringComparison.Ordinal)
        && !string.Equals(Environment.GetEnvironmentVariable("VIBLYY_ACCOUNT"), "off", StringComparison.OrdinalIgnoreCase);
}
