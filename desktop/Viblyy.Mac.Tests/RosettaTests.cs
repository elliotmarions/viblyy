namespace Viblyy.Mac.Tests;

/// <summary>
/// Viblyy for Intel on Apple silicon. The numbers are a probe's of 2026-10-20 on an M3, run
/// through Rosetta beside a native busy process (Rosetta).
/// </summary>
public sealed class RosettaTests
{
    [Fact]
    public void Under_Rosetta_a_tick_of_the_chip_is_125_3_ns() =>
        Assert.Equal(125.0 / 3, Rosetta.Scale(translated: true, 24_000_000), 9);

    [Fact]
    public void A_busy_second_read_through_Rosetta_is_a_second_again()
    {
        // 23,787,829 ticks in the second, which .NET under Rosetta took for nanoseconds.
        var read = TimeSpan.FromMilliseconds(23_787_829 / 1e6);
        Assert.InRange(read.TotalMilliseconds * Rosetta.Scale(true, 24_000_000), 980, 1000);
    }

    [Theory]
    [InlineData(false, 24_000_000L)]   // natively .NET is told 125/3 and is right already
    [InlineData(false, 0L)]            // an Intel Mac
    [InlineData(true, 0L)]             // the chip did not say: left as read rather than guessed
    [InlineData(true, 1_000_000_000L)] // a chip that ticks in nanoseconds
    public void Otherwise_times_are_left_as_read(bool translated, long ticksPerSecond) =>
        Assert.Equal(1.0, Rosetta.Scale(translated, ticksPerSecond));

    [Fact]
    public void Only_a_translated_copy_has_something_to_say()
    {
        Assert.Null(Rosetta.Body(false));
        Assert.Null(Rosetta.Line(false, 1));
        Assert.Contains("Apple silicon", Rosetta.Body(true));
        Assert.Contains(Rosetta.DownloadUrl, Rosetta.Line(true, 125.0 / 3));
        Assert.Contains("42 times low", Rosetta.Line(true, 1));
    }
}
