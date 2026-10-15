namespace Viblyy.Tests;

/// <summary>
/// The demo on the sign-in and the welcome of both apps, as a matter of the time alone: the
/// order things happen in, which is the site's, without a window to draw it in.
/// </summary>
public class DemoLoopTests
{
    private static readonly (string Question, string Answer) First = WindowText.DemoTurns[0];
    private static readonly (string Question, string Answer) Second = WindowText.DemoTurns[1];

    /// <summary>When the second question, the first to be typed, is sent: the first look, its letters, and the pause.</summary>
    private static readonly double Sent = DemoLoop.Hold + Second.Question.Length * DemoLoop.PerLetter + DemoLoop.BeforeSend;

    private static readonly double Written = Sent + DemoLoop.Thinking + Second.Answer.Split(' ').Length * DemoLoop.PerWord;

    [Fact]
    public void It_opens_on_the_first_answer_read_and_the_music_down()
    {
        var s = DemoLoop.At(0);

        Assert.Equal(First.Question, s.Question);
        Assert.Equal(First.Answer, s.Answer);
        Assert.Equal("", s.Typed);
        Assert.True(s.Ducked);
        Assert.Equal(0, s.Up);
    }

    [Fact]
    public void The_next_question_is_typed_a_letter_at_a_time_under_the_answer_before_it()
    {
        var one = DemoLoop.At(DemoLoop.Hold);
        var five = DemoLoop.At(DemoLoop.Hold + 4 * DemoLoop.PerLetter + 1);

        Assert.Equal(Second.Question[..1], one.Typed);
        Assert.Equal(Second.Question[..5], five.Typed);
        Assert.Equal(First.Answer, five.Answer);
        Assert.True(five.Ducked);
    }

    [Fact]
    public void Sending_brings_the_music_up_and_the_answer_starts_with_the_dots()
    {
        var before = DemoLoop.At(Sent - 1);
        var sent = DemoLoop.At(Sent + 1);
        var up = DemoLoop.At(Sent + DemoLoop.FadeMs);

        Assert.Equal(Second.Question, before.Typed);
        Assert.Equal(First.Question, before.Question);
        Assert.Equal(Second.Question, sent.Question);
        Assert.Equal("", sent.Typed);
        Assert.True(sent.Thinking);
        Assert.False(sent.Ducked);
        Assert.Equal(1, up.Up, 3);
    }

    [Fact]
    public void The_answer_is_written_a_word_at_a_time_while_the_music_plays()
    {
        var start = Sent + DemoLoop.Thinking;
        var one = DemoLoop.At(start + 1);
        var three = DemoLoop.At(start + 2 * DemoLoop.PerWord + 1);

        Assert.Equal(Second.Answer.Split(' ')[0], one.Answer);
        Assert.Equal(string.Join(' ', Second.Answer.Split(' ')[..3]), three.Answer);
        Assert.True(three.Caret);
        Assert.False(three.Thinking);
        Assert.False(three.Ducked);
        Assert.Equal(1, three.Up, 3);
    }

    [Fact]
    public void The_music_steps_back_once_the_answer_is_done_and_not_before()
    {
        var done = DemoLoop.At(Written + 1);
        var down = DemoLoop.At(Written + DemoLoop.BeforeDown + 1);
        var read = DemoLoop.At(Written + DemoLoop.BeforeDown + DemoLoop.FadeMs);

        Assert.Equal(Second.Answer, done.Answer);
        Assert.False(done.Caret);
        Assert.False(done.Ducked);
        Assert.True(down.Ducked);
        Assert.Equal(0, read.Up, 3);
    }

    [Fact]
    public void The_turns_follow_each_other_for_good()
    {
        var round = DemoLoop.Length(0) + DemoLoop.Length(1);
        var later = DemoLoop.Hold + DemoLoop.Length(1) + 1;

        // After the second turn the first question is typed again, under the second's answer.
        Assert.Equal(First.Question[..1], DemoLoop.At(later).Typed);
        Assert.Equal(Second.Answer, DemoLoop.At(later).Answer);
        Assert.Equal(DemoLoop.At(later), DemoLoop.At(later + round * 3));
    }

    [Fact]
    public void A_bar_is_the_same_twice_and_low_while_the_music_is_down()
    {
        const double low = 0.15;

        Assert.Equal(DemoLoop.Bar(3, 4321, 1, low), DemoLoop.Bar(3, 4321, 1, low));
        for (var bar = 0; bar < DemoLoop.Bars; bar++)
            for (var ms = 0.0; ms < 3000; ms += 70)
            {
                Assert.InRange(DemoLoop.Bar(bar, ms, 0, low), 0.04, low + 0.001);
                Assert.InRange(DemoLoop.Bar(bar, ms, 1, low), 0.3, 1);
            }
    }

    [Fact]
    public void The_tip_about_Chrome_has_the_way_to_the_extension_for_its_button()
    {
        Assert.Equal(WindowText.GetExtension, WindowText.TipAction(Tip.LinkChrome));
        Assert.StartsWith("https://chromewebstore.google.com/detail/", WindowText.ExtensionUrl);
    }

    [Fact]
    public void The_column_says_what_was_answered()
    {
        Assert.Equal("Nothing picked yet", WindowText.WhereSummary(SetupUses.None));
        Assert.Equal("Code, Chrome", WindowText.WhereSummary(new SetupUses(true, false, true)));
        Assert.Equal($"Turn down · {WindowText.Percent(15)}", WindowText.WhatSummary(MusicMode.TurnDown, 15));
        Assert.Equal("Pause", WindowText.WhatSummary(MusicMode.Pause, 15));
        Assert.Equal("It works", WindowText.TrySummary(true));
        foreach (var step in Enum.GetValues<SetupStep>().Where(s => s != SetupStep.Welcome))
            Assert.NotEmpty(WindowText.SetupStepName(step));
    }
}
