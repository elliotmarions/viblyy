namespace Viblyy;

/// <summary>
/// What the icon in the notification area says without a click: the music playing, Claude
/// answering while it still plays, the music down, or Viblyy paused.
/// </summary>
public enum TrayState { Playing, Working, Down, Paused }

/// <summary>
/// Every word the tray shows, kept apart from the tray itself so it can be tested without a
/// desktop. A session is named by its folder: that is what a person recognises, and three
/// Claude Code sessions are three folders far more often than they are three of the same.
/// </summary>
public static class TrayText
{
    /// <summary>What Windows allows in a notification-area tooltip.</summary>
    public const int TooltipMax = 127;

    /// <summary>
    /// Paused first, since a pause holds whatever else is true; then the music down; then an
    /// answer on its way while the music still plays. The last is what makes the drop expected.
    /// </summary>
    public static TrayState State(TrackerView view, DateTimeOffset now) =>
        view.IsPaused(now) ? TrayState.Paused
        : view.Ducked ? TrayState.Down
        : Answering(view) is not null ? TrayState.Working
        : TrayState.Playing;

    /// <summary>
    /// The session writing an answer now, the latest first, among those that move the music:
    /// with one chosen under Follow, the others working says nothing about the music.
    /// </summary>
    public static SessionInfo? Answering(TrackerView view) =>
        view.Sessions
            .Where(s => s.Phase == SessionPhase.Working && (view.LockedTo is null || view.LockedTo == s.Key))
            .MaxBy(s => s.LastSeen);

    public static string Status(TrackerView view, DateTimeOffset? now = null)
    {
        if (now is { } n && view.IsPaused(n))
            return $"Paused {WindowText.PausedFor(view.PausedUntil!.Value, n, TimeZoneInfo.Local)} — the music stays up";

        var status = view.Ducked
            ? Down(view)
            : Answering(view) is { } who
                ? $"Music playing — {Name(who)} is answering"
                : view.Sessions.Count == 0
                    ? "Music playing — no Claude session yet"
                    : $"Music playing — following {Count(view.Sessions.Count)}";

        var locked = view.LockedTo is null ? null : view.Sessions.FirstOrDefault(s => s.Key == view.LockedTo);
        if (locked is not null) status += $" · only {Name(locked)}";
        return status;
    }

    /// <summary>
    /// What is happening first and the app's name after it: a hover is a glance, and a
    /// tooltip cut at Windows' limit should lose the name, not the news.
    /// </summary>
    public static string Tooltip(TrackerView view, DateTimeOffset? now = null)
    {
        const string name = "\nViblyy";
        var status = Status(view, now);
        if (status.Length + name.Length <= TooltipMax) return status + name;
        return status[..(TooltipMax - name.Length - 1)] + "…" + name;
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
        var id = string.IsNullOrEmpty(s.Session) || s.Source is Sources.ClaudeDesktop or Sources.Browser || s.Session == Sources.ChatGptWindow ? "" : $"  ({Short(s.Session)})";
        return $"{Name(s)} — {doing}{id}";
    }

    /// <summary>
    /// What a person calls the session: its folder for a terminal agent, and the program's
    /// name for the Claude Desktop chat and the ChatGPT app, which have no folder to show.
    /// </summary>
    public static string Name(SessionInfo s) =>
        s.Cwd is not null ? Folder(s.Cwd)
        : s.Source == Sources.ClaudeDesktop ? WindowText.ClaudeDesktop
        : s.Source == CodexRollout.ChatGptSource ? WindowText.ChatGpt
        : s.Source == CodexRollout.CodexSource ? WindowText.Codex
        : s.Source;

    public static string Short(string? session) =>
        string.IsNullOrEmpty(session) ? "-" : session.Length <= 8 ? session : session[..8];

    public static string Folder(string? cwd)
    {
        if (string.IsNullOrEmpty(cwd)) return "-";
        // Either separator on either system: GetFileName knows only its own system's, and a
        // folder written the other way (WSL, a test) would be shown whole.
        var trimmed = cwd.TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length > 0 ? name : cwd;
    }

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
