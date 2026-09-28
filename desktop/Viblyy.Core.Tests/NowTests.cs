namespace Viblyy.Tests;

/// <summary>
/// The Now page's numbers, today's list and the card at the top: what a day adds up to, what
/// the file keeps, and which one next step is offered.
/// </summary>
public class NowTests
{
    private static readonly DateOnly Day = new(2026, 9, 26);
    private static readonly DateTimeOffset Noon = new(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly SetupUses Code = new(true, false, false);

    [Fact]
    public void An_answer_counts_on_the_day_it_began_with_its_quiet()
    {
        var totals = new DailyTotals();
        totals.Add(Day, TimeSpan.FromMinutes(3));
        totals.Add(Day, TimeSpan.FromSeconds(40));

        Assert.Equal(new DayTotal(2, TimeSpan.FromSeconds(220)), totals.On(Day));
        Assert.Equal(2, totals.AllAnswers);
    }

    [Fact]
    public void The_answer_still_holding_the_music_is_counted_today()
    {
        var totals = new DailyTotals();
        totals.Add(Day, TimeSpan.FromMinutes(1));
        var open = new Dip(Noon.AddMinutes(-2), null, "vibly");

        Assert.Equal(new DayTotal(2, TimeSpan.FromMinutes(3)), totals.Today(Day, open, Noon, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Days_in_a_row_run_back_to_the_first_day_without_an_answer()
    {
        var totals = new DailyTotals();
        foreach (var back in new[] { 1, 2, 3, 5 }) totals.Add(Day.AddDays(-back), TimeSpan.FromMinutes(1));

        Assert.Equal(4, totals.Streak(Day, answersToday: 1));
        // Before today's first answer the run is still yesterday's, not broken.
        Assert.Equal(3, totals.Streak(Day, answersToday: 0));
        Assert.Equal(0, new DailyTotals().Streak(Day, answersToday: 0));
    }

    [Fact]
    public void The_file_keeps_the_numbers_across_a_restart_and_nothing_else()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"viblyy-tests-{Guid.NewGuid():N}");
        try
        {
            var totals = DailyTotals.Load(folder);
            totals.Add(Day, TimeSpan.FromSeconds(90));

            var again = DailyTotals.Load(folder);
            Assert.Equal(new DayTotal(1, TimeSpan.FromSeconds(90)), again.On(Day));
            var json = File.ReadAllText(Path.Combine(folder, DailyTotals.FileName));
            Assert.Contains("\"2026-09-26\"", json);
            Assert.DoesNotContain("vibly", json);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_broken_file_starts_the_numbers_over()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"viblyy-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, DailyTotals.FileName), "{ not json");
            Assert.Equal(0, DailyTotals.Load(folder).AllAnswers);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_history_hands_over_the_dip_a_view_ended()
    {
        var history = new LevelHistory(Noon);
        var a = new SessionInfo("claude-code/a", "claude-code", "a", "C:/w/vibly", SessionPhase.Answered, Noon);

        Assert.Null(history.Observe(new TrackerView(true, a.Key, null, [a], Noon), Noon));
        var ended = history.Observe(new TrackerView(false, null, null, [a]), Noon.AddSeconds(80));

        Assert.Equal(TimeSpan.FromSeconds(80), ended!.Length(Noon.AddSeconds(80)));
        Assert.Equal("vibly", history.StartedToday(Noon.AddMinutes(5), TimeZoneInfo.Utc).Single().Who);
    }

    [Fact]
    public void The_numbers_read_as_tiles()
    {
        Assert.Equal(new WindowText.Stat("1", "", "answer today"), WindowText.AnswersToday(1));
        Assert.Equal(new WindowText.Stat("14", "min", "of quiet reading today"), WindowText.QuietToday(TimeSpan.FromMinutes(14.7)));
        Assert.Equal(new WindowText.Stat("1:05", "h", "of quiet reading today"), WindowText.QuietToday(TimeSpan.FromMinutes(65)));
        Assert.Equal("days in a row", WindowText.Streak(3).Label);
    }

    [Fact]
    public void Connecting_Claude_Code_comes_first_and_a_closed_tip_stays_closed()
    {
        var none = new HashSet<Tip>();
        Assert.Equal(Tip.ConnectCode, Tips.Next(Code, false, false, DuckAt.WhenDone, 0, none));
        Assert.Null(Tips.Next(Code, false, false, DuckAt.WhenDone, 0, new HashSet<Tip> { Tip.ConnectCode }));
    }

    [Fact]
    public void As_it_arrives_is_offered_only_after_twenty_answers_when_it_is_done()
    {
        var closed = new HashSet<Tip> { Tip.Taskbar };
        Assert.Null(Tips.Next(Code, true, false, DuckAt.WhenDone, 19, closed));
        Assert.Equal(Tip.AsItArrives, Tips.Next(Code, true, false, DuckAt.WhenDone, 20, closed));
        Assert.Null(Tips.Next(Code, true, false, DuckAt.AsItArrives, 50, closed));
    }

    [Fact]
    public void The_taskbar_tip_waits_for_the_first_answer()
    {
        var desktop = new SetupUses(false, true, false);
        Assert.Null(Tips.Next(desktop, false, false, DuckAt.WhenDone, 0, new HashSet<Tip>()));
        Assert.Equal(Tip.Taskbar, Tips.Next(desktop, false, false, DuckAt.WhenDone, 1, new HashSet<Tip>()));
    }

    [Fact]
    public void Closed_tips_are_kept_in_words()
    {
        Assert.Equal(new HashSet<Tip> { Tip.LinkChrome, Tip.Taskbar }, Tips.ParseClosed("link-chrome, taskbar,unknown"));
    }
}
