using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Viblyy.Mac;

/// <summary>
/// The app in the menu bar: an icon with a menu that says what the music is doing, Settings,
/// and Quit. No Dock icon (<c>LSUIElement</c> in Info.plist, and <c>ShowInDock</c> in Program),
/// the way the Windows app lives in the notification area and nowhere else.
/// </summary>
public sealed class MenuBarApp : Application
{
    /// <summary>The control words the running app understands over its socket (SocketInbox).</summary>
    public const string Quit = "quit";
    public const string OpenSettings = "settings";

    /// <summary>Opened by hand rather than at login: then Settings shows, so the start is seen.</summary>
    public static bool OpenSettingsAtStart { get; set; }

    private readonly LogFile _file = new();
    private readonly CancellationTokenSource _stop = new();
    private MacHost? _host;
    private Task? _running;
    private NativeMenuItem? _status;
    private SettingsWindow? _settings;
    private TrackerView _view = TrackerView.Empty;
    private DateTimeOffset? _lastHook;
    private bool _quitting;

    public override void Initialize()
    {
        Name = "Viblyy";
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Prefs.ReadTheme() == AppTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        _status = new NativeMenuItem(WindowText.Title(_view)) { IsEnabled = false };
        var settings = new NativeMenuItem("Settings…");
        settings.Click += (_, _) => ShowSettings();
        var quit = new NativeMenuItem("Quit Viblyy");
        quit.Click += (_, _) => _ = QuitAsync();

        var menu = new NativeMenu();
        menu.Add(_status);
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
            },
            onCommand: c => _file.Write(LogFile.Line(c)),
            onChanged: view => Dispatcher.UIThread.Post(() => Show(view)),
            onControl: word => Dispatcher.UIThread.Post(() => Control(word)));
        _running = Task.Run(() => _host.RunAsync(_stop.Token));

        if (OpenSettingsAtStart) ShowSettings();
        base.OnFrameworkInitializationCompleted();
    }

    public static string Version =>
        typeof(MenuBarApp).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public MacHost? Host => _host;

    public DateTimeOffset? LastHook => _lastHook;

    public TrackerView View => _view;

    public string LogPath => _file.FilePath;

    private void Log(string line) => _file.Write(line);

    private void Show(TrackerView view)
    {
        _view = view;
        if (_status is not null) _status.Header = WindowText.Title(view);
        _settings?.Refresh();
    }

    private void Control(string word)
    {
        if (word == Quit) _ = QuitAsync();
        else if (word == OpenSettings) ShowSettings();
    }

    private void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(this);
            _settings.Closed += (_, _) => _settings = null;
        }
        _settings.Show();
        _settings.Activate();
    }

    /// <summary>The music back first, then away: a closed app is the one state nothing brings it back from.</summary>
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
