using System.Globalization;

namespace Viblyy.Tests;

/// <summary>
/// D6b: the end of an answer in a minimised Claude Desktop, read off its CPU. The rules are
/// held one at a time, and then against the run they were measured from — four chat turns on
/// 2026-09-19, replayed second by second from the probe's own log.
/// </summary>
public class MinimisedAnswerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 19, 12, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Feeds one sample a second from <paramref name="from"/>; the second an end came, or null.</summary>
    private static int? Feed(MinimisedAnswer answer, int from, params double[] cpu)
    {
        for (var i = 0; i < cpu.Length; i++)
            if (answer.Sample(cpu[i], At(from + i))) return from + i;
        return null;
    }

    [Fact]
    public void A_plateau_and_then_quiet_is_the_end()
    {
        var answer = new MinimisedAnswer();
        // Settle, five seconds streaming, then quiet: the third quiet second is the end.
        Assert.Equal(10, Feed(answer, 0, 5.0, 3.0, 0.1, 0.5, 0.6, 0.4, 0.8, 0.5, 0.0, 0.1, 0.0));
    }

    [Fact]
    public void Quiet_before_any_plateau_is_the_model_thinking()
    {
        var answer = new MinimisedAnswer();
        Assert.Null(Feed(answer, 0, 0.1, 0.0, 0.0, 0.0, 0.1, 0.0, 0.0, 0.0, 0.1, 0.0));
    }

    [Fact]
    public void The_decay_after_a_minimise_is_not_a_plateau()
    {
        // The measured shape that fooled a naive rule on turn 3: the minimise costs a few
        // percent and decays through the streaming band before the thinking resumes.
        var answer = new MinimisedAnswer();
        Assert.Null(Feed(answer, 0, 3.7, 3.2, 0.6, 0.6, 0.8, 0.1, 0.0, 0.0, 0.8, 0.3, 0.0, 0.3));
    }

    [Fact]
    public void A_spike_neither_streams_nor_ends()
    {
        var answer = new MinimisedAnswer();
        Feed(answer, 0, 0, 0, 0, 0.5, 0.5, 0.5, 0.5, 0.5);
        // The spike at 9 does not count as quiet, and does not break the quiet around it.
        Assert.Null(Feed(answer, 8, 0.0, 8.1, 0.0));
        Assert.Equal(11, Feed(answer, 11, 0.0));
    }

    [Fact]
    public void One_second_out_of_the_band_does_not_break_a_stream()
    {
        var answer = new MinimisedAnswer();
        // Settle, four seconds streaming, one quiet tick, a fifth: that is a stream.
        Assert.Equal(12, Feed(answer, 0, 5.0, 3.0, 1.0, 0.5, 0.5, 0.5, 0.5, 0.13, 0.5, 0.5, 0.0, 0.0, 0.0, 0.0));
    }

    [Fact]
    public void Two_seconds_out_of_the_band_do()
    {
        var answer = new MinimisedAnswer();
        Assert.Null(Feed(answer, 0, 5.0, 3.0, 1.0, 0.5, 0.5, 0.5, 0.5, 0.13, 0.0, 0.5, 0.0, 0.0, 0.0, 0.0));
    }

    /// <summary>
    /// Four short answers with a web search, minimised, measured 2026-09-21 on 12 cores, where
    /// the CPU comes in steps of one scheduler tick (0.13 %). One sample a second from the
    /// minimise. The phone announced each within the same minute; under the first rule (five
    /// seconds in a row from 0.25 %) two never ended and one ended ten seconds late.
    /// </summary>
    [Theory]
    [InlineData(13, new[] { 8.69, 1.36, 0.51, 1.77, 0.51, 0.38, 0.38, 0.51, 0.13, 0.38, 0.26, 0.13, 0.13, 0.00, 0.26, 0.00, 0.00, 0.00, 0.00 })]
    [InlineData(14, new[] { 2.56, 0.38, 0.38, 0.63, 0.50, 0.38, 0.63, 0.13, 0.51, 0.88, 0.26, 0.50, 0.13, 0.00, 0.00, 0.00, 0.13, 0.13, 0.00, 0.00 })]
    // Two ticks read as 0.25, which a floor of 0.25 left out of the band: three seconds of stream, no end.
    [InlineData(10, new[] { 4.20, 1.38, 1.02, 0.25, 0.25, 0.89, 1.38, 0.90, 0.00, 0.00, 0.12, 0.00, 0.00 })]
    // A long tail of single ticks, two-tick seconds and a spike. It ends late (the phone said
    // about 14:10:23, this is 14:10:30), but it ends once.
    [InlineData(33, new[] { 3.82, 1.15, 0.51, 1.02, 0.76, 1.77, 0.51, 1.00, 0.76, 0.50, 0.26, 0.38, 0.00, 0.38, 0.00, 0.00, 0.25, 0.25, 0.00, 0.13, 0.89, 0.51, 0.77, 8.72, 2.80, 0.00, 0.26, 0.90, 0.13, 0.25, 0.38, 0.00, 0.00, 0.13, 0.00, 0.00 })]
    public void A_short_web_search_answer_ends_once(int expected, double[] cpu)
    {
        var answer = new MinimisedAnswer();
        Assert.Equal(expected, Feed(answer, 0, cpu));
        Assert.Null(Feed(answer, cpu.Length, 0.0, 0.0, 0.0, 0.0, 0.0));
    }

    [Fact]
    public void A_plateau_survives_a_restore_within_the_turn()
    {
        var answer = new MinimisedAnswer();
        Feed(answer, 0, 0, 0, 0, 0.5, 0.5, 0.5, 0.5, 0.5);
        answer.Restored();
        // Minimised again: settle, then quiet ends it without a second plateau.
        Assert.Equal(25, Feed(answer, 20, 0.4, 0.4, 0.4, 0.0, 0.0, 0.0));
    }

    [Fact]
    public void A_new_turn_starts_without_the_last_one_s_plateau()
    {
        var answer = new MinimisedAnswer();
        Feed(answer, 0, 0, 0, 0, 0.5, 0.5, 0.5, 0.5, 0.5);
        answer.Reset();
        Assert.Null(Feed(answer, 20, 0, 0, 0, 0.0, 0.0, 0.0, 0.0));
    }

    [Fact]
    public void The_stale_button_after_a_cpu_end_does_not_restart_the_turn()
    {
        // The end came while minimised; the tree still holds the button when the window is
        // shown, and drops it 0.6 s later. Neither is a turn.
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        foreach (var (t, cpu) in new[] { (1, 0.0), (2, 0.0), (3, 0.0), (4, 0.5), (5, 0.5), (6, 0.5), (7, 0.5), (8, 0.5), (9, 0.0), (10, 0.0) })
            Assert.Null(turns.Observe(present: true, minimised: true, At(t), cpu));
        Assert.Equal("turn-end", turns.Observe(present: true, minimised: true, At(11), 0.0));

        Assert.Null(turns.Observe(present: true, minimised: false, At(40)));
        Assert.Null(turns.Observe(present: false, minimised: false, At(40.6)));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(70)));
    }

    // ------------------------------------------------------------ the measured run

    private sealed record Line(double At, string Kind, string Detail);

    private static List<Line> Read()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "minimised-2026-09-19.log");
        return File.ReadLines(path)
            .Select(l => l.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 3)
            .Select(p => new Line(TimeSpan.Parse(p[0], CultureInfo.InvariantCulture).TotalSeconds, p[1], p[2].Trim()))
            .ToList();
    }

    /// <summary>
    /// Where each measured answer actually ended: the step down in the CPU, read by eye and
    /// written in architecture.md's table. The person's own marks came later — from the phone,
    /// or after restoring and reading — so they bound the end rather than give it.
    /// </summary>
    private static readonly string[] MeasuredEnds = ["13:21:40", "13:23:26", "13:26:34", "13:27:42"];

    [Fact]
    public void The_measured_turns_each_end_once_close_to_where_the_answer_ended()
    {
        var log = Read();
        var sends = log.Where(l => l.Detail == "sent").Select(l => l.At).ToList();
        var dones = log.Where(l => l.Detail == "answer done").Select(l => l.At).ToList();
        var trueEnds = MeasuredEnds.Select(t => TimeSpan.Parse(t, CultureInfo.InvariantCulture).TotalSeconds).ToList();
        Assert.Equal(4, sends.Count);

        // The button is in the tree from the send until the answer really ended; the watcher
        // only reads it while the window is shown.
        bool Streaming(double t) => sends.Zip(trueEnds).Any(p => t >= p.First - 1 && t < p.Second);

        var turns = new StopButtonTurns();
        var ends = new List<double>();
        var minimised = false;
        DateTimeOffset When(double s) => DateTimeOffset.UnixEpoch.AddSeconds(s);

        foreach (var line in log)
        {
            string? ev = null;
            switch (line.Kind)
            {
                case "mark" when line.Detail == "sent":
                    // The watcher saw the button while the window was up, just before the
                    // minimise — which on turns 2 to 4 was logged a moment ahead of the mark.
                    turns.Observe(present: false, minimised: false, When(line.At - 1.5));
                    turns.Observe(present: true, minimised: false, When(line.At - 1));
                    break;
                case "state":
                    minimised = line.Detail == "minimised";
                    ev = turns.Observe(Streaming(line.At), minimised, When(line.At));
                    break;
                case "cpu":
                    var cpu = double.Parse(line.Detail.Replace("%", "").Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
                    ev = turns.Observe(Streaming(line.At), minimised, When(line.At), minimised ? cpu : null);
                    break;
            }
            if (ev == "turn-end") ends.Add(line.At);
        }

        for (var i = 0; i < sends.Count; i++)
        {
            var next = i + 1 < sends.Count ? sends[i + 1] : double.MaxValue;
            var inTurn = ends.Where(e => e > sends[i] && e < next).ToList();
            Assert.True(inTurn.Count == 1, $"turn {i + 1}: {inTurn.Count} ends, expected one");

            var end = inTurn[0];
            Assert.True(end >= trueEnds[i] - 1 && end <= trueEnds[i] + 6,
                $"turn {i + 1}: ended at {TimeSpan.FromSeconds(end)}, the answer ended at {MeasuredEnds[i]}");
            Assert.True(end <= dones[i] + 10,
                $"turn {i + 1}: ended at {TimeSpan.FromSeconds(end)}, more than ten seconds after the person knew");
        }
    }
    // The ChatGPT app minimised, live 2026-09-28 with nothing reading its tree: two answers
    // in Chat mode, replayed from Viblyy's own log, one sample a second from the minimise.
    [Fact]
    public void The_ChatGPT_app_minimised_ends_at_its_third_second_at_one_tick_or_less()
    {
        var a = new MinimisedAnswer(ChatGptWatcher.MinimisedCpuFor(4));
        Assert.Equal(14, Feed(a, 0, 1.17, 1.17, 0.39, 5.44, 0.39, 3.11, 1.94, 1.95, 4.28, 2.33, 9.72, 1.17, 0.39, 0.39, 0.00, 0.00, 0.39));

        var b = new MinimisedAnswer(ChatGptWatcher.MinimisedCpuFor(4));
        Assert.Equal(11, Feed(b, 0, 0.78, 0.00, 0.00, 0.39, 0.00, 0.00, 0.00, 3.11, 6.22, 0.00, 0.00, 0.00, 0.00));
    }

    [Fact]
    public void The_ChatGPT_app_minimised_and_only_ticking_is_not_an_answer_ending()
    {
        var a = new MinimisedAnswer(ChatGptWatcher.MinimisedCpuFor(4));
        Assert.Null(Feed(a, 0, 0.00, 0.39, 0.00, 0.00, 0.39, 0.78, 0.00, 0.00, 0.39, 0.00, 0.00, 0.00, 0.39, 0.00));
    }

    [Fact]
    public void The_covered_rule_never_ended_a_minimised_ChatGPT_answer()
    {
        // Why the app has two shapes: the numbers above, read by the covered one.
        var a = new MinimisedAnswer(ChatGptWatcher.CpuFor(4));
        Assert.Null(Feed(a, 0, 1.17, 1.17, 0.39, 5.44, 0.39, 3.11, 1.94, 1.95, 4.28, 2.33, 9.72, 1.17, 0.39, 0.39, 0.00, 0.00, 0.39));
    }
    [Fact]
    public void The_ChatGPT_rule_reads_the_same_work_the_same_on_more_cores()
    {
        // The same milliseconds are half the share of the machine on eight cores.
        double[] fourCores = [1.17, 1.17, 0.39, 5.44, 0.39, 3.11, 1.94, 1.95, 4.28, 2.33, 9.72, 1.17, 0.39, 0.39, 0.00, 0.00, 0.39];
        var a = new MinimisedAnswer(ChatGptWatcher.MinimisedCpuFor(8));
        Assert.Equal(14, Feed(a, 0, fourCores.Select(c => c / 2).ToArray()));
    }
}
