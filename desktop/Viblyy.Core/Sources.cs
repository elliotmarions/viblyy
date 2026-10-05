namespace Viblyy;

/// <summary>
/// The names a signal's source and session go by, for the sources whose watcher is written
/// per platform: the Claude Desktop window, the ChatGPT window and the browser's native host.
/// The tracker and the texts tell those sessions apart by these names, and they are the same
/// on every platform, so they live here and the watchers point at them.
/// </summary>
public static class Sources
{
    /// <summary>Claude Desktop, read from its window (ClaudeDesktopWatcher).</summary>
    public const string ClaudeDesktop = "claude-desktop";

    /// <summary>Claude Desktop's chat: one session, as there is one window to read.</summary>
    public const string ClaudeDesktopChat = "chat";

    /// <summary>Claude Desktop's Code tab, read from the same window.</summary>
    public const string ClaudeDesktopCode = "code";

    /// <summary>The ChatGPT app's window: one session for its Chat mode (ChatGptWatcher).</summary>
    public const string ChatGptWindow = "chat";

    /// <summary>The extension, through Chrome's native messaging host (NativeHost).</summary>
    public const string Browser = "browser";
}

/// <summary>
/// Claude Desktop's buttons by the names its accessibility tree gives them, in English: what
/// the Windows watcher finds through UI Automation and the macOS one through the Accessibility
/// API. Measured on Windows (docs/desktop.md, D5 and 2026-09-27 for the Code tab); the app is
/// the same Electron page on the Mac, and the names there are to be confirmed by
/// tools/macos-probe/ax.swift.
/// </summary>
public static class ClaudeDesktopLabels
{
    /// <summary>The chat's stop button: there from the send to the end of the answer.</summary>
    public const string Stop = "Stop response";

    /// <summary>The chat's send button: on while there is text in the box.</summary>
    public const string Send = "Send message";

    /// <summary>The Code tab's stop button.</summary>
    public const string CodeStop = "Stop";

    /// <summary>The Code tab's send button.</summary>
    public const string CodeSend = "Send";
}
