namespace Viblyy;

/// <summary>Where the person stands with their account, which decides what the window shows and whether the music moves.</summary>
public enum AccountStatus
{
    /// <summary>No WorkOS environment set up (<see cref="AccountConfig.IsConfigured"/>): Viblyy runs as it did before accounts.</summary>
    NotRequired,
    /// <summary>No account on this PC. The window asks for one, and the music is not moved.</summary>
    SignedOut,
    /// <summary>Signed in, and the account was confirmed within the offline allowance.</summary>
    SignedIn,
    /// <summary>Signed in, but Viblyy has not reached the server for longer than the allowance.</summary>
    NeedsCheck,
}

/// <summary>
/// The account, as the tray holds it: signing in through the browser, keeping the session
/// fresh, signing out and deleting. The steps and the reasons for them are in
/// docs/accounts.md.
///
/// Everything here runs on the tray's thread — its awaits come back to it — except
/// <see cref="MayDuck"/>, which the host reads from its own and is kept in a volatile field
/// for that.
/// </summary>
public sealed class Account
{
    /// <summary>
    /// How long Viblyy keeps working without reaching the server. Long enough that a laptop
    /// on a trip never notices; short enough that a deleted or blocked account stops. A
    /// network that is merely down never signs anyone out — only the server saying no does.
    /// </summary>
    public static readonly TimeSpan OfflineAllowance = TimeSpan.FromDays(30);

    /// <summary>How often a running app confirms the account. Each confirmation also rotates the refresh token.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(12);

    private readonly AccountStore _store;
    private readonly AccountClient _client;
    private readonly Action<string> _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly bool _required;
    private volatile bool _mayDuck;

    public Account(AccountStore store, AccountClient client, Action<string> log, Func<DateTimeOffset>? now = null, bool? required = null)
    {
        _store = store;
        _client = client;
        _log = log;
        _now = now ?? (() => DateTimeOffset.Now);
        _required = required ?? AccountConfig.IsConfigured;
        Session = _required ? store.LoadSession() : null;
        Settle();
    }

    public AccountSession? Session { get; private set; }

    public AccountStatus Status { get; private set; }

    /// <summary>Whether the music may move: signed in, or no account required. Read from the host's thread.</summary>
    public bool MayDuck => _mayDuck;

    /// <summary>Between "Sign in via browser" and the code coming back.</summary>
    public bool Waiting { get; private set; }

    /// <summary>A call is on its way; the window's buttons wait for it.</summary>
    public bool Busy { get; private set; }

    /// <summary>What went wrong last, in a sentence for the window. Cleared by the next attempt.</summary>
    public string? Problem { get; private set; }

    /// <summary>Raised on the tray's thread whenever anything above changed.</summary>
    public event Action? Changed;

    /// <summary>The status for a session at a moment: the one rule, kept apart so it is tested without a server.</summary>
    public static AccountStatus StatusOf(AccountSession? session, DateTimeOffset now, bool required) =>
        !required ? AccountStatus.NotRequired
        : session is null ? AccountStatus.SignedOut
        : now - session.Verified > OfflineAllowance ? AccountStatus.NeedsCheck
        : AccountStatus.SignedIn;

    /// <summary>
    /// Opens the sign-in page in the browser. The verifier is kept on disk rather than in
    /// memory, so a code that comes back after the app was restarted still finds it.
    /// </summary>
    public void BeginSignIn(Action<string> openUrl)
    {
        var verifier = SignInLink.NewVerifier();
        _store.SaveVerifier(verifier);
        Waiting = true;
        Problem = null;
        _log("[viblyy/account] sign-in opened in the browser");
        openUrl(SignInLink.AuthorizeUrl(SignInLink.Challenge(verifier), SignInLink.State(verifier)));
        Settle();
    }

    /// <summary>
    /// The link the browser opened the running app with. One that does not carry this
    /// sign-in's state changes nothing here and sends nothing (<see cref="SignInLink.CodeFromLink"/>).
    /// </summary>
    public Task FinishSignInFromLinkAsync(string link)
    {
        if (SignInLink.CodeFromLink(link, _store.LoadVerifier()) is { } code) return FinishSignInAsync(code);
        _log("[viblyy/account] a sign-in link without this sign-in's state was left alone");
        return Task.CompletedTask;
    }

    /// <summary>A code left by a second start (<see cref="AccountStore.LeaveCode"/>), if there is one.</summary>
    public Task PickUpCodeAsync() => _store.TakeCode() is { } code ? FinishSignInAsync(code) : Task.CompletedTask;

    /// <summary>The code from the browser — by the link, or pasted — exchanged for a session.</summary>
    public async Task FinishSignInAsync(string code)
    {
        if (Busy) return;
        var verifier = _store.LoadVerifier();
        if (verifier is null)
        {
            Problem = "This sign-in was started somewhere else. Press Sign in via browser to start again.";
            Settle();
            return;
        }
        Busy = true;
        Problem = null;
        Settle();
        var result = await _client.ExchangeAsync(code, verifier, _now());
        Busy = false;
        switch (result.Reply)
        {
            case AccountReply.Ok:
                _store.DeleteVerifier();
                Keep(result.Session!);
                Waiting = false;
                // Not the address: the log is what a person mails to support (2026-10-06).
                _log("[viblyy/account] signed in");
                break;
            case AccountReply.Refused:
                // The code is spent or expired (they live minutes); a new one needs a new start.
                _store.DeleteVerifier();
                Waiting = false;
                Problem = "That sign-in has expired. Press Sign in via browser to try again.";
                _log($"[viblyy/account] sign-in refused: {result.Message}");
                break;
            default:
                Problem = "Viblyy could not reach its server. Check the connection, and paste the code again.";
                _log($"[viblyy/account] sign-in could not reach the server: {result.Message}");
                break;
        }
        Settle();
    }

    /// <summary>
    /// Confirms the account and rotates the refresh token. A refusal signs out — the account
    /// was deleted, or the session ended elsewhere; no answer changes nothing.
    /// </summary>
    public async Task CheckAsync()
    {
        if (Session is not { } session || Busy) return;
        Busy = true;
        var result = await _client.RefreshAsync(session.RefreshToken, _now());
        Busy = false;
        switch (result.Reply)
        {
            case AccountReply.Ok:
                Keep(result.Session!);
                break;
            case AccountReply.Refused:
                _log($"[viblyy/account] the server no longer knows this session ({result.Message}): signed out");
                Forget();
                Problem = "You were signed out. Sign in again to keep using Viblyy.";
                break;
            default:
                _log($"[viblyy/account] could not confirm the account: {result.Message}");
                break;
        }
        Settle();
    }

    /// <summary>Signs out here, and ends the session on the server when it can be reached.</summary>
    public async Task SignOutAsync()
    {
        if (Session is null || Busy) return;
        Busy = true;
        Settle();
        if (await FreshAccessAsync() is { } access) await _client.SignOutAsync(access);
        Busy = false;
        Forget();
        _log("[viblyy/account] signed out");
        Settle();
    }

    /// <summary>
    /// Deletes the account on the server, then here. Needs the server: a delete that could not
    /// be confirmed leaves the person signed in and says so, rather than pretending.
    /// </summary>
    public async Task<bool> DeleteAsync()
    {
        if (Session is null || Busy) return false;
        Busy = true;
        Problem = null;
        Settle();
        var access = await FreshAccessAsync();
        var reply = access is null ? AccountReply.Unreachable : await _client.DeleteAsync(access);
        Busy = false;
        if (reply == AccountReply.Ok)
        {
            Forget();
            _log("[viblyy/account] account deleted");
        }
        else
        {
            Problem = "The account could not be deleted just now. Check the connection and try again.";
            _log($"[viblyy/account] delete failed: {reply}");
        }
        Settle();
        return reply == AccountReply.Ok;
    }

    /// <summary>An access token with some life left, refreshing first when it has little.</summary>
    private async Task<string?> FreshAccessAsync()
    {
        if (Session is not { } session) return null;
        if (session.AccessExpires - _now() > TimeSpan.FromMinutes(2)) return session.AccessToken;
        var result = await _client.RefreshAsync(session.RefreshToken, _now());
        if (result.Reply != AccountReply.Ok) return null;
        Keep(result.Session!);
        return result.Session!.AccessToken;
    }

    // The new refresh token is on disk before anything else happens: the old one is already spent.
    private void Keep(AccountSession session)
    {
        try { _store.SaveSession(session); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            _log($"[viblyy/account] could not keep the session on disk: {e.Message}");
        }
        Session = session;
    }

    private void Forget()
    {
        _store.DeleteSession();
        Session = null;
    }

    private void Settle()
    {
        Status = StatusOf(Session, _now(), _required);
        _mayDuck = Status is AccountStatus.NotRequired or AccountStatus.SignedIn;
        Changed?.Invoke();
    }

    /// <summary>Reads the clock again: an app left running past the allowance stops at the next look.</summary>
    public void Tick()
    {
        var status = StatusOf(Session, _now(), _required);
        if (status != Status) Settle();
    }
}
