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
    public static string ChatGptHint(bool allowed, bool unrecognised) => ChatGptHint(allowed, unrecognised, MacHost.FollowChatGptChat);

    /// <param name="following">Whether the chat is read at all (<see cref="MacHost.FollowChatGptChat"/>).</param>
    public static string ChatGptHint(bool allowed, bool unrecognised, bool following) =>
        !following ? "Its Work mode and Codex are followed through the files Codex writes. Its Chat mode is not followed on a Mac yet."
        : unrecognised ? $"{WindowText.ChatGptLanguageTitle}{WindowText.ChatGptLanguageHint}"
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

    // ------------------------------------------------------------ the setup (Setup, SetupCard)
    // The Windows setup's words, less what is only true there: the Claude app is a Mac's, it
    // waits in the menu bar, and the players are Spotify and Apple Music, which macOS asks
    // about the first time.

    public const string WhereDesktop = "The Claude app for Mac, set to English";

    public const string ConnectBody = "Everything stays on this Mac. Nothing is sent over the network.";

    public const string LoginHint = "So Viblyy is there after a restart. It waits in the menu bar";

    /// <summary>Claude Desktop in the setup: English, and the Accessibility permission, which is the one thing to allow.</summary>
    public static (string Hint, bool Ok) DesktopSetup(bool allowed, string? locale) =>
        locale is not null && !ClaudeLanguage.IsEnglish(locale) ? (WindowText.DesktopSetup(ClaudeLanguage.Name(locale)), false)
        : allowed ? (WindowText.DesktopSetup(null), true)
        : ("macOS has to allow Viblyy under Privacy & Security → Accessibility. Viblyy looks for the stop button and nothing else", false);

    public static string TryBody(DuckAt at, MusicMode mode) =>
        WindowText.TryBody(at, mode).Replace("Play music in any app,", "Play music in Spotify, Apple Music or a Chrome tab,", StringComparison.Ordinal) +
        " The first time, macOS asks whether Viblyy may control the player: choose OK.";

    /// <summary>
    /// The window's sentence over the last step's two halves (the Windows window's
    /// <see cref="WindowText.TryLead"/>), with macOS's question, which comes in this step.
    /// </summary>
    public static string TryLead(DuckAt at, MusicMode mode) =>
        WindowText.TryLead(at, mode) + " The first time, macOS asks whether Viblyy may control the player: choose OK.";

    /// <summary>Where to play it on a Mac, until one of the players says it is playing; then which.</summary>
    public static string TryPlayDetail(string? playing) =>
        playing is null ? "In Spotify, Apple Music or a Chrome tab" : WindowText.TryPlayDetail(playing);

    public static string TrySlow(SetupUses uses, bool hooksInstalled) =>
        "Nothing yet? The music has to play in Spotify or Apple Music, or in a Chrome tab once the extension is linked. " +
        "If macOS asked whether Viblyy may control the player and the answer was no, turn it on under Privacy & Security → Automation." +
        (uses.Code && !hooksInstalled ? " Claude Code isn't connected yet: go back a step to connect it." : "");

    public const string DoneBody = "That's all. Viblyy keeps running in the menu bar, also when this window is closed.";
}
