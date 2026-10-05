using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Viblyy.Mac.Ui;

/// <summary>Everything the window shows, taken from the app in one piece each time it is drawn.</summary>
public sealed record WindowView(
    TrackerView View,
    DateTimeOffset Now,
    bool HooksInstalled,
    DateTimeOffset? LastHook,
    bool DesktopAllowed,
    string? ClaudeLocale,
    bool ChatGptUnrecognised,
    bool BrowserLinked,
    bool OpenAtLogin,
    AccountStatus Account,
    string? Email,
    bool AccountBusy,
    bool AccountWaiting,
    string? AccountProblem,
    string? NewVersion,
    string? MoveBody,
    string Version)
{
    /// <summary>Signed out, the sign-in card stands in for Now: nothing on it would move the music.</summary>
    public bool SignInBlocks => Account is AccountStatus.SignedOut or AccountStatus.NeedsCheck;
}

/// <summary>What the window can ask the app to do. The window decides nothing itself.</summary>
public sealed record WindowActions(
    Action BringMusicBack,
    Action ConnectHooks,
    Action DisconnectHooks,
    Action AllowDesktop,
    Action<MusicMode> SetMode,
    Action<DuckAt> SetDuckAt,
    Action<int> SetDuckLevel,
    Action<bool> SetOpenAtLogin,
    Action<AppTheme> SetTheme,
    Action<bool> SetCheckUpdates,
    Action Download,
    Action SignIn,
    Func<string, Task> FinishSignIn,
    Action SignOut,
    Func<Task<bool>> DeleteAccount,
    Action OpenLog,
    Action OpenPrivacy,
    Action Quit)
{
    /// <summary>For a window that is only looked at: the screenshots.</summary>
    public static readonly WindowActions None = new(
        () => { }, () => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, () => { },
        () => { }, _ => Task.CompletedTask, () => { }, () => Task.FromResult(false), () => { }, () => { }, () => { });
}

/// <summary>
/// Viblyy's window on a Mac: Now, with what the music is doing and the sessions it follows,
/// and Settings. It is the Windows window (Viblyy/Ui/StatusWindow.cs; the design and the
/// reasons for it are in docs/desktop.md, "The window") in the same colours, sizes and
/// words, under a Mac's own title bar. Closing it leaves the app in the menu bar.
/// </summary>
public sealed class ViblyyWindow : Window
{
    private readonly Func<WindowView> _state;
    private readonly WindowActions _do;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Action> _refresh = [];
    private Palette _p = Palette.Current;
    private WindowView _last;
    private int _page;
    private string _sessionsShown = "\0";
    private bool _deleteAsked;
    private string? _accountSaid;
    private StackPanel _sessionRows = new();

    public ViblyyWindow(Func<WindowView> state, WindowActions actions)
    {
        _state = state;
        _do = actions;
        _last = state();
        Title = "Viblyy";
        Width = 840;
        Height = 640;
        MinWidth = 720;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // The page's colour runs up under the title bar and its three buttons, as in the
        // Windows window, where the caption is drawn in the page's colour.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBar;
        Build();
        _tick.Tick += (_, _) => Refresh();
        Opened += (_, _) => _tick.Start();
        Closed += (_, _) => _tick.Stop();
    }

    /// <summary>The height a Mac's title bar takes, which the tabs stand under.</summary>
    public const double TitleBar = 28;

    public void ShowNow() => ShowPage(0);

    public void ShowSettings() => ShowPage(1);

    private void ShowPage(int page)
    {
        if (_page == page) return;
        _page = page;
        Build();
    }

    /// <summary>Everything again, in the palette chosen now. A theme is changed seldom; a window built twice is simpler than one that repaints every piece.</summary>
    private void Build()
    {
        _p = Palette.Current;
        _refresh.Clear();
        _sessionsShown = "\0";
        RequestedThemeVariant = _p.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = new SolidColorBrush(_p.Page);

        var tabs = new TabBar(_p, "Now", "Settings") { Margin = new Thickness(20, TitleBar + 4, 20, 0), Selected = _page };
        tabs.SelectionChanged += (_, _) => ShowPage(tabs.Selected);
        var page = new ScrollViewer { Content = _page == 0 ? Now() : Settings() };
        Avalonia.Automation.AutomationProperties.SetName(page, _page == 0 ? "Now" : "Settings");
        DockPanel.SetDock(tabs, Dock.Top);
        Content = new DockPanel { Children = { tabs, page } };
        Refresh();
    }

    public void Refresh()
    {
        _last = _state();
        foreach (var piece in _refresh) piece();
    }

    // ------------------------------------------------------------ Now

    private Control Now()
    {
        var stack = new StackPanel { Margin = new Thickness(32, 12, 32, 24) };

        if (_last.MoveBody is { } move) stack.Children.Add(MoveCard(move));

        var signIn = SignInCard();
        stack.Children.Add(signIn);

        var language = new InfoBar(_p, WindowText.LanguageTitle, WindowText.LanguageHint(ClaudeLanguage.Name(_last.ClaudeLocale ?? "")), null) { Margin = new Thickness(0, 0, 0, 20) };
        var chatGpt = new InfoBar(_p, WindowText.ChatGptLanguageTitle, WindowText.ChatGptLanguageHint, null) { Margin = new Thickness(0, 0, 0, 20) };
        stack.Children.Add(language);
        stack.Children.Add(chatGpt);

        var title = Ramp.Text("", Ramp.Title, _p.Text, strong: true);
        var since = Ramp.Text("", Ramp.Caption, _p.Text3);
        since.VerticalAlignment = VerticalAlignment.Bottom;
        since.Margin = new Thickness(12, 0, 0, 6);
        var why = new TextBlock { FontSize = Ramp.Body, LineHeight = Ramp.Line(Ramp.Body), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        var bringBack = new PushButton(_p, "Music back up now") { Margin = new Thickness(24, 0, 0, 0) };
        bringBack.Click += (_, _) => _do.BringMusicBack();
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { title, since } }, why },
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 20), MinHeight = 76 };
        header.Children.Add(words);
        Grid.SetColumn(bringBack, 1);
        header.Children.Add(bringBack);
        stack.Children.Add(header);

        var following = new SectionHeader(_p, "Following", () => WindowText.FollowHint(_last.View)) { Margin = new Thickness(0, 4, 0, 8) };
        var noSession = new SettingRow(_p, Icons.Info, "No session yet", () => ("Start Claude Code, or send a message in Claude Desktop.", false), null);
        _sessionRows = new StackPanel { Spacing = 4 };
        stack.Children.Add(following);
        stack.Children.Add(noSession);
        stack.Children.Add(_sessionRows);

        _refresh.Add(() =>
        {
            var s = _last;
            var cover = s.SignInBlocks || s.MoveBody is not null;
            signIn.IsVisible = s.SignInBlocks && s.MoveBody is null;
            language.IsVisible = !s.SignInBlocks && ClaudeLanguage.Warn(s.ClaudeLocale);
            chatGpt.IsVisible = !s.SignInBlocks && s.ChatGptUnrecognised;
            header.IsVisible = following.IsVisible = _sessionRows.IsVisible = !cover;
            title.Text = WindowText.Title(s.View, s.Now);
            var paused = s.View.IsPaused(s.Now);
            since.Text = !paused && s.View.Ducked && s.View.DuckedSince is { } at ? WindowText.Since(s.Now - at) : "";
            var sentence = WindowText.Why(s.View, s.Now);
            Ramp.Sentence(why, sentence.Bold, sentence.Rest, _p);
            bringBack.IsVisible = s.View.Ducked && !paused;
            following.Refresh();
            noSession.IsVisible = !cover && s.View.Sessions.Count == 0;
            ShowSessions(cover ? [] : s.View.Sessions);
        });
        return stack;
    }

    // Rows are made again only when what they say has changed: once a second is how often the
    // window looks, and a row made again under the pointer would lose its hover.
    private void ShowSessions(IReadOnlyList<SessionInfo> sessions)
    {
        var shown = string.Join("\n", sessions.Select(s => $"{s.Key}|{s.Phase}|{s.Cwd}|{WindowText.Detail(s, sessions)}"));
        if (shown == _sessionsShown) return;
        _sessionsShown = shown;
        _sessionRows.Children.Clear();
        foreach (var s in sessions) _sessionRows.Children.Add(new SessionRow(_p, s, WindowText.Detail(s, sessions)));
    }

    /// <summary>From a disk image or a translocated copy this card is the page (RunsFrom).</summary>
    private Control MoveCard(string body)
    {
        var quit = new PushButton(_p, "Quit Viblyy", ButtonKind.Primary) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        quit.Click += (_, _) => _do.Quit();
        return new Card(_p, new StackPanel
        {
            Spacing = 8,
            Children = { Ramp.Text(RunsFrom.Title, Ramp.Subtitle, _p.Text, strong: true, wrap: true), Ramp.Text(body, Ramp.Body, _p.Text2, wrap: true), quit },
        });
    }

    /// <summary>
    /// The account, while it blocks: who is asked to sign in, the ways in, and how it is going.
    /// The Windows AccountCard.
    /// </summary>
    private Control SignInCard()
    {
        var title = Ramp.Text("", Ramp.Subtitle, _p.Text, strong: true, wrap: true);
        var body = Ramp.Text("", Ramp.Body, _p.Text2, wrap: true);
        var ways = Ramp.Text(WindowText.AccountWays, Ramp.Caption, _p.Text3, wrap: true);
        var signIn = new PushButton(_p, "", ButtonKind.Primary);
        signIn.Click += (_, _) => _do.SignIn();
        var paste = new PushButton(_p, WindowText.AccountPaste);
        var progress = Ramp.Text("", Ramp.Caption, _p.Text3, wrap: true);
        paste.Click += async (_, _) =>
        {
            var text = GetTopLevel(this)?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            if (SignInLink.CodeFrom(text) is { } code) await _do.FinishSignIn(code);
            else _accountSaid = WindowText.AccountNoCode;
            Refresh();
        };
        var card = new Card(_p, new StackPanel
        {
            Spacing = 8,
            Children =
            {
                title, body, ways,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 8, 0, 0), Children = { signIn, paste } },
                progress,
            },
        }) { Margin = new Thickness(0, 0, 0, 20) };

        _refresh.Add(() =>
        {
            var s = _last;
            title.Text = WindowText.AccountTitle(s.Account);
            body.Text = WindowText.AccountBody(s.Account);
            signIn.Text = WindowText.AccountButton(s.Account);
            signIn.IsEnabled = paste.IsEnabled = !s.AccountBusy;
            paste.IsVisible = s.Account == AccountStatus.SignedOut;
            if (s.AccountBusy || s.AccountWaiting) _accountSaid = null;
            progress.Text = _accountSaid ?? WindowText.AccountProgress(s.AccountWaiting, s.AccountBusy, s.AccountProblem);
            progress.IsVisible = !string.IsNullOrEmpty(progress.Text);
        });
        return card;
    }

    // ------------------------------------------------------------ Settings

    private Control Settings()
    {
        var stack = new StackPanel { Margin = new Thickness(32, 12, 32, 24), Spacing = 4 };
        void Row(SettingRow row)
        {
            stack.Children.Add(row);
            _refresh.Add(row.Refresh);
        }

        stack.Children.Add(Ramp.Text("Settings", Ramp.Title, _p.Text, strong: true));

        stack.Children.Add(new SectionHeader(_p, "Where Viblyy listens") { Margin = new Thickness(0, 12, 0, 4) });
        var connect = new PushButton(_p, "Connect");
        connect.Click += (_, _) =>
        {
            if (_last.HooksInstalled) _do.DisconnectHooks(); else _do.ConnectHooks();
            Refresh();
        };
        Row(new SettingRow(_p, Icons.Terminal, "Claude Code hooks",
            () => (WindowText.Hooks(_last.HooksInstalled, _last.LastHook, _last.Now), _last.HooksInstalled), connect));
        var allow = new PushButton(_p, "Allow…");
        allow.Click += (_, _) => _do.AllowDesktop();
        Row(new SettingRow(_p, Icons.Chat, WindowText.ClaudeDesktop,
            () => (MacText.DesktopHint(_last.DesktopAllowed, _last.ClaudeLocale), false), allow));
        Row(new SettingRow(_p, Icons.Desktop, WindowText.ChatGpt,
            () => (MacText.ChatGptHint(_last.DesktopAllowed, _last.ChatGptUnrecognised), false), null));
        var linked = Ramp.Text("", Ramp.Body, _p.Text2);
        Row(new SettingRow(_p, Icons.Globe, WindowText.BrowserMusic, () => (WindowText.BrowserHint(_last.BrowserLinked), false), linked));
        Row(new SettingRow(_p, Icons.Players, "Spotify and Apple Music", () => (MacText.PlayersHint, false), null));

        stack.Children.Add(new SectionHeader(_p, "Behaviour"));
        // The extension's "What to do", in its words and its order. Pause hides "Turn down to",
        // as the extension's popup hides its slider: a level means nothing to a paused player.
        var mode = new Segmented(_p, "What to do", Prefs.ReadMode() == MusicMode.Pause ? 1 : 0, WindowText.WhatDown, WindowText.WhatPause);
        Row(new SettingRow(_p, Icons.Music, "What to do", () => (WindowText.ModeHint(mode.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown), false), mode));
        var duckAt = new Segmented(_p, "When the music goes down", _last.View.DuckAt == DuckAt.AsItArrives ? 1 : 0, WindowText.WhenDone, WindowText.WhenArrives);
        duckAt.Chosen += (_, _) =>
        {
            _do.SetDuckAt(duckAt.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone);
            Refresh();
        };
        Row(new SettingRow(_p, Icons.Volume, "When the music goes down",
            () => (WindowText.DuckAtHint(duckAt.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone), false), duckAt));
        var level = new LevelSlider(_p, "Turn down to", Prefs.MinDuckLevel, Prefs.MaxDuckLevel, Prefs.ReadDuckLevel(), WindowText.Percent);
        var levelRow = new SettingRow(_p, Icons.VolumeLow, "Turn down to", () => (MacText.LevelHint(level.Value), false), level)
        {
            IsVisible = mode.Selected == 0,
        };
        level.Moved += (_, _) =>
        {
            _do.SetDuckLevel(level.Value);
            levelRow.Refresh();
        };
        Row(levelRow);
        mode.Chosen += (_, _) =>
        {
            _do.SetMode(mode.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown);
            levelRow.IsVisible = mode.Selected == 0;
            Refresh();
        };
        Row(new SettingRow(_p, Icons.Filter, "Sessions that move the music", () => ("Every session Viblyy hears from", false),
            Ramp.Text("Every session", Ramp.Body, _p.Text2)));
        var login = new Toggle(_p, "Open at login", _last.OpenAtLogin);
        login.IsCheckedChanged += (_, _) => _do.SetOpenAtLogin(login.On);
        Row(new SettingRow(_p, Icons.Power, "Open at login", () => ("Viblyy waits in the menu bar from the moment you log in", false), login));

        // Dark for everyone at first, Light for whoever picks it; applied at once.
        stack.Children.Add(new SectionHeader(_p, "Appearance"));
        var theme = new Segmented(_p, "Theme", _p.IsDark ? (int)AppTheme.Dark : (int)AppTheme.Light, "Light", "Dark");
        theme.Chosen += (_, _) =>
        {
            _do.SetTheme((AppTheme)theme.Selected);
            Build();
        };
        Row(new SettingRow(_p, Icons.Theme, "Theme", () => (MacText.ThemeHint((AppTheme)theme.Selected), false), theme));

        // Who is signed in, the way out, and the way to be forgotten. Not there on a build
        // with no account project (AccountConfig.IsConfigured), where there is nothing to show.
        if (_last.Account != AccountStatus.NotRequired)
        {
            stack.Children.Add(new SectionHeader(_p, "Account"));
            var signOut = new PushButton(_p, "Sign out");
            signOut.Click += (_, _) => _do.SignOut();
            Row(new SettingRow(_p, Icons.Contact, "Account", () => (WindowText.AccountHint(_last.Account, _last.Email), false), signOut));
            // Asked in the row itself, and the second press deletes: a question that has to be
            // answered twice is the safeguard a dialog would be.
            var delete = new PushButton(_p, "Delete account");
            string? said = null;
            var deleteRow = new SettingRow(_p, Icons.Delete, "Delete account", () => (said ?? WindowText.DeleteAccountHint, false), delete);
            delete.Click += async (_, _) =>
            {
                if (!_deleteAsked)
                {
                    _deleteAsked = true;
                    said = WindowText.DeleteAccountQuestion.Replace("this PC", "this Mac", StringComparison.Ordinal);
                    delete.Text = "Delete for good";
                    deleteRow.Refresh();
                    return;
                }
                _deleteAsked = false;
                delete.Text = "Delete account";
                said = await _do.DeleteAccount() ? WindowText.DeleteAccountDone : null;
                Refresh();
            };
            Row(deleteRow);
            _refresh.Add(() =>
            {
                signOut.IsVisible = _last.Account == AccountStatus.SignedIn;
                deleteRow.IsVisible = _last.Email is not null;
            });
        }

        stack.Children.Add(new SectionHeader(_p, "About"));
        // The Mac app is a download and never updates itself, so it says when a newer one is
        // out (Updates), and asking viblyy.com can be turned off.
        var download = new PushButton(_p, "", ButtonKind.Primary);
        download.Click += (_, _) => _do.Download();
        var newer = new SettingRow(_p, Icons.Update, "A newer Viblyy is out", () => ($"You have {_last.Version}", false), download);
        Row(newer);
        var updates = new Toggle(_p, "Check for updates", Prefs.ReadCheckUpdates());
        updates.IsCheckedChanged += (_, _) => _do.SetCheckUpdates(updates.On);
        Row(new SettingRow(_p, Icons.Update, "Check for updates", () => ("Asks viblyy.com once a day whether a newer version is out", false), updates));
        var openLog = new PushButton(_p, "Open");
        openLog.Click += (_, _) => _do.OpenLog();
        Row(new SettingRow(_p, Icons.Document, "Log", () => ("Every signal and what Viblyy did with it, kept on this Mac", false), openLog));
        var privacy = new PushButton(_p, "viblyy.com/privacy");
        privacy.Click += (_, _) => _do.OpenPrivacy();
        Row(new SettingRow(_p, Icons.Shield, "Privacy", () => (WindowText.PrivacyHint(_last.Account != AccountStatus.NotRequired), false), privacy));

        var quit = new PushButton(_p, "Quit Viblyy");
        quit.Click += (_, _) => _do.Quit();
        var footer = Ramp.Text($"Viblyy {_last.Version} · Closing this window keeps Viblyy running in the menu bar.", Ramp.Caption, _p.Text3, wrap: true);
        footer.VerticalAlignment = VerticalAlignment.Center;
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        foot.Children.Add(footer);
        Grid.SetColumn(quit, 1);
        foot.Children.Add(quit);
        stack.Children.Add(foot);

        _refresh.Add(() =>
        {
            var s = _last;
            connect.Text = s.HooksInstalled ? "Disconnect" : "Connect";
            allow.IsVisible = !s.DesktopAllowed;
            linked.Text = WindowText.BrowserStatus(s.BrowserLinked);
            linked.Foreground = new SolidColorBrush(s.BrowserLinked ? _p.Ok : _p.Text2);
            newer.IsVisible = s.NewVersion is not null;
            download.Text = s.NewVersion is null ? "" : $"Download {s.NewVersion}";
        });
        return stack;
    }
}
