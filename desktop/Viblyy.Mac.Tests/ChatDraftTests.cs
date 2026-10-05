namespace Viblyy.Mac.Tests;

/// <summary>
/// Claude Desktop's chat on a Mac, 2026-10-05: a word typed in the box mid-answer took the
/// stop button away, with Send on in its place, and the music went down under the typing.
/// The chat's reader, made as ClaudeDesktopWatcher makes it.
/// </summary>
public sealed class ChatDraftTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 5, 18, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    private static StopButtonTurns Chat() => new(WindowTuning.ClaudeCpu, covered: WindowTuning.ClaudeCpu, draftHidesStop: true);

    [Fact]
    public void A_word_typed_mid_answer_is_not_the_end_and_the_end_comes_with_the_stop_button()
    {
        var chat = Chat();
        Assert.Equal("turn-start", chat.Observe(present: true, minimised: false, At(0)));
        Assert.Null(chat.Observe(present: true, minimised: false, At(10)));
        // A word in the box: the stop button gives its place to Send.
        Assert.Null(chat.Observe(present: false, minimised: false, At(12), sendReady: true));
        Assert.Null(chat.Observe(present: false, minimised: false, At(30), sendReady: true));
        // The draft taken out while Claude still writes: the stop button is back.
        Assert.Null(chat.Observe(present: true, minimised: false, At(31)));
        Assert.Equal("turn-end", chat.Observe(present: false, minimised: false, At(50)));
    }

    [Fact]
    public void An_answer_that_ends_with_an_empty_box_ends_at_once()
    {
        var chat = Chat();
        chat.Observe(present: true, minimised: false, At(0));
        Assert.Equal("turn-end", chat.Observe(present: false, minimised: false, At(20)));
    }
}
