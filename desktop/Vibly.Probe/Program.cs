using Vibly.Probe;

// Test harness for step 2. No UI, no WebSocket, no AI detection — just the WASAPI
// layer, so that desktop music control can be verified on its own.

using var controller = new AudioSessionController();
var media = new MediaControls();
var command = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

switch (command)
{
    case "list":
        await ListAsync();
        break;

    case "watch":
        await WatchAsync();
        break;

    case "raw":
        RawDump();
        break;

    case "duck":
        {
            if (!TryPid(out var pid)) return 1;
            var volume = ArgFloat(2, 0.15f);
            var fade = ArgInt(3, 400);
            // The number is a PROPORTION of the process's current volume, not a level to
            // lower to. With the player at 40 %, 0.15 therefore gives 6 %, not 15 %.
            Console.WriteLine($"Ducking pid {pid} to {volume:P0} of its current volume over {fade} ms...");
            await controller.DuckAsync(pid, volume, fade);
            Console.WriteLine($"Done. Volume now: {controller.GetVolume(pid):P0}");
            break;
        }

    case "restore":
        {
            if (!TryPid(out var pid)) return 1;
            var fade = ArgInt(2, 400);
            await controller.RestoreAsync(pid, fade);
            Console.WriteLine($"Restored. Volume now: {controller.GetVolume(pid):P0}");
            break;
        }

    case "demo":
        await DemoAsync();
        break;

    case "fight":
        {
            if (!TryPid(out var pid)) return 1;
            await FightAsync(pid, ArgInt(2, 30));
            break;
        }

    case "smtc":
        await SmtcAsync();
        break;

    case "serve":
        return await ServeAsync();

    case "pair":
        Pair();
        break;

    default:
        Console.WriteLine("""
            Usage:
              vibly-probe list              List audio sources and which are actually playing
              vibly-probe watch             Refreshes the list every second until you press a key
              vibly-probe raw               Unfiltered dump of every session - for debugging
              vibly-probe duck <pid> [vol] [fadeMs]
              vibly-probe restore <pid> [fadeMs]
              vibly-probe demo              Duck everything playing, wait 5 s, restore
              vibly-probe fight <pid> [sec] Imitate a player that writes its volume back
              vibly-probe smtc              List Windows media sessions and how they match WASAPI
              vibly-probe serve             Take commands from the extension
              vibly-probe pair              Show the token to paste into the extension settings
            """);
        return 1;
}

return 0;

async Task ListAsync()
{
    var sources = await controller.ListWithPeakAsync();
    Print(sources);
}

void Print(IReadOnlyList<AudioSource> sources)
{
    if (sources.Count == 0)
    {
        Console.WriteLine("No audio sessions found.");
        return;
    }

    Console.WriteLine($"{"PID",-7} {"Process",-22} {"Vol",-6} {"Peak",-7} {"Playing",-7} Device");
    Console.WriteLine(new string('-', 78));
    foreach (var s in sources.OrderByDescending(s => s.IsPlaying).ThenBy(s => s.ProcessName))
    {
        var note = s.IsBrowser ? "  (browser — controlled by the extension)" : "";
        Console.WriteLine(
            $"{s.ProcessId,-7} {Trim(s.ProcessName, 22),-22} {s.Volume,-6:P0} " +
            $"{s.Peak,-7:F4} {(s.IsPlaying ? "yes" : "no"),-7} {Trim(s.DeviceName, 20)}{note}");
    }
}

// Filters nothing: every device whatever its state, every session whether or not we
// could look up the process name. If the source exists on the machine at all, it shows here.
void RawDump()
{
    var sources = controller.List(NAudio.CoreAudioApi.DeviceState.All);
    Console.WriteLine($"{sources.Count} session(s), unfiltered\n");

    foreach (var s in sources)
    {
        Console.WriteLine($"PID {s.ProcessId}  {s.ProcessName}");
        Console.WriteLine($"  name resolved: {(s.NameResolved ? "yes (process lookup)" : "NO - derived from the identifier")}");
        Console.WriteLine($"  device       : {s.DeviceName}");
        Console.WriteLine($"  state        : {s.State}   volume: {s.Volume:P0}   mute: {s.Muted}   peak: {s.Peak:F4}");
        Console.WriteLine($"  system sounds: {s.IsSystemSounds}   browser: {s.IsBrowser}");
        Console.WriteLine($"  displayName  : {(string.IsNullOrWhiteSpace(s.DisplayName) ? "(empty)" : s.DisplayName)}");
        Console.WriteLine($"  identifier   : {s.SessionIdentifier}");
        Console.WriteLine();
    }
}

async Task WatchAsync()
{
    Console.WriteLine("Refreshes every second. Press a key to stop.\n");
    while (!Console.KeyAvailable)
    {
        var sources = await controller.ListWithPeakAsync();
        Console.Clear();
        Console.WriteLine($"Vibly - audio sources  {DateTime.Now:HH:mm:ss}\n");
        Print(sources);
        await Task.Delay(700);
    }
}

async Task DemoAsync()
{
    var sources = await controller.ListWithPeakAsync();

    // Browsers are skipped: their tab audio is mixed into a shared session, so ducking
    // them here would have hit everything else in the browser too.
    var targets = sources.Where(s => s.IsPlaying && !s.IsBrowser).ToList();

    if (targets.Count == 0)
    {
        Console.WriteLine("Nothing is playing right now (outside the browser). Start music and run again.");
        var browsers = sources.Where(s => s.IsPlaying && s.IsBrowser).ToList();
        if (browsers.Count > 0)
            Console.WriteLine($"Did find audio in {string.Join(", ", browsers.Select(b => b.ProcessName))} " +
                              "- that is controlled by the extension, not here.");
        return;
    }

    Console.WriteLine($"Ducking {targets.Count} source(s): {string.Join(", ", targets.Select(t => t.ProcessName))}");
    await Task.WhenAll(targets.Select(t => controller.DuckAsync(t.ProcessId, 0.15f, 400)));

    Console.WriteLine("Ducked. Listen - it should have glided down, not jumped. Restoring in 5 s...");
    await Task.Delay(5000);

    await Task.WhenAll(targets.Select(t => controller.RestoreAsync(t.ProcessId, 400)));
    Console.WriteLine("Restored.");
}

/// The counterpart to the fallback. Start it against a player and let Vibly duck while
/// it runs, and the server log should show three attempts to hold the volume and then a
/// pause instead - the whole chain, without waiting for the right player to turn up.
async Task FightAsync(uint pid, int seconds)
{
    var volume = controller.GetVolume(pid);
    if (volume is null)
    {
        Console.Error.WriteLine($"No audio session for pid {pid}. Run 'vibly-probe list' first.");
        return;
    }

    Console.WriteLine($"Holding pid {pid} at {volume.Value:P0} for {seconds} s.");
    Console.WriteLine("Let an AI answer finish while it runs, and Vibly will duck in the middle of this.\n");

    var writes = await controller.HoldVolumeAsync(pid, volume.Value, seconds);

    Console.WriteLine($"Done. Wrote the volume back {writes} time(s).");
    Console.WriteLine(writes == 0
        ? "Zero means nobody touched the volume - did Vibly really duck this process?"
        : "See the server log: three attempts to hold the duck, then a pause instead.");
}

// ------------------------------------------------------------ step 3: SMTC

/// Measurement, not function. SMTC and WASAPI share no identity, and before building a
/// fallback on play/pause we need to see how the two lists can actually be paired up on
/// a real machine. The name matching below is the most naive imaginable - the point is
/// to find out whether it suffices or not.
async Task SmtcAsync()
{
    var sessions = await media.ListAsync();
    if (sessions.Count == 0)
    {
        Console.WriteLine("No media sessions. Start a player and run again.");
        return;
    }

    var audio = controller.List();

    // The AppId is not shortened. The column was 32 characters until 2026-08-15, and that
    // hid precisely what was worth knowing: the installed Chrome app's
    // `Chrome._crx_pjibgdaldikeohf.UserData.Profile1` is 45 characters, so the profile
    // part fell off and the shape stood truncated in the code for two weeks. A measurement
    // that truncates its own measured value is no measurement. A long line breaks the
    // layout instead - that is the right price here.
    Console.WriteLine($"{"App ID",-46} {"Status",-8} {"Pause",-5} {"Play",-6} {"WASAPI",-14} Now playing");
    Console.WriteLine(new string('-', 124));

    foreach (var s in sessions)
    {
        var match = audio.FirstOrDefault(s.MatchesSource);

        var wasapi = s.IsBrowserHosted ? "browser"
            : match is null ? "NO MATCH"
            : $"pid {match.ProcessId}";
        var now = string.IsNullOrWhiteSpace(s.Title) ? "" : $"{s.Artist} — {s.Title}".Trim(' ', '—');

        Console.WriteLine(
            $"{s.AppId,-46} {s.Status,-8} {(s.CanPause ? "yes" : "no"),-5} " +
            $"{(s.CanPlay ? "yes" : "no"),-6} {wasapi,-14} {Trim(now, 34)}{(s.IsCurrent ? "   <- current" : "")}");
    }

    Console.WriteLine();
    Console.WriteLine("The link: AppId without .exe against the process name, or the package family for Store apps.");
    Console.WriteLine("\"browser\" is never touched from here - those are controlled from inside the page by the extension.");
    Console.WriteLine("If it says NO MATCH the name does not suffice, and the link needs to be built differently.");
}

// ------------------------------------------------------------ step 4: the transport

async Task<int> ServeAsync()
{
    // The token is generated here if missing, but never printed here. Showing it in the
    // window that has to stay open invites selecting it and pressing Ctrl+C - which
    // without a selection is interrupt, not copy, and kills the server.
    var token = LinkStore.EnsureToken();
    using var server = new LinkServer(controller, media, token);

    if (!server.Start())
    {
        Console.Error.WriteLine(
            $"No free port among {string.Join(", ", LinkServer.Ports)}. Close whatever is holding them and try again.");
        return 1;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    Console.WriteLine($"Listening on ws://127.0.0.1:{server.Port}/vibly - loopback only.");
    Console.WriteLine("Run \"vibly-probe pair\" in ANOTHER window to fetch your token.");
    Console.WriteLine("Ctrl+C quits - otherwise leave this window standing.\n");

    try
    {
        await server.RunAsync(cts.Token);
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C. A normal way to stop, not an error.
    }

    Console.WriteLine("Stopped.");
    return 0;
}

void Pair()
{
    var token = LinkStore.EnsureToken();
    var port = LinkStore.Read()?.Port ?? 0;

    Console.WriteLine($"Token : {token}");
    Console.WriteLine($"Port  : {(port > 0 ? port.ToString() : "unknown - run 'vibly-probe serve' first")}");
    Console.WriteLine($"File  : {LinkStore.Path}");
    Console.WriteLine();
    Console.WriteLine("Open the extension settings, paste the token under \"Vibly Desktop\"");
    Console.WriteLine("and press Connect. The token stays between restarts.");
}

bool TryPid(out uint pid)
{
    pid = 0;
    if (args.Length > 1 && uint.TryParse(args[1], out pid)) return true;
    Console.Error.WriteLine("Give a process ID. Run 'vibly-probe list' to see them.");
    return false;
}

float ArgFloat(int index, float fallback) =>
    args.Length > index && float.TryParse(args[index], System.Globalization.CultureInfo.InvariantCulture, out var v)
        ? v : fallback;

int ArgInt(int index, int fallback) =>
    args.Length > index && int.TryParse(args[index], out var v) ? v : fallback;

static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
