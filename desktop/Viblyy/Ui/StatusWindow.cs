namespace Viblyy.Ui;

/// <summary>Everything the window shows, taken from the app in one piece each time it is drawn.</summary>
internal sealed record WindowState(
    TrackerView View,
    IReadOnlyList<Dip> Dips,
    DayTotal Today,
    int Streak,
    int AllAnswers,
    IReadOnlyList<Dip> TodayDips,
    DateTimeOffset Started,
    PlayerInfo? Player,
    string? Playing,
    bool HooksInstalled,
    DateTimeOffset? LastHookSignal,
    WslView Wsl,
    bool BrowserLinked,
    string? Inside,
    string? ClaudeLocale,
    bool ChatGptUnrecognised,
    bool AutostartOn,
    bool NothingYet,
    AccountView Account,
    DateTimeOffset Now,
    // The keys that bring the music back up from anywhere, or null when another app holds them (Hotkey).
    string? Hotkey = null,
    // Linked, but the extension is switched off in its popup (BrowserSwitches).
    bool BrowserOff = false);

/// <summary>
/// Claude Code in WSL: the distributions installed, the ones Viblyy's hooks are in, and
/// whether a connect is under way, which can take seconds while WSL starts.
/// </summary>
internal sealed record WslView(IReadOnlyList<string> Distros, IReadOnlyList<string> Connected, bool Busy)
{
    /// <summary>Shown only where there is WSL, or hooks left in one that has since gone.</summary>
    public bool Shown => Distros.Count > 0 || Connected.Count > 0;

    /// <summary>Every distribution has the hooks: the button takes them out. Otherwise it puts them in.</summary>
    public bool AllConnected => Connected.Count > 0 && Distros.All(d => Connected.Contains(d, StringComparer.OrdinalIgnoreCase));
}

/// <summary>What the window can ask the app to do. The window decides nothing itself.</summary>
internal sealed record WindowActions(
    Action BringMusicBack,
    Action<WindowText.PauseChoice> Pause,
    Action Resume,
    Action OpenWindow,
    Action OpenSettings,
    Action<string> Lock,
    Action Unlock,
    Action<bool> SetAutostart,
    Action<DuckAt> SetDuckAt,
    Action<WhileTasksRun> SetWhileTasksRun,
    Action<MusicMode> SetMode,
    Action<int> SetDuckLevel,
    Action<AppTheme> SetTheme,
    Func<int, Task> PreviewDuckLevel,
    Func<Task> EndPreview,
    Action ConnectHooks,
    Action DisconnectHooks,
    Action ConnectWsl,
    Action DisconnectWsl,
    Action OpenLog,
    Action OpenPrivacy,
    Action<string> Tell,
    Action<Tip> CloseTip,
    Action<string> DismissLanguage,
    Action SignIn,
    Action PasteCode,
    Action SignOut,
    Action DeleteAccount,
    Action PrepareUninstall,
    Action Quit,
    Action OpenExtension)
{
    /// <summary>For a window that is only looked at: the screenshots (desktop/Viblyy.Snap).</summary>
    public static readonly WindowActions None = new(
        () => { }, _ => { }, () => { }, () => { }, () => { }, _ => { }, () => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { },
        _ => Task.CompletedTask, () => Task.CompletedTask, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, _ => { }, _ => { },
        _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { });
}

/// <summary>
/// Viblyy's window: Now, with the music and the sessions it follows, and Settings.
/// The design and the reasons for it are in docs/desktop.md, under "The window".
///
/// It opens at 1120 x 630, the proportion of a screen, and both pages are laid out across
/// it, never down it: Now is the music on the left and the sessions and today on the right;
/// Settings is its three pages named on the left and the open one's tiles on the right. The
/// window does not go narrower than 960 x 540, where both still stand side by side; on a
/// screen smaller than that the page scrolls instead of stacking.
///
/// Closing it hides it — the app lives in the notification area and the window is one way
/// in. Every size goes through <see cref="Look.S"/>, so the window is sharp at any scale, and
/// the colours are the Theme chosen in Settings, dark until Light is picked.
/// </summary>
internal sealed class StatusWindow : Form
{
    private readonly Look _look = new();
    private readonly Func<WindowState> _state;
    private readonly WindowActions _do;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private WindowState? _last;

    // Decided at the first look and kept, so connecting Claude Code halfway through — which
    // alone would count as met before (Setup.IsDone) — does not end the setup under the hand.
    private bool? _setupOpen;

    // Set from the state, never read back from a control: a control reads as hidden while its
    // page is. Whether the sign-in card or the setup stands in for Now; whether Settings shows
    // the account, the way to delete it, and WSL; whether Pause is chosen, which has no level;
    // and how many of the places someone uses Claude in are not connected.
    private bool _cover;
    private bool _hasAccount, _canDelete, _hasWsl, _pause;
    private int _missing;

    private readonly SelectorBar _tabs;
    private readonly Panel _now;
    private readonly Panel _settings;

    // Now
    private readonly FluentButton _bringBack;
    private readonly HeroCard _hero;
    private readonly FollowingCard _following;
    private readonly TodayCard _today;
    private readonly SetupCard _setup;
    private readonly AccountCard _account;
    private readonly InfoBar _inside;
    private readonly InfoBar _language;
    private readonly InfoBar _chatGptLanguage;
    private bool _chatGptHidden;
    private readonly TipCard _tip;
    private readonly Dictionary<string, SessionRow> _rows = new(StringComparer.Ordinal);

    // Settings: the pages down the left, and every tile of all three.
    private readonly RailItem[] _rail;
    private int _pane;
    private readonly HowView _how;
    private readonly SettingTile _modeTile, _duckAtTile, _tasksTile, _levelTile, _sessionsTile, _shortcutTile;
    private readonly SettingTile _hooksTile, _desktopTile, _browserTile, _wslTile, _uninstallTile;
    private readonly SettingTile _autostartTile, _themeTile, _accountTile, _logTile, _privacyTile, _deleteTile;
    private readonly SettingTile[] _tiles;
    private readonly Segmented _duckAtChoice;
    private readonly Segmented _tasksChoice;
    private readonly Segmented _themeChoice;
    private readonly Segmented _modeChoice;
    private readonly Slider _duckLevelSlider;

    // The slider's preview, kept in step with the sound: while one is on its way only the
    // latest value waits, and the release lets the last one land before the music is let go.
    private Task _levelWork = Task.CompletedTask;
    private int? _pendingLevel;
    private readonly FluentButton _connectHooks;
    private readonly FluentButton _connectWsl;
    private readonly FluentButton _getExtension;
    private readonly FluentButton _signOut;
    private readonly ToggleSwitch _autostartSwitch;
    private readonly TextBlock _footer;
    private readonly FluentButton _quit;

    public StatusWindow(Func<WindowState> state, WindowActions actions, Icon icon)
    {
        _state = state;
        _do = actions;
        Text = "Viblyy";
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        _tabs = new SelectorBar(_look, "Now", "Settings");
        _tabs.SelectionChanged += (_, _) => ShowPage();
        _now = Page("Now");
        _settings = Page("Settings");
        // A page's scroll bar takes its theme from its own handle, which the window's first
        // ApplyTheme comes too early for: without this it opened light on a dark page.
        foreach (var page in new[] { _now, _settings }) page.HandleCreated += (_, _) => Dwm.ScrollBars(page, _look.P);
        Controls.AddRange([_tabs, _now, _settings]);

        _bringBack = new FluentButton(_look, "Music back up now", ButtonKind.Primary);
        _bringBack.Click += (_, _) =>
        {
            if (_last?.View.IsPaused(DateTimeOffset.Now) == true) _do.Resume(); else _do.BringMusicBack();
        };
        _hero = new HeroCard(_look, _bringBack);
        _following = new FollowingCard(_look, () => _last is null ? "" : WindowText.FollowHint(_last.View));
        _today = new TodayCard(_look);
        _setup = new SetupCard(_look, actions, FinishSetup);
        // Signed out, this stands in for the whole page, the setup included: nothing on it
        // moves the music until someone is signed in (Account.MayDuck).
        _account = new AccountCard(_look, _do.SignIn, _do.PasteCode) { Visible = false };
        // Started from inside another app's package, and the way out through Explorer did not
        // work (Container). Above everything else: until it is started again, Chrome cannot
        // find it, and nothing else on the page would say why.
        var quitFromBar = new FluentButton(_look, "Quit Viblyy", ButtonKind.Primary);
        quitFromBar.Click += (_, _) => _do.Quit();
        _inside = new InfoBar(_look, () =>
        [
            new Run(WindowText.InsideTitle(_last?.Inside ?? "another app"), _look.T.BodyStrong, _look.P.Text),
            new Run(WindowText.InsideHint, _look.T.Body, _look.P.Text),
        ], quitFromBar);
        // Claude Desktop in another language than English (ClaudeLanguage): nothing else on the
        // page would say why its chat is not followed. Hidden by hand for that language only.
        var hideLanguage = new FluentButton(_look, "Hide");
        hideLanguage.Click += (_, _) => { if (_last?.ClaudeLocale is { } locale) _do.DismissLanguage(locale); };
        _language = new InfoBar(_look, () =>
        [
            new Run(WindowText.LanguageTitle, _look.T.BodyStrong, _look.P.Text),
            new Run(WindowText.LanguageHint(ClaudeLanguage.Name(_last?.ClaudeLocale ?? "")), _look.T.Body, _look.P.Text),
        ], hideLanguage);
        // The ChatGPT app in a language the watcher's labels do not know (ChatGptWatcher):
        // its Chat mode goes unfollowed, and nothing else would say why. Hidden until Viblyy
        // starts again.
        var hideChatGpt = new FluentButton(_look, "Hide");
        hideChatGpt.Click += (_, _) => { _chatGptHidden = true; if (_last is { } last) Refresh(last); };
        _chatGptLanguage = new InfoBar(_look, () =>
        [
            new Run(WindowText.ChatGptLanguageTitle, _look.T.BodyStrong, _look.P.Text),
            new Run(WindowText.ChatGptLanguageHint, _look.T.Body, _look.P.Text),
        ], hideChatGpt);
        // The one next step (Tips): Claude Code's hooks, the link with Chrome, the other moment
        // for the music, the icon onto the taskbar. Its button does it; its cross closes it.
        _tip = new TipCard(_look, tip =>
        {
            // The way to the extension is not the end of the tip: it stays until a browser is linked.
            if (tip == Tip.LinkChrome) { _do.OpenExtension(); return; }
            if (tip == Tip.ConnectCode) _do.ConnectHooks();
            else if (tip == Tip.AsItArrives) _do.SetDuckAt(DuckAt.AsItArrives);
            _do.CloseTip(tip);
        }, _do.CloseTip);
        _now.Controls.AddRange([_hero, _following, _today, _account, _setup, _inside, _language, _chatGptLanguage, _tip]);

        // Music: the picture, and the four choices it draws.
        _how = new HowView(_look);
        // The extension's "What to do", in its words and its order. Pause hides "Turn down to",
        // as the extension's popup hides its slider: a level means nothing to a paused player.
        _modeChoice = new Segmented(_look, "What to do", "Turn down", "Pause");
        _modeChoice.Chosen += (_, _) =>
        {
            _do.SetMode(Mode);
            if (_last is not null) Refresh(_state());
        };
        _modeTile = new SettingTile(_look, null, "What to do", () => (WindowText.ModeHint(Mode), false), _modeChoice);
        _duckAtChoice = new Segmented(_look, "When the music goes down", "When it's done", "As it arrives");
        _duckAtChoice.Chosen += (_, _) =>
        {
            _do.SetDuckAt(At);
            ShowHow();
        };
        _duckAtTile = new SettingTile(_look, null, "When the music goes down", () => (WindowText.DuckAtHint(At), false), _duckAtChoice);
        // Claude Code ends a turn with a task still running in the background, and is woken
        // when it is done. Whether that first answer counts is a choice, Elliot's 2026-10-12.
        _tasksChoice = new Segmented(_look, WindowText.WhileTasksRunTitle, WindowText.TasksGoDown, WindowText.TasksStayUp)
        {
            Selected = Prefs.ReadWhileTasksRun() == WhileTasksRun.StayUp ? 1 : 0,
        };
        _tasksTile = new SettingTile(_look, null, WindowText.WhileTasksRunTitle, () => (WindowText.WhileTasksRunHint(Tasks), false), _tasksChoice);
        _tasksChoice.Chosen += (_, _) =>
        {
            _do.SetWhileTasksRun(Tasks);
            _tasksTile.Invalidate();
        };
        _duckLevelSlider = new Slider(_look, "Turn down to", Prefs.MinDuckLevel, Prefs.MaxDuckLevel, WindowText.Percent)
        {
            Value = Prefs.ReadDuckLevel(),
        };
        _duckLevelSlider.Moved += (_, _) => PreviewLevel();
        _duckLevelSlider.Released += (_, _) => ReleaseLevel();
        _levelTile = new SettingTile(_look, null, "Turn down to", () => (WindowText.DuckLevelHint(_duckLevelSlider.Value), false), _duckLevelSlider);
        _sessionsTile = new SettingTile(_look, null, "Sessions that move the music",
            () => ("Every session, or only one you pick on the Now page", false),
            new TextBlock(_look, () => [new Run(_last?.View.LockedTo is null ? "Every session" : WindowText.FollowHint(_last.View), _look.T.Body, _look.P.Text2)]));
        // The shortcut is fixed, not a setting (docs/desktop.md), but the menu by the clock was
        // the only place that named it, and nobody opens that to learn what the keyboard can do.
        _shortcutTile = new SettingTile(_look, null, WindowText.ShortcutTitle, () => (WindowText.ShortcutHint(_last?.Hotkey), false),
            new TextBlock(_look, () => _last?.Hotkey is { } keys
                ? [new Run(keys, _look.T.BodyStrong, _look.P.Text)]
                : [new Run(WindowText.ShortcutTaken, _look.T.Body, _look.P.Text2)]));

        // Connections: where Viblyy listens, each with its state in the corner.
        // Connect, or Disconnect once connected: the way to take the hooks out before an
        // uninstall, which cannot reach Claude Code's settings itself (ClaudeCodeHooks, "Disconnecting").
        _connectHooks = new FluentButton(_look, "Connect");
        _connectHooks.Click += (_, _) =>
        {
            if (_last?.HooksInstalled == true) _do.DisconnectHooks();
            else _do.ConnectHooks();
        };
        _hooksTile = new SettingTile(_look, Glyph.Terminal, "Claude Code hooks",
            () => _last is null ? ("", false) : (WindowText.HooksSignal(_last.HooksInstalled, _last.LastHookSignal, _last.Now), false),
            _connectHooks, HooksState, claude: true);
        _desktopTile = new SettingTile(_look, Glyph.Chat, WindowText.ClaudeDesktop,
            () => ("Followed automatically, whether its window is open or minimised", false), null, DesktopState, claude: true);
        // Not linked may be an extension not installed, which the app cannot tell from one
        // whose link is off: while nothing is linked, the button is the way to the extension.
        _getExtension = new FluentButton(_look, WindowText.GetExtension);
        _getExtension.Click += (_, _) => _do.OpenExtension();
        _browserTile = new SettingTile(_look, Glyph.Globe, WindowText.BrowserMusic,
            () => (WindowText.BrowserHint(_last?.BrowserLinked == true, _last?.BrowserOff == true), false), _getExtension, BrowserState, claude: true);
        _connectWsl = new FluentButton(_look, "Connect");
        _connectWsl.Click += (_, _) =>
        {
            if (_last is null || _last.Wsl.Busy) return;
            if (_last.Wsl.AllConnected) _do.DisconnectWsl();
            else _do.ConnectWsl();
        };
        _wslTile = new SettingTile(_look, Glyph.Terminal, "Claude Code in WSL",
            () => _last is null ? ("", false) : (WindowText.Wsl(_last.Wsl.Distros, _last.Wsl.Connected, _last.Wsl.Busy), false),
            _connectWsl, WslState, claude: true);
        // Packaged only: the Store's uninstall runs none of Viblyy's code, so this is where the
        // hooks and Chrome's key come out (TrayApp.PrepareUninstall). A loose exe has Disconnect,
        // and is removed by hand.
        var cleanUp = new FluentButton(_look, "Clean up");
        cleanUp.Click += (_, _) => _do.PrepareUninstall();
        _uninstallTile = new SettingTile(_look, Glyph.Delete, WindowText.PrepareUninstall, () => (WindowText.PrepareUninstallHint, false), cleanUp);

        // General: the app itself, and who is signed in.
        _autostartSwitch = new ToggleSwitch(_look, "Start with Windows");
        _autostartSwitch.Toggled += (_, _) => _do.SetAutostart(_autostartSwitch.Checked);
        _autostartTile = new SettingTile(_look, Glyph.Power, "Start with Windows",
            () => ("Viblyy waits in the notification area from sign-in", false), _autostartSwitch);
        // Dark for everyone at first, Light for whoever picks it; applied at once.
        _themeChoice = new Segmented(_look, "Theme", "Light", "Dark") { Selected = (int)Prefs.ReadTheme() };
        _themeChoice.Chosen += (_, _) =>
        {
            _do.SetTheme((AppTheme)_themeChoice.Selected);
            UseTheme();
        };
        _themeTile = new SettingTile(_look, Glyph.Theme, "Theme", () => (WindowText.ThemeHint((AppTheme)_themeChoice.Selected), false), _themeChoice);
        // Who is signed in, the way out, and the way to be forgotten. Left out on a build with
        // no account project (AccountConfig.IsConfigured), where there is nothing to show.
        _signOut = new FluentButton(_look, "Sign out");
        _signOut.Click += (_, _) => _do.SignOut();
        _accountTile = new SettingTile(_look, Glyph.Contact, "Account",
            () => (WindowText.AccountHint(_last?.Account.Status ?? AccountStatus.NotRequired, _last?.Account.Email), false), _signOut);
        var openLog = new FluentButton(_look, "Open");
        openLog.Click += (_, _) => _do.OpenLog();
        _logTile = new SettingTile(_look, Glyph.Document, "Log",
            () => ("Every signal and what Viblyy did with it, kept on this PC", false), openLog);
        var privacy = new FluentButton(_look, "viblyy.com/privacy");
        privacy.Click += (_, _) => _do.OpenPrivacy();
        _privacyTile = new SettingTile(_look, Glyph.Shield, "Privacy",
            () => (WindowText.PrivacyHint(AccountConfig.IsConfigured), false), privacy);
        var delete = new FluentButton(_look, "Delete account");
        delete.Click += (_, _) => _do.DeleteAccount();
        _deleteTile = new SettingTile(_look, Glyph.Close, "Delete account", () => (WindowText.DeleteAccountHint, false), delete);

        _tiles =
        [
            _modeTile, _duckAtTile, _tasksTile, _levelTile, _sessionsTile, _shortcutTile,
            _hooksTile, _desktopTile, _browserTile, _wslTile, _uninstallTile,
            _autostartTile, _themeTile, _accountTile, _logTile, _privacyTile, _deleteTile,
        ];

        // The three pages, each with a line that says how it stands.
        _rail =
        [
            new RailItem(_look, Glyph.Music, WindowText.SettingsMusic, () => (WindowText.MusicSummary(Mode, _duckLevelSlider.Value, At), false)),
            new RailItem(_look, Glyph.Link, WindowText.SettingsConnections, () => (WindowText.ConnectionsSummary(_missing), _missing == 0)),
            new RailItem(_look, Glyph.Settings, WindowText.SettingsGeneral, () => (WindowText.GeneralSummary((AppTheme)_themeChoice.Selected), false)),
        ];
        for (var i = 0; i < _rail.Length; i++)
        {
            var pane = i;
            _rail[i].Click += (_, _) => ShowPane(pane);
        }
        _rail[0].Selected = true;

        _footer = new TextBlock(_look, () =>
            [new Run($"Viblyy {Version} · Closing this window keeps Viblyy running in the notification area.", _look.T.Caption, _look.P.Text3)]);
        _quit = new FluentButton(_look, "Quit Viblyy");
        _quit.Click += (_, _) => _do.Quit();
        foreach (var item in _rail) _settings.Controls.Add(item);
        _settings.Controls.Add(_how);
        foreach (var tile in _tiles) _settings.Controls.Add(tile);
        _settings.Controls.AddRange([_quit, _footer]);

        _tick.Tick += (_, _) => Refresh(_state());
        ShowPage();
    }

    /// <summary>Set when the app is quitting, so closing really closes.</summary>
    public bool Quitting { get; set; }

    /// <summary>For the screenshots: shown without taking the keyboard from whoever is typing.</summary>
    public bool Quiet { get; init; }

    protected override bool ShowWithoutActivation => Quiet;

    /// <summary>For the screenshots: the setup open at a step, with these answers.</summary>
    public void ShowSetup(SetupStep step, SetupUses uses, bool claudeSeen = false, bool tried = false)
    {
        _setupOpen = true;
        _setup.Show(step, uses, claudeSeen, tried);
        if (_last is not null) Refresh(_last);
    }

    /// <summary>For the screenshots: a page of Settings, without bringing the window to the front.</summary>
    public void ShowSettingsPane(int pane)
    {
        _tabs.Selected = 1;
        ShowPane(pane);
        if (_last is not null) Refresh(_last);
    }

    public static string Version =>
        typeof(StatusWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

    private MusicMode Mode => _modeChoice.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown;

    private DuckAt At => _duckAtChoice.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone;

    private WhileTasksRun Tasks => _tasksChoice.Selected == 1 ? WhileTasksRun.StayUp : WhileTasksRun.GoDown;

    // The word and the dot in the corner of each connection's tile.

    private (string Text, bool Ok)? HooksState()
    {
        if (_last is not { } s) return null;
        return (WindowText.Connected(s.HooksInstalled), s.HooksInstalled);
    }

    private (string Text, bool Ok)? DesktopState() => (WindowText.DesktopFollowed, true);

    private (string Text, bool Ok)? BrowserState()
    {
        var linked = _last?.BrowserLinked == true;
        return (WindowText.BrowserStatus(linked, _last?.BrowserOff == true), linked);
    }

    private (string Text, bool Ok)? WslState()
    {
        if (_last is not { } s) return null;
        return (WindowText.Connected(s.Wsl.AllConnected), s.Wsl.AllConnected);
    }

    public void ShowNow()
    {
        _tabs.Selected = 0;
        Bring();
    }

    public void ShowSettings()
    {
        _tabs.Selected = 1;
        Bring();
    }

    private void Bring()
    {
        Refresh(_state());
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    /// <summary>The picture over the Music settings, drawn again for what is chosen now.</summary>
    private void ShowHow()
    {
        _how.Show(Mode, At, _duckLevelSlider.Value);
        _duckAtTile.Invalidate();
        _levelTile.Invalidate();
        _rail[0].Invalidate();
    }

    private void PreviewLevel()
    {
        ShowHow();
        _pendingLevel = _duckLevelSlider.Value;
        if (_levelWork.IsCompleted) _levelWork = RunPreviews();
    }

    private async Task RunPreviews()
    {
        while (_pendingLevel is { } level)
        {
            _pendingLevel = null;
            try { await _do.PreviewDuckLevel(level); }
            catch (Exception) { /* a preview is a courtesy; the level is saved at the release either way */ }
        }
    }

    private async void ReleaseLevel()
    {
        var level = _duckLevelSlider.Value;
        _pendingLevel = null;
        await _levelWork;
        _do.SetDuckLevel(level);
        try { await _do.EndPreview(); }
        catch (Exception) { /* the next send brings the music up in any case */ }
        Refresh(_state());
    }

    public void Refresh(WindowState state)
    {
        _last = state;
        if (!Visible) return;

        var v = state.View;
        var paused = v.IsPaused(state.Now);
        // Signed out, the account card instead of the page; then the setup instead of the
        // page, until it is done or skipped. Only the notice that Chrome cannot find this
        // start stands above them: nothing in either would work. The setup is decided only
        // once the account is settled, so signing in does not skip it.
        var signIn = state.Account.Blocks;
        var setup = !signIn && (_setupOpen ??= !Setup.IsDone(state.HooksInstalled));
        _cover = signIn || setup;
        _account.Visible = signIn;
        if (signIn) _account.Show(state.Account);
        _setup.Visible = setup;
        if (setup) _setup.Refresh(state);
        _inside.Visible = state.Inside is not null;
        _language.Visible = !signIn && ClaudeLanguage.Warn(state.ClaudeLocale);
        _chatGptLanguage.Visible = !signIn && state.ChatGptUnrecognised && !_chatGptHidden;

        _bringBack.Text = paused ? "Resume" : "Music back up now";
        // Not over a browser out of reach: nothing of its music is down to bring back.
        _bringBack.Visible = (paused || (v.Ducked && state.Player is not { OutOfReach: true })) && !state.NothingYet;
        _hero.Visible = !_cover;
        _following.Visible = !_cover;
        _today.Visible = !_cover;
        if (!_cover) _hero.Show(state);

        // Hooks in WSL are Claude Code connected too: no tip asks someone who uses only WSL to connect.
        var codeConnected = state.HooksInstalled || state.Wsl.Connected.Count > 0;
        var uses = Setup.ReadUses();
        // An extension switched off is linked all the same: the tip about linking is not its answer.
        var tip = _cover ? null : Tips.Next(uses, codeConnected, state.BrowserLinked || state.BrowserOff, v.DuckAt, state.AllAnswers, Tips.ReadClosed());
        _tip.Visible = tip is not null;
        if (tip is { } t && _tip.Tip != t) _tip.Show(t);

        _today.Dips = _cover ? [] : state.TodayDips;
        _today.Now = state.Now;
        _today.Hint = WindowText.TodaySince(state.Started, state.Now, TimeZoneInfo.Local);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in _cover ? [] : v.Sessions)
        {
            keys.Add(s.Key);
            if (!_rows.TryGetValue(s.Key, out var row))
            {
                row = new SessionRow(_look, r =>
                {
                    if (r.Session is not { } session) return;
                    if (r.Locked) _do.Unlock(); else _do.Lock(session.Key);
                });
                _rows[s.Key] = row;
                _following.Controls.Add(row);
            }
            row.Show(s, WindowText.Detail(s, v.Sessions), v.LockedTo == s.Key);
        }
        foreach (var gone in _rows.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _rows[gone].Dispose();
            _rows.Remove(gone);
        }
        _following.Empty = _rows.Count == 0;

        _hasAccount = state.Account.Status != AccountStatus.NotRequired;
        _canDelete = _hasAccount && state.Account.Email is not null;
        // The way out is there only for someone who is in. Signed out the row read "Not signed
        // in" beside a "Sign out" that had nothing to do (seen 2026-10-08, with the first build
        // that requires the account); the Mac's window has hidden it from the start.
        _signOut.Visible = state.Account.Status == AccountStatus.SignedIn;

        // "Connect again" went: pointing moved hooks at a moved exe is what Disconnect and
        // Connect do in turn, and the packaged app's hooks call its alias, which never moves.
        _connectHooks.Text = state.HooksInstalled ? "Disconnect" : "Connect";
        _hasWsl = state.Wsl.Shown;
        _connectWsl.Text = state.Wsl.AllConnected ? "Disconnect" : "Connect";
        _connectWsl.Enabled = !state.Wsl.Busy;
        _getExtension.Visible = !state.BrowserLinked && !state.BrowserOff;
        _autostartSwitch.Checked = state.AutostartOn;
        _duckAtChoice.Selected = v.DuckAt == DuckAt.AsItArrives ? 1 : 0;
        _tasksChoice.Selected = Prefs.ReadWhileTasksRun() == WhileTasksRun.StayUp ? 1 : 0;
        _pause = Prefs.ReadMode() == MusicMode.Pause;
        _modeChoice.Selected = _pause ? 1 : 0;
        // What someone said they use and is not connected. WSL counts once some of it is in:
        // a distribution nobody connected is a choice, not something missing.
        _missing = (uses.Code && !codeConnected ? 1 : 0)
            + (uses.Browser && !state.BrowserLinked ? 1 : 0)
            + (state.Wsl.Connected.Count > 0 && !state.Wsl.AllConnected ? 1 : 0);
        _how.Show(Mode, At, _duckLevelSlider.Value);

        LayoutPages();
        InvalidateAll(this);
    }

    private static Panel Page(string name) => new DoubleBufferedPanel { AutoScroll = true, AccessibleName = name, AccessibleRole = AccessibleRole.PropertyPage };

    private void ShowPage()
    {
        _now.Visible = _tabs.Selected == 0;
        _settings.Visible = _tabs.Selected == 1;
        LayoutPages();
    }

    private void ShowPane(int pane)
    {
        _pane = pane;
        for (var i = 0; i < _rail.Length; i++) _rail[i].Selected = i == pane;
        LayoutPages();
        InvalidateAll(_settings);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Rescale(DeviceDpi);
        ApplyTheme();
        // The proportion of a screen, and never taller than the one it opens on.
        MinimumSize = Least();
        var area = Screen.FromControl(this).WorkingArea;
        var size = SizeFromClientSize(new Size(_look.S(1120), _look.S(630)));
        Size = new Size(Math.Min(size.Width, area.Width), Math.Min(size.Height, area.Height));
        CenterToScreen();
    }

    private const int WmNcActivate = 0x0086;

    /// <summary>
    /// The title bar in the active window's dark, whether the window has the keyboard or not.
    /// Windows 10 has no caption colour to set (<see cref="Dwm"/>'s <c>CaptionColor</c> is
    /// Windows 11's), and draws a dark title bar black while the window is active and grey
    /// when another window is: two colours over the same page, which Elliot did not want
    /// (2026-10-12). So the frame is always told it is active. The price: on Windows 10 the
    /// title bar no longer shows whether Viblyy has the keyboard. Windows 11 paints the
    /// caption in the page's colour in both states, and is left as it is.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcActivate && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) m.WParam = 1;
        base.WndProc(ref m);
    }

    /// <summary>
    /// 960 x 540: the least at which Now's two columns and Settings' tiles still stand side
    /// by side. On a screen smaller than that, the screen: a window cannot be made to fit by
    /// being forbidden to.
    /// </summary>
    private Size Least()
    {
        var area = Screen.FromControl(this).WorkingArea.Size;
        var least = SizeFromClientSize(new Size(_look.S(960), _look.S(540)));
        return new Size(Math.Min(least.Width, area.Width), Math.Min(least.Height, area.Height));
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Rescale(e.DeviceDpiNew);
        MinimumSize = Least();
        LayoutPages();
    }

    private void Rescale(int dpi)
    {
        var old = _look.T;
        _look.T = new TypeRamp(dpi / 96f);
        if (!ReferenceEquals(old, _look.T)) old.Dispose();
    }

    /// <summary>The palette the Theme choice gives now, if it is not the one on screen.</summary>
    private void UseTheme()
    {
        var now = Palette.Current;
        if (now.IsDark == _look.P.IsDark) return;
        _look.P = now;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        BackColor = _look.P.Page;
        foreach (var page in new[] { _now, _settings })
        {
            page.BackColor = _look.P.Page;
            Dwm.ScrollBars(page, _look.P);
        }
        _tabs.BackColor = _look.P.Page;
        if (IsHandleCreated) Dwm.Apply(Handle, _look.P);
        LayoutPages();
        InvalidateAll(this);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutPages();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _tick.Enabled = Visible;
        if (Visible && _last is not null) Refresh(_last);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!Quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { HideToTray(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    /// <summary>Closing hides; the first time, the app says it is still there (Setup.TakeFirstHide).</summary>
    private void HideToTray()
    {
        Hide();
        if (Setup.TakeFirstHide()) _do.Tell(WindowText.StillRunning);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _look.T.Dispose();
        }
        base.Dispose(disposing);
    }

    private void LayoutPages()
    {
        if (!IsHandleCreated) return;
        var S = _look.S;
        // A tab's name stands 12 in from its box, so the row starts 12 before the page's margin.
        _tabs.Bounds = new Rectangle(S(12), S(4), Math.Max(0, ClientSize.Width - S(24)), S(44));
        var pageBounds = new Rectangle(0, S(48), ClientSize.Width, Math.Max(0, ClientSize.Height - S(48)));
        _now.Bounds = _settings.Bounds = pageBounds;
        if (_now.Visible) LayoutNow();
        if (_settings.Visible) LayoutSettings();
    }

    /// <summary>
    /// Now, across the window: what has to be said first in bars over the whole width, then
    /// the music on the left and the sessions and today on the right, with one top and one
    /// bottom. The sign-in and the setup stand there instead, as wide and as tall.
    /// </summary>
    private void LayoutNow()
    {
        var S = _look.S;
        int margin = S(24), top = S(12), bottom = S(24), gap = S(20);
        var width = Math.Max(S(320), _now.ClientSize.Width - margin * 2);
        var scroll = _now.AutoScrollPosition.Y;
        var y = top;

        foreach (var bar in new[] { _inside, _language, _chatGptLanguage })
        {
            if (!bar.Visible) continue;
            bar.Bounds = new Rectangle(margin, y + scroll, width, S(72));
            bar.Tint();
            y += S(72 + 16);
        }

        if (_cover)
        {
            // What is left of the window's height, as the page they stand in for has it.
            var tall = Math.Max(_now.ClientSize.Height - y - bottom, S(420));
            foreach (var cover in new Surface[] { _account, _setup })
            {
                if (!cover.Visible) continue;
                cover.Bounds = new Rectangle(margin, y + scroll, width, tall);
                cover.PerformLayout();
            }
            _now.AutoScrollMinSize = new Size(0, y + tall + bottom);
            return;
        }

        if (_tip.Visible)
        {
            var h = _tip.HeightFor(width);
            _tip.Bounds = new Rectangle(margin, y + scroll, width, h);
            _tip.Tint();
            y += h + S(16);
        }

        // What is left of the window's height, and never less than the music's card needs.
        var height = Math.Max(_now.ClientSize.Height - y - bottom, Math.Max(_hero.Least, S(420)));
        var left = (width - gap) * 59 / 100;
        var right = width - gap - left;
        _hero.Bounds = new Rectangle(margin, y + scroll, left, height);
        _hero.Tint();
        _hero.PerformLayout();

        // The sessions take up to four rows, and leave today's list room for a few of its own.
        var rx = margin + left + gap;
        var rowH = S(FollowingCard.Row);
        var rows = _rows.Values.ToList();
        var room = height - gap - S(140) - _following.Head - S(4);
        var shown = Math.Min(rows.Count, Math.Clamp(room / rowH, 1, 4));
        _following.Hidden = rows.Count - shown;
        var followingH = _following.HeightFor(shown);
        _following.Bounds = new Rectangle(rx, y + scroll, right, followingH);
        _following.Tint();
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].Visible = i < shown;
            if (i >= shown) continue;
            rows[i].Ruled = i > 0;
            rows[i].Bounds = new Rectangle(1, _following.Head + i * rowH, Math.Max(0, right - 2), rowH);
        }
        _today.Bounds = new Rectangle(rx, y + scroll + followingH + gap, right, Math.Max(0, height - followingH - gap));
        _today.Tint();

        _now.AutoScrollMinSize = new Size(0, y + height + bottom);
    }

    /// <summary>
    /// Settings, across the window: the three pages named down the left, Quit and the version
    /// at that column's foot, and the open page's tiles on the right, sharing its width and
    /// its height. Music has its picture over its tiles, and the picture takes what they leave.
    /// </summary>
    private void LayoutSettings()
    {
        var S = _look.S;
        int margin = S(24), top = S(12), bottom = S(24), gap = S(12);
        var scroll = _settings.AutoScrollPosition.Y;
        var height = Math.Max(_settings.ClientSize.Height - top - bottom, S(440));
        var railW = S(200);

        for (var i = 0; i < _rail.Length; i++)
        {
            _rail[i].Bounds = new Rectangle(margin, top + scroll + i * S(52 + 4), railW, S(52));
            _rail[i].BackColor = _settings.BackColor;
        }
        var footH = _footer.HeightFor(railW);
        _footer.Bounds = new Rectangle(margin, top + scroll + height - footH, railW, footH);
        _footer.BackColor = _settings.BackColor;
        var quit = _quit.Natural;
        _quit.Bounds = new Rectangle(margin, top + scroll + height - footH - S(8) - quit.Height, quit.Width, quit.Height);
        _quit.BackColor = _settings.BackColor;

        var x = margin + railW + S(24);
        var area = new Rectangle(x, top + scroll, Math.Max(S(320), _settings.ClientSize.Width - margin - x), height);

        var page = new List<SettingTile>();
        if (_pane == 0)
        {
            page.Add(_modeTile);
            page.Add(_duckAtTile);
            page.Add(_tasksTile);
            if (!_pause) page.Add(_levelTile);
            page.Add(_sessionsTile);
            page.Add(_shortcutTile);
        }
        else if (_pane == 1)
        {
            page.Add(_hooksTile);
            page.Add(_desktopTile);
            page.Add(_browserTile);
            if (_hasWsl) page.Add(_wslTile);
            if (Packaged.IsPackaged) page.Add(_uninstallTile);
        }
        else
        {
            page.Add(_autostartTile);
            page.Add(_themeTile);
            if (_hasAccount) page.Add(_accountTile);
            page.Add(_logTile);
            page.Add(_privacyTile);
            if (_canDelete) page.Add(_deleteTile);
        }
        foreach (var tile in _tiles) tile.Visible = page.Contains(tile);
        _how.Visible = _pane == 0;

        var used = height;
        if (_pane == 0)
        {
            // Two to a row under the picture; with Pause chosen one is left over, and takes its row.
            var tileH = Math.Max(S(124), page.Max(t => t.Least((area.Width - gap) / 2)));
            var tileRows = (page.Count + 1) / 2;
            var tilesH = tileRows * tileH + (tileRows - 1) * gap;
            var howH = Math.Max(S(120), area.Height - tilesH - gap);
            _how.Bounds = new Rectangle(area.X, area.Y, area.Width, howH);
            _how.Tint();
            Tiles(page, new Rectangle(area.X, area.Y + howH + gap, area.Width, tilesH), 2, tileH);
            used = howH + gap + tilesH;
        }
        else
        {
            // Three to a row; four make two rows of two. A row that is not full is shared out.
            Tiles(page, area, page.Count == 4 ? 2 : Math.Min(3, page.Count), 0);
        }

        _settings.AutoScrollMinSize = new Size(0, top + Math.Max(height, used) + bottom);
    }

    /// <summary>
    /// Tiles in rows of <paramref name="perRow"/>, each row's tiles sharing its width. With
    /// no <paramref name="rowHeight"/> given the rows share the area's height, up to a height
    /// a tile still reads as one thing at.
    /// </summary>
    private void Tiles(IReadOnlyList<SettingTile> tiles, Rectangle area, int perRow, int rowHeight)
    {
        if (tiles.Count == 0 || perRow <= 0) return;
        var S = _look.S;
        var gap = S(12);
        var rows = (tiles.Count + perRow - 1) / perRow;
        var h = rowHeight > 0 ? rowHeight : Math.Min((area.Height - gap * (rows - 1)) / rows, S(260));
        if (rowHeight <= 0) h = Math.Max(h, tiles.Max(t => t.Least((area.Width - gap * (perRow - 1)) / perRow)));
        for (var r = 0; r < rows; r++)
        {
            var inRow = Math.Min(perRow, tiles.Count - r * perRow);
            var w = (area.Width - gap * (inRow - 1)) / inRow;
            for (var c = 0; c < inRow; c++)
            {
                var tile = tiles[r * perRow + c];
                var x = area.X + c * (w + gap);
                // The last in a row takes what the division left over, so the right edge is one line.
                tile.Bounds = new Rectangle(x, area.Y + r * (h + gap), c == inRow - 1 ? area.Right - x : w, h);
                tile.Tint();
                tile.PerformLayout();
            }
        }
    }

    /// <summary>Done or skipped: skipped at the welcome keeps "everything" as what is used, so nothing is hidden.</summary>
    private void FinishSetup(SetupUses? uses)
    {
        Setup.MarkDone(uses);
        _setupOpen = false;
        if (_last is not null) Refresh(_state());
    }

    private static void InvalidateAll(Control c)
    {
        c.Invalidate();
        foreach (Control child in c.Controls) InvalidateAll(child);
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() => DoubleBuffered = true;
    }
}
