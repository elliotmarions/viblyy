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
    NowData Data,
    bool HooksInstalled,
    DateTimeOffset? LastHook,
    bool DesktopAllowed,
    string? ClaudeLocale,
    bool ChatGptUnrecognised,
    bool BrowserLinked,
    string? Playing,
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

/// <summary>
/// What the Now page counts and shows, beside the tracker's view: the last fifteen minutes,
/// today's numbers, today's answers, and the music that was turned down. The Windows
/// WindowState's same fields.
/// </summary>
public sealed record NowData(
    IReadOnlyList<Dip> Dips,
    DayTotal Today,
    int Streak,
    int AllAnswers,
    IReadOnlyList<Dip> TodayDips,
    DateTimeOffset Started,
    PlayerInfo? Player,
    bool NothingYet)
{
    public static readonly NowData Empty = new([], new DayTotal(0, TimeSpan.Zero), 0, 0, [], DateTimeOffset.Now, null, true);
}

/// <summary>What the window can ask the app to do. The window decides nothing itself.</summary>
public sealed record WindowActions(
    Action BringMusicBack,
    Action<string> Lock,
    Action Unlock,
    Action<Tip> CloseTip,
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
    Action Quit,
    Action LookForMusic)
{
    /// <summary>For a window that is only looked at: the screenshots.</summary>
    public static readonly WindowActions None = new(
        () => { }, _ => { }, () => { }, _ => { }, () => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, () => { },
        () => { }, _ => Task.CompletedTask, () => { }, () => Task.FromResult(false), () => { }, () => { }, () => { }, () => { });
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
    private StackPanel _todayRows = new();
    // The setup, decided once the account is settled, so signing in does not skip it. The card
    // is kept when the page is made again (a tab, a theme), so its step is not lost.
    private bool? _setupOpen;
    private SetupCard? _setup;
    private string _todayShown = "\0";

    public ViblyyWindow(Func<WindowView> state, WindowActions actions)
    {
        _state = state;
        _do = actions;
        _last = state();
        Title = "Viblyy";
        Width = 840;
        Height = 640;
        MinWidth = 720;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // The page's colour runs up under the title bar and its three buttons, as in the
        // Windows window, where the caption is drawn in the page's colour.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBar;
        Build();
        _tick.Tick += (_, _) => Refresh();
        Opened += (_, _) => _tick.Start();
        // A size the person chose is kept: from then on the window is never fitted again.
        Resized += (_, e) => { if (e.Reason == WindowResizeReason.User) _sizedByHand = true; };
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
        _todayShown = "\0";
        RequestedThemeVariant = _p.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = new SolidColorBrush(_p.Page);

        var tabs = new TabBar(_p, "Now", "Settings") { Margin = new Thickness(20, TitleBar + 4, 20, 0), Selected = _page };
        tabs.SelectionChanged += (_, page) => ShowPage(page);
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
        _nowPage = stack;

        if (_last.MoveBody is { } move) stack.Children.Add(MoveCard(move));

        var signIn = SignInCard();
        stack.Children.Add(signIn);

        // The first start: the setup instead of the page, until it is done or skipped.
        var setupSlot = new ContentControl();
        stack.Children.Add(setupSlot);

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
        var player = new PlayerCard(_p) { Margin = new Thickness(12, 0, 0, 0) };
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { title, since } }, why },
        };
        // The title and its sentence on the left; the hand and the player on the right.
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 20), MinHeight = 76 };
        header.Children.Add(words);
        Grid.SetColumn(bringBack, 1);
        header.Children.Add(bringBack);
        Grid.SetColumn(player, 2);
        header.Children.Add(player);
        stack.Children.Add(header);

        // The one next step (Tips): Claude Code's hooks, the link with Chrome, the other moment
        // for the music. Its button does it; its cross closes it.
        var tip = new TipCard(_p, t =>
        {
            if (t == Tip.ConnectCode) _do.ConnectHooks();
            else if (t == Tip.AsItArrives) _do.SetDuckAt(DuckAt.AsItArrives);
            _do.CloseTip(t);
            Refresh();
        }, t => { _do.CloseTip(t); Refresh(); }) { Margin = new Thickness(0, 0, 0, 20) };
        stack.Children.Add(tip);

        // Wispr Flow's three numbers, for what Viblyy gives: answers, quiet, days in a row.
        StatTile answers = new(_p), quiet = new(_p), streak = new(_p);
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*,12,*"), Margin = new Thickness(0, 0, 0, 12) };
        tiles.Children.Add(answers);
        Grid.SetColumn(quiet, 2);
        tiles.Children.Add(quiet);
        Grid.SetColumn(streak, 4);
        tiles.Children.Add(streak);
        stack.Children.Add(tiles);
        var curve = new CurveView(_p) { Margin = new Thickness(0, 0, 0, 24) };
        stack.Children.Add(curve);

        var following = new SectionHeader(_p, "Following", () => WindowText.FollowHint(_last.View)) { Margin = new Thickness(0, 4, 0, 8) };
        var noSession = new SettingRow(_p, Icons.Info, "No session yet", () => ("Start Claude Code, or send a message in Claude Desktop.", false), null);
        _sessionRows = new StackPanel { Spacing = 4 };
        stack.Children.Add(following);
        stack.Children.Add(noSession);
        stack.Children.Add(_sessionRows);

        // Today's answers under the sessions, the latest first.
        var today = new SectionHeader(_p, "Today", () => WindowText.TodaySince(_last.Data.Started, _last.Now, TimeZoneInfo.Local)) { Margin = new Thickness(0, 20, 0, 8) };
        _todayRows = new StackPanel { Spacing = 4 };
        var earlier = Ramp.Text("", Ramp.Caption, _p.Text3);
        earlier.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(today);
        stack.Children.Add(_todayRows);
        stack.Children.Add(earlier);

        _refresh.Add(() =>
        {
            var s = _last;
            var d = s.Data;
            var setup = !s.SignInBlocks && s.MoveBody is null && (_setupOpen ??= !Setup.IsDone(s.HooksInstalled));
            var cover = s.SignInBlocks || s.MoveBody is not null || setup;
            signIn.IsVisible = s.SignInBlocks && s.MoveBody is null;
            if (setup)
            {
                if (_setup is null || _setupPalette != _p)
                {
                    var keep = _setup;
                    _setup = new SetupCard(_p, s, _do, FinishSetup);
                    _setup.StepShown += () => FitToNow($"setup {_setup.Step}");
                    if (keep is not null) _setup.Show(keep.Step, keep.Uses);
                    _setupPalette = _p;
                }
                if (setupSlot.Content != _setup)
                {
                    (_setup.Parent as ContentControl)?.SetValue(ContentControl.ContentProperty, null);
                    setupSlot.Content = _setup;
                }
                _setup.Refresh(s);
            }
            setupSlot.IsVisible = setup;
            language.IsVisible = !s.SignInBlocks && ClaudeLanguage.Warn(s.ClaudeLocale);
            chatGpt.IsVisible = !s.SignInBlocks && s.ChatGptUnrecognised;
            header.IsVisible = tiles.IsVisible = curve.IsVisible = following.IsVisible = _sessionRows.IsVisible = !cover;
            title.Text = WindowText.Title(s.View, s.Now);
            var paused = s.View.IsPaused(s.Now);
            since.Text = !paused && s.View.Ducked && s.View.DuckedSince is { } at ? WindowText.Since(s.Now - at) : "";
            var sentence = WindowText.Why(s.View, s.Now);
            Ramp.Sentence(why, sentence.Bold, sentence.Rest, _p);
            bringBack.IsVisible = s.View.Ducked && !paused && !d.NothingYet;
            player.IsVisible = d.Player is not null && !d.NothingYet;
            if (d.Player is { } music) player.Show(music, s.View.Ducked);

            var next = cover ? null : MacText.NextTip(Setup.ReadUses(), s.HooksInstalled, s.BrowserLinked, s.View.DuckAt, d.AllAnswers);
            tip.IsVisible = next is not null;
            if (next is { } t) tip.Show(t);

            answers.Show(WindowText.AnswersToday(d.Today.Answers));
            quiet.Show(WindowText.QuietToday(d.Today.Quiet));
            streak.Show(WindowText.Streak(d.Streak));
            curve.Dips = d.Dips;
            curve.Now = s.Now;
            curve.Ducked = s.View.Ducked;
            curve.InvalidateVisual();

            following.Refresh();
            noSession.IsVisible = !cover && s.View.Sessions.Count == 0;
            ShowSessions(cover ? [] : s.View.Sessions, s.View.LockedTo);

            var dips = cover ? [] : d.TodayDips;
            ShowToday(dips, s.Now);
            today.IsVisible = _todayRows.IsVisible = dips.Count > 0;
            today.Refresh();
            var more = dips.Count - Math.Min(dips.Count, ListedDips);
            earlier.Text = WindowText.Earlier(more);
            earlier.IsVisible = more > 0;

            FitToNow(s.MoveBody is not null ? "move" : s.SignInBlocks ? "sign-in" : setup ? $"setup {_setup!.Step}" : "now");
        });
        return stack;
    }

    private Palette? _setupPalette;
    private StackPanel? _nowPage;
    private string? _fittedTo;
    private bool _sizedByHand;

    /// <summary>
    /// The window's height to what Now holds, as the Windows window's FitToNow: a short
    /// sign-in card does not stand in a tall empty window, and a long page is not cut at 640.
    /// Done again when what covers the page changes — the sign-in, a step of the setup,
    /// nothing — and never once the window was sized by hand. The setup's card is one height
    /// for every step (SetupCard.Tallest), so from step to step there is nothing to fit; the
    /// growing below is for a step that turns out taller than it was measured.
    /// </summary>
    private void FitToNow(string shows)
    {
        if (_fittedTo == shows || _page != 0 || _sizedByHand || WindowState != WindowState.Normal || _nowPage is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_nowPage is not { } page || _page != 0 || _sizedByHand) return;
            var screen = Screens.ScreenFromWindow(this);
            var cap = screen is null ? 900 : screen.WorkingArea.Height / screen.Scaling - 48;
            // Its desired height, margins included: a scroll viewer stretches what it holds to itself.
            var needed = TitleBar + 4 + 44 + page.DesiredSize.Height;
            // The page itself no lower than Windows' 440; a card that covers it may be.
            var least = shows == "now" ? 440 : MinHeight;
            var height = Math.Clamp(Math.Ceiling(needed), least, Math.Max(least, cap));
            // From one step of the setup to the next it only grows, so Next stays where it was.
            var stepToStep = shows.StartsWith("setup", StringComparison.Ordinal) && _fittedTo?.StartsWith("setup", StringComparison.Ordinal) == true;
            if (!stepToStep || height > Height) Height = height;
            // Grown downwards from where it opened, it may reach past the screen: moved up, as
            // the Windows window keeps itself inside the working area.
            if (screen is not null)
            {
                var bottom = Position.Y + (int)Math.Ceiling(Height * screen.Scaling);
                var area = screen.WorkingArea;
                if (bottom > area.Bottom) Position = new PixelPoint(Position.X, Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(Height * screen.Scaling)));
            }
            _fittedTo = shows;
        }, DispatcherPriority.Background);
    }

    private void FinishSetup(SetupUses? uses)
    {
        Setup.MarkDone(uses);
        _setupOpen = false;
        _setup = null;
        Refresh();
    }

    /// <summary>For the screenshots: the setup open at a step, with these answers.</summary>
    public void ShowSetup(SetupStep step, SetupUses uses)
    {
        _setupOpen = true;
        Refresh();
        _setup?.Show(step, uses);
        Refresh();
    }

    /// <summary>For the screenshots: the setup's last step as far as it has come.</summary>
    public void ShowTried(bool claudeSeen, bool tried, bool slow)
    {
        _setup?.ShowTried(claudeSeen, tried, slow);
        Refresh();
    }

    /// <summary>How many of today's answers are listed; the rest are counted under them.</summary>
    private const int ListedDips = 6;

    // Rows are made again only when what they say has changed: once a second is how often the
    // window looks, and a row made again under the pointer would lose its hover.
    private void ShowSessions(IReadOnlyList<SessionInfo> sessions, string? lockedTo)
    {
        var shown = lockedTo + "\n" + string.Join("\n", sessions.Select(s => $"{s.Key}|{s.Phase}|{s.Cwd}|{WindowText.Detail(s, sessions)}"));
        if (shown == _sessionsShown) return;
        _sessionsShown = shown;
        _sessionRows.Children.Clear();
        foreach (var s in sessions)
        {
            var locked = lockedTo == s.Key;
            _sessionRows.Children.Add(new SessionRow(_p, s, WindowText.Detail(s, sessions), locked, () =>
            {
                if (locked) _do.Unlock(); else _do.Lock(s.Key);
            }));
        }
    }

    private void ShowToday(IReadOnlyList<Dip> dips, DateTimeOffset now)
    {
        var mode = Prefs.ReadMode();
        var listed = dips.Take(ListedDips).Select(d => (At: WindowText.At(d.Start, TimeZoneInfo.Local), d.Who, Length: WindowText.DipLength(d, now, mode), Now: d.End is null)).ToList();
        var shown = string.Join("\n", listed);
        if (shown == _todayShown) return;
        _todayShown = shown;
        _todayRows.Children.Clear();
        foreach (var row in listed) _todayRows.Children.Add(new DipRow(_p, row.At, row.Who, row.Length, row.Now));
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
        var followed = Ramp.Text("", Ramp.Body, _p.Text2);
        Row(new SettingRow(_p, Icons.Filter, "Sessions that move the music", () => ("Every session, or only one you pick on the Now page", false), followed));
        _refresh.Add(() => followed.Text = _last.View.LockedTo is null ? "Every session" : WindowText.FollowHint(_last.View));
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
