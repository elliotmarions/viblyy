using Flow.Probe;

// Testharness för steg 2. Inget UI, ingen WebSocket, ingen AI-detektion — bara
// WASAPI-lagret, så att musikstyrningen på desktop går att verifiera för sig.

using var controller = new AudioSessionController();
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
            Console.WriteLine($"Dämpar pid {pid} till {volume:P0} över {fade} ms...");
            await controller.DuckAsync(pid, volume, fade);
            Console.WriteLine($"Klart. Volym nu: {controller.GetVolume(pid):P0}");
            break;
        }

    case "restore":
        {
            if (!TryPid(out var pid)) return 1;
            var fade = ArgInt(2, 400);
            await controller.RestoreAsync(pid, fade);
            Console.WriteLine($"Återställd. Volym nu: {controller.GetVolume(pid):P0}");
            break;
        }

    case "demo":
        await DemoAsync();
        break;

    default:
        Console.WriteLine("""
            Användning:
              flow-probe list              Lista ljudkällor och vilka som faktiskt spelar
              flow-probe watch             Uppdaterar listan varje sekund tills du trycker en tangent
              flow-probe raw               Ofiltrerad dump av varje session — för felsökning
              flow-probe duck <pid> [vol] [fadeMs]
              flow-probe restore <pid> [fadeMs]
              flow-probe demo              Dämpa allt som spelar, vänta 5 s, återställ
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
        Console.WriteLine("Inga ljudsessioner hittades.");
        return;
    }

    Console.WriteLine($"{"PID",-7} {"Process",-22} {"Vol",-6} {"Peak",-7} {"Spelar",-7} Enhet");
    Console.WriteLine(new string('-', 78));
    foreach (var s in sources.OrderByDescending(s => s.IsPlaying).ThenBy(s => s.ProcessName))
    {
        var note = s.IsBrowser ? "  (webbläsare — styrs av extensionen)" : "";
        Console.WriteLine(
            $"{s.ProcessId,-7} {Trim(s.ProcessName, 22),-22} {s.Volume,-6:P0} " +
            $"{s.Peak,-7:F4} {(s.IsPlaying ? "ja" : "nej"),-7} {Trim(s.DeviceName, 20)}{note}");
    }
}

// Filtrerar ingenting: alla enheter oavsett tillstånd, alla sessioner oavsett om vi
// kunde slå upp processnamnet. Finns källan överhuvudtaget på maskinen syns den här.
void RawDump()
{
    var sources = controller.List(NAudio.CoreAudioApi.DeviceState.All);
    Console.WriteLine($"{sources.Count} session(er), ofiltrerat\n");

    foreach (var s in sources)
    {
        Console.WriteLine($"PID {s.ProcessId}  {s.ProcessName}");
        Console.WriteLine($"  namn upplöst : {(s.NameResolved ? "ja (processuppslag)" : "NEJ — härlett ur identifieraren")}");
        Console.WriteLine($"  enhet        : {s.DeviceName}");
        Console.WriteLine($"  tillstånd    : {s.State}   volym: {s.Volume:P0}   mute: {s.Muted}   peak: {s.Peak:F4}");
        Console.WriteLine($"  systemljud   : {s.IsSystemSounds}   webbläsare: {s.IsBrowser}");
        Console.WriteLine($"  displayName  : {(string.IsNullOrWhiteSpace(s.DisplayName) ? "(tomt)" : s.DisplayName)}");
        Console.WriteLine($"  identifierare: {s.SessionIdentifier}");
        Console.WriteLine();
    }
}

async Task WatchAsync()
{
    Console.WriteLine("Uppdaterar varje sekund. Tryck en tangent för att sluta.\n");
    while (!Console.KeyAvailable)
    {
        var sources = await controller.ListWithPeakAsync();
        Console.Clear();
        Console.WriteLine($"Flow — ljudkällor  {DateTime.Now:HH:mm:ss}\n");
        Print(sources);
        await Task.Delay(700);
    }
}

async Task DemoAsync()
{
    var sources = await controller.ListWithPeakAsync();

    // Webbläsare hoppas över: deras fliksljud mixas i en gemensam session, så att
    // dämpa dem här hade träffat allt annat i webbläsaren också.
    var targets = sources.Where(s => s.IsPlaying && !s.IsBrowser).ToList();

    if (targets.Count == 0)
    {
        Console.WriteLine("Inget spelar just nu (utanför webbläsaren). Starta musik och kör igen.");
        var browsers = sources.Where(s => s.IsPlaying && s.IsBrowser).ToList();
        if (browsers.Count > 0)
            Console.WriteLine($"Hittade dock ljud i {string.Join(", ", browsers.Select(b => b.ProcessName))} " +
                              "— det styrs av extensionen, inte här.");
        return;
    }

    Console.WriteLine($"Dämpar {targets.Count} källa/källor: {string.Join(", ", targets.Select(t => t.ProcessName))}");
    await Task.WhenAll(targets.Select(t => controller.DuckAsync(t.ProcessId, 0.15f, 400)));

    Console.WriteLine("Dämpat. Lyssna — det ska ha glidit ner, inte hoppat. Återställer om 5 s...");
    await Task.Delay(5000);

    await Task.WhenAll(targets.Select(t => controller.RestoreAsync(t.ProcessId, 400)));
    Console.WriteLine("Återställt.");
}

bool TryPid(out uint pid)
{
    pid = 0;
    if (args.Length > 1 && uint.TryParse(args[1], out pid)) return true;
    Console.Error.WriteLine("Ange ett process-ID. Kör 'flow-probe list' för att se dem.");
    return false;
}

float ArgFloat(int index, float fallback) =>
    args.Length > index && float.TryParse(args[index], System.Globalization.CultureInfo.InvariantCulture, out var v)
        ? v : fallback;

int ArgInt(int index, int fallback) =>
    args.Length > index && int.TryParse(args[index], out var v) ? v : fallback;

static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
