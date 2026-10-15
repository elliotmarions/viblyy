using Avalonia;
using Viblyy;
using Viblyy.Mac;

// Viblyy Desktop for macOS. The plan is in docs/macos.md. The menu bar app is the app; `run`
// is the same app in a terminal, for watching the signals arrive; `signal` is what a hook
// calls. The commands are the Windows app's, so a hook reads the same on both.

MacPlatform.Install();

// A browser starting the relay for the extension (MacNativeHost): the extension's origin first.
if (NativeHost.IsLaunch(args)) return MacNativeHost.Serve();

// A sign-in link given as an argument: `viblyy "viblyy://signin?code=…"` from a terminal, for
// when the browser cannot open the app. macOS itself hands the link to the running app as an
// event (MenuBarApp); this is the same road the Windows app takes, a code left beside the log
// for the app, which is told to look, or started to.
if (args.Length > 0 && args[0].StartsWith($"{SignInLink.Scheme}:", StringComparison.OrdinalIgnoreCase))
{
    // Only with the state of the sign-in begun here, as on Windows (SignInLink.CodeFromLink).
    var store = AccountStore.Default();
    if (SignInLink.CodeFromLink(args[0], store.LoadVerifier()) is not { } code) return 1;
    store.LeaveCode(code);
    return SocketSignalClient.TrySendControl(MacPlatform.SocketPath, MenuBarApp.SignIn) ? 0 : Tray(["--settings"]);
}

var command = args.Length > 0 ? args[0].ToLowerInvariant() : "tray";
var rest = args.Skip(1).ToArray();

return command switch
{
    "tray" => Tray(rest),
    "settings" => Tray([.. rest, "--settings"]),
    "quit" => SocketSignalClient.TrySendControl(MacPlatform.SocketPath, MenuBarApp.Quit) ? 0 : 1,
    "run" => await RunAsync(),
    "signal" => SendSignal(rest),
    "look" when rest.FirstOrDefault() == "buttons" => LookAtButtons(rest.Skip(1).FirstOrDefault() ?? ChatGptWatcher.ProcessName),
    "look" => LookAtClaude(),
    "hooks" when rest.FirstOrDefault() == "install" => InstallHooks(),
    "hooks" => PrintHooks(),
    _ => Usage(),
};

static int Tray(string[] rest)
{
    // One app per user, as on Windows: a second would take the socket from the first. Started
    // by hand while it runs, the running one opens Settings, the way a Mac app comes forward
    // when it is opened again; from the login item a second start does nothing.
    if (SocketSignalClient.IsListening(MacPlatform.SocketPath))
    {
        if (!rest.Contains("--autostart")) SocketSignalClient.TrySendControl(MacPlatform.SocketPath, MenuBarApp.OpenSettings);
        return 0;
    }

    MenuBarApp.OpenSettingsAtStart = rest.Contains("--settings") || !rest.Contains("--autostart");
    return AppBuilder.Configure<MenuBarApp>()
        .UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false })
        .StartWithClassicDesktopLifetime(rest, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
}

static void PrintError(string message) => Console.Error.WriteLine(message);

static int PrintHooks()
{
    var exe = Environment.ProcessPath ?? "viblyy";
    Console.WriteLine(ClaudeCodeHooks.Settings(exe));
    PrintError($"""

        Put the "hooks" block above into ~/.claude/settings.json. If the file already has a
        "hooks" object, add these entries to it rather than replacing it.

        The path is this app's own: {exe}
        Move Viblyy.app and the hooks point nowhere - they fail silently, the music simply
        stops following. Run `viblyy hooks install` again from the new place.
        """);
    return 0;
}

static int InstallHooks()
{
    // The hooks hold this app's path, and from a disk image that path goes away (RunsFrom).
    if (RunsFrom.Line(RunsFrom.Here) is { } moveFirst)
    {
        PrintError($"viblyy: {moveFirst}.");
        return 1;
    }

    var outcome = ClaudeCodeHooks.Install(HooksStatus.SettingsPath, Environment.ProcessPath ?? "viblyy");
    PrintError(outcome.Ok ? $"{outcome.Message} ({HooksStatus.SettingsPath})" : outcome.Message);
    return outcome.Ok ? 0 : 1;
}

// The menu bar app in a terminal, printing every signal and every decision. It holds the same
// socket as the menu bar app, so only one of the two can run.
static async Task<int> RunAsync()
{
    if (SocketSignalClient.IsListening(MacPlatform.SocketPath))
    {
        PrintError("viblyy is already running - quit the one in the menu bar first.");
        return 1;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    var host = new MacHost(
        log: PrintError,
        onSignal: s => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {LogFile.Line(s)}"),
        onCommand: c => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {LogFile.Line(c)}"),
        onControl: word => { if (word == MenuBarApp.Quit) cts.Cancel(); });

    PrintError($"viblyy: listening on {MacPlatform.SocketPath}. Ctrl+C stops.");
    await host.RunAsync(cts.Token);
    return 0;
}

// Never fails a hook over the app being closed: that exits 0 without a word. Only a malformed
// command line exits non-zero (SignalCommand).
static int SendSignal(string[] rest)
{
    if (SignalCommand.Parse(rest, out var error) is not { } command)
    {
        PrintError(error!);
        return 2;
    }

    var (ev, source, session, cwd, _) = command;
    string? transcript = null;
    int? tasks = null;
    var interactive = !Console.IsInputRedirected;
    if (!interactive)
    {
        (var hookSession, var hookCwd, transcript, tasks) = SignalCommand.ReadHookInput();
        session ??= hookSession;
        cwd ??= hookCwd;
    }

    var delivered = SocketSignalClient.TrySend(MacPlatform.SocketPath, new Signal(source, ev, session, cwd, transcript, Tasks: tasks));
    if (interactive) PrintError(delivered ? $"viblyy: {ev} delivered." : "viblyy: the app is not running - nothing was sent.");
    return 0;
}

// What the watcher would see right now, in words: for the first run on a Mac, and for CI,
// where it shows that the Accessibility calls load and answer on both chips.
static int LookAtClaude()
{
    Console.WriteLine($"accessibility: {(Accessibility.Allowed ? "allowed" : "not allowed (System Settings → Privacy & Security → Accessibility)")}");
    Console.WriteLine($"chat cache: {(Directory.Exists(ChatCache.Folder) ? "found" : "none")} at {ChatCache.Folder}");
    Console.WriteLine(ClaudeDesktopWatcher.Describe());
    Console.WriteLine(ChatGptWatcher.Describe());
    return 0;
}

// Every button in an app's windows with its names, for an app whose buttons the watcher does
// not know (AxDump). Buttons only, as the watcher reads: no text of the conversation.
static int LookAtButtons(string app)
{
    Console.WriteLine(AxDump.Buttons(app));
    return 0;
}

static int Usage()
{
    PrintError("""
        Usage:
          viblyy                         The app, in the menu bar (the same as `viblyy tray`)
          viblyy settings                The same, opening Settings
          viblyy quit                    Quit the running app; the music goes back up first
          viblyy run                     The same app in this terminal, printing every signal
          viblyy signal <event> --source <name> [--session <id>] [--cwd <path>]
                                         Send one; <event> is turn-start, turn-end, waiting, resumed
                                         or session-end. A hook's JSON on stdin supplies session and cwd.
          viblyy look                    What Viblyy sees of Claude Desktop's and the ChatGPT app's windows right now
          viblyy look buttons [app]      Every button in an app's windows with its names (ChatGPT by default)
          viblyy hooks                   Print the Claude Code hooks, with this app's path in them
          viblyy hooks install           Write them into ~/.claude/settings.json, keeping what is there
        """);
    return 1;
}
