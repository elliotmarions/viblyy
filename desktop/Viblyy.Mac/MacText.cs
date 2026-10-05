namespace Viblyy.Mac;

/// <summary>
/// The words only the Mac's window says. Everything the two apps say alike is in WindowText;
/// these are about what a Mac asks of the person at it: the Accessibility permission, and
/// the question macOS puts the first time a player is turned down.
/// </summary>
public static class MacText
{
    public const string PlayersHint =
        "Turned down here. The first time, macOS asks whether Viblyy may control them. Music in Chrome follows through the Viblyy extension.";

    /// <summary>
    /// "Turn down to", in the Windows window's words less what a Mac does not do: there the
    /// music follows the slider while it is dragged, and here it is heard at the next answer.
    /// </summary>
    public static string LevelHint(int percent) => WindowText.DuckLevelHint(percent).Replace(". Drag to hear it", "", StringComparison.Ordinal);

    /// <summary>The Windows window's words for the theme, with a Mac's menu bar where Windows has a flyout.</summary>
    public static string ThemeHint(AppTheme theme) => WindowText.ThemeHint(theme).Replace(". The window and the flyout", "", StringComparison.Ordinal);

    /// <summary>What Settings says about Claude Desktop's window, allowed or not: the same promise both ways.</summary>
    /// <param name="locale">
    /// Claude Desktop's language (ClaudeLanguage), null where it has never run. In any other
    /// than English its buttons are not found, and that is said before anything else, as the
    /// Windows window says it.
    /// </param>
    public static string DesktopHint(bool allowed, string? locale) =>
        locale is not null && !ClaudeLanguage.IsEnglish(locale)
            ? $"{WindowText.LanguageTitle}{WindowText.LanguageHint(ClaudeLanguage.Name(locale))}"
            : DesktopHint(allowed);

    public static string DesktopHint(bool allowed) => allowed
        ? "Followed through its window. Viblyy looks for the stop button and nothing else; the chat is never read."
        : "To follow Claude Desktop, macOS has to allow Viblyy under Privacy & Security → Accessibility. Viblyy looks for the stop button and nothing else; the chat is never read.";

    /// <summary>
    /// What Settings says about the ChatGPT app: its chat is read from its window under the
    /// same permission as Claude Desktop's, and its Work mode needs none. When its buttons
    /// have not been found, that is said in the Windows window's words.
    /// </summary>
    public static string ChatGptHint(bool allowed, bool unrecognised) =>
        unrecognised ? $"{WindowText.ChatGptLanguageTitle}{WindowText.ChatGptLanguageHint}"
        : allowed ? "Its chat is followed through its window, the same way as Claude Desktop. Its Work mode and Codex are followed through the files Codex writes."
        : "Its Work mode and Codex are followed through the files Codex writes. Its chat is followed once Viblyy is allowed under Accessibility, above.";

    /// <summary>
    /// The Now page's one next step (Tips), less the one about the taskbar: a Mac's menu bar
    /// shows Viblyy's icon all along, and there is nothing to drag it onto.
    /// </summary>
    public static Tip? NextTip(SetupUses uses, bool hooksInstalled, bool browserLinked, DuckAt duckAt, int allAnswers) =>
        Tips.Next(uses, hooksInstalled, browserLinked, duckAt, allAnswers, Tips.ReadClosed()) is { } tip && tip != Tip.Taskbar ? tip : null;

    /// <summary>The name a player goes by in the window: Apple Music's process is called Music.</summary>
    public static string PlayerName(string name) => name == "Music" ? "Apple Music" : name;
}
