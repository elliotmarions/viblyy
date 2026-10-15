namespace Viblyy;

/// <summary>
/// Viblyy as a person meets it: an icon in the notification area, and a menu with the few
/// things there are to decide. The app behind it is <see cref="AppHost"/>, the same one
/// <c>viblyy run</c> puts in a console.
///
/// The host runs on the thread pool and reports here through <see cref="TrackerView"/>
/// copies. Everything that touches a control is marshalled onto this thread first; the
/// menu is rebuilt from the latest copy each time it opens, so it is never stale and never
/// read across threads.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly string _exe;
    private readonly string? _inside;
    private readonly NotifyIcon _icon;
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _stop = new();
    private readonly AppHost _host;
    private readonly Task _running;
    private readonly LogFile _log = new();
    private volatile TrackerView _view = TrackerView.Empty;
    private bool _quitting;

    // What the window shows beyond the tracker's view. All of it is touched on this thread only.
    private readonly LevelHistory _history = new();
    private readonly DailyTotals _totals = DailyTotals.Load(Packaged.DataFolder);
    private Ui.PlayerInfo? _player;
    private (uint ProcessId, string Name)? _playing;
    private DateTimeOffset? _lastHook;
    private (bool Installed, DateTimeOffset ReadAt) _hooks;
    private (IReadOnlyList<string> Distros, DateTimeOffset ReadAt) _wslDistros = (Array.Empty<string>(), DateTimeOffset.MinValue);
    private bool _wslBusy;
    // Claude Desktop's language, read every few seconds, and the last one a notification was
    // shown for, so each language not English is said once per start (ClaudeLanguage).
    private (string? Locale, DateTimeOffset ReadAt) _claudeLanguage;
    private string? _toldLanguage;
    private bool _toldChatGpt;
    private bool _anythingYet;
    private Ui.StatusWindow? _window;
    private Ui.Flyout? _flyout;
    private TrayState _shown = TrayState.Playing;
    private readonly System.Windows.Forms.Timer _pauseClock = new() { Interval = 15_000 };
    // What the player says it is playing, asked again every few seconds while a window shows it.
    private readonly System.Windows.Forms.Timer _trackClock = new() { Interval = 3_000 };
    private bool _trackBusy;
    private readonly IDisposable _opens;
    private readonly Hotkey _hotkey;
    private readonly Account _account;
    private DateTimeOffset _accountChecked;

    private TrayApp(string exe, string pipeName, bool greet, OpenRequest.Page page, string? inside)
    {
        _exe = exe;
        _inside = inside;
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("the tray needs a UI thread");

        var menu = new ContextMenuStrip();
        menu.Opening += (_, e) => { Fill(menu); e.Cancel = false; };

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = TrayText.Tooltip(_view, DateTimeOffset.Now),
            ContextMenuStrip = menu,
            Visible = true,
        };
        // A left click shows what a person most likely wants: the flyout by the clock. A
        // double click is the menu's default command, Open Viblyy. Nothing happening on a
        // left click reads as an icon that has frozen (Windows' notification area guidelines).
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Flyout().Toggle(); };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) Window().ShowNow(); };
        // A pause runs out on the clock, not on a signal, so the icon is checked now and then.
        // So does the account's offline allowance, and its twice-daily check.
        _pauseClock.Tick += (_, _) => { ShowState(); KeepAccount(); CheckClaudeLanguage(); CheckChatGptLanguage(); };
        _pauseClock.Start();
        _trackClock.Tick += (_, _) => _ = RefreshTrackAsync();
        _trackClock.Start();

        var file = _log;
        file.Write($"viblyy started from {exe}{(Packaged.IsPackaged ? " (packaged)" : "")}");
        // Written into the container's copy of the log, like everything from this start; the
        // window says it where a person looks.
        if (inside is not null) file.Write($"[viblyy] started inside {inside}'s package and could not get out: Chrome will not find this start");
        // The account comes before the host: the host asks it, at every signal, whether the
        // music may move (docs/accounts.md).
        Protocol.Register(exe, file.Write);
        _account = new Account(AccountStore.Default(), new AccountClient(), file.Write);
        _account.Changed += OnAccountChanged;

        _host = new AppHost(
            log: file.Write,
            onSignal: s =>
            {
                file.Write(LogFile.Line(s));
                if (s.Source == ClaudeCodeHooks.Source) OnUi(() => _lastHook = DateTimeOffset.Now);
                if (s.Event == Signal.Music)
                {
                    var tabs = s.Cwd is { } names ? new Ui.PlayerInfo(names, Ui.Players.FromDataUrl(s.Icon), NowPlaying.Side.Tabs) : null;
                    OnUi(() => ShowPlayer(tabs, NowPlaying.Side.Tabs));
                }
            },
            onCommand: c =>
            {
                file.Write(LogFile.Line(c));
                if (c.Kind == CommandKind.Notice) OnUi(() => Tell(c.Reason));
            },
            onChanged: v =>
            {
                _view = v;
                OnUi(() =>
                {
                    ShowState();
                    if (_history.Observe(v, DateTimeOffset.Now) is { } ended)
                        _totals.Add(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ended.Start, TimeZoneInfo.Local).DateTime), ended.Length(DateTimeOffset.Now));
                    _anythingYet |= v.Sessions.Count > 0 || v.Ducked;
                    _window?.Refresh(State());
                    if (_flyout?.Visible == true) _flyout.Refresh(State());
                });
            },
            onDucked: outcome =>
            {
                var player = Ui.Players.Of(outcome);
                OnUi(() =>
                {
                    ShowPlayer(player, NowPlaying.Side.Programs);
                    _ = RefreshTrackAsync();
                });
            },
            mayDuck: () => _account.MayDuck);

        OfferAutostart(file);
        RepairHooks(file);

        // The keys do what the button does, and only that: pressed while Viblyy is paused, the
        // music is already up and the pause stays.
        _hotkey = new Hotkey(() =>
        {
            file.Write($"[viblyy] {Hotkey.Keys} pressed");
            _host.BringMusicBack();
        }, file.Write);

        _running = Task.Run(() => _host.RunAsync(pipeName, _stop.Token));
        _ = WatchAsync();
        _ = StartAccountAsync();

        // Windows 11 puts a new icon in the overflow, where nobody finds it, so a start by
        // hand opens the window. A start with Windows is quiet: the icon, nothing more —
        // unless no one is signed in, when a quiet icon would be an app silently doing nothing.
        if (greet || inside is not null || !_account.MayDuck) Open(page);
        _opens = OpenRequest.Listen(pipeName, p => OnUi(() => Open(p)));
    }

    /// <summary>
    /// Start with Windows, turned on at the very first start (Setup.TakeAutostartOffer). The
    /// setup shows the switch, so it is never on without the person seeing where to turn it off.
    /// </summary>
    private void OfferAutostart(LogFile file)
    {
        if (!Setup.TakeAutostartOffer(HooksStatus.IsInstalled(), _exe) || Autostart.IsOn(_exe)) return;
        try
        {
            var refused = Autostart.Set(true, _exe);
            file.Write(refused is null ? "[viblyy] first start: Start with Windows turned on" : $"[viblyy] first start: Start with Windows not turned on: {refused}");
        }
        catch (Exception e) { file.Write($"[viblyy] first start: could not turn on Start with Windows: {e.Message}"); }
    }

    /// <summary>
    /// Claude Code's hooks pointed at this exe when the one they ran is gone
    /// (<see cref="ClaudeCodeHooks.Repair"/>). Written down either way it ends: a hook that
    /// calls nothing fails without a word anywhere else.
    /// </summary>
    private void RepairHooks(LogFile file)
    {
        var exe = Packaged.HookCommandPath(_exe);
        if (ClaudeCodeHooks.Repair(HooksStatus.SettingsPath, exe, out var gone) is not { } outcome) return;
        file.Write(outcome.Ok
            ? $"[viblyy] Claude Code's hooks ran {gone}, which is gone: they run {exe} now"
            : $"[viblyy] Claude Code's hooks run {gone}, which is gone, and could not be mended: {outcome.Message}");
    }

    private void Open(OpenRequest.Page page)
    {
        switch (page)
        {
            case OpenRequest.Page.Settings: Window().ShowSettings(); break;
            case OpenRequest.Page.Flyout: Flyout().Toggle(); break;
            case OpenRequest.Page.Quit: Quit(); break;
            case OpenRequest.Page.SignIn:
                Window().ShowNow();
                _ = _account.PickUpCodeAsync();
                break;
            default: Window().ShowNow(); break;
        }
    }

    private Ui.StatusWindow Window()
    {
        if (_window is null)
        {
            _window = new Ui.StatusWindow(State, Actions(), LoadIcon(new Size(256, 256)));
            // Opened: the track is asked for at once, not at the clock's next turn.
            _window.VisibleChanged += (_, _) => _ = RefreshTrackAsync();
        }
        return _window;
    }

    /// <summary>
    /// The title, the artist and the cover of what the shown player plays, read from Windows'
    /// media controls (<see cref="Audio.MediaControls.TrackAsync"/>) while the window or the
    /// flyout is open. Kept in memory for the window to draw, and nowhere else: not in the log,
    /// not in a file. The tabs' music is the extension's to name while one is linked. With
    /// none linked a browser that plays is named too, by what Windows knows of it, and marked
    /// as out of reach (<see cref="Ui.PlayerInfo.OutOfReach"/>).
    /// </summary>
    private async Task RefreshTrackAsync()
    {
        if (_trackBusy || (_window?.Visible != true && _flyout?.Visible != true)) return;
        // Music that plays before anything has turned it down is named now, not at the first
        // answer (Elliot, 2026-10-12): the program a duck would turn down, read the way a duck
        // reads it. A tab is left to the extension, which names it at its own duck.
        // A browser named as out of reach goes when it stops, when another takes over, and
        // when an extension links: from then on the tabs are named by the extension.
        if (_player is { OutOfReach: true } heard && _host.Unlinked?.ProcessId != heard.Source?.ProcessId) _player = null;
        // And the other way: the tabs the extension named go when no extension is linked and
        // on, or the card went on naming them at their own volume as if in reach (2026-10-15,
        // the extension switched off in its popup).
        if (_player is { Side: NowPlaying.Side.Tabs } && _host.BrowserListeners == 0) _player = null;
        if (_player is null && _host.Playing is { IsBrowser: false } playing)
        {
            _player = Ui.Players.Of(playing);
            _window?.Refresh(State());
            if (_flyout?.Visible == true) _flyout.Refresh(State());
        }
        // Nothing the app can turn down plays, and a browser does, with no extension linked.
        // Until 2026-10-13 the window said "No music playing" over a YouTube that was (Elliot).
        else if (_player is null && _host.Unlinked is { } browser)
        {
            _player = Ui.Players.Of(browser) with { OutOfReach = true };
            _window?.Refresh(State());
            if (_flyout?.Visible == true) _flyout.Refresh(State());
        }
        if (_player is not { Source: { } source } player) return;
        _trackBusy = true;
        try
        {
            var track = await Task.Run(() => global::Viblyy.Audio.MediaControls.TrackAsync(source));
            // The player may have been replaced, or cleared, while Windows was asked.
            if (!ReferenceEquals(_player, player) || Ui.Players.Shows(player, track)) return;
            _player = Ui.Players.With(player, track);
            _window?.Refresh(State());
            if (_flyout?.Visible == true) _flyout.Refresh(State());
        }
        catch (Exception e)
        {
            _log.Write($"[viblyy] could not read what is playing: {e.Message}");
        }
        finally
        {
            _trackBusy = false;
        }
    }

    private Ui.Flyout Flyout() => _flyout ??= new Ui.Flyout(new Ui.Look(), State, Actions());

    /// <summary>The icon and its tooltip say what is happening: playing, Claude answering, down, or Viblyy paused.</summary>
    private void ShowState()
    {
        var now = DateTimeOffset.Now;
        _icon.Text = TrayText.Tooltip(_view, now);
        var state = Ui.TrayIcons.Of(_view, now);
        if (state == _shown) return;
        _shown = state;
        var old = _icon.Icon;
        _icon.Icon = state == TrayState.Playing ? LoadIcon() : Ui.TrayIcons.Draw(state, SystemInformation.SmallIconSize.Width);
        old?.Dispose();
    }

    /// <summary>
    /// The name of what is playing right now, for the setup's last step: unlike
    /// <see cref="_player"/> it is known before any answer has turned the music down. The name
    /// is read from the exe once for each process, not once a second.
    /// </summary>
    private string? PlayingNow()
    {
        if (_host.Playing is not { } source) return null;
        if (_playing is not { } known || known.ProcessId != source.ProcessId) _playing = known = (source.ProcessId, Ui.Players.NameOf(source));
        return known.Name;
    }

    /// <summary>What a duck turned down, from the app's side or the tabs'. See <see cref="NowPlaying"/>.</summary>
    private void ShowPlayer(Ui.PlayerInfo? player, NowPlaying.Side told)
    {
        // The same program turned down again keeps the track it was showing, until Windows is
        // asked anew: a title that blinked away at every answer would read as a new song.
        if (player is not null)
            _player = _player is { Title: not null, Source: { } was } before && player.Source is { } source && was.ProcessId == source.ProcessId
                ? player with { Title = before.Title, Artist = before.Artist, Cover = before.Cover }
                : player;
        // A duck that found no program to turn down says nothing about a browser it never
        // reaches: that one is taken back by RefreshTrackAsync, when it stops.
        else if (_player is { OutOfReach: true }) return;
        else if (_player is { } shown && NowPlaying.Clears(shown.Side, told, _host.BrowserListeners > 0)) _player = null;
        else return;
        _window?.Refresh(State());
    }

    private void Pause(WindowText.PauseChoice choice) => _host.Pause(WindowText.PauseUntil(choice, DateTimeOffset.Now, TimeZoneInfo.Local));

    private Ui.WindowActions Actions() => new(
        BringMusicBack: _host.BringMusicBack,
        Pause: Pause,
        Resume: _host.Resume,
        OpenWindow: () => Window().ShowNow(),
        OpenSettings: () => Window().ShowSettings(),
        Lock: _host.Lock,
        Unlock: _host.Unlock,
        SetAutostart: on =>
        {
            try { if (Autostart.Set(on, _exe) is { } refused) Tell(refused); }
            catch (Exception e) { Tell($"Could not change Start with Windows: {e.Message}"); }
        },
        SetDuckAt: SetDuckAt,
        SetWhileTasksRun: SetWhileTasksRun,
        SetMode: SetMode,
        SetDuckLevel: SetDuckLevel,
        SetTheme: SetTheme,
        PreviewDuckLevel: _host.PreviewDuckLevel,
        EndPreview: _host.EndPreview,
        ConnectHooks: ConnectHooks,
        DisconnectHooks: DisconnectHooks,
        ConnectWsl: ConnectWsl,
        DisconnectWsl: DisconnectWsl,
        OpenLog: OpenLog,
        OpenPrivacy: () => Open("https://viblyy.com/privacy"),
        Tell: Tell,
        CloseTip: tip => { Tips.Close(tip); _window?.Refresh(State()); },
        DismissLanguage: locale => { ClaudeLanguage.Dismiss(locale); _window?.Refresh(State()); },
        SignIn: () =>
        {
            if (_account.Status == AccountStatus.NeedsCheck) _ = _account.CheckAsync();
            else _account.BeginSignIn(Open);
        },
        PasteCode: PasteCode,
        SignOut: () => _ = _account.SignOutAsync(),
        DeleteAccount: DeleteAccount,
        PrepareUninstall: PrepareUninstall,
        Quit: Quit,
        OpenExtension: () => Open(WindowText.ExtensionUrl));

    private Ui.WindowState State()
    {
        var now = DateTimeOffset.Now;
        // The settings file is read at most every few seconds; the window refreshes every second.
        if (now - _hooks.ReadAt > TimeSpan.FromSeconds(5)) _hooks = (HooksStatus.IsInstalled(), now);
        if (now - _wslDistros.ReadAt > TimeSpan.FromSeconds(5)) _wslDistros = (Wsl.Distros(), now);
        if (now - _claudeLanguage.ReadAt > TimeSpan.FromSeconds(5)) _claudeLanguage = (ClaudeLanguage.Read(), now);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).DateTime);
        var today = _totals.Today(day, _history.Open, now, TimeZoneInfo.Local);
        return new Ui.WindowState(
            View: _view,
            Dips: _history.Recent(now),
            Today: today,
            Streak: _totals.Streak(day, today.Answers),
            AllAnswers: _totals.AllAnswers,
            TodayDips: _history.StartedToday(now, TimeZoneInfo.Local),
            Started: _history.Started,
            Player: _player,
            Playing: PlayingNow(),
            HooksInstalled: _hooks.Installed,
            LastHookSignal: _lastHook,
            Wsl: new Ui.WslView(_wslDistros.Distros, Prefs.ReadWslHooks(), _wslBusy),
            BrowserLinked: _host.BrowserListeners > 0,
            Inside: _inside,
            ClaudeLocale: _claudeLanguage.Locale,
            ChatGptUnrecognised: _host.ChatGptUnrecognised,
            AutostartOn: Autostart.IsOn(_exe),
            NothingYet: !_anythingYet,
            Account: new Ui.AccountView(_account.Status, _account.Session?.Email, _account.Waiting, _account.Busy, _account.Problem),
            Now: now,
            Hotkey: _hotkey is { Registered: true } ? Hotkey.Keys : null,
            BrowserOff: _host.BrowserOff);
    }

    /// <summary>A code a second start left before this one was listening, then the account confirmed once.</summary>
    private async Task StartAccountAsync()
    {
        await _account.PickUpCodeAsync();
        _accountChecked = DateTimeOffset.Now;
        await _account.CheckAsync();
    }

    private void KeepAccount()
    {
        _account.Tick();
        var now = DateTimeOffset.Now;
        if (_account.Session is null || now - _accountChecked < Account.CheckEvery) return;
        _accountChecked = now;
        _ = _account.CheckAsync();
    }

    // Signed out with the music down, nothing would ever bring it back up: the gate drops the
    // send that would. So it comes back up the moment the gate closes.
    private void OnAccountChanged()
    {
        var may = _account.MayDuck;
        if (_mayDuckWas && !may) _host?.BringMusicBack();
        _mayDuckWas = may;
        _window?.Refresh(State());
    }

    private bool _mayDuckWas = true;

    private void PasteCode()
    {
        string? text = null;
        try { text = Clipboard.GetText(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ThreadStateException) { }
        if (SignInLink.CodeFrom(text) is { } code) _ = _account.FinishSignInAsync(code);
        else Tell(WindowText.AccountNoCode);
    }

    private async void DeleteAccount()
    {
        var sure = MessageBox.Show(WindowText.DeleteAccountQuestion, "Viblyy", MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (sure != DialogResult.Yes) return;
        if (await _account.DeleteAsync()) Tell(WindowText.DeleteAccountDone);
    }

    private void SetDuckLevel(int percent)
    {
        try { _host.SetDuckLevel(percent); }
        catch (Exception e) { Tell($"Could not save how far the music goes down: {e.Message}"); }
    }

    private void SetTheme(AppTheme theme)
    {
        try { Prefs.WriteTheme(theme); }
        catch (Exception e) { Tell($"Could not save the theme: {e.Message}"); }
        // The flyout needs nothing: it takes the palette each time it opens.
    }

    private void SetMode(MusicMode mode)
    {
        try { _host.SetMode(mode); }
        catch (Exception e) { Tell($"Could not save what to do with the music: {e.Message}"); }
        _window?.Refresh(State());
        if (_flyout?.Visible == true) _flyout.Refresh(State());
    }

    private void SetDuckAt(DuckAt mode)
    {
        try { _host.SetDuckAt(mode); }
        catch (Exception e) { Tell($"Could not save when the music goes down: {e.Message}"); }
    }

    private void SetWhileTasksRun(WhileTasksRun choice)
    {
        try { _host.SetWhileTasksRun(choice); }
        catch (Exception e) { Tell($"Could not save what the music does while a task runs: {e.Message}"); }
    }

    private void ConnectHooks()
    {
        var outcome = ClaudeCodeHooks.Install(HooksStatus.SettingsPath, Packaged.HookCommandPath(_exe));
        _log.Write($"[viblyy] connect Claude Code: {outcome.Message}");
        // Read again at once, so the window says Connected now rather than in five seconds.
        _hooks = (HooksStatus.IsInstalled(), DateTimeOffset.Now);
        _window?.Refresh(State());
        Tell(outcome.Message);
    }

    private void DisconnectHooks()
    {
        var outcome = ClaudeCodeHooks.Uninstall(HooksStatus.SettingsPath);
        _log.Write($"[viblyy] disconnect Claude Code: {outcome.Message}");
        _hooks = (HooksStatus.IsInstalled(), DateTimeOffset.Now);
        _window?.Refresh(State());
        Tell(outcome.Message);
    }

    /// <summary>
    /// The hooks into every WSL distribution (<see cref="Wsl"/>). Off the window's thread:
    /// reaching a distribution's files starts it, and that can take seconds.
    /// </summary>
    private async void ConnectWsl()
    {
        var exe = Packaged.HookCommandPath(_exe);
        var distros = Wsl.Distros();
        _wslBusy = true;
        _window?.Refresh(State());
        var outcomes = await Task.Run(() => distros.Select(d => (Distro: d, Outcome: ConnectWslOne(d, exe), Codex: ConnectCodexInWsl(d, exe))).ToList());
        _wslBusy = false;

        var connected = outcomes.Where(o => o.Outcome.Ok).Select(o => o.Distro).ToList();
        try { Prefs.WriteWslHooks(Prefs.ReadWslHooks().Concat(connected)); }
        catch (Exception e) { _log.Write($"[viblyy] could not note the WSL hooks: {e.Message}"); }
        foreach (var (distro, outcome, codex) in outcomes)
        {
            _log.Write($"[viblyy] connect Claude Code in WSL ({distro}): {outcome.Message}");
            if (codex is not null) _log.Write($"[viblyy] connect Codex in WSL ({distro}): {codex.Message}");
        }
        _window?.Refresh(State());
        Tell(WindowText.WslConnected(connected, outcomes.Where(o => !o.Outcome.Ok).Select(o => (o.Distro, o.Outcome.Message)).ToList(),
            outcomes.Where(o => o.Codex?.Ok == true).Select(o => o.Distro).ToList()));
    }

    private static ClaudeCodeHooks.Outcome ConnectWslOne(string distro, string exe)
    {
        var settings = Wsl.SettingsPath(distro);
        if (settings is null) return new ClaudeCodeHooks.Outcome(false, "Viblyy could not find its home folder.");
        return ClaudeCodeHooks.Install(settings, Wsl.ToLinux(exe, Wsl.MountRoot(distro)), distro);
    }

    /// <summary>Codex's hooks too, where Codex has a folder (<see cref="CodexHooks"/>). Null where it has none.</summary>
    private static ClaudeCodeHooks.Outcome? ConnectCodexInWsl(string distro, string exe)
    {
        var hooks = Wsl.CodexHooksPath(distro);
        return hooks is null ? null : CodexHooks.Install(hooks, Wsl.ToLinux(exe, Wsl.MountRoot(distro)), distro);
    }

    private async void DisconnectWsl()
    {
        var connected = Prefs.ReadWslHooks();
        _wslBusy = true;
        _window?.Refresh(State());
        var outcomes = await Task.Run(() => connected.Select(d => (Distro: d, Outcome: DisconnectWslOne(d))).ToList());
        _wslBusy = false;

        // One that has gone from WSL has no settings left to hold the hooks.
        var left = outcomes.Where(o => !o.Outcome.Ok && Wsl.Distros().Contains(o.Distro, StringComparer.OrdinalIgnoreCase)).Select(o => o.Distro);
        try { Prefs.WriteWslHooks(left); }
        catch (Exception e) { _log.Write($"[viblyy] could not note the WSL hooks: {e.Message}"); }
        foreach (var (distro, outcome) in outcomes) _log.Write($"[viblyy] disconnect Claude Code in WSL ({distro}): {outcome.Message}");
        _window?.Refresh(State());
        Tell(WindowText.WslDisconnected(outcomes.Where(o => !o.Outcome.Ok).Select(o => (o.Distro, o.Outcome.Message)).ToList()));
    }

    /// <summary>
    /// "Before you uninstall", on the packaged app: everything Viblyy wrote outside its package
    /// comes out — Claude Code's hooks, those in WSL, and Chrome's key with its manifest — and
    /// then it quits. A Store uninstall runs no code of the app's, and the package's own folder,
    /// with the settings, the log and the sign-in, goes with it. Anything that could not be
    /// taken out is said, and the app stays, so that it can be tried again. A start after this
    /// registers with Chrome again; the hooks wait for Connect.
    /// </summary>
    private async void PrepareUninstall()
    {
        var sure = MessageBox.Show(WindowText.PrepareUninstallQuestion, "Viblyy", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (sure != DialogResult.Yes) return;
        var failures = new List<string>();

        if (HooksStatus.IsInstalled())
        {
            var outcome = ClaudeCodeHooks.Uninstall(HooksStatus.SettingsPath);
            _log.Write($"[viblyy] before uninstall, disconnect Claude Code: {outcome.Message}");
            if (!outcome.Ok) failures.Add($"Claude Code's hooks: {outcome.Message}");
            _hooks = (HooksStatus.IsInstalled(), DateTimeOffset.Now);
        }

        var connected = Prefs.ReadWslHooks();
        if (connected.Count > 0)
        {
            _wslBusy = true;
            _window?.Refresh(State());
            var outcomes = await Task.Run(() => connected.Select(d => (Distro: d, Outcome: DisconnectWslOne(d))).ToList());
            _wslBusy = false;
            var left = outcomes.Where(o => !o.Outcome.Ok && Wsl.Distros().Contains(o.Distro, StringComparer.OrdinalIgnoreCase)).ToList();
            try { Prefs.WriteWslHooks(left.Select(o => o.Distro)); }
            catch (Exception e) { _log.Write($"[viblyy] could not note the WSL hooks: {e.Message}"); }
            foreach (var (distro, outcome) in outcomes) _log.Write($"[viblyy] before uninstall, disconnect Claude Code in WSL ({distro}): {outcome.Message}");
            failures.AddRange(left.Select(o => $"Claude Code's hooks in {o.Distro}: {o.Outcome.Message}"));
        }

        if (!WindowsNativeHost.Unregister(line => _log.Write(line))) failures.Add("Chrome's registry entry: see the log");

        _window?.Refresh(State());
        if (failures.Count > 0)
        {
            MessageBox.Show(WindowText.PrepareUninstallFailed(failures), "Viblyy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        MessageBox.Show(WindowText.PrepareUninstallDone, "Viblyy", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Quit();
    }

    private static ClaudeCodeHooks.Outcome DisconnectWslOne(string distro)
    {
        var settings = Wsl.SettingsPath(distro);
        if (settings is null) return new ClaudeCodeHooks.Outcome(false, "Viblyy could not find its home folder.");
        // Codex's go with Claude Code's. Not kept apart in the prefs: one Connect wrote both.
        if (Wsl.CodexHooksPath(distro) is { } codex && File.Exists(codex)) CodexHooks.Uninstall(codex);
        return ClaudeCodeHooks.Uninstall(settings);
    }

    private void CopyHooks()
    {
        Clipboard.SetText(ClaudeCodeHooks.Settings(Packaged.HookCommandPath(_exe)));
        Tell("Copied. Add the \"hooks\" block to ~/.claude/settings.json, next to any hooks already there.");
    }

    private void OpenLog()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_log.FilePath) { UseShellExecute = true }); }
        catch (Exception e) { Tell($"Could not open the log: {e.Message}"); }
    }

    private void Open(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Tell($"Could not open {url}: {e.Message}"); }
    }

    /// <summary>The tray's thread, from the icon to the last restore. STA, as WinForms and the clipboard require.</summary>
    public static int Run(string exe, string pipeName, bool greet, OpenRequest.Page page = OpenRequest.Page.Now, string? inside = null)
    {
        var exit = 0;
        var thread = new Thread(() =>
        {
            ApplicationConfiguration.Initialize();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var app = new TrayApp(exe, pipeName, greet, page, inside);
            Application.Run(app);
            exit = app._exitCode;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return exit;
    }

    private int _exitCode;

    private void Fill(ContextMenuStrip menu)
    {
        var view = _view;
        menu.Items.Clear();

        // The default command first and in bold, as Windows' own icons do.
        var open = new ToolStripMenuItem("Open Viblyy") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => Window().ShowNow();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripMenuItem(TrayText.Status(view, DateTimeOffset.Now)) { Enabled = false });
        if (!_account.MayDuck)
        {
            var signIn = new ToolStripMenuItem(WindowText.AccountTitle(_account.Status));
            signIn.Click += (_, _) => Window().ShowNow();
            menu.Items.Add(signIn);
        }
        var paused = view.IsPaused(DateTimeOffset.Now);
        if (view.Ducked && !paused)
        {
            var back = new ToolStripMenuItem("Music back up now") { ShortcutKeyDisplayString = _hotkey.Registered ? Hotkey.Keys : null };
            back.Click += (_, _) => _host.BringMusicBack();
            menu.Items.Add(back);
        }
        if (paused)
        {
            var resume = new ToolStripMenuItem("Resume Viblyy");
            resume.Click += (_, _) => _host.Resume();
            menu.Items.Add(resume);
        }
        else
        {
            // Background tasks in the notification area can be suspended (Windows' guidelines).
            var pause = new ToolStripMenuItem("Pause Viblyy");
            foreach (var choice in Enum.GetValues<WindowText.PauseChoice>())
            {
                var item = new ToolStripMenuItem(WindowText.Label(choice));
                item.Click += (_, _) => Pause(choice);
                pause.DropDownItems.Add(item);
            }
            menu.Items.Add(pause);
        }
        menu.Items.Add(new ToolStripSeparator());

        // Which sessions move the music. All of them is the default (docs/desktop.md,
        // "Several sessions at once"); one is the counterpart of the extension's locked tab.
        var sessions = new ToolStripMenuItem("Follow");
        var all = new ToolStripMenuItem("Every session") { Checked = view.LockedTo is null };
        all.Click += (_, _) => _host.Unlock();
        sessions.DropDownItems.Add(all);
        if (view.Sessions.Count == 0)
        {
            sessions.DropDownItems.Add(new ToolStripMenuItem("No Claude session yet") { Enabled = false });
        }
        else
        {
            sessions.DropDownItems.Add(new ToolStripSeparator());
            foreach (var s in view.Sessions)
            {
                var key = s.Key;
                var item = new ToolStripMenuItem($"Only {TrayText.Label(s)}") { Checked = view.LockedTo == key };
                item.Click += (_, _) => _host.Lock(key);
                sessions.DropDownItems.Add(item);
            }
        }
        menu.Items.Add(sessions);

        // The extension's "What to do", under the same two names as its popup.
        var what = new ToolStripMenuItem("What to do");
        var current = Prefs.ReadMode();
        foreach (var (mode, label) in new[] { (MusicMode.TurnDown, "Turn down"), (MusicMode.Pause, "Pause") })
        {
            var item = new ToolStripMenuItem(label) { Checked = current == mode };
            item.Click += (_, _) => SetMode(mode);
            what.DropDownItems.Add(item);
        }
        menu.Items.Add(what);

        // The extension's duckAt, under the same two names as its options page.
        var duckAt = new ToolStripMenuItem("Music goes down");
        foreach (var (mode, label) in new[] { (DuckAt.WhenDone, "When it's done"), (DuckAt.AsItArrives, "As it arrives (Claude Code)") })
        {
            var item = new ToolStripMenuItem(label) { Checked = view.DuckAt == mode };
            item.Click += (_, _) => SetDuckAt(mode);
            duckAt.DropDownItems.Add(item);
        }
        menu.Items.Add(duckAt);

        var autostart = new ToolStripMenuItem("Start with Windows") { Checked = Autostart.IsOn(_exe) };
        autostart.Click += (_, _) =>
        {
            try { if (Autostart.Set(!autostart.Checked, _exe) is { } refused) Tell(refused); }
            catch (Exception e) { Tell($"Could not change Start with Windows: {e.Message}"); }
        };
        menu.Items.Add(autostart);

        if (!HooksStatus.IsInstalled())
        {
            var connect = new ToolStripMenuItem("Connect Claude Code");
            connect.Click += (_, _) => ConnectHooks();
            menu.Items.Add(connect);
        }
        var hooks = new ToolStripMenuItem("Copy the Claude Code hooks");
        hooks.Click += (_, _) => CopyHooks();
        menu.Items.Add(hooks);

        var log = new ToolStripMenuItem("Open the log");
        log.Click += (_, _) => OpenLog();
        menu.Items.Add(log);

        menu.Items.Add(new ToolStripSeparator());
        var quit = new ToolStripMenuItem("Quit Viblyy");
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);
    }

    // Quitting waits for the host, because the host's last act is putting the music back.
    // The icon stays until then: an app that vanishes while the music is still down looks
    // like one that forgot it.
    private void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        if (_window is not null)
        {
            _window.Quitting = true;
            _window.Close();
        }
        _flyout?.Hide();
        _stop.Cancel();
    }

    private async Task WatchAsync()
    {
        try
        {
            await _running;
        }
        catch (Exception e)
        {
            _exitCode = 1;
            _log.Write($"[viblyy] stopped: {e.GetType().Name}: {e.Message}");
            MessageBox.Show($"Viblyy stopped: {e.Message}", "Viblyy", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        _icon.Visible = false;
        ExitThread();
    }

    /// <summary>
    /// Claude Desktop not in English: said once in a notification, for someone who never opens
    /// the window, and after that by the window until it is changed or hidden.
    /// </summary>
    private void CheckClaudeLanguage()
    {
        var now = DateTimeOffset.Now;
        var locale = ClaudeLanguage.Read();
        _claudeLanguage = (locale, now);
        if (!ClaudeLanguage.Warn(locale) || locale == _toldLanguage) return;
        _toldLanguage = locale;
        _log.Write($"[viblyy] Claude Desktop is in {locale}: its buttons are found by their English names, so its chat is not followed");
        Tell(WindowText.LanguageNotice(ClaudeLanguage.Name(locale!)));
    }

    /// <summary>The ChatGPT app in a language Viblyy cannot read: said once a run, then by the window.</summary>
    private void CheckChatGptLanguage()
    {
        if (!_host.ChatGptUnrecognised || _toldChatGpt) return;
        _toldChatGpt = true;
        Tell(WindowText.ChatGptLanguageNotice);
    }

    private void Tell(string text) => _icon.ShowBalloonTip(5000, "Viblyy", text, ToolTipIcon.None);

    private void OnUi(Action action) => _ui.Post(_ => action(), null);

    private static Icon LoadIcon() => LoadIcon(SystemInformation.SmallIconSize);

    /// <summary>The icon file holds every size; Windows picks the title bar's and the taskbar's from it.</summary>
    private static Icon LoadIcon(Size size)
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("viblyy.ico")
            ?? throw new InvalidOperationException("viblyy.ico is not embedded");
        return new Icon(stream, size);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _opens.Dispose();
            _hotkey.Dispose();
            _pauseClock.Dispose();
            _trackClock.Dispose();
            _flyout?.Dispose();
            _window?.Dispose();
            _icon.Dispose();
            _stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
