using System.Globalization;

namespace Viblyy.Mac;

/// <summary>
/// The numbers and names the Claude Desktop watcher reads by, which on the Mac are the Windows
/// answers until they have been measured (docs/macos.md, "Claude Desktop on the Mac"). So that
/// a session with a Mac can try another name or another number without a new build, each can
/// be set in <c>settings.json</c> beside the log, and is read when the app starts:
///
/// <code>
/// "ClaudeDesktop.StopLabels":     ["Stop response"]
/// "ClaudeDesktop.SendLabels":     ["Send message"]
/// "ClaudeDesktop.CodeStopLabels": ["Stop"]
/// "ClaudeDesktop.CodeSendLabels": ["Send"]
/// "ClaudeDesktop.ButtonRoles":    ["AXButton", "AXMenuButton", "AXPopUpButton"]
/// "ClaudeDesktop.LookMs":         500
/// "ClaudeDesktop.TypingLookMs":   150
/// "ClaudeDesktop.Cpu":            "0.2,3,0.15,5,3"
/// "ClaudeDesktop.Covered":        "shown"
/// </code>
///
/// <c>Cpu</c> is <see cref="MinimisedAnswer.Shape"/> in its own order: the streaming band's
/// floor and ceiling and the quiet level, in percent of the whole machine, then the seconds
/// of streaming and of quiet. <c>Covered</c> is what a window behind others counts as:
/// <c>shown</c>, or <c>still</c> for a tree that stands still there (<see cref="CoveredAs"/>).
/// A value that cannot be read is the default, and the log says which were taken from the
/// file. What a measurement settles goes into the code; this is not a setting for people.
/// </summary>
public sealed record ClaudeDesktopTuning(
    IReadOnlyList<string> StopLabels,
    IReadOnlyList<string> SendLabels,
    IReadOnlyList<string> CodeStopLabels,
    IReadOnlyList<string> CodeSendLabels,
    IReadOnlyList<string> ButtonRoles,
    TimeSpan Look,
    TimeSpan TypingLook,
    MinimisedAnswer.Shape Cpu,
    CoveredAs Covered)
{
    public const string Prefix = "ClaudeDesktop.";

    public static readonly ClaudeDesktopTuning Default = new(
        [ClaudeDesktopLabels.Stop],
        [ClaudeDesktopLabels.Send],
        [ClaudeDesktopLabels.CodeStop],
        [ClaudeDesktopLabels.CodeSend],
        ["AXButton", "AXMenuButton", "AXPopUpButton"],
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(150),
        MinimisedAnswer.Claude,
        CoveredAs.Shown);

    /// <summary>The names in the file that were read, for the log: a number that is not the code's should not be a surprise later.</summary>
    public IReadOnlyList<string> FromFile { get; init; } = [];

    public static ClaudeDesktopTuning Read() => Read(SettingsStore.Current);

    public static ClaudeDesktopTuning Read(ISettingsStore store)
    {
        var taken = new List<string>();

        object? Get(string name)
        {
            try { return store.Get(Prefix + name); }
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
            // either a load on Claude Desktop or no watcher.
            if (Get(name) is not int ms || ms < 50 || ms > 5000) return otherwise;
            taken.Add(name);
            return TimeSpan.FromMilliseconds(ms);
        }

        var d = Default;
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

        return new ClaudeDesktopTuning(
            Names("StopLabels", d.StopLabels),
            Names("SendLabels", d.SendLabels),
            Names("CodeStopLabels", d.CodeStopLabels),
            Names("CodeSendLabels", d.CodeSendLabels),
            Names("ButtonRoles", d.ButtonRoles),
            Ms("LookMs", d.Look),
            Ms("TypingLookMs", d.TypingLook),
            cpu,
            covered)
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

    /// <summary>One line for the log and for <c>viblyy look</c>.</summary>
    public string Describe() => FromFile.Count == 0
        ? "the code's own names and numbers"
        : $"from settings.json: {string.Join(", ", FromFile)}";
}

/// <summary>What a Claude Desktop window behind other windows counts as.</summary>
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
