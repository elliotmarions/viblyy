using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The end of a Code tab turn that ends minimised, read from Claude Desktop's session file.
/// The files here are written by hand with the two numbers measured on 2026-10-02 and
/// made-up keys around them; no real session file, which holds the person's folder and the
/// session's title, is ever a fixture.
/// </summary>
public class CodeSessionFilesTests
{
    private static byte[] Session(int turns, long? sentAt = 1790932464764)
    {
        var sent = sentAt is null ? "" : ", \"latestUserFrameAt\": " + sentAt.Value;
        return Encoding.UTF8.GetBytes(
            "{ \"sessionId\": \"local_00000000-0000-4000-8000-000000000001\", \"title\": \"not looked at\", " +
            "\"prs\": [ { \"completedTurns\": 99 } ], \"completedTurns\": " + turns + ", " +
            "\"spawnSeed\": { \"latestUserFrameAt\": 1 }" + sent + " }");
    }

    // ------------------------------------------------------------ the file

    [Fact]
    public void The_two_numbers_are_read_from_the_top_of_the_file()
    {
        Assert.Equal<(int, long)?>((17, 1790932464764L), CodeSessionCounts.In(Session(17)));
    }

    [Fact]
    public void A_session_nobody_has_sent_to_has_no_send_time()
    {
        Assert.Equal<(int, long)?>((0, 0L), CodeSessionCounts.In(Session(0, sentAt: null)));
    }

    [Fact]
    public void The_same_names_further_down_are_not_the_sessions_own()
    {
        // "prs" holds a completedTurns of 99 and "spawnSeed" a latestUserFrameAt of 1.
        Assert.Equal<(int, long)?>((3, 500L), CodeSessionCounts.In(Session(3, sentAt: 500)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "title": "no count in it" }""")]
    [InlineData("""{ "completedTurns": 4, "title": "cut off he""")]
    [InlineData("""{ "completedTurns": 4""")]
    public void A_file_that_is_not_a_whole_session_file_is_nothing(string json)
    {
        Assert.Null(CodeSessionCounts.In(Encoding.UTF8.GetBytes(json)));
    }

    // ------------------------------------------------------------ what a change means

    private const string A = @"C:\sessions\local_a.json";
    private const string B = @"C:\sessions\local_b.json";

    [Fact]
    public void A_count_that_went_up_is_a_turn_that_ended()
    {
        // As measured: the send written first, the count nine seconds later.
        var counts = new CodeSessionCounts();
        Assert.False(counts.Observe(A, turns: 16, sentAt: 100));
        Assert.False(counts.Observe(A, turns: 16, sentAt: 200));
        Assert.True(counts.Observe(A, turns: 17, sentAt: 200));
    }

    [Fact]
    public void The_first_look_at_a_file_says_nothing()
    {
        Assert.False(new CodeSessionCounts().Observe(A, turns: 17, sentAt: 200));
    }

    [Fact]
    public void The_same_file_written_again_says_nothing()
    {
        var counts = new CodeSessionCounts();
        counts.Observe(A, turns: 16, sentAt: 200);
        counts.Observe(A, turns: 17, sentAt: 200);
        Assert.False(counts.Observe(A, turns: 17, sentAt: 200));
    }

    [Fact]
    public void A_turn_started_by_a_background_task_ends_too()
    {
        // No send goes with it: latestUserFrameAt stood still through the turn (2026-10-02).
        var counts = new CodeSessionCounts();
        counts.Observe(A, turns: 15, sentAt: 200);
        Assert.True(counts.Observe(A, turns: 16, sentAt: 200));
    }

    [Fact]
    public void A_count_written_together_with_the_next_send_is_the_turn_before()
    {
        var counts = new CodeSessionCounts();
        counts.Observe(A, turns: 16, sentAt: 200);
        Assert.False(counts.Observe(A, turns: 17, sentAt: 300));
        // And the turn that was sent then ends as any other.
        Assert.True(counts.Observe(A, turns: 18, sentAt: 300));
    }

    [Fact]
    public void Another_session_finishing_behind_the_one_sent_to_last_is_not_the_end()
    {
        var counts = new CodeSessionCounts();
        counts.Observe(B, turns: 4, sentAt: 100);
        counts.Observe(A, turns: 16, sentAt: 200);
        Assert.False(counts.Observe(B, turns: 5, sentAt: 100));
        Assert.True(counts.Observe(A, turns: 17, sentAt: 200));
    }

    // ------------------------------------------------------------ in the turn

    private static readonly DateTimeOffset T0 = new(2026, 10, 2, 9, 14, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    [Fact]
    public void Minimised_a_counted_turn_is_the_end()
    {
        // 2026-10-02: sent at 11:14:24.9, minimised 0.5 s later, counted at 11:14:36.
        var turns = new StopButtonTurns();
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(24.9)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(25.4)));
        Assert.Equal("turn-end", turns.CountedDone(At(36.8)));
        Assert.False(turns.InTurn);
    }

    [Fact]
    public void The_stale_button_after_a_counted_end_starts_nothing_when_the_window_is_back()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(24.9));
        turns.Observe(present: true, minimised: true, At(25.4));
        turns.CountedDone(At(36.8));

        // The tree still holds the button for a moment, then lets it go.
        Assert.Null(turns.Observe(present: true, minimised: false, At(50.2)));
        Assert.Null(turns.Observe(present: false, minimised: false, At(50.4)));
    }

    [Fact]
    public void With_the_window_up_a_count_ends_nothing_and_is_not_kept()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Null(turns.CountedDone(At(5)));
        Assert.True(turns.InTurn);
        // Unlike a saved answer, it does not end the turn at the next minimise.
        Assert.Null(turns.Observe(present: true, minimised: true, At(10)));
        Assert.True(turns.InTurn);
    }

    [Fact]
    public void A_count_outside_a_turn_says_nothing()
    {
        var turns = new StopButtonTurns();
        Assert.Null(turns.CountedDone(At(0)));
        turns.Observe(present: false, minimised: true, At(1));
        Assert.Null(turns.CountedDone(At(2)));
    }

    [Fact]
    public void A_count_right_after_the_button_went_is_the_turn_the_button_ended()
    {
        // The file is written a second or two after the button goes. A new turn sent and
        // minimised inside that time must not be ended by the old turn's count.
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(10)));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(11)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(11.5)));

        Assert.Null(turns.CountedDone(At(12)));
        Assert.True(turns.InTurn);
        Assert.Equal("turn-end", turns.CountedDone(At(40)));
    }

    // ------------------------------------------------------------ where Claude Desktop keeps it

    [Fact]
    public void The_folder_written_to_last_is_the_one_in_use()
    {
        var root = Path.Combine(Path.GetTempPath(), "viblyy-claude-" + Guid.NewGuid().ToString("N"));
        try
        {
            var plain = Directory.CreateDirectory(Path.Combine(root, "Roaming", "Claude")).FullName;
            var packaged = Directory.CreateDirectory(Path.Combine(root, "Packages", "Claude_x", "LocalCache", "Roaming", "Claude")).FullName;
            var missing = Path.Combine(root, "Packages", "Claude_y", "LocalCache", "Roaming", "Claude");
            Directory.SetLastWriteTimeUtc(plain, new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc));
            Directory.SetLastWriteTimeUtc(packaged, new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc));

            Assert.Equal(packaged, ClaudeDesktopData.Newest([plain, missing, packaged]));
            Assert.Equal(plain, ClaudeDesktopData.Newest([plain, missing]));
            Assert.Null(ClaudeDesktopData.Newest([missing]));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
