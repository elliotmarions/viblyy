namespace Viblyy.Tests;

/// <summary>
/// D6a: the stop button seen from outside, and the one trap measured on 2026-09-19 — a
/// minimised Claude Desktop's tree stands still and catches up when the window is shown.
/// </summary>
public class StopButtonTurnsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 19, 12, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    [Fact]
    public void The_button_appearing_is_the_start_and_going_away_is_the_end()
    {
        var turns = new StopButtonTurns();

        Assert.Null(turns.Observe(present: false, minimised: false, At(0)));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(1)));
        Assert.Null(turns.Observe(present: true, minimised: false, At(2)));
        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(60)));
    }

    [Fact]
    public void Nothing_counts_while_the_window_is_minimised()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));

        // What the caller passes as present is ignored; the tree is not being read.
        Assert.Null(turns.Observe(present: false, minimised: true, At(10)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(20)));
    }

    [Fact]
    public void The_tree_catching_up_after_a_restore_is_not_an_answer_ending()
    {
        // The measured case: the answer ended while minimised, and the button went away
        // 0.6 s after the window came back. Read as an end, the music would drop just as
        // the person returns.
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.Observe(present: true, minimised: true, At(1));

        Assert.Null(turns.Observe(present: true, minimised: false, At(128)));
        Assert.Null(turns.Observe(present: false, minimised: false, At(128.6)));
    }

    [Fact]
    public void An_answer_that_ends_well_after_the_restore_is_an_end()
    {
        // Minimised mid-answer and shown again while it is still being written: the end that
        // comes later is real.
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.Observe(present: true, minimised: true, At(5));
        turns.Observe(present: true, minimised: false, At(10));

        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(40)));
    }

    [Fact]
    public void After_a_swallowed_end_the_next_turn_starts_as_usual()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.Observe(present: true, minimised: true, At(1));
        turns.Observe(present: false, minimised: false, At(100));

        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(130)));
        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(190)));
    }

    [Fact]
    public void A_closed_window_forgets_the_turn_it_had()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.Forget();

        Assert.Null(turns.Observe(present: false, minimised: false, At(5)));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(6)));
    }

    [Fact]
    public void The_chat_is_named_by_the_program_in_the_tray()
    {
        var chat = new SessionInfo($"{ClaudeDesktopWatcher.Source}/{ClaudeDesktopWatcher.Session}",
            ClaudeDesktopWatcher.Source, ClaudeDesktopWatcher.Session, null, SessionPhase.Answered, T0);

        Assert.Equal("Claude Desktop — answered", TrayText.Label(chat));
        Assert.Equal("Music down — Claude Desktop answered",
            TrayText.Status(new TrackerView(true, chat.Key, null, [chat])));
    }
    // The ChatGPT app (2026-09-28): behind another window its tree may stand still too, and
    // its CPU ends the answer. Hidden, it streamed at 2.2-9 % and idled at 0.6-2.3 %.
    [Fact]
    public void Covered_the_CPU_ends_the_answer_and_the_stale_button_starts_nothing()
    {
        var turns = new StopButtonTurns(ChatGptWatcher.CpuFor(4));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(0)));

        // Behind another window from 1 s: the button stands, the CPU streams, then idles.
        double[] cpu = [12.2, 5.7, 2.2, 5.5, 4.1, 4.2, 3.0, 4.0, 7.1, 3.0, 3.0, 3.9, 9.2, 7.2, 4.2, 1.6, 2.3, 0.7, 1.6, 1.3];
        string? ended = null;
        var at = 0;
        for (var i = 0; i < cpu.Length && ended is null; i++)
        {
            at = 1 + i;
            ended = turns.Observe(present: true, minimised: false, At(at), cpu[i], covered: true);
        }
        Assert.Equal("turn-end", ended);
        Assert.Equal(18, at);   // the third quiet second after the stream

        // Still covered, the tree still shows the button: not a new send.
        Assert.Null(turns.Observe(present: true, minimised: false, At(20), 1.0, covered: true));
        // In front, it catches up quietly.
        Assert.Null(turns.Observe(present: true, minimised: false, At(40)));
        Assert.Null(turns.Observe(present: false, minimised: false, At(40.2)));
    }

    [Fact]
    public void Covered_a_tree_that_moves_still_ends_the_answer()
    {
        var turns = new StopButtonTurns(ChatGptWatcher.CpuFor(4));
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Null(turns.Observe(present: true, minimised: false, At(2), 5.0, covered: true));
        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(11), 4.0, covered: true));
    }

    [Fact]
    public void Covered_the_idle_of_an_app_in_front_is_not_quiet()
    {
        // In front the app idles at 4.7-8.9 %; nothing is sampled then, and covered or not,
        // numbers in the band never end a turn.
        var turns = new StopButtonTurns(ChatGptWatcher.CpuFor(4));
        turns.Observe(present: true, minimised: false, At(0));
        for (var i = 1; i < 40; i++)
            Assert.Null(turns.Observe(present: true, minimised: false, At(i), 6.0, covered: true));
    }
    [Fact]
    public void A_send_just_after_the_window_comes_forward_is_a_send()
    {
        // Live 2026-09-28: the window clicked forward at 14:29:24.2 and "Stop" showed at 25.2.
        var turns = new StopButtonTurns(ChatGptWatcher.MinimisedCpuFor(4), covered: ChatGptWatcher.CpuFor(4));
        Assert.Null(turns.Observe(present: false, minimised: false, At(0), covered: true));
        Assert.Null(turns.Observe(present: false, minimised: false, At(10)));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(11)));
    }
}
