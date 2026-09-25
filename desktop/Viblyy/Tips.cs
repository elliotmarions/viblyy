using Microsoft.Win32;

namespace Viblyy;

/// <summary>The suggestions the Now page can make, one at a time, in the order they matter.</summary>
public enum Tip { ConnectCode, LinkChrome, AsItArrives, Taskbar }

/// <summary>
/// The card at the top of the Now page: the one next step that would make Viblyy work better
/// for this person, and nothing once there is none. Wispr Flow's home puts one such card
/// first; here it is the step someone missed in the setup or has not met yet.
///
/// Each can be closed and then stays closed, kept in <c>HKCU\Software\Viblyy\TipsClosed</c>.
/// Which one shows is decided here without a desktop.
/// </summary>
public static class Tips
{
    private const string ClosedValue = "TipsClosed";

    /// <summary>Enough answers that "When it's done" has been lived with, so another way can be offered.</summary>
    public const int AnswersBeforeAsItArrives = 20;

    /// <summary>The first tip that applies and has not been closed, or none.</summary>
    public static Tip? Next(SetupUses uses, bool hooksInstalled, bool browserLinked, DuckAt duckAt, int allAnswers, IReadOnlySet<Tip> closed)
    {
        bool Open(Tip t) => !closed.Contains(t);
        if (uses.Code && !hooksInstalled && Open(Tip.ConnectCode)) return Tip.ConnectCode;
        if (uses.Browser && !browserLinked && Open(Tip.LinkChrome)) return Tip.LinkChrome;
        if (uses.Code && hooksInstalled && duckAt == DuckAt.WhenDone && allAnswers >= AnswersBeforeAsItArrives && Open(Tip.AsItArrives))
            return Tip.AsItArrives;
        if (allAnswers >= 1 && Open(Tip.Taskbar)) return Tip.Taskbar;
        return null;
    }

    public static string Word(Tip t) => t switch
    {
        Tip.ConnectCode => "connect-code",
        Tip.LinkChrome => "link-chrome",
        Tip.AsItArrives => "as-it-arrives",
        _ => "taskbar",
    };

    public static IReadOnlySet<Tip> ParseClosed(string? words) =>
        (words ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(w => Enum.GetValues<Tip>().Where(t => Word(t) == w))
            .ToHashSet();

    public static IReadOnlySet<Tip> ReadClosed()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Prefs.Key);
            return ParseClosed(key?.GetValue(ClosedValue) as string);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return new HashSet<Tip>();
        }
    }

    public static void Close(Tip tip)
    {
        var closed = ReadClosed().Append(tip).Distinct().Select(Word);
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Prefs.Key);
            key.SetValue(ClosedValue, string.Join(",", closed), RegistryValueKind.String);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }
}
