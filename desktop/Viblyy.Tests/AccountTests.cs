using System.Net;
using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The account, without Supabase: the PKCE pair against the RFC's own example, the code the
/// browser hands back in each of its two shapes, the rule that decides whether the music
/// may move, and the sign-in, check and sign-out against a server this file answers for.
/// The session file is real and DPAPI-encrypted, in a folder of its own per test.
/// </summary>
public sealed class AccountTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);
    private const string Code = "0b6d3c1e-8a2f-4e4b-9d61-5a7c2e9f1b30";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "viblyy-account-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    // ------------------------------------------------------------ PKCE and the link

    [Fact]
    public void The_challenge_is_the_one_RFC_7636_gives_for_its_example_verifier()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            SignInLink.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void A_verifier_is_43_url_safe_characters_and_never_the_same_twice()
    {
        var a = SignInLink.NewVerifier();
        Assert.Equal(43, a.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
        Assert.NotEqual(a, SignInLink.NewVerifier());
    }

    [Fact]
    public void The_page_is_given_the_challenge_and_not_the_verifier()
    {
        var verifier = SignInLink.NewVerifier();
        var url = SignInLink.PageUrl(SignInLink.Challenge(verifier));
        Assert.StartsWith("https://viblyy.com/signin?challenge=", url);
        Assert.DoesNotContain(verifier, url);
    }

    [Theory]
    [InlineData("viblyy://signin?code=" + Code)]
    [InlineData("VIBLYY://signin/?state=x&code=" + Code)]
    [InlineData("  " + Code + "\r\n")]
    [InlineData(Code)]
    public void The_code_is_read_from_the_link_or_on_its_own(string text)
    {
        Assert.Equal(Code, SignInLink.CodeFrom(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("viblyy://signin")]
    [InlineData("viblyy://signin?error=access_denied")]
    [InlineData("Dear Elliot, here are the notes from today")]
    [InlineData("code'; drop table")]
    public void Anything_that_is_not_a_code_is_not_sent(string? text)
    {
        Assert.Null(SignInLink.CodeFrom(text));
    }

    [Fact]
    public void The_link_is_found_among_the_arguments_quoted_or_not()
    {
        Assert.Equal("viblyy://signin?code=" + Code, SignInLink.Find(["\"viblyy://signin?code=" + Code + "\""]));
        Assert.Equal("viblyy://signin?code=" + Code, SignInLink.Find(["viblyy://signin?code=" + Code]));
        Assert.Null(SignInLink.Find(["tray", "--autostart"]));
        Assert.Null(SignInLink.Find([]));
    }

    // ------------------------------------------------------------ the rule

    [Fact]
    public void Without_an_account_project_nothing_is_asked_and_the_music_moves()
    {
        Assert.Equal(AccountStatus.NotRequired, Account.StatusOf(null, T0, required: false));
        var account = new Account(new AccountStore(_folder), new AccountClient(new Server()), _log.Add, () => T0, required: false);
        Assert.True(account.MayDuck);
    }

    [Fact]
    public void Signed_out_the_music_stays_where_it_is()
    {
        Assert.Equal(AccountStatus.SignedOut, Account.StatusOf(null, T0, required: true));
        var account = new Account(new AccountStore(_folder), new AccountClient(new Server()), _log.Add, () => T0, required: true);
        Assert.False(account.MayDuck);
    }

    [Fact]
    public void A_month_without_reaching_the_server_asks_for_a_check_and_a_day_does_not()
    {
        var session = Session(verified: T0);
        Assert.Equal(AccountStatus.SignedIn, Account.StatusOf(session, T0.AddDays(1), required: true));
        Assert.Equal(AccountStatus.SignedIn, Account.StatusOf(session, T0.AddDays(30), required: true));
        Assert.Equal(AccountStatus.NeedsCheck, Account.StatusOf(session, T0.AddDays(30).AddMinutes(1), required: true));
    }

    // ------------------------------------------------------------ Supabase's answers

    [Fact]
    public void A_session_is_read_from_Supabase_token_answer()
    {
        var session = AccountClient.ParseSession(TokenJson("access-1", "refresh-1"), T0);
        Assert.NotNull(session);
        Assert.Equal("user-1", session.UserId);
        Assert.Equal("elliot@example.com", session.Email);
        Assert.Equal("refresh-1", session.RefreshToken);
        Assert.Equal(T0.AddHours(1), session.AccessExpires);
        Assert.Equal(T0, session.Verified);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"access_token\":\"a\",\"refresh_token\":\"r\"}")]
    [InlineData("not json")]
    public void An_answer_without_what_the_app_needs_is_no_session(string json)
    {
        Assert.Null(AccountClient.ParseSession(json, T0));
    }

    [Fact]
    public void Both_of_Supabase_error_shapes_give_their_sentence()
    {
        Assert.Equal("Invalid Refresh Token: Already Used", AccountClient.ErrorText("{\"code\":400,\"error_code\":\"refresh_token_already_used\",\"msg\":\"Invalid Refresh Token: Already Used\"}"));
        Assert.Equal("invalid flow state", AccountClient.ErrorText("{\"error\":\"invalid_grant\",\"error_description\":\"invalid flow state\"}"));
        Assert.Equal("refused", AccountClient.ErrorText("<html>"));
    }

    // ------------------------------------------------------------ the flows

    [Fact]
    public async Task Signing_in_exchanges_the_code_with_the_verifier_the_browser_never_saw()
    {
        var server = new Server();
        server.Answer("grant_type=pkce", HttpStatusCode.OK, TokenJson("access-1", "refresh-1"));
        var store = new AccountStore(_folder);
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0, required: true);

        string? opened = null;
        account.BeginSignIn(url => opened = url);
        Assert.True(account.Waiting);
        var verifier = store.LoadVerifier();
        Assert.NotNull(verifier);
        Assert.Contains(SignInLink.Challenge(verifier), opened);

        await account.FinishSignInAsync(Code);

        Assert.Equal(AccountStatus.SignedIn, account.Status);
        Assert.True(account.MayDuck);
        Assert.False(account.Waiting);
        Assert.Contains($"\"auth_code\":\"{Code}\"", server.Bodies.Single());
        Assert.Contains($"\"code_verifier\":\"{verifier}\"", server.Bodies.Single());
        Assert.Null(store.LoadVerifier());
        Assert.Equal("refresh-1", new AccountStore(_folder).LoadSession()?.RefreshToken);
    }

    [Fact]
    public async Task A_code_that_went_stale_asks_for_a_new_start()
    {
        var server = new Server();
        server.Answer("grant_type=pkce", HttpStatusCode.BadRequest, "{\"error_code\":\"flow_state_expired\",\"msg\":\"invalid flow state, flow state has expired\"}");
        var account = new Account(new AccountStore(_folder), new AccountClient(server), _log.Add, () => T0, required: true);
        account.BeginSignIn(_ => { });

        await account.FinishSignInAsync(Code);

        Assert.Equal(AccountStatus.SignedOut, account.Status);
        Assert.Contains("expired", account.Problem);
        Assert.Null(new AccountStore(_folder).LoadVerifier());
    }

    [Fact]
    public async Task A_code_with_no_sign_in_started_here_is_not_sent()
    {
        var server = new Server();
        var account = new Account(new AccountStore(_folder), new AccountClient(server), _log.Add, () => T0, required: true);

        await account.FinishSignInAsync(Code);

        Assert.Empty(server.Bodies);
        Assert.NotNull(account.Problem);
    }

    [Fact]
    public async Task A_second_start_leaves_the_code_and_the_running_app_takes_it_once()
    {
        var server = new Server();
        server.Answer("grant_type=pkce", HttpStatusCode.OK, TokenJson("access-1", "refresh-1"));
        var store = new AccountStore(_folder);
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0, required: true);
        account.BeginSignIn(_ => { });

        store.LeaveCode(Code);
        await account.PickUpCodeAsync();
        await account.PickUpCodeAsync();

        Assert.Equal(AccountStatus.SignedIn, account.Status);
        Assert.Single(server.Bodies);
    }

    [Fact]
    public async Task A_check_keeps_the_rotated_refresh_token()
    {
        var server = new Server();
        server.Answer("grant_type=refresh_token", HttpStatusCode.OK, TokenJson("access-2", "refresh-2"));
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var later = T0.AddDays(3);
        var account = new Account(store, new AccountClient(server), _log.Add, () => later, required: true);

        await account.CheckAsync();

        Assert.Contains("\"refresh_token\":\"refresh-1\"", server.Bodies.Single());
        var kept = new AccountStore(_folder).LoadSession();
        Assert.Equal("refresh-2", kept?.RefreshToken);
        Assert.Equal(later, kept?.Verified);
    }

    [Fact]
    public async Task A_check_the_server_refuses_signs_out()
    {
        var server = new Server();
        server.Answer("grant_type=refresh_token", HttpStatusCode.BadRequest, "{\"error_code\":\"refresh_token_not_found\",\"msg\":\"Invalid Refresh Token: Refresh Token Not Found\"}");
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0.AddHours(13), required: true);

        await account.CheckAsync();

        Assert.Equal(AccountStatus.SignedOut, account.Status);
        Assert.False(account.MayDuck);
        Assert.Null(new AccountStore(_folder).LoadSession());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task A_check_with_no_real_answer_changes_nothing(HttpStatusCode status)
    {
        var server = new Server();
        server.Answer("grant_type=refresh_token", status, "");
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0.AddDays(2), required: true);

        await account.CheckAsync();

        Assert.Equal(AccountStatus.SignedIn, account.Status);
        Assert.Equal("refresh-1", new AccountStore(_folder).LoadSession()?.RefreshToken);
    }

    [Fact]
    public async Task Offline_the_app_keeps_working_until_the_allowance_runs_out()
    {
        var server = new Server { Offline = true };
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var now = T0.AddDays(29);
        var account = new Account(store, new AccountClient(server), _log.Add, () => now, required: true);

        await account.CheckAsync();
        Assert.True(account.MayDuck);

        now = T0.AddDays(31);
        account.Tick();
        Assert.Equal(AccountStatus.NeedsCheck, account.Status);
        Assert.False(account.MayDuck);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_on_the_server_and_forgets_it_here()
    {
        var server = new Server();
        server.Answer("/logout", HttpStatusCode.NoContent, "");
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0.AddMinutes(5), required: true);

        await account.SignOutAsync();

        Assert.Equal("Bearer access-1", server.Authorizations.Single());
        Assert.Equal(AccountStatus.SignedOut, account.Status);
        Assert.Null(new AccountStore(_folder).LoadSession());
    }

    [Fact]
    public async Task Offline_sign_out_still_signs_out_here()
    {
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var account = new Account(store, new AccountClient(new Server { Offline = true }), _log.Add, () => T0.AddMinutes(5), required: true);

        await account.SignOutAsync();

        Assert.Equal(AccountStatus.SignedOut, account.Status);
    }

    [Fact]
    public async Task A_delete_that_could_not_be_confirmed_leaves_the_person_signed_in()
    {
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        var account = new Account(store, new AccountClient(new Server { Offline = true }), _log.Add, () => T0.AddMinutes(5), required: true);

        Assert.False(await account.DeleteAsync());

        Assert.Equal(AccountStatus.SignedIn, account.Status);
        Assert.NotNull(account.Problem);
    }

    [Fact]
    public async Task A_delete_goes_to_the_Worker_with_a_fresh_access_token()
    {
        var server = new Server();
        server.Answer("grant_type=refresh_token", HttpStatusCode.OK, TokenJson("access-2", "refresh-2"));
        server.Answer("/api/account/delete", HttpStatusCode.OK, "{\"deleted\":true}");
        var store = new AccountStore(_folder);
        store.SaveSession(Session(verified: T0));
        // Two hours on, the hour-long access token has run out and is refreshed first.
        var account = new Account(store, new AccountClient(server), _log.Add, () => T0.AddHours(2), required: true);

        Assert.True(await account.DeleteAsync());

        Assert.Equal("Bearer access-2", server.Authorizations.Last());
        Assert.Equal(AccountStatus.SignedOut, account.Status);
        Assert.Null(new AccountStore(_folder).LoadSession());
    }

    [Fact]
    public void A_session_file_from_elsewhere_reads_as_signed_out()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, AccountStore.SessionFile), "{\"refreshToken\":\"stolen\"}");
        Assert.Null(new AccountStore(_folder).LoadSession());
    }

    // ------------------------------------------------------------ helpers

    private static AccountSession Session(DateTimeOffset verified) =>
        new("user-1", "elliot@example.com", "access-1", verified.AddHours(1), "refresh-1", verified);

    private static string TokenJson(string access, string refresh) => $$$"""
        {"access_token":"{{{access}}}","token_type":"bearer","expires_in":3600,"expires_at":1790000000,
         "refresh_token":"{{{refresh}}}","user":{"id":"user-1","aud":"authenticated","email":"elliot@example.com"}}
        """;

    /// <summary>Supabase and the Worker, as far as this file needs them: canned answers by the URL's end.</summary>
    private sealed class Server : HttpMessageHandler
    {
        private readonly List<(string Match, HttpStatusCode Status, string Body)> _answers = [];

        public bool Offline { get; init; }
        public List<string> Bodies { get; } = [];
        public List<string> Authorizations { get; } = [];

        public void Answer(string urlContains, HttpStatusCode status, string body) => _answers.Add((urlContains, status, body));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("No such host is known.");
            if (request.Content is not null) Bodies.Add(await request.Content.ReadAsStringAsync(ct));
            Authorizations.Add(request.Headers.Authorization?.ToString() ?? "");
            Assert.True(request.Headers.Contains("apikey"));
            var url = request.RequestUri!.ToString();
            foreach (var (match, status, body) in _answers)
                if (url.Contains(match, StringComparison.Ordinal))
                    return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") };
        }
    }
}
