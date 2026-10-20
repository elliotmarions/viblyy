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
    string Version,
    // Linked, but the extension is switched off in its popup (BrowserSwitches).
    bool BrowserOff = false,
    // Viblyy for Intel, run through Rosetta on Apple silicon (Rosetta).
    bool Translated = false)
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
    Action<WhileTasksRun> SetWhileTasksRun,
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
    Action LookForMusic,
    Action OpenExtension,
    Action OpenAppleSilicon)
{
    /// <summary>For a window that is only looked at: the screenshots.</summary>
    public static readonly WindowActions None = new(
        () => { }, _ => { }, () => { }, _ => { }, () => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, () => { },
        () => { }, _ => Task.CompletedTask, () => { }, () => Task.FromResult(false), () => { }, () => { }, () => { }, () => { }, () => { }, () => { });
}

/// <summary>
/// Viblyy's window on a Mac: Now, with what the music is doing and the sessions it follows,
/// and Settings. It is the Windows window (Viblyy/Ui/StatusWindow.cs; the design and the
/// reasons for it are in docs/desktop.md, "The window") in the same colours, sizes and
/// words, under a Mac's own title bar. Closing it leaves the app in the menu bar.
///
/// As on Windows since 2026-10-09 it opens at 1120 x 630 under its title bar, the proportion
/// of a screen, and both pages are laid out across it, never down it: Now is the music on the
/// left and the sessions and today on the right; Settings is its three pages named on the
/// left and the open one's tiles on the right. It goes no narrower than 960 x 540, and a
/// page that still has no room scrolls.
/// </summary>
public sealed class ViblyyWindow : Window
{
    private readonly Func<WindowView> _state;
    private readonly WindowActions _do;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    // The fades, the bars and the line in Settings: thirty times a second, and only while
    // something moves (Move).
    private readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly List<Action> _refresh = [];
    private Palette _p = Palette.Current;
    private WindowView _last;
    private int _page;
    private int _pane;
    private string _sessionsShown = "\0";
    private bool _deleteAsked;
    private string? _accountSaid;
    private StackPanel _sessionRows = new();
    private StackPanel _todayRows = new();
    // The setup, decided once the account is settled, so signing in does not skip it. The card
    // is kept when the page is made again (a tab, a theme), so its step is not lost.
    private bool? _setupOpen;
    private SetupCard? _setup;
    private Palette? _setupPalette;
    private string _todayShown = "\0";
    private HeroCard? _hero;
    private HowView? _how;

    public ViblyyWindow(Func<WindowView> state, WindowActions actions)
    {
        _state = state;
        _do = actions;
        _last = state();
        Title = "Viblyy";
        Width = 1120;
        Height = 630 + TitleBar;
        MinWidth = 960;
        MinHeight = 540 + TitleBar;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // The page's colour runs up under the title bar and its three buttons, as in the
        // Windows window, where the caption is drawn in the page's colour.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBar;
        Build();
        _tick.Tick += (_, _) => Refresh();
        _motion.Tick += (_, _) => Move();
        Opened += (_, _) => _tick.Start();
        Closed += (_, _) =>
        {
            _tick.Stop();
            _motion.Stop();
        };
    }

    /// <summary>The height a Mac's title bar takes, which the tabs stand under.</summary>
    public const double TitleBar = 28;

    /// <summary>The widest the card that says to move the app is drawn.</summary>
    private const double CoverWidth = 776;

    public void ShowNow() => ShowPage(0);

    public void ShowSettings() => ShowPage(1);

    private void ShowPage(int page)
    {
        if (_page == page) return;
        _page = page;
        Build();
    }

    private void ShowPane(int pane)
    {
        if (_pane == pane) return;
        _pane = pane;
        Build();
    }

    /// <summary>Everything again, in the palette chosen now. A theme is changed seldom; a window built twice is simpler than one that repaints every piece.</summary>
    private void Build()
    {
        _p = Palette.Current;
        _refresh.Clear();
        _sessionsShown = "\0";
        _todayShown = "\0";
        _hero = null;
        _how = null;
        RequestedThemeVariant = _p.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = new SolidColorBrush(_p.Page);

        // A tab's name stands 12 in from its edge, so the row starts 12 before the page's margin.
        var tabs = new TabBar(_p, "Now", "Settings") { Margin = new Thickness(12, TitleBar + 4, 12, 0), Selected = _page };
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

    /// <summary>One step of whatever is moving on the page that is shown; the clock stops when nothing is.</summary>
    private void Move()
    {
        var moving = false;
        if (_page == 0 && _hero is { } hero) moving |= hero.Step();
        if (_page == 1 && _how is { } how) moving |= how.Step();
        if (!moving) _motion.Stop();
    }

    // ------------------------------------------------------------ Now

    /// <summary>
    /// Now, across the window: what has to be said first over the whole width, then the
    /// music on the left and the sessions and today on the right, with one top and one
    /// bottom. The sign-in and the setup stand there instead, as wide.
    /// </summary>
    private Control Now()
    {
        var root = new Grid { Margin = new Thickness(24, 12, 24, 24), RowDefinitions = new RowDefinitions("Auto,*") };
        var over = new StackPanel();
        root.Children.Add(over);

        if (_last.MoveBody is { } move) over.Children.Add(MoveCard(move));

        // The sign-in, and after it the first start's setup, until it is done or skipped:
        // each stands where the page would, across the window as the page is.
        var signIn = SignInCard();
        Grid.SetRow(signIn, 1);
        root.Children.Add(signIn);
        var setupSlot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Grid.SetRow(setupSlot, 1);
        root.Children.Add(setupSlot);

        var language = new InfoBar(_p, WindowText.LanguageTitle, WindowText.LanguageHint(ClaudeLanguage.Name(_last.ClaudeLocale ?? "")), null) { Margin = new Thickness(0, 0, 0, 16) };
        var chatGpt = new InfoBar(_p, WindowText.ChatGptLanguageTitle, WindowText.ChatGptLanguageHint, null) { Margin = new Thickness(0, 0, 0, 16) };
        over.Children.Add(language);
        over.Children.Add(chatGpt);

        // The one next step (Tips): Claude Code's hooks, the link with Chrome, the other moment
        // for the music. Its button does it; its cross closes it.
        var tip = new TipCard(_p, t =>
        {
            // The way to the extension is not the end of the tip: it stays until a browser is linked.
            if (t == Tip.LinkChrome) { _do.OpenExtension(); return; }
            if (t == Tip.ConnectCode) _do.ConnectHooks();
            else if (t == Tip.AsItArrives) _do.SetDuckAt(DuckAt.AsItArrives);
            _do.CloseTip(t);
            Refresh();
        }, t => { _do.CloseTip(t); Refresh(); }) { Margin = new Thickness(0, 0, 0, 16) };
        over.Children.Add(tip);

        var hero = new HeroCard(_p, _do.BringMusicBack);
        _hero = hero;

        // The sessions, in one card: a row each, under the card's own heading.
        var followHint = Ramp.Text("", Ramp.Caption, _p.Text3);
        var noSession = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };
        noSession.Children.Add(Ramp.Text("No session yet", Ramp.Body, _p.Text, strong: true));
        noSession.Children.Add(Ramp.Text("Start Claude Code, or send a message in Claude Desktop.", Ramp.Caption, _p.Text3, wrap: true));
        _sessionRows = new StackPanel();
        var moreSessions = Ramp.Text("", Ramp.Caption, _p.Text3);
        moreSessions.Margin = new Thickness(16, 8, 16, 12);
        var sessionList = new StackPanel();
        sessionList.Children.Add(noSession);
        sessionList.Children.Add(_sessionRows);
        sessionList.Children.Add(moreSessions);
        var following = ListCard("Following", followHint, sessionList);

        // Today's answers under them, the latest first, in the card that takes what is left.
        var todayHint = Ramp.Text("", Ramp.Caption, _p.Text3);
        var none = Ramp.Text(WindowText.NoAnswersYet, Ramp.Caption, _p.Text3);
        none.Margin = new Thickness(16, 12, 16, 12);
        _todayRows = new StackPanel();
        var earlier = Ramp.Text("", Ramp.Caption, _p.Text3);
        earlier.Margin = new Thickness(16, 8, 16, 12);
        var todayList = new StackPanel();
        todayList.Children.Add(none);
        todayList.Children.Add(_todayRows);
        todayList.Children.Add(earlier);
        var today = ListCard("Today", todayHint, todayList);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,20,*") };
        right.Children.Add(following);
        Grid.SetRow(today, 2);
        right.Children.Add(today);

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("59*,20,41*"), MinHeight = 420 };
        columns.Children.Add(hero);
        Grid.SetColumn(right, 2);
        columns.Children.Add(right);
        Grid.SetRow(columns, 1);
        root.Children.Add(columns);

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
            columns.IsVisible = !cover;

            // An extension switched off is linked all the same: the tip about linking is not its answer.
            var next = cover ? null : MacText.NextTip(Setup.ReadUses(), s.HooksInstalled, s.BrowserLinked || s.BrowserOff, s.View.DuckAt, d.AllAnswers);
            tip.IsVisible = next is not null;
            if (next is { } t) tip.Show(t);
            if (cover) return;

            if (hero.Show(s)) _motion.Start();

            // Up to as many sessions as the menu lists; the rest are counted under them.
            var sessions = s.View.Sessions;
            var listed = Math.Min(sessions.Count, MenuBarMenu.ListedSessions);
            followHint.Text = WindowText.FollowHint(s.View);
            noSession.IsVisible = sessions.Count == 0;
            ShowSessions(sessions, listed, s.View.LockedTo);
            moreSessions.Text = WindowText.More(sessions.Count - listed);
            moreSessions.IsVisible = sessions.Count > listed;

            // As many of today's answers as the column has room for under the sessions. The
            // heights are the rows' own: a heading is 45, the line under the last row 36.
            var room = columns.Bounds.Height > 0 ? columns.Bounds.Height : 546;
            var followingHeight = 45 + Math.Max(1, listed) * SessionRow.Tall + (sessions.Count > listed ? 36 : 0);
            var fit = (int)Math.Clamp(Math.Floor((room - followingHeight - 20 - 45 - 36) / DipRow.Tall), 1, 8);
            var dips = d.TodayDips;
            ShowToday(dips, s.Now, fit);
            todayHint.Text = WindowText.TodaySince(d.Started, s.Now, TimeZoneInfo.Local);
            none.IsVisible = dips.Count == 0;
            var more = dips.Count - Math.Min(dips.Count, fit);
            earlier.Text = WindowText.Earlier(more);
            earlier.IsVisible = more > 0;
        });
        return root;
    }

    /// <summary>A card with its own heading: the name in semibold, a hint on the right in small type, a line under both, then what it lists.</summary>
    private Border ListCard(string title, TextBlock hint, Control body)
    {
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        hint.VerticalAlignment = VerticalAlignment.Bottom;
        var words = new Grid();
        words.Children.Add(Ramp.Text(title, Ramp.Body, _p.Text, strong: true));
        words.Children.Add(hint);
        var head = new Border
        {
            BorderBrush = new SolidColorBrush(_p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12),
            Child = words,
        };
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(body);
        return new Border
        {
            Background = new SolidColorBrush(_p.Card),
            BorderBrush = new SolidColorBrush(_p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = stack,
        };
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

    // Rows are made again only when what they say has changed: once a second is how often the
    // window looks, and a row made again under the pointer would lose its hover.
    private void ShowSessions(IReadOnlyList<SessionInfo> sessions, int listed, string? lockedTo)
    {
        var rows = sessions.Take(listed).ToList();
        var shown = lockedTo + "\n" + string.Join("\n", rows.Select(s => $"{s.Key}|{s.Phase}|{s.Cwd}|{WindowText.Detail(s, sessions)}"));
        if (shown == _sessionsShown) return;
        _sessionsShown = shown;
        _sessionRows.Children.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var s = rows[i];
            var locked = lockedTo == s.Key;
            _sessionRows.Children.Add(new SessionRow(_p, s, WindowText.Detail(s, sessions), locked, () =>
            {
                if (locked) _do.Unlock(); else _do.Lock(s.Key);
            }, ruled: i > 0));
        }
    }

    private void ShowToday(IReadOnlyList<Dip> dips, DateTimeOffset now, int fit)
    {
        var mode = Prefs.ReadMode();
        var listed = dips.Take(fit).Select(d => (At: WindowText.At(d.Start, TimeZoneInfo.Local), d.Who, Length: WindowText.DipLength(d, now, mode), Now: d.End is null)).ToList();
        var shown = string.Join("\n", listed);
        if (shown == _todayShown) return;
        _todayShown = shown;
        _todayRows.Children.Clear();
        for (var i = 0; i < listed.Count; i++)
        {
            var row = listed[i];
            _todayRows.Children.Add(new DipRow(_p, row.At, row.Who, row.Length, row.Now, ruled: i > 0));
        }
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
        }) { MaxWidth = CoverWidth };
    }

    /// <summary>
    /// The account, while it blocks: who is asked to sign in, the ways in, and how it is going.
    /// The Windows AccountCard. Laid out as the setup's welcome, which comes after it
    /// (SetupCard.Cover): the words on the left, and on the right what is being signed in to, happening.
    /// </summary>
    private Control SignInCard()
    {
        var title = SetupCard.Heading(_p, "");
        var body = Ramp.Text("", Ramp.Body, _p.Text2, wrap: true);
        var ways = Ramp.Text(WindowText.AccountWays, Ramp.Caption, _p.Text3, wrap: true);
        var signIn = new PushButton(_p, "", ButtonKind.Cover);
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
        var card = SetupCard.Cover(_p, new StackPanel
        {
            Spacing = 8,
            Children =
            {
                title, body, ways,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 20, 0, 0), Children = { signIn, paste } },
                progress,
            },
        });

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

    /// <summary>
    /// Settings, across the window: the three pages named down the left, each with a line
    /// that says how it stands, Quit and the version at that column's foot, and the open
    /// page's tiles on the right, sharing its width and its height.
    /// </summary>
    private Control Settings()
    {
        var root = new Grid { Margin = new Thickness(24, 12, 24, 24), ColumnDefinitions = new ColumnDefinitions("200,24,*"), MinHeight = 440 };

        var items = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        void Item(int pane, string icon, string title, Func<(string Text, bool Ok)> say)
        {
            var item = new RailItem(_p, icon, title, _pane == pane, say);
            item.Click += (_, _) => ShowPane(pane);
            items.Children.Add(item);
            _refresh.Add(item.Refresh);
        }
        Item(0, Icons.Music, WindowText.SettingsMusic, () => (WindowText.MusicSummary(Prefs.ReadMode(), Prefs.ReadDuckLevel(), _last.View.DuckAt), false));
        Item(1, Icons.Link, WindowText.SettingsConnections, ConnectionsSummary);
        Item(2, Icons.Settings, WindowText.SettingsGeneral, () => (WindowText.GeneralSummary(_p.IsDark ? AppTheme.Dark : AppTheme.Light), false));

        var quit = new PushButton(_p, "Quit Viblyy") { HorizontalAlignment = HorizontalAlignment.Left };
        quit.Click += (_, _) => _do.Quit();
        var footer = Ramp.Text($"Viblyy {_last.Version} · Closing this window keeps Viblyy running in the menu bar.", Ramp.Caption, _p.Text3, wrap: true);
        footer.Margin = new Thickness(0, 8, 0, 0);
        var foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        foot.Children.Add(quit);
        foot.Children.Add(footer);
        var rail = new Grid();
        rail.Children.Add(items);
        rail.Children.Add(foot);
        root.Children.Add(rail);

        Control pane;
        if (_pane == 0) pane = MusicPane();
        else if (_pane == 1) pane = ConnectionsPane();
        else pane = GeneralPane();
        Grid.SetColumn(pane, 2);
        root.Children.Add(pane);
        return root;
    }

    /// <summary>What someone said they use and is not connected, for the line under Connections.</summary>
    private (string Text, bool Ok) ConnectionsSummary()
    {
        var uses = Setup.ReadUses();
        var missing = (uses.Code && !_last.HooksInstalled ? 1 : 0) + (uses.Desktop && !_last.DesktopAllowed ? 1 : 0) + (uses.Browser && !_last.BrowserLinked ? 1 : 0);
        return (WindowText.ConnectionsSummary(missing), missing == 0);
    }

    /// <summary>A tile whose sentence and state are looked at again at every refresh.</summary>
    private SettingTile Tile(string? icon, string title, Func<(string Text, bool Ok)> hint, Control? action,
        Func<(string Text, bool Ok)?>? state = null, bool claude = false)
    {
        var tile = new SettingTile(_p, icon, title, hint, action, state, claude);
        _refresh.Add(tile.Refresh);
        return tile;
    }

    /// <summary>
    /// Tiles in rows of <paramref name="perRow"/>, each row's tiles sharing its width, so a
    /// row that is not full is shared out and never left with a hole. With <paramref name="fill"/>
    /// the rows share the page's height, up to a height a tile still reads as one thing at.
    /// </summary>
    internal static Grid TileGrid(IReadOnlyList<Control> tiles, int perRow, bool fill)
    {
        var rows = (tiles.Count + perRow - 1) / perRow;
        var grid = new Grid { RowDefinitions = new RowDefinitions(string.Join(",12,", Enumerable.Repeat(fill ? "*" : "Auto", rows))) };
        for (var r = 0; r < rows; r++)
        {
            var inRow = tiles.Skip(r * perRow).Take(perRow).ToList();
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",12,", Enumerable.Repeat("*", inRow.Count))) };
            for (var c = 0; c < inRow.Count; c++)
            {
                Grid.SetColumn(inRow[c], c * 2);
                line.Children.Add(inRow[c]);
            }
            Grid.SetRow(line, r * 2);
            grid.Children.Add(line);
        }
        if (fill)
        {
            grid.MaxHeight = rows * 260 + (rows - 1) * 12;
            grid.VerticalAlignment = VerticalAlignment.Top;
        }
        return grid;
    }

    /// <summary>Three to a row; four make two rows of two.</summary>
    internal static Grid Tiles(IReadOnlyList<Control> tiles) => TileGrid(tiles, tiles.Count == 4 ? 2 : 3, fill: true);

    /// <summary>Music: the picture of one answer, and under it the choices it draws, two by two.</summary>
    private Control MusicPane()
    {
        var how = new HowView(_p) { MinHeight = 120 };
        _how = how;

        // The extension's "What to do", in its words and its order. Pause leaves out "Turn down
        // to", as the extension's popup hides its slider: a level means nothing to a paused player.
        var pause = Prefs.ReadMode() == MusicMode.Pause;
        var mode = new Segmented(_p, "What to do", pause ? 1 : 0, WindowText.WhatDown, WindowText.WhatPause);
        mode.Chosen += (_, _) =>
        {
            _do.SetMode(mode.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown);
            // The level's tile comes or goes, and the others take its place: the page is made again.
            Dispatcher.UIThread.Post(Build);
        };
        var duckAt = new Segmented(_p, "When the music goes down", _last.View.DuckAt == DuckAt.AsItArrives ? 1 : 0, WindowText.WhenDone, WindowText.WhenArrives);
        duckAt.Chosen += (_, _) =>
        {
            _do.SetDuckAt(duckAt.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone);
            Refresh();
        };
        var tasks = new Segmented(_p, WindowText.WhileTasksRunTitle, Prefs.ReadWhileTasksRun() == WhileTasksRun.StayUp ? 1 : 0, WindowText.TasksGoDown, WindowText.TasksStayUp);
        tasks.Chosen += (_, _) =>
        {
            _do.SetWhileTasksRun(tasks.Selected == 1 ? WhileTasksRun.StayUp : WhileTasksRun.GoDown);
            Refresh();
        };
        var level = new LevelSlider(_p, "Turn down to", Prefs.MinDuckLevel, Prefs.MaxDuckLevel, Prefs.ReadDuckLevel(), WindowText.Percent);
        level.Moved += (_, _) =>
        {
            _do.SetDuckLevel(level.Value);
            Refresh();
        };
        var followed = Ramp.Text("", Ramp.Body, _p.Text2);

        var tiles = new List<Control>
        {
            Tile(null, "What to do", () => (WindowText.ModeHint(mode.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown), false), mode),
            Tile(null, "When the music goes down", () => (WindowText.DuckAtHint(duckAt.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone), false), duckAt),
            Tile(null, WindowText.WhileTasksRunTitle, () => (WindowText.WhileTasksRunHint(tasks.Selected == 1 ? WhileTasksRun.StayUp : WhileTasksRun.GoDown), false), tasks),
        };
        if (!pause) tiles.Add(Tile(null, "Turn down to", () => (MacText.LevelHint(level.Value), false), level));
        tiles.Add(Tile(null, "Sessions that move the music", () => ("Every session, or only one you pick on the Now page", false), followed));

        _refresh.Add(() =>
        {
            followed.Text = _last.View.LockedTo is null ? "Every session" : WindowText.FollowHint(_last.View);
            var moving = how.Show(mode.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown,
                duckAt.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone, level.Value);
            if (moving) _motion.Start();
        });

        var choices = TileGrid(tiles, 2, fill: false);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,12,Auto") };
        grid.Children.Add(how);
        Grid.SetRow(choices, 2);
        grid.Children.Add(choices);
        return grid;
    }

    /// <summary>Connections: where Viblyy listens, each with its state in the corner.</summary>
    private Control ConnectionsPane()
    {
        var connect = new PushButton(_p, "Connect");
        connect.Click += (_, _) =>
        {
            if (_last.HooksInstalled) _do.DisconnectHooks(); else _do.ConnectHooks();
            Refresh();
        };
        var allow = new PushButton(_p, "Allow…");
        allow.Click += (_, _) => _do.AllowDesktop();
        // Not linked may be an extension not installed: the button is the way to it.
        var get = new PushButton(_p, WindowText.GetExtension);
        get.Click += (_, _) => _do.OpenExtension();

        var tiles = new List<Control>
        {
            Tile(Icons.Terminal, "Claude Code hooks", () => (WindowText.HooksSignal(_last.HooksInstalled, _last.LastHook, _last.Now), false), connect, HooksState, claude: true),
            Tile(Icons.Chat, WindowText.ClaudeDesktop, () => (MacText.DesktopHint(_last.DesktopAllowed, _last.ClaudeLocale), false), allow, DesktopState, claude: true),
            Tile(Icons.Desktop, WindowText.ChatGpt, () => (MacText.ChatGptHint(_last.DesktopAllowed, _last.ChatGptUnrecognised), false), null, null, claude: true),
            Tile(Icons.Globe, WindowText.BrowserMusic, () => (WindowText.BrowserHint(_last.BrowserLinked, _last.BrowserOff), false), get, BrowserState, claude: true),
            Tile(Icons.Players, "Spotify and Apple Music", () => (MacText.PlayersHint, false), null),
        };

        _refresh.Add(() =>
        {
            connect.Text = _last.HooksInstalled ? "Disconnect" : "Connect";
            allow.IsVisible = !_last.DesktopAllowed;
            get.IsVisible = !_last.BrowserLinked && !_last.BrowserOff;
        });
        return Tiles(tiles);
    }

    // The word and the dot in the corner of each connection's tile.

    private (string Text, bool Ok)? HooksState() => (WindowText.Connected(_last.HooksInstalled), _last.HooksInstalled);

    /// <summary>Claude Desktop is followed once macOS allows it; until then its tile has the button and no state.</summary>
    private (string Text, bool Ok)? DesktopState()
    {
        if (!_last.DesktopAllowed) return null;
        return (WindowText.DesktopFollowed, true);
    }

    private (string Text, bool Ok)? BrowserState() => (WindowText.BrowserStatus(_last.BrowserLinked, _last.BrowserOff), _last.BrowserLinked);

    /// <summary>General: the app itself, who is signed in, and what it keeps.</summary>
    private Control GeneralPane()
    {
        var tiles = new List<Control>();

        var login = new Toggle(_p, "Open at login", _last.OpenAtLogin);
        login.IsCheckedChanged += (_, _) => _do.SetOpenAtLogin(login.On);
        tiles.Add(Tile(Icons.Power, "Open at login", () => ("Viblyy waits in the menu bar from the moment you log in", false), login));

        // Dark for everyone at first, Light for whoever picks it; applied at once.
        var theme = new Segmented(_p, "Theme", _p.IsDark ? (int)AppTheme.Dark : (int)AppTheme.Light, "Light", "Dark");
        theme.Chosen += (_, _) =>
        {
            _do.SetTheme((AppTheme)theme.Selected);
            Dispatcher.UIThread.Post(Build);
        };
        tiles.Add(Tile(Icons.Theme, "Theme", () => (MacText.ThemeHint((AppTheme)theme.Selected), false), theme));

        // Who is signed in, the way out, and the way to be forgotten. Not there on a build
        // with no account project (AccountConfig.IsConfigured), where there is nothing to show.
        var hasAccount = _last.Account != AccountStatus.NotRequired;
        var canDelete = hasAccount && _last.Email is not null;
        var hasNewer = _last.NewVersion is not null;
        PushButton? signOut = null;
        if (hasAccount)
        {
            signOut = new PushButton(_p, "Sign out");
            signOut.Click += (_, _) => _do.SignOut();
            tiles.Add(Tile(Icons.Contact, "Account", () => (WindowText.AccountHint(_last.Account, _last.Email), false), signOut));
        }

        // The Mac app is a download and never updates itself, so it says when a newer one is
        // out (Updates), and asking viblyy.com can be turned off.
        PushButton? download = null;
        if (hasNewer)
        {
            download = new PushButton(_p, "", ButtonKind.Primary);
            download.Click += (_, _) => _do.Download();
            tiles.Add(Tile(Icons.Update, "A newer Viblyy is out", () => ($"You have {_last.Version}", false), download));
        }

        // Viblyy for Intel on Apple silicon reads other apps' CPU through Rosetta's numbers,
        // and the build for the chip needs none of that (Rosetta), so it says where that one is.
        if (_last.Translated)
        {
            var appleSilicon = new PushButton(_p, "Download", ButtonKind.Primary);
            appleSilicon.Click += (_, _) => _do.OpenAppleSilicon();
            tiles.Add(Tile(Icons.Info, Rosetta.Title, () => (Rosetta.Body(true)!, false), appleSilicon));
        }
        var updates = new Toggle(_p, "Check for updates", Prefs.ReadCheckUpdates());
        updates.IsCheckedChanged += (_, _) => _do.SetCheckUpdates(updates.On);
        tiles.Add(Tile(Icons.Update, "Check for updates", () => ("Asks viblyy.com once a day whether a newer version is out", false), updates));
        var openLog = new PushButton(_p, "Open");
        openLog.Click += (_, _) => _do.OpenLog();
        tiles.Add(Tile(Icons.Document, "Log", () => ("Every signal and what Viblyy did with it, kept on this Mac", false), openLog));
        var privacy = new PushButton(_p, "viblyy.com/privacy");
        privacy.Click += (_, _) => _do.OpenPrivacy();
        tiles.Add(Tile(Icons.Shield, "Privacy", () => (WindowText.PrivacyHint(_last.Account != AccountStatus.NotRequired), false), privacy));

        if (canDelete)
        {
            // Asked in the tile itself, and the second press deletes: a question that has to be
            // answered twice is the safeguard a dialog would be.
            var delete = new PushButton(_p, "Delete account");
            string? said = null;
            var deleteTile = Tile(Icons.Delete, "Delete account", () => (said ?? WindowText.DeleteAccountHint, false), delete);
            delete.Click += async (_, _) =>
            {
                if (!_deleteAsked)
                {
                    _deleteAsked = true;
                    said = WindowText.DeleteAccountQuestion.Replace("this PC", "this Mac", StringComparison.Ordinal);
                    delete.Text = "Delete for good";
                    deleteTile.Refresh();
                    return;
                }
                _deleteAsked = false;
                delete.Text = "Delete account";
                said = await _do.DeleteAccount() ? WindowText.DeleteAccountDone : null;
                Refresh();
            };
            tiles.Add(deleteTile);
        }

        _refresh.Add(() =>
        {
            var s = _last;
            if (signOut is not null) signOut.IsVisible = s.Account == AccountStatus.SignedIn;
            if (download is not null) download.Text = s.NewVersion is null ? "" : $"Download {s.NewVersion}";
            // A tile that should come or go is another page: made again, once this look is over.
            var account = s.Account != AccountStatus.NotRequired;
            if (account != hasAccount || (account && s.Email is not null) != canDelete || (s.NewVersion is not null) != hasNewer)
                Dispatcher.UIThread.Post(Build);
        });
        return Tiles(tiles);
    }
}
