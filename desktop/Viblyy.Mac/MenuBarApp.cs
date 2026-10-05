using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Viblyy.Mac.Ui;

namespace Viblyy.Mac;

/// <summary>
/// The app in the menu bar: an icon with a menu that says what the music is doing, Settings,
/// and Quit. No Dock icon (<c>LSUIElement</c> in Info.plist, and <c>ShowInDock</c> in Program),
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
    private NativeMenuItem? _status;
    private NativeMenuItem? _signInItem;
    private NativeMenuItem? _updateItem;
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
                if (e is ProtocolActivatedEventArgs { Uri: { } uri } && SignInLink.CodeFrom(uri.ToString()) is { } code)
                    _ = Account.FinishSignInAsync(code);
            };

        _status = new NativeMenuItem(WindowText.Title(_view)) { IsEnabled = false };
        _signInItem = new NativeMenuItem(WindowText.AccountTitle(Account.Status)) { IsVisible = !Account.MayDuck };
        _signInItem.Click += (_, _) => ShowSettings();
        // A newer version, when viblyy.com has one (Updates): the page to download it from.
        _updateItem = new NativeMenuItem { IsVisible = false };
        _updateItem.Click += (_, _) => { if (Updates.Available is { } r) OpenUrl(r.Url); };
        var settings = new NativeMenuItem("Settings…");
        settings.Click += (_, _) => ShowSettings();
        var quit = new NativeMenuItem("Quit Viblyy");
        quit.Click += (_, _) => _ = QuitAsync();

        var menu = new NativeMenu();
        menu.Add(_status);
        menu.Add(_signInItem);
        menu.Add(_updateItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(settings);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(quit);

        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://viblyy/Assets/TrayIcon.png"))),
            ToolTipText = "Viblyy",
            Menu = menu,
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
            onDucked: found =>
            {
                var player = found is null ? null : new PlayerInfo(MacText.PlayerName(found.Name), PlayerIcons.Of(found));
                Dispatcher.UIThread.Post(() => ShowPlayer(player, NowPlaying.Side.Programs));
            });
        _running = Task.Run(() => _host.RunAsync(_stop.Token));

        Updates = new Updates(typeof(MenuBarApp).Assembly.GetName().Version ?? new Version(0, 0, 0), Updates.MacFeed, Log);
        Updates.Changed += () => Dispatcher.UIThread.Post(ShowUpdate);
        _ = Updates.RunAsync(_stop.Token);

        // The account is looked at once a minute: the offline allowance is read against the
        // clock, and every twelve hours it is confirmed with the server (Account.CheckEvery).
        DispatcherTimer.Run(() => { KeepAccount(); return !_quitting; }, TimeSpan.FromMinutes(1));
        _ = StartAccountAsync();

        // From a disk image Settings says to move the app, however it was started (RunsFrom).
        if (OpenSettingsAtStart || !Account.MayDuck || RunsFrom.Here != Place.Stays) ShowSettings();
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
        if (_signInItem is not null)
        {
            _signInItem.Header = WindowText.AccountTitle(Account.Status);
            _signInItem.IsVisible = !may;
        }
        _window?.Refresh();
    }

    private void ShowUpdate()
    {
        if (_updateItem is not null && Updates.Available is var release)
        {
            _updateItem.Header = release is null ? "" : $"Viblyy {Updates.Show(release.Version)} is out: download…";
            _updateItem.IsVisible = release is not null;
        }
        _window?.Refresh();
    }

    /// <summary>What a duck turned down, from the app's side or the tabs'. See <see cref="NowPlaying"/>.</summary>
    private void ShowPlayer(PlayerInfo? player, NowPlaying.Side told)
    {
        if (player is not null) _player = player;
        else if (_player is { } shown && NowPlaying.Clears(shown.Side, told, _host?.Outbox?.Readers > 0)) _player = null;
        else return;
        _window?.Refresh();
    }

    private void Show(TrackerView view)
    {
        _view = view;
        if (_history.Observe(view, DateTimeOffset.Now) is { } ended)
            _totals.Add(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ended.Start, TimeZoneInfo.Local).DateTime), ended.Length(DateTimeOffset.Now));
        _anythingYet |= view.Sessions.Count > 0 || view.Ducked;
        if (_status is not null) _status.Header = WindowText.Title(view);
        _window?.Refresh();
    }

    private void Control(string word)
    {
        switch (word)
        {
            case Quit: _ = QuitAsync(); break;
            case OpenSettings: ShowSettings(); break;
            // A code left beside the log by `viblyy viblyy://signin?code=…` (Program).
            case SignIn: _ = Account.PickUpCodeAsync(); ShowSettings(); break;
        }
    }

    private void ShowSettings()
    {
        if (_window is null)
        {
            _window = new ViblyyWindow(State, Actions());
            _window.Closed += (_, _) => _window = null;
        }
        _window.Show();
        _window.Activate();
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
            BrowserLinked: _host?.Outbox?.Readers > 0,
            OpenAtLogin: LoginItem.IsOn(),
            Account: Account.Status,
            Email: Account.Session?.Email,
            AccountBusy: Account.Busy,
            AccountWaiting: Account.Waiting,
            AccountProblem: Account.Problem,
            NewVersion: Updates?.Available is { } release ? $"Viblyy {Updates.Show(release.Version)}" : null,
            MoveBody: RunsFrom.Body(RunsFrom.Here),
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
        Quit: () => _ = QuitAsync());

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
