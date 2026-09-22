namespace Viblyy.Tests;

/// <summary>
/// The Code tab's answer, from the list as it was measured on 2026-09-22: the working row at
/// the bottom, asides of 23–73 px between tool rows, and an answer that appears whole.
/// </summary>
public class CodeTabAnswersTests
{
    private readonly CodeTabAnswers _answers = new();

    private static TailItem Boundary => new(TailKind.Boundary, 31);
    private static TailItem Tool => new(TailKind.Tool, 26);
    private static TailItem Working => new(TailKind.Working, 26);
    private static TailItem Line(double h = 23) => new(TailKind.Content, h);
    private static TailItem List => new(TailKind.Content, 81, Block: true);

    private string? Look(params TailItem[] children) => _answers.Observe(true, children);

    [Fact]
    public void The_working_row_alone_is_nothing()
    {
        Assert.Null(Look(Boundary, Working));
    }

    [Fact]
    public void An_aside_before_a_tool_is_not_the_answer()
    {
        Assert.Null(Look(Boundary, Tool, Line(73), Working));
        Assert.Null(Look(Boundary, Tool, Line(73), Tool, Working));
    }

    [Fact]
    public void Text_taller_than_an_aside_after_the_last_tool_is_the_answer()
    {
        Look(Boundary, Tool, Working);

        Assert.Equal("answer", Look(Boundary, Tool, Line(73), Line(48), Line(23), Working));
    }

    [Fact]
    public void A_list_after_the_last_tool_is_the_answer_however_short()
    {
        Assert.Equal("answer", Look(Boundary, Tool, Line(), List, Working));
    }

    [Fact]
    public void The_answer_is_said_once()
    {
        Look(Boundary, Tool, Line(200), Working);

        Assert.Null(Look(Boundary, Tool, Line(200), Line(73), Working));
    }

    [Fact]
    public void Text_before_the_turn_does_not_count()
    {
        Assert.Null(Look(Line(400), List, Boundary, Working));
    }

    [Fact]
    public void A_tool_after_the_answer_takes_it_back_and_the_next_answer_is_said_again()
    {
        Assert.Equal("answer", Look(Boundary, Tool, Line(200), Working));

        Assert.Equal("working", Look(Boundary, Tool, Line(200), Tool, Working));
        Assert.Equal("answer", Look(Boundary, Tool, Line(200), Tool, Line(150), Working));
    }

    [Fact]
    public void Nothing_is_read_while_the_bottom_of_the_list_is_not_rendered()
    {
        Assert.Null(Look(Tool, Line(400), List));
    }

    [Fact]
    public void A_turn_that_ended_forgets_its_answer()
    {
        Look(Boundary, Tool, Line(200), Working);
        Assert.Null(_answers.Observe(false, []));
        Assert.False(_answers.Announced);

        Assert.Equal("answer", Look(Boundary, Line(200), Working));
    }

    [Fact]
    public void Fewer_tools_than_before_is_a_new_turn_and_says_no_working()
    {
        Look(Boundary, Tool, Tool, Line(200), Working);

        Assert.Null(Look(Boundary, Working));
        Assert.Equal("answer", Look(Boundary, Line(300), Working));
    }
}
