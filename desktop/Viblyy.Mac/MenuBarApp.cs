using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Viblyy.Mac.Ui;

namespace Viblyy.Mac;

/// <summary>
/// The app in the menu bar: an icon with a menu that says what the music is doing and brings
/// it back, the Windows flyout's things (MenuBarMenu), then the window and Quit. No Dock icon (<c>LSUIElement</c> in Info.plist, and <c>ShowInDock</c> in Program),
/// the way the Windows app lives in the notification area and nowhere else.
///
/// It holds the account as the Windows tray does (docs/accounts.md): nothing moves the music
/// until someone is signed in, the sign-in finishes through <c>viblyy://signin</c> or a pasted
/// code, and the account is confirmed every twelve hours while the app runs.
/// </summary>
public sealed class MenuBarApp : Application
{
    /// <summary>The control words the running app understands over its socket (SocketInbox).</summary>
    public const string Quit = "quit";
    public const string OpenSettings = "settings";
    public const string SignIn = "signin";

    /// <summary>Opened by hand rather than at login: then Settings shows, so the start is seen.</summary>
    public static bool OpenSettingsAtStart { get; set; }

    private readonly LogFile _file = new();
    private readonly CancellationTokenSource _stop = new();
    private MacHost? _host;
    private Task? _running;
    private readonly NativeMenu _menu = new();
    private string _menuShown = "";
    private bool _menuOpen;
    private ViblyyWindow? _window;
    private TrackerView _view = TrackerView.Empty;
    private DateTimeOffset? _lastHook;
    private DateTimeOffset _accountChecked;
    private bool _mayDuckWas = true;
    // What the Now page counts, as the Windows tray keeps it: the dips since the start, the
    // days' totals kept across starts, and the music last turned down.
    private readonly LevelHistory _history = new();
    private readonly DailyTotals _totals = DailyTotals.Load(AppPlatform.DataFolder);
    private PlayerInfo? _player;
    private bool _anythingYet;
    private bool _quitting;

    public Account Account { get; private set; } = null!;

    public override void Initialize()
    {
        Name = "Viblyy";
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Prefs.ReadTheme() == AppTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Account = new Account(AccountStore.Default(), new AccountClient(), Log);
        Account.Changed += OnAccountChanged;
        _mayDuckWas = Account.MayDuck;

        // viblyy://signin?code=… from the web page. macOS hands a link to the running app as an
        // event, not as a new start with the link as its argument, which is how it reaches
        // Windows; Avalonia passes the event on here.
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            activatable.Activated += (_, e) =>
            {
                if (e is ProtocolActivatedEventArgs { Uri: { } uri })
                    _ = Account.FinishSignInFromLinkAsync(uri.ToString());
            };

        // Made fresh as it opens, and never made again while open: a menu whose items are
        // replaced under the pointer closes or jumps.
        _menu.NeedsUpdate += (_, _) => ShowMenu(opening: true);
        _menu.Opening += (_, _) => _menuOpen = true;
        _menu.Closed += (_, _) => _menuOpen = false;
        ShowMenu();
        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://viblyy/Assets/TrayIcon.png"))),
            ToolTipText = "Viblyy",
            Menu = _menu,
            IsVisible = true,
        };
        TrayIcon.SetIcons(this, [tray]);

        Log($"[viblyy] started, version {Version}");
        _host = new MacHost(
            Log,
            onSignal: s =>
            {
                _file.Write(LogFile.Line(s));
                if (s.Source == ClaudeCodeHooks.Source) _lastHook = DateTimeOffset.Now;
                // The tabs the extension turned down, named with their favicon.
                if (s.Event == Signal.Music)
                {
                    var tabs = s.Cwd is { } names ? new PlayerInfo(names, PlayerIcons.FromDataUrl(s.Icon), NowPlaying.Side.Tabs) : null;
                    Dispatcher.UIThread.Post(() => ShowPlayer(tabs, NowPlaying.Side.Tabs));
                }
            },
            onCommand: c => _file.Write(LogFile.Line(c)),
            onChanged: view => Dispatcher.UIThread.Post(() => Show(view)),
            onControl: word => Dispatcher.UIThread.Post(() => Control(word)),
            mayDuck: () => Account.MayDuck,
            // Off the hands' own thread: the first icon is a sips run, and a restore that waits on
            // the duck would wait on it too. Whatever goes wrong there costs the picture only.
            onDucked: found => _ = Task.Run(() =>
            {
                Bitmap? icon = null;
                try { if (found is not null) icon = PlayerIcons.Of(found); }
                catch (Exception e) { Log($"[viblyy] no icon for {found?.Name}: {e.GetType().Name}: {e.Message}"); }
                var player = found is null ? null : new PlayerInfo(MacText.PlayerName(found.Name), icon) { Source = found };
                Dispatcher.UIThread.Post(() =>
                {
                    ShowPlayer(player, NowPlaying.Side.Programs);
                    _ = RefreshTrackAsync();
                });
            }));
        _running = Task.Run(() => _host.RunAsync(_stop.Token));

        Updates = new Updates(typeof(MenuBarApp).Assembly.GetName().Version ?? new Version(0, 0, 0), Updates.MacFeed, Log);
        Updates.Changed += () => Dispatcher.UIThread.Post(ShowUpdate);
        _ = Updates.RunAsync(_stop.Token);

        // The account and the menu are looked at once a minute: a pause ends by the clock, the
        // offline allowance is read against the clock, and every twelve hours the account is
        // confirmed with the server (Account.CheckEvery).
        DispatcherTimer.Run(() => { KeepAccount(); ShowMenu(); return !_quitting; }, TimeSpan.FromMinutes(1));
        // What the shown player plays, while the window is open to show it (RefreshTrackAsync).
        DispatcherTimer.Run(() => { _ = RefreshTrackAsync(); return !_quitting; }, TimeSpan.FromSeconds(3));
        _ = StartAccountAsync();

        OfferLogin();

        // From a disk image Settings says to move the app, however it was started (RunsFrom).
        if (OpenSettingsAtStart || !Account.MayDuck || RunsFrom.Here != Place.Stays) ShowWindow();
        base.OnFrameworkInitializationCompleted();
    }

    public static string Version =>
        typeof(MenuBarApp).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public MacHost? Host => _host;

    public Updates Updates { get; private set; } = null!;

    public DateTimeOffset? LastHook => _lastHook;

    public TrackerView View => _view;

    public string LogPath => _file.FilePath;

    public void Log(string line) => _file.Write(line);

    /// <summary>Opens a link in the person's browser.</summary>
    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { url }, UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>
    /// Open at login, turned on at the very first start, as Start with Windows is
    /// (Setup.TakeAutostartOffer): an app in the menu bar that is gone after a restart looks
    /// broken. The setup shows the switch, so it is never on without the person seeing where
    /// to turn it off. Not from a disk image, whose path is gone at the next start (RunsFrom).
    /// An agent an earlier build wrote is written again, so that it names the app (LoginItem).
    /// </summary>
    private void OfferLogin()
    {
        var exe = Environment.ProcessPath ?? "viblyy";
        if (RunsFrom.Here != Place.Stays) return;
        try
        {
            if (LoginItem.Refresh(exe)) Log("[viblyy] Open at login: the agent was written again");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log($"[viblyy] Open at login: could not write the agent again: {e.Message}"); }
        if (!Setup.TakeAutostartOffer(HooksStatus.IsInstalled(), exe) || LoginItem.IsOn()) return;
        try
        {
            LoginItem.Set(true, exe);
            Log("[viblyy] first start: Open at login turned on");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log($"[viblyy] first start: could not turn on Open at login: {e.Message}"); }
    }

    private async Task StartAccountAsync()
    {
        await Account.PickUpCodeAsync();
        _accountChecked = DateTimeOffset.Now;
        await Account.CheckAsync();
    }

    private void KeepAccount()
    {
        Account.Tick();
        var now = DateTimeOffset.Now;
        if (Account.Session is null || now - _accountChecked < Account.CheckEvery) return;
        _accountChecked = now;
        _ = Account.CheckAsync();
    }

    // Signed out with the music down, nothing would ever bring it back up: the gate drops the
    // send that would. So it comes back up the moment the gate closes, as on Windows.
    private void OnAccountChanged()
    {
        var may = Account.MayDuck;
        if (_mayDuckWas && !may) _host?.BringMusicBack();
        _mayDuckWas = may;
        ShowMenu();
        _window?.Refresh();
    }

    private void ShowUpdate()
    {
        ShowMenu();
        _window?.Refresh();
    }

    /// <summary>
    /// The menu from the icon (MenuBarMenu), made again only when a line of it has changed:
    /// the view changes at every signal, and a menu made again while it is open would close.
    /// </summary>
    private void ShowMenu(bool opening = false)
    {
        if (_menuOpen && !opening) return;
        var now = DateTimeOffset.Now;
        var lines = MenuBarMenu.Build(_view, now, _player?.Name, !Account.MayDuck, Account.Status,
            Updates?.Available is { } release ? $"Viblyy {Updates.Show(release.Version)}" : null);
        var shown = Say(lines);
        if (shown == _menuShown) return;
        _menuShown = shown;
        _menu.Items.Clear();
        foreach (var line in lines) _menu.Items.Add(Native(line));

        static string Say(IEnumerable<MenuLine> lines) =>
            string.Join("\n", lines.Select(l => $"{l.Text}|{l.Do}|{l.Key}|{l.Checked}|{(l.Under is { } under ? Say(under) : "")}"));
    }

    private NativeMenuItemBase Native(MenuLine line)
    {
        if (line.IsSeparator) return new NativeMenuItemSeparator();
        var item = new NativeMenuItem(line.Text) { IsEnabled = line.Enabled };
        if (line.Checked)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = true;
        }
        if (line.Under is { } under)
        {
            item.Menu = new NativeMenu();
            foreach (var l in under) item.Menu.Items.Add(Native(l));
        }
        if (line.Do == MenuDo.OpenSettings) item.Gesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.OemComma, Avalonia.Input.KeyModifiers.Meta);
        item.Click += (_, _) => Do(line);
        return item;
    }

    private void Do(MenuLine line)
    {
        switch (line.Do)
        {
            case MenuDo.BringBack: _host?.BringMusicBack(); break;
            case MenuDo.Resume: _host?.Resume(); break;
            case MenuDo.Pause: _host?.Pause(WindowText.PauseUntil(line.Choice, DateTimeOffset.Now, TimeZoneInfo.Local)); break;
            case MenuDo.FollowAll: _host?.Unlock(); break;
            case MenuDo.FollowOnly when line.Key is { } key: _host?.Lock(key); break;
            case MenuDo.Download: if (Updates.Available is { } r) OpenUrl(r.Url); break;
            case MenuDo.SignIn:
            case MenuDo.OpenNow: ShowWindow(); _window?.ShowNow(); break;
            case MenuDo.OpenSettings: ShowWindow(); _window?.ShowSettings(); break;
            case MenuDo.Quit: _ = QuitAsync(); break;
        }
    }

    /// <summary>What a duck turned down, from the app's side or the tabs'. See <see cref="NowPlaying"/>.</summary>
    private void ShowPlayer(PlayerInfo? player, NowPlaying.Side told)
    {
        // The same player turned down again keeps the track it was showing, until it is asked
        // anew: a title that blinked away at every answer would read as a new song.
        if (player is not null)
            _player = _player is { Title: not null, Source: { } was } before && player.Source == was
                ? player with { Title = before.Title, Artist = before.Artist, Playing = before.Playing }
                : player;
        else if (_player is { } shown && NowPlaying.Clears(shown.Side, told, _host?.BrowserListeners > 0)) _player = null;
        else return;
        ShowMenu();
        _window?.Refresh();
    }

    // The player's scripts for the window's own question, apart from the hands'.
    private OsascriptPlayers? _scripts;
    private bool _trackBusy;

    /// <summary>
    /// The title and the artist of what the shown player plays, and whether it plays at all,
    /// asked of the player while the window is open (OsascriptPlayers.TrackAsync): one script
    /// every three seconds, to a player Viblyy has already turned down, so macOS has already
    /// been asked whether it may. Kept in memory for the window to draw, and nowhere else:
    /// not in the log, not in a file. The tabs' music is the extension's to name.
    /// </summary>
    private async Task RefreshTrackAsync()
    {
        // The tabs the extension named go when no extension is linked and on, as on Windows.
        if (_player is { Side: NowPlaying.Side.Tabs } && _host?.BrowserListeners is null or 0) _player = null;
        if (_trackBusy || _window is null || _player is not { Source: { } source } player) return;
        _trackBusy = true;
        try
        {
            _scripts ??= new OsascriptPlayers(Log);
            var track = await _scripts.TrackAsync(source, _stop.Token);
            // The player may have been replaced, or cleared, while it was asked.
            if (!ReferenceEquals(_player, player)) return;
            var playing = track?.Playing == true;
            if (player.Title == track?.Title && player.Artist == track?.Artist && player.Playing == playing) return;
            _player = player with { Title = track?.Title, Artist = track?.Artist, Playing = playing };
            _window?.Refresh();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            Log($"[viblyy/players] could not ask what is playing: {e.Message}");
        }
        finally
        {
            _trackBusy = false;
        }
    }

    private void Show(TrackerView view)
    {
        _view = view;
        ShowMenu();
        if (_history.Observe(view, DateTimeOffset.Now) is { } ended)
            _totals.Add(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ended.Start, TimeZoneInfo.Local).DateTime), ended.Length(DateTimeOffset.Now));
        _anythingYet |= view.Sessions.Count > 0 || view.Ducked;
        _window?.Refresh();
    }

    private void Control(string word)
    {
        switch (word)
        {
            case Quit: _ = QuitAsync(); break;
            case OpenSettings: ShowWindow(); break;
            // A code left beside the log by `viblyy viblyy://signin?code=…` (Program).
            case SignIn: _ = Account.PickUpCodeAsync(); ShowWindow(); _window?.ShowNow(); break;
        }
    }

    /// <summary>The window, on the page it was left on; a new one opens on Now.</summary>
    private void ShowWindow()
    {
        if (_window is null)
        {
            _window = new ViblyyWindow(State, Actions());
            _window.Closed += (_, _) => _window = null;
        }
        _window.Show();
        _window.Activate();
        _ = RefreshTrackAsync();
    }

    /// <summary>Everything the window shows, as it is now.</summary>
    private WindowView State()
    {
        var now = DateTimeOffset.Now;
        return new(
            View: _view,
            Now: now,
            Data: Data(now),
            HooksInstalled: HooksStatus.IsInstalled(),
            LastHook: _lastHook,
            DesktopAllowed: Accessibility.Allowed,
            ClaudeLocale: ClaudeLanguage.Read(),
            ChatGptUnrecognised: _host?.ChatGpt?.Unrecognised == true,
            BrowserLinked: _host?.BrowserListeners > 0,
            BrowserOff: _host?.BrowserOff == true,
            Playing: _host?.Playing,
            OpenAtLogin: LoginItem.IsOn(),
            Account: Account.Status,
            Email: Account.Session?.Email,
            AccountBusy: Account.Busy,
            AccountWaiting: Account.Waiting,
            AccountProblem: Account.Problem,
            NewVersion: Updates?.Available is { } release ? $"Viblyy {Updates.Show(release.Version)}" : null,
            MoveBody: RunsFrom.Body(RunsFrom.Here),
            Translated: Rosetta.Translated,
            Version: Version);
    }

    private NowData Data(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).DateTime);
        var today = _totals.Today(day, _history.Open, now, TimeZoneInfo.Local);
        return new NowData(
            Dips: _history.Recent(now),
            Today: today,
            Streak: _totals.Streak(day, today.Answers),
            AllAnswers: _totals.AllAnswers,
            TodayDips: _history.StartedToday(now, TimeZoneInfo.Local),
            Started: _history.Started,
            Player: _player,
            NothingYet: !_anythingYet);
    }

    private WindowActions Actions() => new(
        BringMusicBack: () => _host?.BringMusicBack(),
        Lock: key => _host?.Lock(key),
        Unlock: () => _host?.Unlock(),
        CloseTip: Tips.Close,
        ConnectHooks: () => Log($"[viblyy] {ClaudeCodeHooks.Install(HooksStatus.SettingsPath, Environment.ProcessPath ?? "viblyy").Message}"),
        DisconnectHooks: () => Log($"[viblyy] {ClaudeCodeHooks.Uninstall(HooksStatus.SettingsPath).Message}"),
        // macOS asks once, by its own dialog; after that the list in System Settings is the
        // only way in, so the button does both.
        AllowDesktop: () =>
        {
            Accessibility.Ask();
            OpenUrl(Accessibility.SettingsUrl);
        },
        SetMode: Prefs.WriteMode,
        SetDuckAt: mode =>
        {
            if (_host is { } host) host.SetDuckAt(mode);
            else Prefs.WriteDuckAt(mode);
        },
        SetWhileTasksRun: choice =>
        {
            if (_host is { } host) host.SetWhileTasksRun(choice);
            else Prefs.WriteWhileTasksRun(choice);
        },
        SetDuckLevel: Prefs.WriteDuckLevel,
        SetOpenAtLogin: on => LoginItem.Set(on, Environment.ProcessPath ?? "viblyy"),
        SetTheme: theme =>
        {
            Prefs.WriteTheme(theme);
            RequestedThemeVariant = theme == AppTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        },
        SetCheckUpdates: on =>
        {
            Prefs.WriteCheckUpdates(on);
            if (on) _ = Updates.CheckAsync();
        },
        Download: () => { if (Updates.Available is { } r) OpenUrl(r.Url); },
        SignIn: () =>
        {
            if (Account.Status == AccountStatus.NeedsCheck) _ = Account.CheckAsync();
            else Account.BeginSignIn(OpenUrl);
        },
        FinishSignIn: code => Account.FinishSignInAsync(code),
        SignOut: () => _ = Account.SignOutAsync(),
        DeleteAccount: () => Account.DeleteAsync(),
        OpenLog: () => OpenUrl(Path.GetDirectoryName(LogPath)!),
        OpenPrivacy: () => OpenUrl("https://viblyy.com/privacy"),
        Quit: () => _ = QuitAsync(),
        LookForMusic: () => _host?.LookForMusic(),
        OpenExtension: () => OpenUrl(WindowText.ExtensionUrl),
        OpenAppleSilicon: () => OpenUrl(Rosetta.DownloadUrl));

    public async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _stop.Cancel();
        if (_running is not null)
        {
            try { await _running.ConfigureAwait(true); }
            catch (Exception e) { Log($"[viblyy] stopped with an error: {e.GetType().Name}: {e.Message}"); }
        }
        Log("[viblyy] quit");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
