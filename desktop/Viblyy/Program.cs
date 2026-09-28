using System.Text;
using System.Text.Json;
using Viblyy;

// Viblyy Desktop. The plan and its order are in docs/desktop.md, under "Viblyy Desktop -
// the plan". The tray is the app (D7): the inbox (D2) feeds the state machine (D3), which
// ducks and restores through Viblyy.Audio. `run` is the same app in a console, for
// watching the signals arrive. `signal` is what a hook calls.
//
// A Windows program rather than a console one, so that neither a start with Windows nor a
// hook opens a console window. The commands that print attach to the console they were
// started from; see Terminal.

// What the shared code (Viblyy.Core) is given from Windows, before anything reads a setting,
// a file or a token: the registry for choices, the package's or the user's folder for files,
// and DPAPI for the account.
SettingsStore.Current = new RegistrySettingsStore();
AppPlatform.DataFolder = Packaged.DataFolder;
AppPlatform.Secrets = new DpapiSecretBox();

// No arguments at all is the common case — a double-click, or Windows at login — so the
// rest is taken with Skip rather than args[1..], which throws on an empty array.
var command = args.Length > 0 ? args[0].ToLowerInvariant() : "tray";
var rest = args.Skip(1).ToArray();

// Chrome starting the host for the extension (NativeHost). First, before anything touches
// the console: here stdin and stdout are Chrome's pipes.
if (NativeHost.IsLaunch(args)) return NativeHost.Serve(Inbox.PipeNameForCurrentUser());

// The sign-in page handing its code back through viblyy://. The code waits beside the log for
// the app, which is asked to look, or started to (Protocol). Before the command: the link is
// the first argument, and would otherwise read as an unknown command.
if (Protocol.LinkOf(args) is { } link) return SignedIn(link);

if (command is not ("tray" or "settings" or "flyout" or "quit")) Terminal.Attach();

return command switch
{
    "tray" => Tray(rest),
    "settings" => Tray([.. rest, "--settings"]),
    "flyout" => Tray([.. rest, "--flyout"]),
    "quit" => OpenRequest.Send(Inbox.PipeNameForCurrentUser(), OpenRequest.Page.Quit) ? 0 : 1,
    "run" => await RunAsync(),
    "signal" => SendSignal(rest),
    "hooks" when rest.FirstOrDefault() == "install" => InstallHooks(),
    "hooks" => PrintHooks(),
    _ => Usage(),
};

static int SignedIn(string link)
{
    if (SignInLink.CodeFrom(link) is { } code) AccountStore.Default().LeaveCode(code);
    return OpenRequest.Send(Inbox.PipeNameForCurrentUser(), OpenRequest.Page.SignIn) ? 0 : Tray(["--signin"]);
}

static int Tray(string[] rest)
{
    var fromAutostart = rest.Contains("--autostart") || Autostart.StartedByStartupTask();
    var exe = Environment.ProcessPath ?? "viblyy.exe";

    // Started from inside another app's package — Claude Code in Claude Desktop, asked to
    // start Viblyy — where Chrome would never find it. Out through Explorer before the mutex,
    // so the start that comes back can take it. If that start is still inside, it runs and
    // says so in the window. See Container.
    var inside = Container.Detect();
    if (inside is not null && Container.Leave(exe, DateTimeOffset.Now)) return 0;

    var pipeName = Inbox.PipeNameForCurrentUser();
    using var single = AppHost.TryBeTheOnlyOne(pipeName);
    var page = rest.Contains("--settings") ? OpenRequest.Page.Settings
        : rest.Contains("--flyout") ? OpenRequest.Page.Flyout
        : rest.Contains("--signin") ? OpenRequest.Page.SignIn
        : OpenRequest.Page.Now;
    if (single is null)
    {
        // Started by hand while it already runs: the running one opens its window, the way
        // any app does when it is started again from the Start menu. From the Run key, a
        // second start is a leftover and does nothing.
        if (!fromAutostart) OpenRequest.Send(pipeName, page);
        return 0;
    }
    return TrayApp.Run(exe, pipeName, greet: !fromAutostart, page, inside);
}

// The JSON on stdout, alone, so it can be redirected into a file; the advice on stderr.
static int PrintHooks()
{
    var exe = Packaged.HookCommandPath(Environment.ProcessPath ?? "viblyy.exe");
    Console.WriteLine(ClaudeCodeHooks.Settings(exe));
    Console.Error.WriteLine($"""

        Put the "hooks" block above into ~/.claude/settings.json. If the file already has a
        "hooks" object, add these six entries to it rather than replacing it.

        The path is this exe's own location, or the app's alias when it is installed from
        the Microsoft Store: {exe}
        Move the exe and the hooks point nowhere - they fail silently, the music simply stops
        following. Run `viblyy hooks` again from the new place.
        """);
    return 0;
}

// What "Connect Claude Code" in the window does, from a terminal.
static int InstallHooks()
{
    var outcome = ClaudeCodeHooks.Install(HooksStatus.SettingsPath, Packaged.HookCommandPath(Environment.ProcessPath ?? "viblyy.exe"));
    Console.Error.WriteLine(outcome.Ok ? $"{outcome.Message} ({HooksStatus.SettingsPath})" : outcome.Message);
    return outcome.Ok ? 0 : 1;
}

// The tray's app in a console, printing every signal and every decision. For watching the
// app work, not for living with: it holds the same pipe as the tray, so only one of the two
// can run.
static async Task<int> RunAsync()
{
    var pipeName = Inbox.PipeNameForCurrentUser();
    using var single = AppHost.TryBeTheOnlyOne(pipeName);
    if (single is null)
    {
        Console.Error.WriteLine("viblyy is already running - quit the one in the notification area first.");
        return 1;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    var host = new AppHost(
        log: Console.Error.WriteLine,
        onSignal: Print,
        onCommand: decided => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {LogFile.Line(decided)}"));

    Console.Error.WriteLine($@"viblyy: listening on \\.\pipe\{pipeName}. Ctrl+C stops.");
    await host.RunAsync(pipeName, cts.Token);
    return 0;
}

static void Print(Signal s) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {LogFile.Line(s)}");

// `viblyy signal <event> --source <name> [--session <id>] [--cwd <path>] [--wsl <distro>]`
//
// Never fails a hook over the app being closed: that exits 0 without a word. Only a
// malformed command line exits non-zero, because that is a mistake in the hook's
// configuration and the only moment anyone will see it.
static int SendSignal(string[] rest)
{
    if (rest.Length == 0 || !Signal.Events.Contains(rest[0]))
    {
        Console.Error.WriteLine($"viblyy signal: the first argument must be one of {string.Join(", ", Signal.Events)}.");
        return 2;
    }

    var ev = rest[0];
    string? source = null, session = null, cwd = null, transcript = null, wsl = null;
    for (var i = 1; i < rest.Length; i++)
    {
        var value = i + 1 < rest.Length ? rest[i + 1] : null;
        switch (rest[i])
        {
            case "--source" when value is not null: source = value; i++; break;
            case "--session" when value is not null: session = value; i++; break;
            case "--cwd" when value is not null: cwd = value; i++; break;
            case "--wsl" when value is not null: wsl = value; i++; break;
            default:
                Console.Error.WriteLine($"viblyy signal: did not understand '{rest[i]}'.");
                return 2;
        }
    }

    if (string.IsNullOrWhiteSpace(source))
    {
        Console.Error.WriteLine("viblyy signal: --source is required, e.g. --source claude-code.");
        return 2;
    }

    // A hook hands its context over stdin. Arguments win over it, so the command can be
    // tried by hand with a made-up session.
    var interactive = !Console.IsInputRedirected;
    if (!interactive)
    {
        (var hookSession, var hookCwd, transcript) = ReadHookInput();
        session ??= hookSession;
        cwd ??= hookCwd;
    }

    // From WSL the transcript's path is Linux's, and the app reads it from Windows. The
    // folder stays as Linux wrote it: it is only shown, and /home/me/app reads as app.
    if (wsl is not null && transcript is not null) transcript = Wsl.ToWindows(transcript, wsl);

    var delivered = SignalClient.TrySend(Inbox.PipeNameForCurrentUser(), new Signal(source, ev, session, cwd, transcript));

    // Said only to a person at a terminal. From a hook it would be noise in someone
    // else's transcript.
    if (interactive)
        Console.Error.WriteLine(delivered ? $"viblyy: {ev} delivered." : "viblyy: the app is not running - nothing was sent.");
    return 0;
}

// Claude Code writes one JSON object to the hook's stdin and closes it. The wait is bounded
// anyway: a caller that leaves stdin open would otherwise hang the user's terminal on a
// read that never ends, and a signal without a session is better than a stuck prompt.
static (string? Session, string? Cwd, string? Transcript) ReadHookInput()
{
    var read = Task.Run(() =>
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        return reader.ReadToEnd();
    });
    if (!read.Wait(TimeSpan.FromMilliseconds(300)) || string.IsNullOrWhiteSpace(read.Result))
        return (null, null, null);

    try
    {
        using var doc = JsonDocument.Parse(read.Result);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null, null);
        var root = doc.RootElement;
        return (Signal.Text(root, "session_id"), Signal.Text(root, "cwd"), Signal.Text(root, "transcript_path"));
    }
    catch (JsonException)
    {
        return (null, null, null);
    }
}

static int Usage()
{
    Console.Error.WriteLine("""
        Usage:
          viblyy                         The app, in the notification area (the same as `viblyy tray`)
          viblyy settings | flyout       The same, opening Settings or the flyout
          viblyy quit                    Quit the running app; the music goes back up first
          viblyy run                    The same app in this console, printing every signal
          viblyy signal <event> --source <name> [--session <id>] [--cwd <path>] [--wsl <distro>]
                                         Send one; <event> is turn-start, turn-end, waiting, resumed
                                         or session-end. A hook's JSON on stdin supplies session and cwd.
                                         --wsl names the WSL distribution a hook runs in.
          viblyy hooks                   Print the Claude Code hooks, with this exe's path in them
          viblyy hooks install           Write them into ~/.claude/settings.json, keeping what is there
        """);
    return 1;
}
