namespace Viblyy;

/// <summary>
/// What the ChatGPT app's window is read by, shared by the Windows and the macOS watcher: its
/// two buttons' names and how its CPU looks while it streams and idles. Measured on Windows
/// 2026-09-28 (architecture.md, "The ChatGPT app for Windows"); the Mac app is another
/// program, and its numbers are these until it has been measured (docs/macos.md).
/// </summary>
public static class ChatGptShapes
{
    /// <summary>The stop button, in Swedish and in English, both measured on Windows.</summary>
    public static readonly string[] StopLabels = ["Stoppa", "Stop"];

    /// <summary>The send button: "Skicka" and "Send", both measured on Windows.</summary>
    public static readonly string[] SendLabels = ["Skicka", "Send"];

    /// <summary>
    /// The app's CPU behind another window on <paramref name="cores"/> logical processors. The
    /// numbers were measured on four, where 2.5 % of the machine is 100 ms of CPU a second.
    /// The rule is held in milliseconds, so the same work reads the same on eight cores, where
    /// it is half the share.
    /// </summary>
    public static MinimisedAnswer.Shape CpuFor(int cores) => InMilliseconds(cores, streamingFrom: 100, streamingTo: 1200, quietAt: 96, plateau: 5, quiet: 3);

    /// <summary>
    /// The app's CPU minimised on <paramref name="cores"/> logical processors. Quiet is one
    /// scheduler tick a second (15.6 ms), 0.39 % on the four cores it was measured on.
    /// </summary>
    public static MinimisedAnswer.Shape MinimisedCpuFor(int cores) => InMilliseconds(cores, streamingFrom: 20, streamingTo: 1200, quietAt: 16, plateau: 2, quiet: 3);

    /// <summary>A rule in CPU milliseconds a second, as the share of the machine the samples come in.</summary>
    private static MinimisedAnswer.Shape InMilliseconds(int cores, double streamingFrom, double streamingTo, double quietAt, int plateau, int quiet)
    {
        var onePercent = Math.Max(1, cores) * 10.0;   // 1 % of the machine for a second, in ms
        return new(streamingFrom / onePercent, streamingTo / onePercent, quietAt / onePercent, plateau, quiet);
    }
}
