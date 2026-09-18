using System.Text;
using System.Text.Json;
using Viblyy;
using Viblyy.Audio;

// Viblyy Desktop. The plan and its order are in docs/desktop.md, under "Viblyy Desktop -
// the plan". `run` is the app: the inbox (D2) feeds the state machine (D3), which ducks
// and restores through Viblyy.Audio. `signal` is what a hook calls.

var command = args.Length > 0 ? args[0].ToLowerInvariant() : "";

return command switch
{
    "run" => await RunAsync(),
    "signal" => SendSignal(args[1..]),
    "hooks" => PrintHooks(),
    _ => Usage(),
};

// The JSON on stdout, alone, so it can be redirected into a file; the advice on stderr.
static int PrintHooks()
{
    var exe = Environment.ProcessPath ?? "viblyy.exe";
    Console.WriteLine(ClaudeCodeHooks.Settings(exe));
    Console.Error.WriteLine($"""

        Put the "hooks" block above into ~/.claude/settings.json. If the file already has a
        "hooks" object, add these five entries to it rather than replacing it.

        The path is this exe's own location: {exe}
        Move the exe and the hooks point nowhere - they fail silently, the music simply stops
        following. Run `viblyy hooks` again from the new place.
        """);
    return 0;
}

async Task<int> RunAsync()
{
    var pipeName = Inbox.PipeNameForCurrentUser();

    // One app per user. A second one would add instances to the same pipe, and every hook
    // would reach one of the two at random — each with half a picture of the turns.
    using var single = new Mutex(initiallyOwned: true, $@"Local\{pipeName}", out var first);
    if (!first)
    {
        Console.Error.WriteLine("viblyy is already running.");
        return 1;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    using var audio = new AudioSessionController();
    using var orchestrator = new DuckOrchestrator(audio, new MediaControls());
    var hands = new OrchestratorHands(orchestrator);
    var executor = new HandsExecutor(hands, message => Console.Error.WriteLine($"[viblyy/hands] {message}"));

    var loop = new TurnLoop(new TurnTracker(), decided =>
    {
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  -> {decided.Kind.ToString().ToLowerInvariant()} ({decided.Reason})");
        executor.Post(decided);
    });
    var inbox = new Inbox(pipeName, s => { Print(s); loop.Post(s); },
        message => Console.Error.WriteLine($"[viblyy/inbox] {message}"));

    Console.Error.WriteLine($@"viblyy: listening on \\.\pipe\{pipeName}. Ctrl+C stops.");

    // The watchdog keeps a list of what is playing, so a duck goes straight out instead of
    // first spending seconds enumerating devices. See AudioSessionController.WatchAsync.
    var watch = audio.WatchAsync(ct: cts.Token);
    var carrying = executor.RunAsync(CancellationToken.None);
    await Task.WhenAll(inbox.RunAsync(cts.Token), loop.RunAsync(cts.Token));

    // Stopping must not leave the music down. The extension once did exactly that — turning
    // Viblyy off left the duck standing — and a closed app is the one state from which
    // nothing will ever bring it back. RestoreAsync is inert when nothing was ducked.
    executor.Complete();
    await carrying;
    await hands.RestoreAsync(CancellationToken.None);
    try { await watch; } catch (OperationCanceledException) { }
    return 0;
}

static void Print(Signal s) =>
    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {s.Source,-12} {Short(s.Session),-8}  {Folder(s.Cwd),-24} {s.Event}");

// `viblyy signal <event> --source <name> [--session <id>] [--cwd <path>]`
//
// Never fails a hook over the app being closed: that exits 0 without a word. Only a
// malformed command line exits non-zero, because that is a mistake in the hook's
// configuration and the only moment anyone will see it.
int SendSignal(string[] rest)
{
    if (rest.Length == 0 || !Signal.Events.Contains(rest[0]))
    {
        Console.Error.WriteLine($"viblyy signal: the first argument must be one of {string.Join(", ", Signal.Events)}.");
        return 2;
    }

    var ev = rest[0];
    string? source = null, session = null, cwd = null;
    for (var i = 1; i < rest.Length; i++)
    {
        var value = i + 1 < rest.Length ? rest[i + 1] : null;
        switch (rest[i])
        {
            case "--source" when value is not null: source = value; i++; break;
            case "--session" when value is not null: session = value; i++; break;
            case "--cwd" when value is not null: cwd = value; i++; break;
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
        var (hookSession, hookCwd) = ReadHookInput();
        session ??= hookSession;
        cwd ??= hookCwd;
    }

    var delivered = SignalClient.TrySend(Inbox.PipeNameForCurrentUser(), new Signal(source, ev, session, cwd));

    // Said only to a person at a terminal. From a hook it would be noise in someone
    // else's transcript.
    if (interactive)
        Console.Error.WriteLine(delivered ? $"viblyy: {ev} delivered." : "viblyy: the app is not running - nothing was sent.");
    return 0;
}

// Claude Code writes one JSON object to the hook's stdin and closes it. The wait is bounded
// anyway: a caller that leaves stdin open would otherwise hang the user's terminal on a
// read that never ends, and a signal without a session is better than a stuck prompt.
static (string? Session, string? Cwd) ReadHookInput()
{
    var read = Task.Run(() =>
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        return reader.ReadToEnd();
    });
    if (!read.Wait(TimeSpan.FromMilliseconds(300)) || string.IsNullOrWhiteSpace(read.Result))
        return (null, null);

    try
    {
        using var doc = JsonDocument.Parse(read.Result);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null);
        return (Signal.Text(doc.RootElement, "session_id"), Signal.Text(doc.RootElement, "cwd"));
    }
    catch (JsonException)
    {
        return (null, null);
    }
}

static int Usage()
{
    Console.Error.WriteLine("""
        Usage:
          viblyy run                     Duck the music when an answer is done, bring it back at the next send
          viblyy signal <event> --source <name> [--session <id>] [--cwd <path>]
                                         Send one; <event> is turn-start, turn-end, waiting, resumed
                                         or session-end. A hook's JSON on stdin supplies session and cwd.
          viblyy hooks                   Print the Claude Code hooks, with this exe's path in them
        """);
    return 1;
}

static string Short(string? session) => string.IsNullOrEmpty(session) ? "-" : session.Length <= 8 ? session : session[..8];

static string Folder(string? cwd) =>
    string.IsNullOrEmpty(cwd) ? "-" : Path.GetFileName(cwd.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : cwd;
