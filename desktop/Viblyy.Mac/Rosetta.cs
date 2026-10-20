namespace Viblyy.Mac;

/// <summary>
/// Whether this is Viblyy for Intel run through Rosetta 2 on Apple silicon, and what that does
/// to the CPU times read of other apps (<see cref="AppCpu"/>).
///
/// Measured 2026-10-20 with the published 0.1.1 x64 image on an M3 (macos.md): minimised, the
/// ChatGPT app's renderers read 0.00–0.05 % where the arm64 build read 0.3–1.3 %, so no end was
/// read off the CPU. A probe built for both chips showed why the same day, beside a native busy
/// process: proc_pid_rusage counts in the chip's ticks, 24,000,000 a second, for every process
/// and under Rosetta too, while mach_timebase_info tells a translated process 1/1 instead of
/// 125/3. .NET turns the ticks into time by the timebase it is told
/// (Process.TotalProcessorTime), so a busy second read as 24 ms, 42 times low. hw.tbfrequency
/// is not translated and said 24,000,000 there too, so the times are put right by it.
/// </summary>
public static class Rosetta
{
    public const string Title = "Viblyy for Apple silicon";
    public const string DownloadUrl = "https://download.viblyy.com/mac/Viblyy-arm64.dmg";

    /// <summary>Run through Rosetta 2. Never on an Intel Mac, where there is nothing to translate.</summary>
    public static bool Translated { get; } = OperatingSystem.IsMacOS() && Native.Translated();

    /// <summary>What a CPU time read of another process is multiplied by here.</summary>
    public static double CpuScale { get; } = Scale(Translated, Translated ? Native.TickFrequency() : 0);

    /// <summary>
    /// 125/3 for Apple silicon's 24 MHz under Rosetta. 1 natively, where .NET is told the true
    /// timebase, and 1 when the chip does not say, rather than a guess.
    /// </summary>
    public static double Scale(bool translated, long ticksPerSecond) =>
        translated && ticksPerSecond > 0 ? 1e9 / ticksPerSecond : 1;

    /// <summary>What Settings says, and null natively.</summary>
    public static string? Body(bool translated) => translated
        ? "This is Viblyy for Intel, run through Rosetta. The Apple silicon download is the one for this Mac, and works fully"
        : null;

    /// <summary>The same for the log at start, with what is done about the CPU times.</summary>
    public static string? Line(bool translated, double scale) => !translated ? null
        : $"Viblyy for Intel, run through Rosetta 2 on Apple silicon: the Apple silicon download works fully ({DownloadUrl}, or viblyy.com/mac). "
          + (scale != 1
              ? $"Other apps' CPU times are read x{scale:F2}, for the chip's ticks"
              : "Other apps' CPU times read about 42 times low, so an answer that ends minimised, covered or on another Space is missed");
}
