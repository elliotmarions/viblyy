using System.Net;

namespace Viblyy.Tests;

/// <summary>
/// Whether a newer Viblyy is out, asked of a server that answers in viblyy.com's place.
/// </summary>
// Both swap SettingsStore.Current, which is one for the whole process: not side by side.
[Collection("SettingsStore.Current")]
public sealed class UpdatesTests
{
    private const string Feed = "https://viblyy.com/mac/latest.json";

    private sealed class Server(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request);
            return Task.FromResult(answer());
        }
    }

    private static Server Answering(string json) =>
        new(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });

    [Fact]
    public async Task A_newer_version_is_told_with_its_page()
    {
        var logged = new List<string>();
        var updates = new Updates(new Version(0, 1, 0), Feed, logged.Add,
            Answering("""{"version":"0.2.0","url":"https://viblyy.com/mac"}"""));
        var changed = 0;
        updates.Changed += () => changed++;

        await updates.CheckAsync();

        Assert.Equal(new Release(new Version(0, 2, 0), "https://viblyy.com/mac"), updates.Available);
        Assert.Equal(1, changed);
        Assert.Equal(["[viblyy/updates] 0.2.0 is out"], logged);
    }

    [Theory]
    [InlineData("0.1.0")]
    [InlineData("0.0.9")]
    public async Task The_same_or_an_older_version_is_nothing_to_tell(string version)
    {
        var updates = new Updates(new Version(0, 1, 0), Feed, _ => { },
            Answering($$"""{"version":"{{version}}","url":"https://viblyy.com/mac"}"""));

        await updates.CheckAsync();

        Assert.Null(updates.Available);
    }

    [Fact]
    public async Task The_question_carries_nothing_about_the_person()
    {
        var server = Answering("""{"version":"0.1.0","url":"https://viblyy.com/mac"}""");
        await new Updates(new Version(0, 1, 0), Feed, _ => { }, server).CheckAsync();

        var asked = Assert.Single(server.Asked);
        Assert.Equal(HttpMethod.Get, asked.Method);
        Assert.Equal(Feed, asked.RequestUri!.ToString());
        Assert.Empty(asked.Headers);
    }

    [Fact]
    public async Task A_failed_check_keeps_what_was_known()
    {
        var up = true;
        var updates = new Updates(new Version(0, 1, 0), Feed, _ => { }, new Server(() => up
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"version":"0.2.0","url":"https://viblyy.com/mac"}""") }
            : throw new HttpRequestException("no network")));
        await updates.CheckAsync();

        up = false;
        await updates.CheckAsync();

        // A network that is down must not read as "up to date".
        Assert.Equal(new Version(0, 2, 0), updates.Available?.Version);
    }

    [Fact]
    public async Task A_page_that_is_not_the_file_changes_nothing()
    {
        var updates = new Updates(new Version(0, 1, 0), Feed, _ => { },
            new Server(() => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>") }));

        await updates.CheckAsync();

        Assert.Null(updates.Available);
    }

    [Theory]
    [InlineData("""{"version":"0.2.0","url":"https://example.com/viblyy.dmg"}""")]
    [InlineData("""{"version":"0.2.0","url":"http://viblyy.com/mac"}""")]
    [InlineData("""{"version":"0.2.0","url":"https://viblyy.com.example.com/mac"}""")]
    [InlineData("""{"version":"0.2","url":"https://viblyy.com/mac"}""")]
    [InlineData("""{"version":"latest","url":"https://viblyy.com/mac"}""")]
    [InlineData("""{"version":"0.2.0"}""")]
    [InlineData("""["0.2.0"]""")]
    [InlineData("""not json""")]
    public void Anything_but_a_version_and_a_link_on_viblyy_com_is_refused(string json) =>
        Assert.Null(Updates.Parse(json));

    [Fact]
    public void The_file_in_the_repository_reads()
    {
        var file = Path.Combine(Repository(), "site", "mac", "latest.json");
        Assert.NotNull(Updates.Parse(File.ReadAllText(file)));
    }

    [Fact]
    public void Checking_is_on_until_turned_off()
    {
        var before = SettingsStore.Current;
        SettingsStore.Current = new MemorySettingsStore();
        try
        {
            Assert.True(Prefs.ReadCheckUpdates());
            Prefs.WriteCheckUpdates(false);
            Assert.False(Prefs.ReadCheckUpdates());
            Prefs.WriteCheckUpdates(true);
            Assert.True(Prefs.ReadCheckUpdates());
        }
        finally
        {
            SettingsStore.Current = before;
        }
    }

    private static string Repository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "site")) && Directory.Exists(Path.Combine(dir.FullName, "desktop")))
                return dir.FullName;
        throw new DirectoryNotFoundException("the repository");
    }
}
