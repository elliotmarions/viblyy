namespace Viblyy.Mac;

/// <summary>What a line of the menu does when chosen. None is a line that only says something.</summary>
public enum MenuDo { None, BringBack, Resume, Pause, FollowAll, FollowOnly, SignIn, Download, OpenNow, OpenSettings, Quit }

/// <summary>One line of the menu bar's menu: a separator when <see cref="Text"/> is empty.</summary>
public sealed record MenuLine(string Text, MenuDo Do = MenuDo.None, string? Key = null, bool Checked = false, IReadOnlyList<MenuLine>? Under = null)
{
    public static readonly MenuLine Separator = new("");

    public bool IsSeparator => Text.Length == 0;

    /// <summary>Only says something: shown greyed, as a Mac menu shows a line that cannot be chosen.</summary>
    public bool Enabled => Do != MenuDo.None || Under is not null;

    /// <summary>The pause chosen, for <see cref="MenuDo.Pause"/>.</summary>
    public WindowText.PauseChoice Choice { get; init; }
}

/// <summary>
/// The menu that opens from Viblyy's icon in the menu bar: the Windows flyout's few things for
/// two seconds — the state of the music, the player and its level, the hand that brings it
/// back, a pause, the sessions — then the way into the window, and Quit.
///
/// A Mac's menu bar item opens a menu, and Avalonia gives its icon nothing else: no click to
/// open a panel of one's own under it. So the flyout is a menu here, in a Mac's own look, and
/// "Open Viblyy" is the window with everything else. Built here as lines, without a desktop,
/// so what it says is tested; MenuBarApp turns them into the native menu.
/// </summary>
public static class MenuBarMenu
{
    /// <summary>As many sessions as the flyout lists; the window has the rest.</summary>
    public const int ListedSessions = 4;

    public static IReadOnlyList<MenuLine> Build(TrackerView view, DateTimeOffset now, string? player, bool signInNeeded, AccountStatus account, string? newVersion)
    {
        var lines = new List<MenuLine> { new(WindowText.Title(view, now)) };
        var why = WindowText.Why(view, now);
        if (why.Bold is { } who) lines.Add(new($"{who}{FirstSentence(why.Rest)}"));
        if (player is not null) lines.Add(new($"{player} at {WindowText.Level(view.Ducked)}"));

        var paused = view.IsPaused(now);
        if (paused) lines.Add(new("Resume Viblyy", MenuDo.Resume));
        else
        {
            if (view.Ducked) lines.Add(new("Music back up now", MenuDo.BringBack));
            lines.Add(new("Pause Viblyy", Under: [.. Enum.GetValues<WindowText.PauseChoice>().Select(c => new MenuLine(WindowText.Label(c), MenuDo.Pause) { Choice = c })]));
        }

        lines.Add(MenuLine.Separator);
        if (view.Sessions.Count == 0) lines.Add(new("No session yet"));
        foreach (var s in view.Sessions.Take(ListedSessions))
            lines.Add(new($"{TrayText.Name(s)} — {(s.Phase == SessionPhase.Waiting ? "Waiting for approval" : WindowText.Phase(s.Phase))}"));
        if (view.Sessions.Count > ListedSessions) lines.Add(new(WindowText.Earlier(view.Sessions.Count - ListedSessions).Replace("earlier", "more", StringComparison.Ordinal)));
        // Which sessions move the music: all of them, or the one picked, as on Windows.
        if (view.Sessions.Count > 0)
        {
            List<MenuLine> follow = [new("Every session", MenuDo.FollowAll, Checked: view.LockedTo is null), MenuLine.Separator];
            follow.AddRange(view.Sessions.Select(s => new MenuLine($"Only {TrayText.Name(s)}", MenuDo.FollowOnly, s.Key, view.LockedTo == s.Key)));
            lines.Add(new("Follow", Under: follow));
        }

        lines.Add(MenuLine.Separator);
        if (signInNeeded) lines.Add(new(WindowText.AccountTitle(account), MenuDo.SignIn));
        if (newVersion is not null) lines.Add(new($"{newVersion} is out: download…", MenuDo.Download));
        lines.Add(new("Open Viblyy", MenuDo.OpenNow));
        lines.Add(new("Settings…", MenuDo.OpenSettings));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Quit Viblyy", MenuDo.Quit));
        return lines;
    }

    /// <summary>" answered in Claude Code." from " answered in Claude Code. The music comes back when…": a menu line is one line.</summary>
    private static string FirstSentence(string rest)
    {
        var end = rest.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? rest : rest[..(end + 1)];
    }
}
