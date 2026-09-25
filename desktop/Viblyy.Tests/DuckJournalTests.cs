using Viblyy.Audio;

namespace Viblyy.Tests;

/// <summary>
/// A duck outlives the process: written down while it stands, and put back by the next start
/// only if the player is still at the level we left. Found in the launch review 2026-09-25 —
/// Windows keeps a program's volume between runs, so a crash while the music was down left
/// it at 15 % for good.
/// </summary>
public sealed class DuckJournalTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);

    private const string Spotify = @"{0.0.0.00000000}.{a1}|\Device\HarddiskVolume3\Users\x\AppData\Roaming\Spotify\Spotify.exe%b{00000000-0000-0000-0000-000000000000}";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"viblyy-journal-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(_folder, "ducks.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static DuckRecord Down(DateTimeOffset? at = null) => new(Spotify, "Spotify", Before: 0.8f, Target: 0.12f, At: at ?? T0);

    // ---------------------------------------------------------------- the rule

    [Fact]
    public void A_player_still_at_our_level_is_put_back() =>
        Assert.Equal(RecoveryVerdict.Restore, Recovery.Judge(Down(), 0.12f, T0.AddHours(1)));

    [Fact]
    public void Close_is_ours_too_since_the_volume_does_not_come_back_exactly() =>
        Assert.Equal(RecoveryVerdict.Restore, Recovery.Judge(Down(), 0.12f + Recovery.Epsilon / 2, T0.AddHours(1)));

    [Theory]
    [InlineData(0.5f)]   // someone turned it up
    [InlineData(0.8f)]   // Windows did not keep it, or it was already put back
    [InlineData(0.02f)]  // someone turned it further down
    public void A_level_that_moved_is_somebody_elses(float now) =>
        Assert.Equal(RecoveryVerdict.Drop, Recovery.Judge(Down(), now, T0.AddHours(1)));

    [Fact]
    public void A_player_that_is_not_running_is_waited_for() =>
        Assert.Equal(RecoveryVerdict.Wait, Recovery.Judge(Down(), null, T0.AddDays(3)));

    [Fact]
    public void A_record_older_than_a_month_is_forgotten_even_at_our_level()
    {
        Assert.Equal(RecoveryVerdict.Drop, Recovery.Judge(Down(), null, T0 + Recovery.Keep + TimeSpan.FromMinutes(1)));
        Assert.Equal(RecoveryVerdict.Drop, Recovery.Judge(Down(), 0.12f, T0 + Recovery.Keep + TimeSpan.FromMinutes(1)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("?", false)]
    [InlineData(Spotify, true)]
    public void Only_a_real_identifier_is_written_down(string? session, bool usable) =>
        Assert.Equal(usable, Recovery.Usable(session));

    // ---------------------------------------------------------------- the file

    [Fact]
    public void What_is_saved_is_what_the_next_start_reads()
    {
        new DuckJournal(FilePath).Save([Down()]);
        Assert.Equal(Down(), Assert.Single(new DuckJournal(FilePath).Load()));
    }

    [Fact]
    public void Nothing_standing_leaves_no_file()
    {
        var journal = new DuckJournal(FilePath);
        journal.Save([Down()]);
        journal.Save([]);
        Assert.False(File.Exists(FilePath));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void No_file_is_nothing_left()
    {
        Assert.Empty(new DuckJournal(FilePath).Load());
    }

    [Fact]
    public void A_broken_file_is_read_as_nothing_and_said()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");
        var said = new List<string>();
        Assert.Empty(new DuckJournal(FilePath, said.Add).Load());
        Assert.Contains(said, s => s.Contains("could not read"));
    }

    [Fact]
    public void A_record_without_a_real_identifier_is_not_read()
    {
        new DuckJournal(FilePath).Save([Down(), Down() with { Session = "?" }]);
        Assert.Equal(Spotify, Assert.Single(new DuckJournal(FilePath).Load()).Session);
    }

    // ---------------------------------------------------------------- the controller

    [Fact]
    public void The_next_start_knows_what_the_last_run_left()
    {
        new DuckJournal(FilePath).Save([Down(DateTimeOffset.Now)]);
        using var audio = new AudioSessionController(new DuckJournal(FilePath));
        Assert.Equal(Spotify, Assert.Single(audio.LeftOver).Session);
    }

    [Fact]
    public async Task A_record_too_old_to_act_on_is_forgotten_by_the_watchdog()
    {
        new DuckJournal(FilePath).Save([Down(DateTimeOffset.Now - Recovery.Keep - TimeSpan.FromDays(1))]);
        using var audio = new AudioSessionController(new DuckJournal(FilePath));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        var watching = audio.WatchAsync(intervalMs: 50, ct: cts.Token);
        while (audio.LeftOver.Count > 0 && !cts.IsCancellationRequested) await Task.Delay(20);
        await cts.CancelAsync();
        await watching;

        Assert.Empty(audio.LeftOver);
        Assert.False(File.Exists(FilePath));
    }
}
