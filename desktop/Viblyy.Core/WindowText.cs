namespace Viblyy;

/// <summary>A sentence with one name in it set in bold, the way the window writes who answered.</summary>
public sealed record Sentence(string? Bold, string Rest);

/// <summary>
/// Every word the window shows, kept apart from the window so it can be tested without a
/// desktop — the same split as <see cref="TrayText"/>, which names sessions the same way.
/// </summary>
public static class WindowText
{
    public const string ClaudeCode = "Claude Code";
    public const string ClaudeDesktop = "Claude Desktop";
    public const string ChatGpt = "ChatGPT";
    public const string Codex = "Codex";
    public const string BrowserMusic = "Music in Chrome";

    /// <summary>What connecting Claude Code does, said before the button is pressed.</summary>
    public const string ConnectHint =
        "One click adds Viblyy's hooks to Claude Code's settings. Anything already there stays as it is.";

    /// <summary>
    /// Music in a tab, through the extension's link. Not linked says where the switch is, since
    /// the extension's settings are the one place it can be turned on. Off is linked with the
    /// extension switched off in its popup, where it ignores every duck (BrowserSwitches).
    /// </summary>
    public static string BrowserHint(bool linked, bool off = false) =>
        off ? "The Viblyy extension is turned off in Chrome. Turn it on in its popup, and music in a Chrome tab follows Claude Desktop and Claude Code again."
        : linked ? "Music in a Chrome tab follows Claude Desktop and Claude Code too, through the Viblyy extension."
        : "For music in a Chrome tab: open the Viblyy extension's settings and turn on Link with Viblyy Desktop.";

    public static string BrowserStatus(bool linked, bool off = false) => off ? "Off in Chrome" : linked ? "Linked" : "Not linked";

    /// <summary>The start that could not get out of another app's package (<see cref="Container"/>), and what to do.</summary>
    public static string InsideTitle(string app) => $"Viblyy was started from inside {app}. ";

    public const string InsideHint =
        "Chrome can't find it from there. Quit, then start Viblyy from the Start menu or by double-clicking viblyy.exe.";

    /// <summary>
    /// Claude Desktop in another language than English (<see cref="ClaudeLanguage"/>): its
    /// buttons are found by their English names, so its chat is not followed.
    /// </summary>
    public const string LanguageTitle = "You need to use Claude in English. ";

    public static string LanguageHint(string language) =>
        $"Claude Desktop is set to {language}, and Viblyy only follows it in English. Change the language to English in Claude's settings.";

    public static string LanguageNotice(string language) =>
        $"You need to use Claude in English. Claude Desktop is set to {language}, so Viblyy can't follow its chat.";

    /// <summary>
    /// The ChatGPT app's Chat mode is followed by its buttons' English and Swedish names
    /// (ChatGptWatcher). Its Work mode is followed by Codex's files, in any language.
    /// </summary>
    public const string ChatGptLanguageTitle = "Use the ChatGPT app in English or Swedish. ";

    public const string ChatGptLanguageHint =
        "Viblyy can't find the ChatGPT app's buttons, so it doesn't follow its Chat mode. Its Work mode is followed in any language.";

    public const string ChatGptLanguageNotice =
        "Viblyy can't find the ChatGPT app's buttons. Use the app in English or Swedish, or Viblyy can't follow its Chat mode.";

    /// <summary>The Claude Desktop row in the setup: nothing to connect, but the language has to be English.</summary>
    public static string DesktopSetup(string? language) => language is null
        ? "Nothing to set up, as long as Claude is in English. Viblyy notices when an answer in the chat starts and ends"
        : $"Claude is set to {language}. Change it to English in Claude's settings, or Viblyy can't follow the chat";

    /// <summary>The choices for pausing, in the order the menu offers them.</summary>
    public enum PauseChoice { OneHour, UntilTomorrow, UntilResumed }

    public static string Label(PauseChoice c) => c switch
    {
        PauseChoice.OneHour => "For 1 hour",
        PauseChoice.UntilTomorrow => "Until tomorrow",
        _ => "Until I resume",
    };

    /// <summary>When a pause chosen now ends: an hour on, the coming midnight, or never.</summary>
    public static DateTimeOffset PauseUntil(PauseChoice c, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (c == PauseChoice.OneHour) return now.AddHours(1);
        if (c == PauseChoice.UntilResumed) return DateTimeOffset.MaxValue;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var midnight = local.Date.AddDays(1);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
    }

    /// <summary>"until 22:14", "until tomorrow", "until you resume it".</summary>
    public static string PausedFor(DateTimeOffset until, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (until == DateTimeOffset.MaxValue) return "until you resume it";
        var end = TimeZoneInfo.ConvertTime(until, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return end.Date == today ? $"until {end:HH:mm}" : "until tomorrow";
    }

    public static string Title(TrackerView view, DateTimeOffset? now = null) =>
        (now is { } n ? view.IsPaused(n) : view.PausedUntil is not null) ? "Paused"
        : view.Ducked ? MusicDown(Prefs.ReadMode())
        : view.Sessions.Count == 0 ? "Waiting for Claude"
        : "Music playing";

    /// <summary>How long the music has been down: "for 38 s", "for 4 min", "for 1 h 5 min".</summary>
    public static string Since(TimeSpan down) => $"for {Duration(down, seconds: true)}";

    public static Sentence Why(TrackerView view, DateTimeOffset? now = null, TimeZoneInfo? zone = null)
    {
        if (now is { } n && view.IsPaused(n))
            return new(null, $"Viblyy is paused {PausedFor(view.PausedUntil!.Value, n, zone ?? TimeZoneInfo.Local)}. Answers do not move the music until then.");

        if (view.Ducked)
        {
            var who = view.Sessions.FirstOrDefault(s => s.Key == view.DuckedFor);
            if (who is null) return new(null, "Claude answered. The music comes back when you send your next message.");
            var where = Where(who);
            return who.Phase switch
            {
                // Under AsItArrives an approval does not bring the music back: Claude goes on answering.
                SessionPhase.Waiting when view.DuckAt == DuckAt.WhenDone =>
                    new(TrayText.Name(who), $" is waiting for your approval{where}. The music comes back when you answer it."),
                SessionPhase.Waiting => new(TrayText.Name(who), $" is waiting for your approval{where}. The music comes back when you send your next message."),
                SessionPhase.Working => new(TrayText.Name(who), $" is answering{where}. The music comes back when you send your next message."),
                _ => new(TrayText.Name(who), $" answered{where}. The music comes back when you send your next message."),
            };
        }

        var working = view.Sessions.FirstOrDefault(s => s.Phase == SessionPhase.Working && Counts(view, s));
        if (working is not null)
        {
            var where = Where(working);
            if (IsBrowser(working))
                return new(TrayText.Name(working), $" is working{where}. The music follows the extension's setting.");
            return AsItArrives(view, working)
                ? new(TrayText.Name(working), $" is working{where}. The music {GoesDown(Prefs.ReadMode())} as the answer appears.")
                : new(TrayText.Name(working), $" is working{where}. The music {GoesDown(Prefs.ReadMode())} when the answer is ready.");
        }

        return view.Sessions.Count == 0
            ? new(null, $"The music {GoesDown(Prefs.ReadMode())} when Claude has answered, and comes back the moment you send.")
            : new(null, $"The music {GoesDown(Prefs.ReadMode())} when the next answer is ready.");
    }

    /// <summary>
    /// The sentence under the window's title, cut to who: what brings the music back is the
    /// same every time, and the page shows it happen (Elliot, 2026-10-09). Nothing at all
    /// while the music plays and no session is working. The whole sentence while no session
    /// has been seen: it is then the only thing on the page that says what Viblyy does.
    /// </summary>
    public static Sentence WhyShort(TrackerView view, DateTimeOffset? now = null, TimeZoneInfo? zone = null)
    {
        var why = Why(view, now, zone);
        var paused = now is { } n && view.IsPaused(n);
        if (why.Bold is null && !paused && !view.Ducked) return view.Sessions.Count == 0 ? why : new(null, "");
        var end = why.Rest.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? why : why with { Rest = why.Rest[..(end + 1)] };
    }

    /// <summary>
    /// The mode only reaches Claude Code, whose answer is seen being written to its transcript.
    /// Claude Desktop's chat, the ChatGPT app and Codex go on ducking when the answer is done.
    /// </summary>
    private static bool AsItArrives(TrackerView view, SessionInfo s) => view.DuckAt == DuckAt.AsItArrives && IsClaudeCode(s);

    /// <summary>The line under "When the music goes down" in Settings.</summary>
    public static string DuckAtHint(DuckAt mode) => mode == DuckAt.AsItArrives
        ? "When Claude Code's answer is written. The chat: when it's done"
        : "When the answer is ready, so the drop tells you. Back up when you send";

    /// <summary>Who a dip on the curve is named after: the folder, or the chat.</summary>
    public static string Who(TrackerView view) =>
        view.Sessions.FirstOrDefault(s => s.Key == view.DuckedFor) is { } who ? TrayText.Name(who) : "Claude";

    public static string Surface(SessionInfo s) =>
        IsDesktop(s) ? ClaudeDesktop : IsBrowser(s) ? Browser : IsChatGpt(s) ? ChatGpt : IsCodex(s) ? Codex : ClaudeCode;

    public const string Browser = "Browser";

    /// <summary>
    /// The second line of a session row: where it runs and which folder. The last two parts
    /// of the path, because "vibly" alone is ambiguous and the whole path does not fit. Two
    /// sessions in one folder are told apart by the start of their id.
    /// </summary>
    public static string Detail(SessionInfo s, IReadOnlyList<SessionInfo> all)
    {
        if (IsDesktop(s)) return s.Session == Sources.ClaudeDesktopCode ? "Code tab" : "Chat window";
        if (IsBrowser(s)) return "Browser · through the Viblyy extension";
        var folder = ShortPath(s.Cwd);
        var surface = Surface(s);
        // Twins are rows that would read the same, not only sessions in the same folder:
        // C:\a\Documents\vibly and D:\b\Documents\vibly both show as Documents\vibly.
        var twin = all.Any(o => o.Key != s.Key && Surface(o) == surface &&
            string.Equals(ShortPath(o.Cwd), folder, StringComparison.OrdinalIgnoreCase));
        var id = twin ? $" · {TrayText.Short(s.Session)}" : "";
        // The window's button follows the Chat mode; the session files follow the Work mode.
        if (IsChatGpt(s)) return s.Session == Sources.ChatGptWindow ? "ChatGPT app · Chat" : $"ChatGPT app · Work{id}";
        return folder is null ? $"{surface}{id}" : $"{surface} · {folder}{id}";
    }

    public static string Phase(SessionPhase phase) => phase switch
    {
        SessionPhase.Working => "Working",
        SessionPhase.Waiting => "Waiting for your approval",
        _ => "Answered",
    };

    public static string FollowHint(TrackerView view)
    {
        if (view.LockedTo is null) return "Every session moves the music";
        var locked = view.Sessions.FirstOrDefault(s => s.Key == view.LockedTo);
        return locked is null ? "Every session moves the music" : $"Only {TrayText.Name(locked)} moves the music";
    }

    /// <summary>The line under "Claude Code in WSL" in Settings.</summary>
    public static string Wsl(IReadOnlyList<string> distros, IReadOnlyList<string> connected, bool busy)
    {
        if (busy) return "Connecting… starting WSL can take a few seconds";
        var on = distros.Where(d => connected.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
        var off = distros.Where(d => !connected.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
        if (on.Count == 0) return $"Not connected · found {And(off)}";
        return off.Count == 0 ? $"Connected in {And(on)}" : $"Connected in {And(on)} · not in {And(off)}";
    }

    /// <summary>What the app says once the hooks are in, and where they could not go.</summary>
    public static string WslConnected(IReadOnlyList<string> connected, IReadOnlyList<(string Distro, string Why)> failed, IReadOnlyList<string>? codex = null)
    {
        var said = connected.Count > 0
            ? $"Claude Code in {And(connected)} is connected. It picks the hooks up from its next message."
            : "";
        if (codex is { Count: > 0 })
            said += (said.Length > 0 ? " " : "") + $"Codex in {And(codex)} too: trust Viblyy's hooks once with /hooks in Codex.";
        foreach (var (distro, why) in failed) said += (said.Length > 0 ? " " : "") + $"Not in {distro}: {why}";
        return said.Length > 0 ? said : "There is no WSL distribution to connect.";
    }

    public static string WslDisconnected(IReadOnlyList<(string Distro, string Why)> failed) =>
        failed.Count == 0
            ? "Claude Code in WSL is disconnected. It stops calling Viblyy from its next message."
            : string.Join(" ", failed.Select(f => $"Still connected in {f.Distro}: {f.Why}"));

    public static string And(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    public static string Hooks(bool installed, DateTimeOffset? lastSignal, DateTimeOffset now) =>
        !installed ? "Not connected"
        : lastSignal is { } at ? $"Connected · last signal {Duration(now - at, seconds: true)} ago"
        : "Connected · no signal yet since Viblyy started";

    /// <summary>
    /// What to call the program that plays: its own description (Spotify writes "Spotify"),
    /// then the name its audio session gives, then the process name with a capital.
    /// </summary>
    public static string PlayerName(string? description, string? displayName, string processName)
    {
        if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
        if (!string.IsNullOrWhiteSpace(displayName) && !displayName.StartsWith('@')) return displayName.Trim();
        return processName.Length == 0 ? "Music" : char.ToUpperInvariant(processName[0]) + processName[1..];
    }

    public static string Level(bool ducked) => Level(ducked, Prefs.ReadMode(), Prefs.ReadDuckLevel());

    /// <summary>How loud the music is now: its level when turned down, "Paused" when paused.</summary>
    public static string Level(bool ducked, MusicMode mode, int percent) =>
        !ducked ? "100 %" : mode == MusicMode.Pause ? "Paused" : Percent(percent);

    /// <summary>What follows the level on the player's card: nothing after "Paused".</summary>
    public static string LevelSuffix(bool ducked) => LevelSuffix(ducked, Prefs.ReadMode());

    public static string LevelSuffix(bool ducked, MusicMode mode) => ducked && mode == MusicMode.Pause ? "" : "of its volume";

    /// <summary>
    /// Under the level of a browser that plays with no extension linked. It is named because
    /// it is what is heard, and it stays at its own volume: only the extension reaches a tab.
    /// </summary>
    public static string NotLinked(string browser) => $"{browser} is not linked";

    /// <summary>The card's heading when an answer has landed and the music named is that browser's: it plays on.</summary>
    public const string NotTurnedDown = "Not turned down";

    /// <summary>The window's title while an answer holds the music: down, or paused.</summary>
    public static string MusicDown(MusicMode mode) => mode == MusicMode.Pause ? "Music paused" : "Music down";

    public static string GoesDown(MusicMode mode) => mode == MusicMode.Pause ? "pauses" : "goes down";

    /// <summary>The line under "What to do" in Settings.</summary>
    public static string ModeHint(MusicMode mode) => mode == MusicMode.Pause
        ? "Pauses the player, and plays it again when you send. Music you paused yourself stays paused"
        : "Keeps the music playing, quietly";

    /// <summary>The setting for an answer that comes while Claude Code has a task running in the background, and its two choices.</summary>
    public const string WhileTasksRunTitle = "While a background task runs";
    public const string TasksGoDown = "Go down";
    public const string TasksStayUp = "Stay up";

    /// <summary>The line under "While a background task runs" in Settings.</summary>
    public static string WhileTasksRunHint(WhileTasksRun choice) => choice == WhileTasksRun.StayUp
        ? "The music waits until what Claude Code started in the background is done"
        : "Claude Code's answer moves the music, though a task it started still runs";

    /// <summary>The keys that bring the music back up from anywhere in Windows, as a setting that is only read.</summary>
    public const string ShortcutTitle = "Music back up now";
    public const string ShortcutTaken = "Not available";

    /// <summary>The line under the shortcut in Settings. No keys: another app held them when Viblyy started.</summary>
    public static string ShortcutHint(string? keys) => keys is null
        ? "Another app holds the keys Viblyy asks Windows for. The music comes back up from the icon or the window"
        : "Anywhere in Windows, without opening Viblyy. The next answer moves the music as usual";

    public static string Percent(int percent) => $"{percent} %";

    /// <summary>The line under "Theme" in Settings.</summary>
    public static string ThemeHint(AppTheme theme) => theme == AppTheme.Dark
        ? "Dark, the default. The window and the flyout"
        : "Light pages and cards. The window and the flyout";

    /// <summary>The line under "Turn down to" in Settings. At the floor it says why it stops there.</summary>
    public static string DuckLevelHint(int percent) => percent <= Prefs.MinDuckLevel
        ? "1 %, the lowest. At 0 a player reads as stopped"
        : $"{percent} % of the music's volume. Drag to hear it";

    internal static string Duration(TimeSpan t, bool seconds)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t < TimeSpan.FromMinutes(1))
            return seconds ? $"{(int)t.TotalSeconds} s" : "under a minute";
        if (t < TimeSpan.FromHours(1)) return $"{(int)t.TotalMinutes} min";
        var minutes = t.Minutes;
        return minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {minutes} min";
    }

    private static bool IsDesktop(SessionInfo s) => s.Source == Sources.ClaudeDesktop;

    private static bool IsBrowser(SessionInfo s) => s.Source == Sources.Browser;

    private static bool IsChatGpt(SessionInfo s) => s.Source == CodexRollout.ChatGptSource;

    private static bool IsCodex(SessionInfo s) => s.Source == CodexRollout.CodexSource;

    private static bool IsClaudeCode(SessionInfo s) => s.Source == ClaudeCodeHooks.Source;

    /// <summary>
    /// Where a session runs, as the end of a sentence: nothing for the chat and the ChatGPT
    /// app, whose names already say it, and nothing for Codex without a folder, named "Codex".
    /// </summary>
    private static string Where(SessionInfo s) =>
        IsDesktop(s) || IsChatGpt(s) ? ""
        : IsBrowser(s) ? " in the browser"
        : IsCodex(s) ? (s.Cwd is null ? "" : $" in {Codex}")
        : $" in {ClaudeCode}";

    private static bool Counts(TrackerView view, SessionInfo s) => view.LockedTo is null || view.LockedTo == s.Key;

    private static string? ShortPath(string? cwd)
    {
        if (string.IsNullOrEmpty(cwd)) return null;
        var parts = cwd.Replace('/', '\\').TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => null,
            1 => parts[0],
            _ => $"{parts[^2]}{Path.DirectorySeparatorChar}{parts[^1]}",
        };
    }

    // The first start (Setup). Wispr Flow's first screen asks which problems are yours; this
    // one asks where Claude is, so only what is used gets set up.

    public const string WelcomeHeading1 = "Read in peace.";
    public const string WelcomeHeading2 = "Viblyy handles the volume.";

    public const string WelcomeBody =
        "When Claude has answered, your music drops so you can read. The moment you send your next message, it comes back up. You never touch the volume.";

    public static string StepOf((int Number, int Of) at) => $"Step {at.Number} of {at.Of}";

    public const string WhereTitle = "Where do you use Claude?";
    public const string WhereBody = "Pick every place. Viblyy sets up only those.";
    public const string WhereCode = "In a terminal or your editor";
    public const string WhereDesktop = "The Claude app for Windows, set to English";
    public const string WhereBrowser = "claude.ai, with the Viblyy extension";
    public const string ClaudeInChrome = "Claude in Chrome";

    public const string WhenTitle = "When should the music go down?";

    /// <summary>
    /// Claude Desktop's chat is only known once the answer is done, so to someone who uses it
    /// too the choice is said to be the others'. Chrome's tabs take it over while the extension
    /// is linked (docs/desktop.md, "The app sets the music up while linked").
    /// </summary>
    public static string WhenBody(SetupUses uses)
    {
        if (!uses.Desktop) return "You can change it later in Settings.";
        var who = uses.Code && uses.Browser ? $"{ClaudeCode} and {ClaudeInChrome}" : uses.Code ? ClaudeCode : ClaudeInChrome;
        return $"This is for {who}. In Claude Desktop the music always waits until the answer is done.";
    }

    public const string WhenDone = "When it's done";
    public const string WhenDoneDetail = "The drop tells you the answer is ready to read. Recommended.";
    public const string WhenArrives = "As it arrives";
    public const string WhenArrivesDetail = "The music goes down as soon as Claude starts writing.";

    public const string WhatTitle = "What should happen to the music?";
    public const string WhatBody = "How far it goes down can be changed in Settings.";
    public const string WhatDown = "Turn down";
    public static string WhatDownDetail(int percent) => $"Keeps playing, quietly, at {Percent(percent)}.";
    public const string WhatPause = "Pause";
    public const string WhatPauseDetail = "Stops the player, and plays it again when you send.";

    public const string ConnectTitle = "Connect what you use";
    public const string ConnectBody = "Everything stays on this PC. Nothing is sent over the network.";
    public const string AutostartHint = "So Viblyy is there after a restart. It waits in the notification area";

    public const string TryTitle = "Try it";

    /// <summary>What to do to see it work, in the words of the moment chosen a step earlier.</summary>
    public static string TryBody(DuckAt at, MusicMode mode) =>
        $"Play music in any app, then send Claude a message. {(at == DuckAt.AsItArrives ? "As the answer starts" : "When the answer is ready")}, the music {GoesDown(mode)}.";

    /// <summary>
    /// The Windows window's sentence instead: there the two things to do are a numbered list
    /// under it, and the lines that ticked themselves were taken for boxes to tick (2026-10-08).
    /// </summary>
    public static string TryLead(DuckAt at, MusicMode mode) =>
        $"Nothing to click here. Do these two things, and {(at == DuckAt.AsItArrives ? "as the answer starts" : "when the answer is ready")} the music {GoesDown(mode)} by itself.";

    public const string TryPlay = "Play music";

    /// <summary>Where to play it, until something is playing; then what is, by its name.</summary>
    public static string TryPlayDetail(string? playing) => playing is null ? "In any app on this PC" : $"{playing} is playing";

    /// <summary>The panel's line while nothing plays: the music is what is missing first.</summary>
    public const string TryMusicMissing = "Waiting for music to play";
    public const string TrySend = "Send Claude a message";

    /// <summary>Where to send it: the places ticked in the first step, or anywhere when none was.</summary>
    public static string TrySendDetail(SetupUses uses)
    {
        var places = new[] { uses.Code ? ClaudeCode : null, uses.Desktop ? ClaudeDesktop : null, uses.Browser ? ClaudeInChrome : null }.OfType<string>().ToList();
        return places.Count switch
        {
            0 => "Wherever you use it",
            1 => $"In {places[0]}",
            _ => $"In {string.Join(", ", places.Take(places.Count - 1))} or {places[^1]}",
        };
    }

    public const string TryClaudeWaiting = "Waiting for a message to Claude";
    public const string TryClaudeSeen = "Claude is answering";
    public static string TryMusicWaiting(MusicMode mode) => $"Waiting for the music to {(mode == MusicMode.Pause ? "pause" : "go down")}";
    public static string TryMusicDone(MusicMode mode) => mode == MusicMode.Pause ? "The music paused" : "The music went down";

    /// <summary>Said when the music has not gone down for a while: the two usual reasons, only the ones that apply.</summary>
    public static string TrySlow(SetupUses uses, bool hooksInstalled) =>
        "Nothing yet? The music has to play in an app on this PC, or in a Chrome tab once the extension is linked." +
        (uses.Code && !hooksInstalled ? " Claude Code isn't connected yet: go back a step to connect it." : "");

    public const string DoneTitle = "It works.";

    // The setup's steps named down its left, as Settings names its pages, with what was
    // answered under each (the window's SetupCard, since 2026-10-11).

    public static string SetupStepName(SetupStep step) => step switch
    {
        SetupStep.Where => "Where",
        SetupStep.When => "When",
        SetupStep.What => "What",
        SetupStep.Connect => "Connect",
        _ => "Try it",
    };

    /// <summary>The places ticked, by the word that tells them apart: the column is 200 wide.</summary>
    public static string WhereSummary(SetupUses uses)
    {
        var places = new[] { uses.Code ? "Code" : null, uses.Desktop ? "Desktop" : null, uses.Browser ? "Chrome" : null }.OfType<string>().ToList();
        return places.Count == 0 ? "Nothing picked yet" : string.Join(", ", places);
    }

    public static string WhatSummary(MusicMode mode, int percent) => mode == MusicMode.Pause ? WhatPause : $"{WhatDown} · {Percent(percent)}";

    public static string TrySummary(bool tried) => tried ? "It works" : "Not tried yet";

    public const string SetupFoot = "Every answer can be changed later in Settings.";

    // The picture on the sign-in and the welcome (the window's DemoStage): viblyy.com's demo.
    // Its two questions and their answers, which take turns, are the site's own word for
    // word (site/index.html, TURNS), and so is what its window and its player say. The one
    // word that is not: the site's music plays in another tab, the app's in a player.

    public static readonly (string Question, string Answer)[] DemoTurns =
    [
        ("What's the quickest way to get better at switching chords?",
         "Practise the change, not the strum. Pick two chords, say G and C, and move between them slowly for a minute without playing a note. Keep the fingers that stay put planted. Once the switch is clean, add one down-strum on the first beat. Speed arrives on its own."),
        ("Nice. And barre chords?",
         "Start with a partial barre: press only the top two strings with your index finger, and add strings as your hand gets stronger. Roll the finger slightly onto its bony edge and keep your thumb low behind the neck. Expect a week of buzzing. That part is normal."),
    ];

    public const string DemoHost = "claude.ai";
    public const string DemoWho = "Claude";
    public const string DemoReply = "Reply to Claude…";
    public const string DemoPlayer = "Spotify";
    public const string DemoTrack = "Late Night Focus";
    public const string DemoTrackKind = "Playlist";
    public const string DemoPlaying = "Playing";
    public const string DemoDown = "Turned down while you read";

    /// <summary>The extension's page in the Chrome Web Store, as viblyy.com links to it (site/index.html).</summary>
    public const string ExtensionUrl = "https://chromewebstore.google.com/detail/vibly/ckfbbkmfpemaclbkapkmkoofckfdklof";

    /// <summary>The button on Music in Chrome while no browser is linked: the app cannot tell an extension that is not installed from one whose link is off.</summary>
    public const string GetExtension = "Get the extension";

    public const string DoneBody =
        "That's all. Viblyy keeps running in the notification area by the clock, also when this window is closed. Tip: drag its icon from the ^ onto the taskbar to keep it in sight.";

    /// <summary>The first time the window is closed (Setup.TakeFirstHide).</summary>
    public const string StillRunning = "Viblyy is still running. It waits in the notification area by the clock, and the music keeps following Claude.";

    // The Now page's numbers, the list under the curve and the card at the top (Fas 3).

    /// <summary>A number for a tile, with its unit set small beside it, and what it counts.</summary>
    public sealed record Stat(string Value, string Unit, string Label);

    public static Stat AnswersToday(int n) =>
        new(n.ToString(System.Globalization.CultureInfo.InvariantCulture), "", n == 1 ? "answer today" : "answers today");

    /// <summary>Minutes up to an hour, then hours and minutes: "14 min", "1:05 h".</summary>
    public static Stat QuietToday(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t < TimeSpan.FromHours(1)
            ? new((int)t.TotalMinutes + "", "min", "of quiet reading today")
            : new($"{(int)t.TotalHours}:{t.Minutes:00}", "h", "of quiet reading today");
    }

    public static Stat Streak(int days) =>
        new(days.ToString(System.Globalization.CultureInfo.InvariantCulture), "", days == 1 ? "day in a row" : "days in a row");

    /// <summary>"12:58".</summary>
    public static string At(DateTimeOffset t, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(t, zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What a dip on the list gave: "1 min 20 s of quiet", or that it still holds the music.</summary>
    public static string DipLength(Dip d, DateTimeOffset now, MusicMode mode) => d.End is null
        ? (mode == MusicMode.Pause ? "Paused now" : "Down now")
        : $"{Duration(d.Length(now), seconds: true)} of quiet";

    /// <summary>
    /// The hint beside "Today": when the list starts, if Viblyy started today. The numbers
    /// above it are kept across a restart; the list is not, so it says where it begins.
    /// </summary>
    public static string TodaySince(DateTimeOffset started, DateTimeOffset now, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(started, zone).Date == TimeZoneInfo.ConvertTime(now, zone).Date
            ? $"Since Viblyy started at {At(started, zone)}"
            : "";

    public static string Earlier(int n) => n == 1 ? "and 1 earlier" : $"and {n} earlier";

    /// <summary>Under the sessions the Now page has room for, how many it has not.</summary>
    public static string More(int n) => n == 1 ? "and 1 more" : $"and {n} more";

    /// <summary>Where the player's name would stand, when nothing has been heard playing. The extension's popup says the same.</summary>
    public const string NoMusic = "No music playing";

    /// <summary>Today's list before its first answer.</summary>
    public const string NoAnswersYet = "No answers yet today";

    // Settings: three pages, named in a column on the left, each with a line that says how
    // it stands without opening it (2026-10-09).

    public const string SettingsMusic = "Music";
    public const string SettingsConnections = "Connections";
    public const string SettingsGeneral = "General";

    /// <summary>"20 % · When it's done", "Pause · As it arrives".</summary>
    public static string MusicSummary(MusicMode mode, int percent, DuckAt at) =>
        $"{(mode == MusicMode.Pause ? WhatPause : Percent(percent))} · {(at == DuckAt.AsItArrives ? WhenArrives : WhenDone)}";

    /// <summary>How many of the places someone uses Claude in are not connected.</summary>
    public static string ConnectionsSummary(int missing) => missing switch
    {
        0 => "All connected",
        1 => "1 not connected",
        _ => $"{missing} not connected",
    };

    public static string GeneralSummary(AppTheme theme) => theme == AppTheme.Dark ? "Dark theme" : "Light theme";

    /// <summary>The word in the corner of a connection's tile.</summary>
    public static string Connected(bool connected) => connected ? "Connected" : "Not connected";

    /// <summary>Claude Desktop needs no connecting, so its tile says what Viblyy does with it.</summary>
    public const string DesktopFollowed = "Following";

    /// <summary>Under "Claude Code hooks": when the last signal came, or what connecting does.</summary>
    public static string HooksSignal(bool installed, DateTimeOffset? lastSignal, DateTimeOffset now) =>
        !installed ? ConnectHint
        : lastSignal is { } at ? $"Last signal {Duration(now - at, seconds: true)} ago"
        : "No signal yet since Viblyy started";

    // The picture over the Music settings: one answer, from the send to the next send.

    public const string HowSend = "You send";
    public const string HowWrites = "Claude writes";
    public const string HowRead = "You read";

    public static string TipTitle(Tip t) => t switch
    {
        Tip.ConnectCode => "Claude Code isn't connected yet.",
        Tip.LinkChrome => "Music in Chrome isn't linked.",
        Tip.AsItArrives => "Want the music down sooner?",
        _ => "Keep Viblyy in sight.",
    };

    public static string TipBody(Tip t) => t switch
    {
        Tip.ConnectCode => "Until it is, its answers leave the music where it is.",
        Tip.LinkChrome => "Open the Viblyy extension's settings and turn on Link with Viblyy Desktop.",
        Tip.AsItArrives => "As it arrives lowers it the moment Claude Code starts writing.",
        _ => "Drag its icon from the ^ by the clock onto the taskbar, so you see when Claude is answering.",
    };

    /// <summary>
    /// The tip's button. The one about Chrome opens the extension's page and leaves the tip,
    /// which goes by itself once a browser is linked; the one that needs nothing from
    /// Viblyy only closes.
    /// </summary>
    public static string TipAction(Tip t) => t switch
    {
        Tip.ConnectCode => "Connect Claude Code",
        Tip.LinkChrome => GetExtension,
        Tip.AsItArrives => "Try As it arrives",
        _ => "Got it",
    };

    // ------------------------------------------------------------ the account (docs/accounts.md)

    /// <summary>The card that stands in for the page while no one is signed in, or the account is overdue a check.</summary>
    public static string AccountTitle(AccountStatus status) => status == AccountStatus.NeedsCheck
        ? "Viblyy needs to check your account"
        : "Sign in to Viblyy";

    public static string AccountBody(AccountStatus status) => status == AccountStatus.NeedsCheck
        ? "It has been more than 30 days since Viblyy could reach its server. Connect to the internet and it checks by itself. Until then, the music stays where it is."
        : "Viblyy Desktop is free. Your account is your email address and nothing else: nothing about your music, or what Claude writes, is ever sent.";

    public const string AccountWays = "With Google, Microsoft, a code by email, or a password. It opens in your browser.";

    public static string AccountButton(AccountStatus status) => status == AccountStatus.NeedsCheck ? "Check now" : "Sign in via browser";

    public const string AccountPaste = "Paste code";

    /// <summary>The line under the buttons: where the sign-in stands. Empty before anything was pressed.</summary>
    public static string AccountProgress(bool waiting, bool busy, string? problem) =>
        problem ?? (busy ? "Signing in…"
            : waiting ? "Finish in your browser, then press Open Viblyy Desktop there. If Viblyy doesn't open, press Copy code there and Paste code here."
            : "");

    public const string AccountNoCode = "The clipboard has no sign-in code. Press Copy code on the web page first.";

    /// <summary>Settings' account row: who is signed in.</summary>
    public static string AccountHint(AccountStatus status, string? email) => status switch
    {
        AccountStatus.SignedIn => $"Signed in as {email}",
        AccountStatus.NeedsCheck => $"{email} · not checked for more than 30 days",
        AccountStatus.NotRequired => "No account needed on this build",
        _ => "Not signed in",
    };

    public const string DeleteAccountHint = "Removes your account and your email address from Viblyy's server for good";

    public const string DeleteAccountQuestion =
        "Delete your Viblyy account? Your email address is removed from Viblyy's server for good, and you are signed out on this PC. Your settings on this PC stay.";

    public const string DeleteAccountDone = "Your account was deleted.";

    /// <summary>
    /// Settings' "Before you uninstall" row, on the packaged app. A Store uninstall runs no
    /// code of Viblyy's, so what it wrote outside its package is taken out here first.
    /// </summary>
    public const string PrepareUninstall = "Before you uninstall";

    public const string PrepareUninstallHint = "Takes out what an uninstall can't reach: Claude Code's hooks and Chrome's registry entry";

    public const string PrepareUninstallQuestion =
        "Remove what Viblyy keeps outside its own folder? Its hooks come out of Claude Code's settings, in WSL too, the registry entry that lets Chrome find Viblyy is deleted, and Viblyy quits. Then uninstall it from Settings > Apps > Installed apps.";

    public const string PrepareUninstallDone =
        "Done. Nothing of Viblyy's is left outside its own folder, which the uninstall deletes. Uninstall it from Settings > Apps > Installed apps.";

    /// <summary>What could not be taken out, one line each. Viblyy stays running so that it can be tried again.</summary>
    public static string PrepareUninstallFailed(IReadOnlyList<string> failures) =>
        "Viblyy could not remove everything, so it is still running:\n\n" + string.Join("\n", failures.Select(f => "- " + f)) +
        "\n\nTry again, or see viblyy.com/support#remove.";

    /// <summary>Settings' Privacy row. With the account, one thing is sent — the address — and the row says so.</summary>
    public static string PrivacyHint(bool account) => account
        ? "Your email address, for the account. No analytics, and nothing about your music or Claude is sent"
        : "No account, no analytics, nothing sent over the network";
}
