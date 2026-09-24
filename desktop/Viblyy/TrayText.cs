namespace Viblyy;

/// <summary>
/// Every word the tray shows, kept apart from the tray itself so it can be tested without a
/// desktop. A session is named by its folder: that is what a person recognises, and three
/// Claude Code sessions are three folders far more often than they are three of the same.
/// </summary>
public static class TrayText
{
    /// <summary>What Windows allows in a notification-area tooltip.</summary>
    public const int TooltipMax = 127;

    public static string Status(TrackerView view)
    {
        var status = view.Ducked
            ? Down(view)
            : view.Sessions.Count == 0
                ? "Music playing — no Claude session yet"
                : $"Music playing — following {Count(view.Sessions.Count)}";

        var locked = view.LockedTo is null ? null : view.Sessions.FirstOrDefault(s => s.Key == view.LockedTo);
        if (locked is not null) status += $" · only {Name(locked)}";
        return status;
    }

    public static string Tooltip(TrackerView view)
    {
        var text = $"Viblyy\n{Status(view)}";
        return text.Length <= TooltipMax ? text : text[..(TooltipMax - 1)] + "…";
    }

    /// <summary>One line in the session menu: the folder, what it is doing, and enough of the id to tell two in one folder apart.</summary>
    public static string Label(SessionInfo s)
    {
        var doing = s.Phase switch
        {
            SessionPhase.Working => "working",
            SessionPhase.Waiting => "waiting for approval",
            _ => "answered",
        };
        var id = string.IsNullOrEmpty(s.Session) || s.Source is ClaudeDesktopWatcher.Source or NativeHost.Source ? "" : $"  ({Short(s.Session)})";
        return $"{Name(s)} — {doing}{id}";
    }

    /// <summary>
    /// What a person calls the session: its folder for a terminal agent, and the program's
    /// name for the Claude Desktop chat, which has no folder to show.
    /// </summary>
    public static string Name(SessionInfo s) =>
        s.Cwd is not null ? Folder(s.Cwd)
        : s.Source == ClaudeDesktopWatcher.Source ? "Claude Desktop"
        : s.Source;

    public static string Short(string? session) =>
        string.IsNullOrEmpty(session) ? "-" : session.Length <= 8 ? session : session[..8];

    public static string Folder(string? cwd) =>
        string.IsNullOrEmpty(cwd) ? "-" : Path.GetFileName(cwd.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : cwd;

    private static string Down(TrackerView view)
    {
        var who = view.DuckedFor is null ? null : view.Sessions.FirstOrDefault(s => s.Key == view.DuckedFor);
        var down = WindowText.MusicDown(Prefs.ReadMode());
        if (who is null) return down;
        return who.Phase switch
        {
            SessionPhase.Waiting => $"{down} — {Name(who)} is waiting for your approval",
            SessionPhase.Working => $"{down} — {Name(who)} is answering",
            _ => $"{down} — {Name(who)} answered",
        };
    }

    private static string Count(int n) => n == 1 ? "1 session" : $"{n} sessions";
}
