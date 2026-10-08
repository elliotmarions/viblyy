using Microsoft.Win32;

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
    DateTimeOffset Now);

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
    Action Quit);

/// <summary>
/// Viblyy's window: Now, with the music's level and the sessions it follows, and Settings.
/// The design and the reasons for it are in docs/desktop.md, under "The window".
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

    // What Now showed when the window was last fitted to it, and whether someone has dragged
    // the window to a size of their own, which is then kept (see FitToNow).
    private Cover _shows;
    private Cover? _fittedTo;
    private bool _sizedByHand;
    private Size _sizeBeforeDrag;

    /// <summary>What stands on Now: the sign-in card, the setup, or the page itself.</summary>
    private enum Cover { SignIn, Setup, None }

    // Decided at the first look and kept, so connecting Claude Code halfway through — which
    // alone would count as met before (Setup.IsDone) — does not end the setup under the hand.
    private bool? _setupOpen;

    // Whether Settings shows the account section: false on a build with no account project.
    private bool _hasAccount;

    private readonly SelectorBar _tabs;
    private readonly Panel _now;
    private readonly Panel _settings;

    // Now
    private readonly HeaderView _header;
    private readonly FluentButton _bringBack;
    private readonly PlayerCard _player;
    private readonly SetupCard _setup;
    private readonly AccountCard _account;
    private readonly InfoBar _inside;
    private readonly InfoBar _language;
    private readonly InfoBar _chatGptLanguage;
    private bool _chatGptHidden;
    private readonly TipCard _tip;
    private readonly StatTile _answers, _quiet, _streak;
    private readonly CurveView _curve;
    private readonly SectionHeader _following;
    private readonly SettingRow _noSession;
    private readonly Dictionary<string, SessionRow> _rows = new(StringComparer.Ordinal);
    private readonly SectionHeader _todayHeader;
    private readonly List<DipRow> _dipRows = [];
    private readonly TextBlock _earlier;
    private int _earlierCount;

    /// <summary>How many of today's answers the list shows before "and 12 earlier".</summary>
    private const int ListedDips = 6;

    // Settings
    private readonly TextBlock _settingsTitle;
    private readonly SectionHeader _whereHeader, _behaviourHeader, _appearanceHeader, _accountHeader, _aboutHeader;
    private readonly SettingRow _hooks, _wsl, _desktop, _browser, _mode, _duckAt, _duckLevel, _sessions, _autostart, _theme, _accountRow, _deleteRow, _log, _privacy, _uninstall;
    private readonly Segmented _duckAtChoice;
    private readonly Segmented _themeChoice;
    private readonly Segmented _modeChoice;
    private readonly Slider _duckLevelSlider;

    // The slider's preview, kept in step with the sound: while one is on its way only the
    // latest value waits, and the release lets the last one land before the music is let go.
    private Task _levelWork = Task.CompletedTask;
    private int? _pendingLevel;
    private readonly FluentButton _connectHooks;
    private readonly FluentButton _connectWsl;
    private readonly FluentButton _signOut;

    // Set from the state, never read back, like _hasAccount.
    private bool _hasWsl;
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

        _header = new HeaderView(_look);
        _bringBack = new FluentButton(_look, "Music back up now");
        _bringBack.Click += (_, _) =>
        {
            if (_last?.View.IsPaused(DateTimeOffset.Now) == true) _do.Resume(); else _do.BringMusicBack();
        };
        _player = new PlayerCard(_look);
        _setup = new SetupCard(_look, actions, LayoutPages, FinishSetup);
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
            if (tip == Tip.ConnectCode) _do.ConnectHooks();
            else if (tip == Tip.AsItArrives) _do.SetDuckAt(DuckAt.AsItArrives);
            _do.CloseTip(tip);
        }, _do.CloseTip);
        // Wispr Flow's three numbers, for what Viblyy gives: answers, quiet, days in a row.
        _answers = new StatTile(_look);
        _quiet = new StatTile(_look);
        _streak = new StatTile(_look);
        _curve = new CurveView(_look);
        _following = new SectionHeader(_look, "Following", () => _last is null ? "" : WindowText.FollowHint(_last.View));
        _noSession = new SettingRow(_look, Glyph.Info, "No session yet",
            () => ("Start Claude Code, or send a message in Claude Desktop.", false), null);
        _todayHeader = new SectionHeader(_look, "Today", () => _last is null ? "" : WindowText.TodaySince(_last.Started, _last.Now, TimeZoneInfo.Local));
        _earlier = new TextBlock(_look, () => [new Run(WindowText.Earlier(_earlierCount), _look.T.Caption, _look.P.Text3)]);
        _now.Controls.AddRange([_header, _bringBack, _player, _account, _setup, _inside, _language, _chatGptLanguage, _tip, _answers, _quiet, _streak, _curve, _following, _noSession,
            _todayHeader, _earlier]);

        _settingsTitle = new TextBlock(_look, () => [new Run("Settings", _look.T.Title, _look.P.Text)]);
        _whereHeader = new SectionHeader(_look, "Where Viblyy listens", () => "");
        // Connect, or Disconnect once connected: the way to take the hooks out before an
        // uninstall, which cannot reach Claude Code's settings itself (ClaudeCodeHooks, "Disconnecting").
        _connectHooks = new FluentButton(_look, "Connect");
        _connectHooks.Click += (_, _) =>
        {
            if (_last?.HooksInstalled == true) _do.DisconnectHooks();
            else _do.ConnectHooks();
        };
        _hooks = new SettingRow(_look, Glyph.Terminal, "Claude Code hooks",
            () => _last is null ? ("", false) : (WindowText.Hooks(_last.HooksInstalled, _last.LastHookSignal, _last.Now), _last.HooksInstalled),
            _connectHooks);
        _connectWsl = new FluentButton(_look, "Connect");
        _connectWsl.Click += (_, _) =>
        {
            if (_last is null || _last.Wsl.Busy) return;
            if (_last.Wsl.AllConnected) _do.DisconnectWsl();
            else _do.ConnectWsl();
        };
        _wsl = new SettingRow(_look, Glyph.Terminal, "Claude Code in WSL",
            () => _last is null ? ("", false) : (WindowText.Wsl(_last.Wsl.Distros, _last.Wsl.Connected, _last.Wsl.Busy), _last.Wsl.AllConnected),
            _connectWsl);
        _desktop = new SettingRow(_look, Glyph.Chat, WindowText.ClaudeDesktop,
            () => ("Followed automatically, whether its window is open or minimised", false), null);
        _browser = new SettingRow(_look, Glyph.Globe, WindowText.BrowserMusic,
            () => (WindowText.BrowserHint(_last?.BrowserLinked == true), false),
            new TextBlock(_look, () => [new Run(WindowText.BrowserStatus(_last?.BrowserLinked == true), _look.T.Body,
                _last?.BrowserLinked == true ? _look.P.Ok : _look.P.Text2)]));
        _behaviourHeader = new SectionHeader(_look, "Behaviour", () => "");
        // The extension's "What to do", in its words and its order. Pause hides "Turn down to",
        // as the extension's popup hides its slider: a level means nothing to a paused player.
        _modeChoice = new Segmented(_look, "What to do", "Turn down", "Pause");
        _modeChoice.Chosen += (_, _) =>
        {
            _do.SetMode(_modeChoice.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown);
            if (_last is not null) Refresh(_state());
        };
        _mode = new SettingRow(_look, Glyph.Music, "What to do",
            () => (WindowText.ModeHint(_modeChoice.Selected == 1 ? MusicMode.Pause : MusicMode.TurnDown), false), _modeChoice);
        _duckAtChoice = new Segmented(_look, "When the music goes down", "When it's done", "As it arrives");
        _duckAtChoice.Chosen += (_, _) => _do.SetDuckAt(_duckAtChoice.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone);
        _duckAt = new SettingRow(_look, Glyph.Volume, "When the music goes down",
            () => (WindowText.DuckAtHint(_duckAtChoice.Selected == 1 ? DuckAt.AsItArrives : DuckAt.WhenDone), false), _duckAtChoice);
        _duckLevelSlider = new Slider(_look, "Turn down to", Prefs.MinDuckLevel, Prefs.MaxDuckLevel, WindowText.Percent)
        {
            Value = Prefs.ReadDuckLevel(),
        };
        _duckLevelSlider.Moved += (_, _) => PreviewLevel();
        _duckLevelSlider.Released += (_, _) => ReleaseLevel();
        _duckLevel = new SettingRow(_look, Glyph.VolumeLow, "Turn down to",
            () => (WindowText.DuckLevelHint(_duckLevelSlider.Value), false), _duckLevelSlider);
        _sessions = new SettingRow(_look, Glyph.Filter, "Sessions that move the music",
            () => ("Every session, or only one you pick on the Now page", false),
            new TextBlock(_look, () => [new Run(_last?.View.LockedTo is null ? "Every session" : WindowText.FollowHint(_last.View), _look.T.Body, _look.P.Text2)]));
        _autostartSwitch = new ToggleSwitch(_look, "Start with Windows");
        _autostartSwitch.Toggled += (_, _) => _do.SetAutostart(_autostartSwitch.Checked);
        _autostart = new SettingRow(_look, Glyph.Power, "Start with Windows",
            () => ("Viblyy waits in the notification area from sign-in", false), _autostartSwitch);
        // Dark for everyone at first, Light for whoever picks it; applied at once.
        _appearanceHeader = new SectionHeader(_look, "Appearance", () => "");
        _themeChoice = new Segmented(_look, "Theme", "Light", "Dark") { Selected = (int)Prefs.ReadTheme() };
        _themeChoice.Chosen += (_, _) =>
        {
            _do.SetTheme((AppTheme)_themeChoice.Selected);
            _theme!.Invalidate();
            UseTheme();
        };
        _theme = new SettingRow(_look, Glyph.Theme, "Theme", () => (WindowText.ThemeHint((AppTheme)_themeChoice.Selected), false), _themeChoice);
        // Who is signed in, the way out, and the way to be forgotten. Hidden on a build with no
        // account project (AccountConfig.IsConfigured), where there is nothing to show.
        _accountHeader = new SectionHeader(_look, "Account", () => "");
        _signOut = new FluentButton(_look, "Sign out");
        _signOut.Click += (_, _) => _do.SignOut();
        _accountRow = new SettingRow(_look, Glyph.Contact, "Account",
            () => (WindowText.AccountHint(_last?.Account.Status ?? AccountStatus.NotRequired, _last?.Account.Email), false), _signOut);
        var delete = new FluentButton(_look, "Delete account");
        delete.Click += (_, _) => _do.DeleteAccount();
        _deleteRow = new SettingRow(_look, Glyph.Close, "Delete account", () => (WindowText.DeleteAccountHint, false), delete);
        _accountHeader.Visible = _accountRow.Visible = _deleteRow.Visible = false;
        _aboutHeader = new SectionHeader(_look, "About", () => "");
        var openLog = new FluentButton(_look, "Open");
        openLog.Click += (_, _) => _do.OpenLog();
        _log = new SettingRow(_look, Glyph.Document, "Log",
            () => ("Every signal and what Viblyy did with it, kept on this PC", false), openLog);
        var privacy = new FluentButton(_look, "viblyy.com/privacy");
        privacy.Click += (_, _) => _do.OpenPrivacy();
        _privacy = new SettingRow(_look, Glyph.Shield, "Privacy",
            () => (WindowText.PrivacyHint(AccountConfig.IsConfigured), false), privacy);
        // Packaged only: the Store's uninstall runs none of Viblyy's code, so this is where the
        // hooks and Chrome's key come out (TrayApp.PrepareUninstall). A loose exe has Disconnect,
        // and is removed by hand.
        var cleanUp = new FluentButton(_look, "Clean up");
        cleanUp.Click += (_, _) => _do.PrepareUninstall();
        _uninstall = new SettingRow(_look, Glyph.Delete, WindowText.PrepareUninstall, () => (WindowText.PrepareUninstallHint, false), cleanUp);
        _uninstall.Visible = Packaged.IsPackaged;
        _footer = new TextBlock(_look, () =>
            [new Run($"Viblyy {Version} · Closing this window keeps Viblyy running in the notification area.", _look.T.Caption, _look.P.Text3)]);
        _quit = new FluentButton(_look, "Quit Viblyy");
        _quit.Click += (_, _) => _do.Quit();
        _settings.Controls.AddRange([_settingsTitle, _whereHeader, _hooks, _wsl, _desktop, _browser, _behaviourHeader, _mode, _duckAt, _duckLevel, _sessions, _autostart,
            _appearanceHeader, _theme, _accountHeader, _accountRow, _deleteRow, _aboutHeader, _log, _privacy, _uninstall, _footer, _quit]);

        _tick.Tick += (_, _) => Refresh(_state());
        ShowPage();
    }

    /// <summary>Set when the app is quitting, so closing really closes.</summary>
    public bool Quitting { get; set; }

    public static string Version =>
        typeof(StatusWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

    public void ShowNow()
    {
        _tabs.Selected = 0;
        Bring();
    }

    private void PreviewLevel()
    {
        _duckLevel.Invalidate();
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
        var cover = signIn || setup;
        _shows = signIn ? Cover.SignIn : setup ? Cover.Setup : Cover.None;
        _account.Visible = signIn;
        if (signIn) _account.Show(state.Account);
        _header.Title = WindowText.Title(v, state.Now);
        _header.Since = !paused && v.Ducked && v.DuckedSince is { } since ? WindowText.Since(state.Now - since) : null;
        _header.Why = WindowText.Why(v, state.Now);
        _bringBack.Text = paused ? "Resume" : "Music back up now";
        _bringBack.Visible = (paused || v.Ducked) && !state.NothingYet && !cover;
        _player.Player = state.Player;
        _player.Ducked = v.Ducked;
        _player.Visible = state.Player is not null && !state.NothingYet && !cover;

        _setup.Visible = setup;
        if (setup) _setup.Refresh(state);
        _inside.Visible = state.Inside is not null;
        _language.Visible = !signIn && ClaudeLanguage.Warn(state.ClaudeLocale);
        _chatGptLanguage.Visible = !signIn && state.ChatGptUnrecognised && !_chatGptHidden;
        _header.Visible = _curve.Visible = _following.Visible = _answers.Visible = _quiet.Visible = _streak.Visible = !cover;

        // Hooks in WSL are Claude Code connected too: no tip asks someone who uses only WSL to connect.
        var codeConnected = state.HooksInstalled || state.Wsl.Connected.Count > 0;
        var tip = cover ? null : Tips.Next(Setup.ReadUses(), codeConnected, state.BrowserLinked, v.DuckAt, state.AllAnswers, Tips.ReadClosed());
        _tip.Visible = tip is not null;
        if (tip is { } t && _tip.Tip != t) _tip.Show(t);

        _answers.Stat = WindowText.AnswersToday(state.Today.Answers);
        _quiet.Stat = WindowText.QuietToday(state.Today.Quiet);
        _streak.Stat = WindowText.Streak(state.Streak);

        _curve.Dips = state.Dips;
        _curve.Now = state.Now;
        _curve.Ducked = v.Ducked;

        ShowToday(cover ? [] : state.TodayDips, state.Now);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in cover ? [] : v.Sessions)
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
                _now.Controls.Add(row);
            }
            row.Show(s, WindowText.Detail(s, v.Sessions), v.LockedTo == s.Key);
        }
        foreach (var gone in _rows.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _rows[gone].Dispose();
            _rows.Remove(gone);
        }
        _noSession.Visible = !cover && v.Sessions.Count == 0;
        // Set from the state, never read back: a control reads as hidden while its page is.
        _hasAccount = state.Account.Status != AccountStatus.NotRequired;
        _accountHeader.Visible = _accountRow.Visible = _hasAccount;
        _deleteRow.Visible = _hasAccount && state.Account.Email is not null;
        // The way out is there only for someone who is in. Signed out the row read "Not signed
        // in" beside a "Sign out" that had nothing to do (seen 2026-10-08, with the first build
        // that requires the account); the Mac's window has hidden it from the start.
        _signOut.Visible = state.Account.Status == AccountStatus.SignedIn;

        // "Connect again" went: pointing moved hooks at a moved exe is what Disconnect and
        // Connect do in turn, and the packaged app's hooks call its alias, which never moves.
        _connectHooks.Text = state.HooksInstalled ? "Disconnect" : "Connect";
        _hasWsl = state.Wsl.Shown;
        _wsl.Visible = _hasWsl;
        _connectWsl.Text = state.Wsl.AllConnected ? "Disconnect" : "Connect";
        _connectWsl.Enabled = !state.Wsl.Busy;
        _autostartSwitch.Checked = state.AutostartOn;
        _duckAtChoice.Selected = v.DuckAt == DuckAt.AsItArrives ? 1 : 0;
        var pause = Prefs.ReadMode() == MusicMode.Pause;
        _modeChoice.Selected = pause ? 1 : 0;
        _duckLevel.Visible = !pause;

        LayoutPages();
        FitToNow();
        InvalidateAll(this);
    }

    /// <summary>Today's answers under the sessions, the latest first, as many rows as <see cref="ListedDips"/>.</summary>
    private void ShowToday(IReadOnlyList<Dip> dips, DateTimeOffset now)
    {
        var shown = dips.Take(ListedDips).ToList();
        while (_dipRows.Count < shown.Count)
        {
            var row = new DipRow(_look);
            _dipRows.Add(row);
            _now.Controls.Add(row);
        }
        var mode = Prefs.ReadMode();
        for (var i = 0; i < _dipRows.Count; i++)
        {
            var row = _dipRows[i];
            // The flag set here, not read back: a control reads as hidden while its page is.
            row.Visible = i < shown.Count;
            if (i >= shown.Count) continue;
            var d = shown[i];
            row.At = WindowText.At(d.Start, TimeZoneInfo.Local);
            row.Who = d.Who;
            row.Length = WindowText.DipLength(d, now, mode);
            row.Now = d.End is null;
        }
        _todayHeader.Visible = shown.Count > 0;
        _earlierCount = dips.Count - shown.Count;
        _earlier.Visible = _earlierCount > 0;
    }

    private static Panel Page(string name) => new DoubleBufferedPanel { AutoScroll = true, AccessibleName = name, AccessibleRole = AccessibleRole.PropertyPage };

    private void ShowPage()
    {
        _now.Visible = _tabs.Selected == 0;
        _settings.Visible = _tabs.Selected == 1;
        LayoutPages();
        FitToNow();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Rescale(DeviceDpi);
        ApplyTheme();
        // Until the first look at Now says how tall it is; see FitToNow.
        ClientSize = new Size(_look.S(840), _look.S(600));
        MinimumSize = SizeFromClientSize(new Size(_look.S(720), _look.S(440)));
    }

    /// <summary>
    /// As tall as Now is, so nothing on it has to be scrolled to: at every opening, and again
    /// when what stands on Now changes. Fitted only once, the window kept the sign-in card's
    /// height after signing in, and the page under it was cut off. Settings scrolls instead,
    /// and only Now is measured — its rows cannot be measured from Settings. A size someone
    /// dragged to is kept, and so is a maximised window. Only a page taller than the screen
    /// still scrolls.
    /// </summary>
    private void FitToNow()
    {
        if (_fittedTo == _shows || _tabs.Selected != 0 || _sizedByHand || WindowState != FormWindowState.Normal) return;
        _fittedTo = _shows;
        var S = _look.S;
        var area = Screen.FromControl(this).WorkingArea;
        var cap = Math.Max(S(440), area.Height - (Height - ClientSize.Height) - S(48));
        // Twice at most: once the page stops scrolling it is wider by the scroll bar, and a line
        // that wrapped may not any more.
        for (var i = 0; i < 2; i++)
        {
            var height = Math.Clamp(S(48) + _now.AutoScrollMinSize.Height, S(440), cap);
            if (height == ClientSize.Height) return;
            var size = SizeFromClientSize(new Size(ClientSize.Width, height));
            // Around the same middle, the way it opened centred, and inside the screen.
            var y = Math.Clamp(Top + (Height - size.Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
            Bounds = new Rectangle(Left, y, size.Width, size.Height);
        }
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        _sizeBeforeDrag = Size;
    }

    // Also raised by a move; only a new size counts as sized by hand.
    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (Size != _sizeBeforeDrag) _sizedByHand = true;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        // Dragged onto a screen of another scale, Windows sizes the window; that is not a size by hand.
        _sizeBeforeDrag = Size;
        Rescale(e.DeviceDpiNew);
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
        if (!Visible) return;
        // Each opening is fitted again: what Now held when it was closed says nothing of now.
        _fittedTo = null;
        if (_last is not null) Refresh(_last);
        FitToNow();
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
        _tabs.Bounds = new Rectangle(S(20), S(4), ClientSize.Width - S(40), S(44));
        var pageBounds = new Rectangle(0, S(48), ClientSize.Width, ClientSize.Height - S(48));
        _now.Bounds = _settings.Bounds = pageBounds;
        if (_now.Visible) LayoutNow();
        if (_settings.Visible) LayoutSettings();
    }

    private void LayoutNow()
    {
        var S = _look.S;
        var stack = new Stack(_now, S(32), S(12), S(24));

        if (_inside.Visible) stack.Put(_inside, S(72), gap: S(24));
        if (_language.Visible) stack.Put(_language, S(72), gap: S(24));
        if (_chatGptLanguage.Visible) stack.Put(_chatGptLanguage, S(72), gap: S(24));
        if (_account.Visible) stack.Put(_account, _account.HeightFor(stack.Width), gap: S(20));
        if (_setup.Visible) stack.Put(_setup, _setup.HeightFor(stack.Width), gap: S(20));
        if (_header.Visible)
        {
            // The title and its sentence on the left; the hand and the player on the right.
            var right = 0;
            if (_player.Visible) right += _player.Natural.Width;
            if (_bringBack.Visible) right += _bringBack.Natural.Width + S(12);
            var headerW = stack.Width - (right > 0 ? right + S(24) : 0);
            var headerH = Math.Max(_header.HeightFor(headerW), _player.Visible ? _player.Natural.Height : 0);
            var top = stack.Take(headerH, gap: S(20));
            _header.Bounds = new Rectangle(stack.X, top, headerW, headerH);
            var x = stack.X + stack.Width;
            if (_player.Visible)
            {
                var size = _player.Natural;
                x -= size.Width;
                _player.Bounds = new Rectangle(x, top + (headerH - size.Height) / 2, size.Width, size.Height);
                x -= S(12);
            }
            if (_bringBack.Visible)
            {
                var size = _bringBack.Natural;
                x -= size.Width;
                _bringBack.Bounds = new Rectangle(x, top + (headerH - size.Height) / 2, size.Width, size.Height);
            }
        }

        if (_tip.Visible) stack.Put(_tip, _tip.HeightFor(stack.Width), gap: S(20));
        if (_answers.Visible)
        {
            // Three tiles side by side, the page's width shared out.
            var gap = S(12);
            var w = (stack.Width - gap * 2) / 3;
            var top = stack.Take(_answers.Natural, gap: S(12));
            var tiles = new[] { _answers, _quiet, _streak };
            for (var i = 0; i < tiles.Length; i++)
            {
                tiles[i].Bounds = new Rectangle(stack.X + i * (w + gap), top, i == 2 ? stack.Width - 2 * (w + gap) : w, _answers.Natural);
                tiles[i].Tint();
            }
        }
        if (_curve.Visible) stack.Put(_curve, _curve.Natural, gap: S(24));
        if (_following.Visible) stack.Put(_following, _following.Natural, gap: S(8));
        if (_noSession.Visible) stack.Put(_noSession, S(60), gap: S(4));
        foreach (var row in _rows.Values) stack.Put(row, S(60), gap: S(4));
        if (_todayHeader.Visible)
        {
            stack.Take(0, gap: S(20));
            stack.Put(_todayHeader, _todayHeader.Natural, gap: S(8));
            foreach (var row in _dipRows.Where(r => r.Visible)) stack.Put(row, S(44), gap: S(4));
            if (_earlier.Visible) stack.Put(_earlier, _earlier.HeightFor(stack.Width), gap: S(4));
        }
        stack.Finish();
    }

    private void LayoutSettings()
    {
        var S = _look.S;
        var stack = new Stack(_settings, S(32), S(12), S(24));
        stack.Put(_settingsTitle, _look.T.Title.Height, gap: S(16));
        stack.Put(_whereHeader, _whereHeader.Natural, gap: S(8));
        stack.Put(_hooks, S(64), gap: S(4));
        if (_hasWsl) stack.Put(_wsl, S(64), gap: S(4));
        stack.Put(_desktop, S(64), gap: S(4));
        stack.Put(_browser, S(64), gap: S(24));
        stack.Put(_behaviourHeader, _behaviourHeader.Natural, gap: S(8));
        stack.Put(_mode, S(64), gap: S(4));
        stack.Put(_duckAt, S(64), gap: S(4));
        if (_duckLevel.Visible) stack.Put(_duckLevel, S(64), gap: S(4));
        stack.Put(_sessions, S(64), gap: S(4));
        stack.Put(_autostart, S(64), gap: S(24));
        stack.Put(_appearanceHeader, _appearanceHeader.Natural, gap: S(8));
        stack.Put(_theme, S(64), gap: S(24));
        if (_hasAccount)
        {
            var canDelete = _last?.Account.Email is not null;
            stack.Put(_accountHeader, _accountHeader.Natural, gap: S(8));
            stack.Put(_accountRow, S(64), gap: canDelete ? S(4) : S(24));
            if (canDelete) stack.Put(_deleteRow, S(64), gap: S(24));
        }
        stack.Put(_aboutHeader, _aboutHeader.Natural, gap: S(8));
        stack.Put(_log, S(64), gap: S(4));
        stack.Put(_privacy, S(64), gap: Packaged.IsPackaged ? S(4) : S(16));
        if (Packaged.IsPackaged) stack.Put(_uninstall, S(64), gap: S(16));
        var quit = _quit.Natural;
        var row = stack.Take(quit.Height, gap: 0);
        _quit.Bounds = new Rectangle(stack.X + stack.Width - quit.Width, row, quit.Width, quit.Height);
        var footW = stack.Width - quit.Width - S(16);
        var footH = _footer.HeightFor(footW);
        _footer.Bounds = new Rectangle(stack.X, row + (quit.Height - footH) / 2, footW, footH);
        stack.Finish();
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

    /// <summary>Top to bottom down a scrolling page, with the page's margins.</summary>
    private sealed class Stack(Panel page, int margin, int top, int bottom)
    {
        private int _y = top;

        public int X => margin;
        public int Width => page.ClientSize.Width - margin * 2;

        public int Take(int height, int gap)
        {
            var at = _y + page.AutoScrollPosition.Y;
            _y += height + gap;
            return at;
        }

        public void Put(Control c, int height, int gap)
        {
            c.Bounds = new Rectangle(X, Take(height, gap), Width, height);
            if (c is Surface s) s.Tint();
            else c.BackColor = page.BackColor;
        }

        public void Finish() => page.AutoScrollMinSize = new Size(0, _y + bottom);
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() => DoubleBuffered = true;
    }
}

/// <summary>"Music down  for 38 s" over the sentence that says who and what brings it back.</summary>
internal sealed class HeaderView : Painted
{
    public HeaderView(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.StaticText;
    }

    public string Title { get; set; } = "";
    public string? Since { get; set; }
    public Sentence Why { get; set; } = new(null, "");

    private IReadOnlyList<Run> WhyRuns() => Why.Bold is null
        ? [new Run(Why.Rest, L.T.Body, L.P.Text2)]
        : [new Run(Why.Bold, L.T.BodyStrong, L.P.Text), new Run(Why.Rest, L.T.Body, L.P.Text2)];

    public int HeightFor(int width) => L.T.Title.Height + L.S(4) + Rich.Measure(WhyRuns(), width).Height;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var textH = HeightFor(Width);
        var y = (Height - textH) / 2;
        TextRenderer.DrawText(g, Title, L.T.Title, new Point(0, y), L.P.Text, TextFormatFlags.NoPadding);
        if (Since is not null)
        {
            var tw = TextRenderer.MeasureText(Title, L.T.Title, Size.Empty, TextFormatFlags.NoPadding).Width;
            // On the title's baseline, not its top.
            var baseline = y + (int)(L.T.Title.Height * 0.78f) - (int)(L.T.Caption.Height * 0.78f);
            TextRenderer.DrawText(g, Since, L.T.Caption, new Point(tw + L.S(12), baseline), L.P.Text3, TextFormatFlags.NoPadding);
        }
        Rich.Draw(g, WhyRuns(), Width, new Point(0, y + L.T.Title.Height + L.S(4)));
        AccessibleName = $"{Title} {Since} {Why.Bold}{Why.Rest}";
    }
}

/// <summary>A section's name in semibold, with a hint on the right in small type.</summary>
internal sealed class SectionHeader : Painted
{
    private readonly string _title;
    private readonly Func<string> _hint;

    public SectionHeader(Look look, string title, Func<string> hint) : base(look)
    {
        _title = title;
        _hint = hint;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = title;
    }

    public int Natural => L.T.BodyStrong.Height;

    protected override void OnPaint(PaintEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics, _title, L.T.BodyStrong, new Point(0, 0), L.P.Text, TextFormatFlags.NoPadding);
        var hint = _hint();
        if (hint.Length == 0) return;
        var w = TextRenderer.MeasureText(hint, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(e.Graphics, hint, L.T.Caption, new Point(Width - w, Height - L.T.Caption.Height - L.S(1)), L.P.Text3, TextFormatFlags.NoPadding);
    }
}
