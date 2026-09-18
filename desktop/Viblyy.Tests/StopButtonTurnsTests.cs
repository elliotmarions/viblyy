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
}
