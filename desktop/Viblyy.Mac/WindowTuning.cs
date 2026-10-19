using System.Globalization;

namespace Viblyy.Mac;

/// <summary>
/// The numbers and names a window watcher reads by — Claude Desktop's and the ChatGPT app's —
/// which on the Mac are the Windows answers until they have been measured (docs/macos.md,
/// "Claude Desktop on the Mac" and "The ChatGPT app on the Mac"). So that a session with a Mac
/// can try another name or another number without a new build, each can be set in
/// <c>settings.json</c> beside the log, and is read when the app starts. For Claude Desktop
/// under <c>ClaudeDesktop.</c>, for the ChatGPT app under <c>ChatGpt.</c>:
///
/// <code>
/// "ClaudeDesktop.StopLabels":     ["Stop response"]
/// "ClaudeDesktop.SendLabels":     ["Send message"]
/// "ClaudeDesktop.CodeStopLabels": ["Stop"]
/// "ClaudeDesktop.CodeSendLabels": ["Send"]
/// "ClaudeDesktop.ButtonRoles":    ["AXButton", "AXMenuButton", "AXPopUpButton"]
/// "ClaudeDesktop.LookMs":         500
/// "ClaudeDesktop.TypingLookMs":   150
/// "ClaudeDesktop.Cpu":            "0.2,3,0.15,5,2"
/// "ClaudeDesktop.Covered":        "shown"
/// "ClaudeDesktop.Minimised":      "still"
/// </code>
///
/// <c>Cpu</c> is <see cref="MinimisedAnswer.Shape"/> in its own order: the streaming band's
/// floor and ceiling and the quiet level, in percent of the whole machine, then the seconds
/// of streaming and of quiet. <c>Covered</c> is what a window behind others counts as:
/// <c>shown</c>, or <c>still</c> for a tree that stands still there (<see cref="CoveredAs"/>).
/// <c>Minimised</c> is the same question for a minimised window: <c>still</c>, or <c>read</c>
/// for an app whose tree goes on moving there (<see cref="MinimisedAs"/>).
/// A value that cannot be read is the default, and the log says which were taken from the
/// file. What a measurement settles goes into the code; this is not a setting for people.
/// </summary>
public sealed record WindowTuning(
    IReadOnlyList<string> StopLabels,
    IReadOnlyList<string> SendLabels,
    IReadOnlyList<string> CodeStopLabels,
    IReadOnlyList<string> CodeSendLabels,
    IReadOnlyList<string> ButtonRoles,
    TimeSpan Look,
    TimeSpan TypingLook,
    MinimisedAnswer.Shape Cpu,
    CoveredAs Covered,
    MinimisedAs Minimised)
{
    public const string ClaudePrefix = "ClaudeDesktop.";
    public const string ChatGptPrefix = "ChatGpt.";

    private static readonly string[] Buttons = ["AXButton", "AXMenuButton", "AXPopUpButton"];

    /// <summary>
    /// Claude Desktop's CPU with no window shown, on a Mac: the Windows band and quiet level,
    /// and two seconds of quiet where Windows has three. Measured 2026-10-05 on an M3 with
    /// eight cores, the chat closed, hidden and with the screen locked (macos.md): it streamed
    /// at 0.14–0.97 % and idled at 0.03–0.19 %, with single seconds of 0.25–0.27 % in the
    /// idle. Those broke a run of three twice in one turn, and the music went down 13 s after
    /// the answer, well after the phone had said so. With two, the end came 2–5 s after the
    /// answer in two turns, and replayed over the day's six turns with no window shown, two
    /// never ended one before its last second of work. Six turns on one Mac, and the
    /// stream's floor is close to the quiet level: the next measurement may move this.
    /// </summary>
    public static readonly MinimisedAnswer.Shape ClaudeCpu = MinimisedAnswer.Claude with { Quiet = 2 };

    /// <summary>Claude Desktop, with the names measured on Windows (ClaudeDesktopLabels) and the Mac's own CPU.</summary>
    public static readonly WindowTuning Claude = new(
        [ClaudeDesktopLabels.Stop],
        [ClaudeDesktopLabels.Send],
        [ClaudeDesktopLabels.CodeStop],
        [ClaudeDesktopLabels.CodeSend],
        Buttons,
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(150),
        ClaudeCpu,
        CoveredAs.Shown,
        MinimisedAs.Still);

    /// <summary>
    /// The ChatGPT app, with the names measured on Windows (<see cref="ChatGptShapes"/>), which
    /// the Mac app has too since it is Chromium: "Skicka" was found there on 2026-10-19. Its
    /// tree stands still behind another window as Chromium's does, so covered is read off the
    /// CPU as minimised is, by the renderers' own shape measured on the Mac that day
    /// (<see cref="ChatGptShapes.MacRendererCpuFor"/>). There is no Code tab; those two lists
    /// are empty.
    /// </summary>
    public static readonly WindowTuning ChatGpt = new(
        ChatGptShapes.StopLabels,
        ChatGptShapes.SendLabels,
        [],
        [],
        Buttons,
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(150),
        ChatGptShapes.MacRendererCpuFor(Environment.ProcessorCount),
        CoveredAs.Still,
        MinimisedAs.Still);

    /// <summary>The names in the file that were read, for the log: a number that is not the code's should not be a surprise later.</summary>
    public IReadOnlyList<string> FromFile { get; init; } = [];

    public static WindowTuning ReadClaude() => ReadClaude(SettingsStore.Current);
    public static WindowTuning ReadClaude(ISettingsStore store) => Read(store, ClaudePrefix, Claude);
    public static WindowTuning ReadChatGpt() => ReadChatGpt(SettingsStore.Current);
    public static WindowTuning ReadChatGpt(ISettingsStore store) => Read(store, ChatGptPrefix, ChatGpt);

    public static WindowTuning Read(ISettingsStore store, string prefix, WindowTuning d)
    {
        var taken = new List<string>();

        object? Get(string name)
        {
            try { return store.Get(prefix + name); }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
        }

        IReadOnlyList<string> Names(string name, IReadOnlyList<string> otherwise)
        {
            if (Get(name) is not string[] names) return otherwise;
            var kept = names.Where(n => !string.IsNullOrWhiteSpace(n)).ToArray();
            if (kept.Length == 0) return otherwise;
            taken.Add(name);
            return kept;
        }

        TimeSpan Ms(string name, TimeSpan otherwise)
        {
            // No look more often than 50 ms, none rarer than 5 s: outside that the watcher is
            // either a load on the app or no watcher.
            if (Get(name) is not int ms || ms < 50 || ms > 5000) return otherwise;
            taken.Add(name);
            return TimeSpan.FromMilliseconds(ms);
        }

        var cpu = d.Cpu;
        if (ParseShape(Get("Cpu") as string) is { } shape)
        {
            cpu = shape;
            taken.Add("Cpu");
        }
        var covered = d.Covered;
        if (Get("Covered") as string is { } word && ParseCovered(word) is { } how)
        {
            covered = how;
            taken.Add("Covered");
        }
        var minimised = d.Minimised;
        if (Get("Minimised") as string is { } minimisedWord && ParseMinimised(minimisedWord) is { } minimisedHow)
        {
            minimised = minimisedHow;
            taken.Add("Minimised");
        }

        return new WindowTuning(
            Names("StopLabels", d.StopLabels),
            Names("SendLabels", d.SendLabels),
            Names("CodeStopLabels", d.CodeStopLabels),
            Names("CodeSendLabels", d.CodeSendLabels),
            Names("ButtonRoles", d.ButtonRoles),
            Ms("LookMs", d.Look),
            Ms("TypingLookMs", d.TypingLook),
            cpu,
            covered,
            minimised)
        { FromFile = taken };
    }

    /// <summary>"0.2,3,0.15,5,3", or null for anything that is not five numbers that make a band.</summary>
    public static MinimisedAnswer.Shape? ParseShape(string? text)
    {
        var parts = text?.Split(',', StringSplitOptions.TrimEntries);
        if (parts is not { Length: 5 }) return null;
        if (!Number(parts[0], out var from) || !Number(parts[1], out var to) || !Number(parts[2], out var quietAt)) return null;
        if (!int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var plateau)) return null;
        if (!int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var quiet)) return null;
        if (from < 0 || to <= from || quietAt < 0 || quietAt > from || plateau < 1 || quiet < 1) return null;
        return new MinimisedAnswer.Shape(from, to, quietAt, plateau, quiet);

        static bool Number(string s, out double value) =>
            double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    public static CoveredAs? ParseCovered(string word) => word switch
    {
        "shown" => CoveredAs.Shown,
        "still" => CoveredAs.Still,
        _ => null,
    };

    public static MinimisedAs? ParseMinimised(string word) => word switch
    {
        "still" => MinimisedAs.Still,
        "read" => MinimisedAs.Read,
        _ => null,
    };

    /// <summary>One line for the log and for <c>viblyy look</c>.</summary>
    public string Describe() => FromFile.Count == 0
        ? "the code's own names and numbers"
        : $"from settings.json: {string.Join(", ", FromFile)}";
}

/// <summary>What a window behind other windows counts as.</summary>
public enum CoveredAs
{
    /// <summary>Its tree moves as when it is in front: the Windows answer for Claude Desktop.</summary>
    Shown,

    /// <summary>
    /// Its tree may stand still, as the ChatGPT app's did on Windows: the button is still read,
    /// and the CPU may end the turn (<see cref="StopButtonTurns.Observe"/>, <c>covered</c>).
    /// </summary>
    Still,
}

/// <summary>What a minimised window counts as.</summary>
public enum MinimisedAs
{
    /// <summary>Its tree stands still, as a Chromium window's does: nothing is read, and the cache or the CPU ends the turn.</summary>
    Still,

    /// <summary>Its tree goes on moving, as an app drawn by macOS itself may: it is read as if it were shown.</summary>
    Read,
}
