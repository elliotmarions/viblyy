namespace Viblyy.Mac.Tests;

/// <summary>
/// The end of a chat answer with no window shown, read off Claude Desktop's CPU on a Mac:
/// two turns of 2026-10-05 on an M3, second by second from Viblyy's own log (macos.md).
/// </summary>
public sealed class ClaudeCpuTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 5, 15, 0, 0, TimeSpan.Zero);

    /// <summary>Feeds one sample a second; the second an end came, or null.</summary>
    private static int? Feed(MinimisedAnswer answer, params double[] cpu)
    {
        for (var i = 0; i < cpu.Length; i++)
            if (answer.Sample(cpu[i], T0.AddSeconds(i))) return i;
        return null;
    }

    // The screen locked at the send, 15:19:29. The answer ended in second 30, the 1.87.
    private static readonly double[] Locked =
    [
        1.92, 0.64, 0.31, 8.46, 0.06, 0.12, 0.13, 1.15, 0.38, 0.38, 0.58, 0.57, 0.34, 0.46, 0.39, 0.5, 0.5,
        0.37, 0.45, 0.47, 0.37, 0.38, 0.46, 0.49, 0.48, 0.36, 0.42, 0.37, 0.41, 0.23, 1.87,
        0.25, 0.07, 0.12, 0.25, 0.04, 0.27, 0.25, 0.04, 0.03, 0.05,
    ];

    // 1500 words with the screen locked, 15:25:58: seventeen seconds of thinking, 58 of
    // streaming as low as 0.14, and the end in second 78, the 9.85.
    private static readonly double[] Long =
    [
        1.61, 0.49, 0.38, 7.29, 0.1, 0.05, 0.1, 0.08, 0.11, 0.11, 0.1, 0.19, 0.17, 0.24, 0.09, 0.09, 0.1, 0.08, 0.08, 0.08,
        0.64, 0.27, 0.29, 0.23, 0.31, 0.35, 0.36, 0.27, 0.27, 0.35, 0.21, 0.42, 0.97, 0.23, 0.16, 0.2, 0.17, 0.53, 0.4,
        0.28, 0.31, 0.16, 0.37, 0.19, 0.16, 0.28, 0.18, 0.14, 0.18, 0.2, 0.17, 0.18, 0.43, 0.21, 0.3, 0.31, 0.19, 0.32,
        0.21, 0.68, 0.21, 0.65, 0.16, 0.76, 0.38, 0.07, 0.3, 0.4, 0.21, 0.3, 0.16, 0.31, 0.23, 0.73, 0.29, 0.21, 0.34,
        0.25, 9.85, 0.06, 0.16, 0.06, 0.04,
    ];

    [Fact]
    public void The_Macs_idle_breaks_three_quiet_seconds_and_not_two()
    {
        // Windows' three: 0.25 and 0.27 in the idle put the end ten seconds after the answer.
        Assert.Equal(40, Feed(new MinimisedAnswer(MinimisedAnswer.Claude), Locked));
        Assert.Equal(33, Feed(new MinimisedAnswer(WindowTuning.ClaudeCpu), Locked));
    }

    [Fact]
    public void A_long_answer_streaming_low_is_not_ended_before_it_is_done()
    {
        Assert.Equal(82, Feed(new MinimisedAnswer(WindowTuning.ClaudeCpu), Long));
    }

    [Fact]
    public void The_Macs_shape_is_Windows_but_for_the_quiet_seconds()
    {
        Assert.Equal(MinimisedAnswer.Claude with { Quiet = 2 }, WindowTuning.ClaudeCpu);
    }
}
