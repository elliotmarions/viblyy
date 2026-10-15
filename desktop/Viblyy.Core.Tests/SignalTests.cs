namespace Viblyy.Tests;

public class SignalTests
{
    [Fact]
    public void A_signal_survives_the_trip_through_a_line()
    {
        var sent = new Signal("claude-code", "turn-end", "0b1c2d3e-session", @"C:\Users\someone\projekt\flow");

        Assert.True(Signal.TryParse(sent.ToLine(), out var read, out var error), error);
        Assert.Equal(sent, read);
    }

    [Fact]
    public void Absent_fields_are_left_out_rather_than_written_as_null()
    {
        var line = new Signal("claude-code", "turn-start").ToLine();

        Assert.DoesNotContain("session", line);
        Assert.DoesNotContain("cwd", line);
        Assert.True(Signal.TryParse(line, out var read, out _));
        Assert.Null(read.Session);
    }

    [Theory]
    [InlineData("turn-start")]
    [InlineData("turn-end")]
    [InlineData("waiting")]
    [InlineData("resumed")]
    [InlineData("session-end")]
    public void Each_of_the_five_words_is_accepted(string ev) =>
        Assert.True(Signal.TryParse(new Signal("claude-code", ev).ToLine(), out _, out _));

    [Theory]
    [InlineData("", "empty line")]
    [InlineData("   ", "empty line")]
    [InlineData("not json", "not JSON")]
    [InlineData("[1,2]", "not a JSON object")]
    [InlineData("""{"source":"claude-code","event":"turn-end"}""", "not version 1")]
    [InlineData("""{"v":2,"source":"claude-code","event":"turn-end"}""", "not version 1")]
    [InlineData("""{"v":"1","source":"claude-code","event":"turn-end"}""", "not version 1")]
    [InlineData("""{"v":1,"event":"turn-end"}""", "no source")]
    [InlineData("""{"v":1,"source":"claude-code","event":"stop"}""", "unknown event 'stop'")]
    [InlineData("""{"v":1,"source":"claude-code"}""", "unknown event ''")]
    public void A_wrong_line_is_refused_with_its_own_reason(string line, string reason)
    {
        Assert.False(Signal.TryParse(line, out var signal, out var error));
        Assert.Null(signal);
        Assert.Equal(reason, error);
    }

    [Fact]
    public void A_line_past_the_limit_is_refused_before_it_is_parsed()
    {
        var line = new Signal("claude-code", "turn-end", Cwd: new string('x', Signal.MaxLineLength)).ToLine();

        Assert.False(Signal.TryParse(line, out _, out var error));
        Assert.StartsWith("line longer than", error);
    }

    [Fact]
    public void A_count_of_tasks_survives_the_trip_and_none_is_left_out()
    {
        var sent = new Signal("claude-code", "turn-end", "0b1c2d3e-session", Tasks: 2);

        Assert.Contains("\"tasks\":2", sent.ToLine());
        Assert.True(Signal.TryParse(sent.ToLine(), out var read, out var error), error);
        Assert.Equal(sent, read);
        Assert.DoesNotContain("tasks", new Signal("claude-code", "turn-end", "0b1c2d3e-session").ToLine());
    }

    [Theory]
    [InlineData("\"two\"")]
    [InlineData("-1")]
    [InlineData("1.5")]
    public void A_count_that_is_not_one_is_left_out_and_the_signal_kept(string tasks)
    {
        var line = "{\"v\":1,\"source\":\"claude-code\",\"event\":\"turn-end\",\"tasks\":" + tasks + "}";

        Assert.True(Signal.TryParse(line, out var read, out var error), error);
        Assert.Null(read.Tasks);
    }
}
