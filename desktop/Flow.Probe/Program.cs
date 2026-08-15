using Flow.Probe;

// Testharness för steg 2. Inget UI, ingen WebSocket, ingen AI-detektion — bara
// WASAPI-lagret, så att musikstyrningen på desktop går att verifiera för sig.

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
            // Talet är en ANDEL av processens nuvarande volym, inte en nivå att sänka
            // till. Står spelaren på 40 % ger 0.15 alltså 6 %, inte 15 %.
            Console.WriteLine($"Dämpar pid {pid} till {volume:P0} av sin nuvarande volym över {fade} ms...");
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
            Användning:
              flow-probe list              Lista ljudkällor och vilka som faktiskt spelar
              flow-probe watch             Uppdaterar listan varje sekund tills du trycker en tangent
              flow-probe raw               Ofiltrerad dump av varje session — för felsökning
              flow-probe duck <pid> [vol] [fadeMs]
              flow-probe restore <pid> [fadeMs]
              flow-probe demo              Dämpa allt som spelar, vänta 5 s, återställ
              flow-probe fight <pid> [sek] Härma en spelare som skriver tillbaka sin volym
              flow-probe smtc              Lista Windows mediasessioner och hur de matchar WASAPI
              flow-probe serve             Ta emot kommandon från tillägget
              flow-probe pair              Visa token att klistra in i tilläggets inställningar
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

/// Motparten till fallbacken. Startar du den mot en spelare och låter Flow dämpa
/// under tiden ska serverloggen visa tre försök att hålla kvar volymen och sedan en
/// paus i stället — hela kedjan, utan att vänta på att rätt spelare ska dyka upp.
async Task FightAsync(uint pid, int seconds)
{
    var volume = controller.GetVolume(pid);
    if (volume is null)
    {
        Console.Error.WriteLine($"Ingen ljudsession för pid {pid}. Kör 'flow-probe list' först.");
        return;
    }

    Console.WriteLine($"Håller pid {pid} på {volume.Value:P0} i {seconds} s.");
    Console.WriteLine("Låt ett AI-svar bli klart under tiden, så dämpar Flow mitt i det här.\n");

    var writes = await controller.HoldVolumeAsync(pid, volume.Value, seconds);

    Console.WriteLine($"Klart. Skrev tillbaka volymen {writes} gång(er).");
    Console.WriteLine(writes == 0
        ? "Noll betyder att ingen rörde volymen — dämpade Flow verkligen den här processen?"
        : "Se serverloggen: tre försök att hålla kvar dämpningen, sedan paus i stället.");
}

// ------------------------------------------------------------ steg 3: SMTC

/// Mätning, inte funktion. SMTC och WASAPI delar ingen identitet, och innan vi bygger
/// en fallback på play/pause behöver vi se hur de två listorna faktiskt går att para
/// ihop på en riktig maskin. Namnmatchningen nedan är den naivaste tänkbara — syftet
/// är att få veta om den räcker eller inte.
async Task SmtcAsync()
{
    var sessions = await media.ListAsync();
    if (sessions.Count == 0)
    {
        Console.WriteLine("Inga mediasessioner. Starta en spelare och kör igen.");
        return;
    }

    var audio = controller.List();

    // AppId:t kortas inte. Kolumnen var 32 tecken fram till 2026-08-15, och det
    // dolde precis det som var värt att veta: den installerade Chrome-appens
    // `Chrome._crx_pjibgdaldikeohf.UserData.Profile1` är 45 tecken, så profilleden
    // föll bort och formen stod avhuggen i koden i två veckor. En mätning som
    // trunkerar sitt eget mätvärde är ingen mätning. En lång rad bryter i stället
    // uppställningen — det är rätt pris här.
    Console.WriteLine($"{"App-ID",-46} {"Status",-8} {"Paus",-5} {"Spela",-6} {"WASAPI",-14} Nu spelas");
    Console.WriteLine(new string('-', 124));

    foreach (var s in sessions)
    {
        var match = audio.FirstOrDefault(s.MatchesSource);

        var wasapi = s.IsBrowserHosted ? "webbläsare"
            : match is null ? "INGEN TRÄFF"
            : $"pid {match.ProcessId}";
        var now = string.IsNullOrWhiteSpace(s.Title) ? "" : $"{s.Artist} — {s.Title}".Trim(' ', '—');

        Console.WriteLine(
            $"{s.AppId,-46} {s.Status,-8} {(s.CanPause ? "ja" : "nej"),-5} " +
            $"{(s.CanPlay ? "ja" : "nej"),-6} {wasapi,-14} {Trim(now, 34)}{(s.IsCurrent ? "   <- aktuell" : "")}");
    }

    Console.WriteLine();
    Console.WriteLine("Kopplingen: AppId utan .exe mot processnamnet, eller paketfamiljen för Store-appar.");
    Console.WriteLine("\"webbläsare\" rörs aldrig härifrån — de styrs inifrån sidan av tillägget.");
    Console.WriteLine("Står det INGEN TRÄFF räcker inte namnet, och kopplingen behöver byggas annorlunda.");
}

// ------------------------------------------------------------ steg 4: transporten

async Task<int> ServeAsync()
{
    // Token genereras här om den saknas, men skrivs aldrig ut här. Att visa den i
    // fönstret som måste förbli öppet bjuder in till att man markerar och trycker
    // Ctrl+C — vilket utan markering är avbryt, inte kopiera, och dödar servern.
    var token = LinkStore.EnsureToken();
    using var server = new LinkServer(controller, media, token);

    if (!server.Start())
    {
        Console.Error.WriteLine(
            $"Ingen ledig port bland {string.Join(", ", LinkServer.Ports)}. Stäng det som håller dem och försök igen.");
        return 1;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    Console.WriteLine($"Lyssnar på ws://127.0.0.1:{server.Port}/flow — bara loopback.");
    Console.WriteLine("Kör \"flow-probe pair\" i ett ANNAT fönster för att hämta din token.");
    Console.WriteLine("Ctrl+C avslutar — låt annars det här fönstret stå.\n");

    try
    {
        await server.RunAsync(cts.Token);
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C. Ett normalt sätt att sluta, inte ett fel.
    }

    Console.WriteLine("Avslutat.");
    return 0;
}

void Pair()
{
    var token = LinkStore.EnsureToken();
    var port = LinkStore.Read()?.Port ?? 0;

    Console.WriteLine($"Token : {token}");
    Console.WriteLine($"Port  : {(port > 0 ? port.ToString() : "okänd — kör 'flow-probe serve' först")}");
    Console.WriteLine($"Fil   : {LinkStore.Path}");
    Console.WriteLine();
    Console.WriteLine("Öppna tilläggets inställningar, klistra in token under \"Flow Desktop\"");
    Console.WriteLine("och tryck Anslut. Token ligger kvar mellan omstarter.");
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
