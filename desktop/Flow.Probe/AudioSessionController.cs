using System.Collections.Concurrent;
using System.Diagnostics;
using NAudio.CoreAudioApi;
// AudioSessionState bor i Interfaces-namnrymden, inte i CoreAudioApi.
using NAudio.CoreAudioApi.Interfaces;

namespace Flow.Probe;

/// <summary>
/// En ljudkälla på maskinen — en process som har en session på någon utenhet.
/// </summary>
public sealed record AudioSource
{
    public required uint ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required string DeviceName { get; init; }
    public required float Volume { get; init; }
    public required bool Muted { get; init; }
    public required float Peak { get; init; }
    public required bool Active { get; init; }

    /// <summary>Sessionens eget namn. Ofta tomt, men Store-appar sätter det ibland.</summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Innehåller normalt hela sökvägen till exe:n. Enda sättet att identifiera en
    /// process vars namn vi inte får läsa — vilket gäller Store-appar i AppContainer.
    /// </summary>
    public required string SessionIdentifier { get; init; }

    public required string State { get; init; }
    public required bool IsSystemSounds { get; init; }

    /// <summary>Kunde processnamnet inte slås upp? Då är namnet härlett, inte läst.</summary>
    public required bool NameResolved { get; init; }

    /// <summary>
    /// Webbläsare mixar allt fliksljud i en gemensam session, så att dämpa dem här
    /// hade träffat videomöten och allt annat i webbläsaren. De styrs i stället
    /// inifrån sidan av extensionen. Vi listar dem men rör dem inte.
    /// </summary>
    public required bool IsBrowser { get; init; }

    /// <summary>Spelar den faktiskt ljud just nu, inte bara "har en öppen session"?</summary>
    public bool IsPlaying => Active && !Muted && !IsSystemSounds && Peak > SilenceThreshold;

    /// <summary>
    /// Paketfamiljenamnet, för appar installerade från Microsoft Store — annars null.
    ///
    /// Det är den enda kopplingen till SMTC för en Store-app. Processnamnet duger inte:
    /// uppmätt 2026-08-01 heter Spotify från Store <c>Spotify</c> i WASAPI och
    /// <c>SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify</c> i SMTC, och de två har inget
    /// gemensamt tecken att jämföra på. Skrivbordsinstallationen av samma app heter
    /// <c>Spotify.exe</c> i båda, vilket är varför namnmatchningen såg tillräcklig ut.
    /// </summary>
    public string? PackageFamily => PackageFamilyFromIdentifier(SessionIdentifier);

    /// <summary>
    /// Plockar ut paketfamiljen ur sessionens identifierare:
    ///
    /// <code>
    /// ...\WindowsApps\SpotifyAB.SpotifyMusic_1.2.63.394_x64__zpdnekdrzrea0\Spotify.exe
    ///                 └─ namn ──────────────┘              └─ utgivare ─┘
    /// </code>
    ///
    /// Mappnamnet är <c>Namn_Version_Arkitektur__UtgivarId</c>, och paketfamiljen är
    /// <c>Namn_UtgivarId</c>. Formen är Windows egen och stabil; det är samma sträng
    /// som SMTC sätter före utropstecknet i sitt AppId.
    /// </summary>
    internal static string? PackageFamilyFromIdentifier(string identifier)
    {
        const string marker = @"\WindowsApps\";
        if (string.IsNullOrEmpty(identifier)) return null;

        var at = identifier.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;

        var start = at + marker.Length;
        var end = identifier.IndexOf('\\', start);
        if (end < 0) return null;

        var folder = identifier[start..end];
        var split = folder.IndexOf("__", StringComparison.Ordinal);
        var underscore = folder.IndexOf('_');
        if (split < 0 || underscore < 0 || underscore > split) return null;

        var name = folder[..underscore];
        var publisher = folder[(split + 2)..];
        return name.Length == 0 || publisher.Length == 0 ? null : $"{name}_{publisher}";
    }

    public const float SilenceThreshold = 0.0005f;

    public string Key => $"{ProcessId}:{DeviceName}";
}

public sealed class AudioSessionController : IDisposable
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "librewolf",
    };

    /// <summary>
    /// Samma uteslutning gäller SMTC-sidan: en webbläsares mediasession tillhör en
    /// flik, och flikar styrs inifrån sidan av tillägget. En sanning, inte två.
    /// </summary>
    internal static bool IsBrowserProcess(string name) => BrowserProcesses.Contains(name);

    private readonly MMDeviceEnumerator _enumerator = new();

    // Volymen innan VI dämpade, per källa. Nyckeln överlever inte omstart, och det
    // är avsiktligt — vid omstart ska vi inte tro oss äga någon annans dämpning.
    //
    // Concurrent sedan steg 4: LinkServer betjänar flera sensorer, var och en på sin
    // egen task, och de rör alla den här tabellen.
    private readonly ConcurrentDictionary<uint, float> _volumeBeforeDuck = new();

    // Nivån vi dämpade TILL, per källa. Utan den går en avläsning inte att tolka: ett
    // tal ensamt säger inte om källan står där vi lämnade den eller om någon flyttat
    // den, och skillnaden är hela grunden för ombaseringen nedan.
    //
    // Hålls i takt med _volumeBeforeDuck. Skrivs bara om av Rebase, som flyttar båda
    // talen i samma andetag — annars hade nästa avläsning skalat på samma rörelse en
    // gång till.
    private readonly ConcurrentDictionary<uint, float> _duckTarget = new();

    /// <summary>
    /// Hur nära den gamla volymen ett värde måste ligga för att räknas som spelarens
    /// egen återställning. Volymen går över COM och kommer inte alltid tillbaka exakt
    /// som den sattes, så en strikt likhet hade missat de flesta fallen.
    /// </summary>
    private const float VolumeEpsilon = 0.02f;

    /// <summary>
    /// Samma tal som webblagrets <c>MAX_REASSERTS</c>, men sedan 2026-08-03 inte längre
    /// samma regel: där räknas bara rättelser tätare än en sekund mot taket, så en
    /// spelare som bråkar långsamt rättas hur länge som helst. Skillnaden finns för att
    /// webblagret mötte en spelare som lägger tillbaka sitt eget värde i stället för
    /// vårt — se architecture.md. Den här sidan gör fortfarande det värdebaserade
    /// testet nedan och har samma blinda fläck kvar.
    /// </summary>
    public const int MaxReasserts = 3;

    /// <summary>
    /// Tid mellan försöken. Kort nog att hela kontrollen ryms långt innanför sensorns
    /// femsekunderstimeout, lång nog att en spelare som synkroniserar sitt tillstånd
    /// hinner göra det innan vi läser av.
    /// </summary>
    private const int ReassertDelayMs = 400;

    /// <summary>Senaste passet från <see cref="WatchAsync"/>. Läses av dämpningen.</summary>
    private volatile Warm? _warm;

    private sealed record Warm(IReadOnlyList<AudioSource> Sources, long At, int CycleMs);

    /// <summary>
    /// Golv för hur gammal den varma listan får vara. Taket sätts av vaktens egen
    /// takt — se <see cref="Warmed"/>.
    /// </summary>
    public const int WarmMinFreshMs = 5000;

    /// <summary>
    /// Den varma listan, om vakten hunnit mäta och mätningen fortfarande duger.
    /// `null` betyder "vet inte" — aldrig "inget spelar". Skillnaden är regel 2.
    ///
    /// Vad "färsk" betyder kan inte vara en konstant. Ett pass kostade 2,4 s på
    /// utvecklarmaskinen och vakten vilar dubbelt så länge, så listan är normalt upp
    /// till ~7 s gammal. En fast femsekundersgräns hade förkastat den ungefär var
    /// tredje gång — och då mätt om i fjorton sekunder, alltså exakt den fördröjning
    /// vakten finns för att ta bort. Gränsen följer därför takten: två cykler, vilket
    /// ger utrymme för ett pass som hoppats över.
    ///
    /// Att dämpa på en några sekunder gammal bild är en liten risk. Det värsta som
    /// händer är att vi sänker något som nyss tystnade, och det hörs inte.
    /// </summary>
    public IReadOnlyList<AudioSource>? Warmed
    {
        get
        {
            var warm = _warm;
            if (warm is null) return null;

            var limit = Math.Max(WarmMinFreshMs, warm.CycleMs * 2);
            return Environment.TickCount64 - warm.At <= limit ? warm.Sources : null;
        }
    }

    /// <summary>
    /// Går igenom alla aktiva utenheter, inte bara standardenheten. Musik kan spelas
    /// på ett headset medan systemljudet ligger på högtalarna.
    /// </summary>
    public IReadOnlyList<AudioSource> List(DeviceState deviceStates = DeviceState.Active) =>
        ListWithMeters(deviceStates).Select(p => p.Source).ToList();

    /// <summary>
    /// Samma pass som <see cref="List"/>, men behåller sessionsobjektet per källa.
    ///
    /// Det är hela skillnaden mellan ett dyrt och ett billigt peak-fönster: peak är det
    /// enda som ändrar sig under fönstret, och mätaren går att läsa om utan att gå
    /// igenom enheterna en gång till. Se <see cref="ListWithPeakAsync"/>.
    ///
    /// Det är sessionen som behålls och inte mätaren, fast det bara är
    /// <c>MasterPeakValue</c> som läses. Skälet är livslängd: NAudios
    /// <c>AudioSessionControl</c> städar sina gränssnitt i sin finalizer, och en mätare
    /// vars session hunnit samlas in under fönstret är en fråga jag hellre konstruerar
    /// bort än testar — den hade yttrat sig som enstaka nollor i peak, alltså "inget
    /// spelar" för en källa som spelar. Att hålla sessionen kostar en referens och
    /// stänger frågan.
    /// </summary>
    private List<(AudioSource Source, AudioSessionControl Session)> ListWithMeters(
        DeviceState deviceStates = DeviceState.Active)
    {
        var result = new List<(AudioSource, AudioSessionControl)>();

        MMDeviceCollection devices;
        try
        {
            devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, deviceStates);
        }
        catch (Exception ex)
        {
            // Regel 4: aldrig krascha. Ingen ljudenhet är ett giltigt tillstånd.
            Log($"kunde inte räkna upp ljudenheter: {ex.Message}");
            return result;
        }

        foreach (var device in devices)
        {
            try
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;

                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try
                    {
                        var pid = session.GetProcessID;
                        var identifier = Safe(() => session.GetSessionIdentifier);

                        // Tidigare hoppade vi över sessioner vars processnamn inte gick
                        // att slå upp. Det gömde undan Store-appar i AppContainer, alltså
                        // exakt de fall man behöver se. Nu härleds namnet i stället ur
                        // sessionens identifierare, som innehåller sökvägen till exe:n.
                        var resolved = ProcessName(pid);
                        var name = resolved ?? NameFromIdentifier(identifier) ?? $"pid:{pid}";
                        var meter = session.AudioMeterInformation;

                        result.Add((new AudioSource
                        {
                            ProcessId = pid,
                            ProcessName = name,
                            DeviceName = device.FriendlyName,
                            Volume = session.SimpleAudioVolume.Volume,
                            Muted = session.SimpleAudioVolume.Mute,
                            Peak = meter.MasterPeakValue,
                            Active = session.State == AudioSessionState.AudioSessionStateActive,
                            DisplayName = Safe(() => session.DisplayName),
                            SessionIdentifier = identifier,
                            State = session.State.ToString().Replace("AudioSessionState", ""),
                            IsSystemSounds = Safe(() => session.IsSystemSoundsSession.ToString()) == "True",
                            NameResolved = resolved is not null,
                            IsBrowser = BrowserProcesses.Contains(name),
                        }, session));
                    }
                    catch (Exception ex)
                    {
                        Log($"hoppade över en session: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"kunde inte läsa enheten {Safe(() => device.FriendlyName)}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Ett enda peak-värde säger ingenting — vågformen passerar noll hela tiden.
    /// Vi samplar under ett kort fönster och tar högsta värdet per källa.
    /// Det här är svaret på regel 2: spelade inget, starta ingenting.
    ///
    /// Räknade fram till 2026-08-13 upp enheterna en gång per sampel, alltså sex gånger,
    /// fast det enda som ändrar sig under fönstret är mätarvärdet. Uppräkningen kostar
    /// ~0,3–0,4 s per aktiv utenhet och sampelavläsningen nästan ingenting, så priset låg
    /// helt i det som inte behövde göras om: 14,7 s blev ~2,5 s på en maskin med sex
    /// enheter. Nu görs ett pass, och sedan läses mätaren om på de sessioner passet
    /// redan håller.
    ///
    /// Följden att känna till: allt utom peak — volym, `Muted`, `State` — kommer nu från
    /// passets början i stället för dess slut, alltså upp till fönstret gammalt. Det är
    /// ofarligt för de tre som läser listan. Vakten kör om varje sekund, `Warmed` är
    /// redan per definition en sekund gammal, och `DuckAsync` läser volymen färskt med
    /// <see cref="GetVolume"/> i samma ögonblick den dämpar — listan väljer vem, aldrig
    /// vilket värde.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> ListWithPeakAsync(
        int windowMs = 300, int samples = 6, CancellationToken ct = default)
    {
        var pass = ListWithMeters();
        if (pass.Count == 0) return Array.Empty<AudioSource>();

        var peaks = new Dictionary<string, float>();
        foreach (var (source, _) in pass)
            peaks[source.Key] = Math.Max(peaks.GetValueOrDefault(source.Key), source.Peak);

        for (int i = 1; i < samples; i++)
        {
            await Task.Delay(windowMs / samples, ct).ConfigureAwait(false);

            foreach (var (source, session) in pass)
            {
                try
                {
                    var peak = session.AudioMeterInformation.MasterPeakValue;
                    peaks[source.Key] = Math.Max(peaks.GetValueOrDefault(source.Key), peak);
                }
                catch
                {
                    // Regel 4: en session som försvinner mitt i fönstret är ett giltigt
                    // tillstånd — spelaren stängdes, enheten kopplades ur. Det vi redan
                    // sett står kvar, och de andra källorna mäts färdigt. Att kasta här
                    // hade gjort hela passet värdelöst för en källa som inte fanns kvar
                    // att rapportera ändå.
                }
            }
        }

        return pass
            .Select(p => p.Source with { Peak = peaks.GetValueOrDefault(p.Source.Key, p.Source.Peak) })
            .ToList();
    }

    /// <summary>
    /// Håller listan varm, så att en dämpning kan gå direkt.
    ///
    /// Skälet är uppmätt 2026-07-31: ett enumereringspass kostade ~2,4 s på en maskin
    /// med sex utenheter, och <see cref="ListWithPeakAsync"/> gör sex — 14,7 s. Att
    /// mäta först och dämpa sedan sköt alltså fram dämpningen ~15 s, vilket var
    /// precis den fördröjning tier 2 finns för att slippa. Nu mäter vakten i
    /// bakgrunden och dämpningen använder det som redan är känt.
    ///
    /// Vilotiden skalar med hur dyrt passet var: aldrig mer än en tredjedel av tiden
    /// i enumerering, hur långsam maskinen än är. En bakgrundsapp som ligger och
    /// räknar upp ljudenheter i ett kör vore ett sämre byte än en sen dämpning.
    /// </summary>
    public async Task WatchAsync(int intervalMs = 1000, CancellationToken ct = default)
    {
        var previous = new Dictionary<string, float>();

        while (!ct.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var pass = List();
                var passMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

                // Samma skäl som i ListWithPeakAsync: ett enda peak-värde säger
                // ingenting, vågformen passerar noll. Här är fönstret i stället två
                // pass — föregående och det här — vilket täcker flera sekunder.
                var merged = pass
                    .Select(s => s with { Peak = Math.Max(s.Peak, previous.GetValueOrDefault(s.Key)) })
                    .ToList();

                previous.Clear();
                foreach (var s in pass) previous[s.Key] = s.Peak;

                // Takten mäts från första passet, inte gissas. Vilotiden nedan är
                // max(intervalMs, passMs * 2), så cykeln är summan av de två.
                _warm = new Warm(merged, Environment.TickCount64,
                    passMs + Math.Max(intervalMs, passMs * 2));
            }
            catch (Exception ex)
            {
                // Regel 4: aldrig krascha. En vakt som dör tyst hade gjort dämpningen
                // långsam igen, utan att något syntes förutom sekunderna.
                Log($"vakten hoppade över ett pass: {ex.Message}");
            }

            var elapsed = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            try { await Task.Delay(Math.Max(intervalMs, elapsed * 2), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// -80 dB. Under den nivån hör ingen skillnad, och det ger exponentialkurvan ett
    /// golv att arbeta mot i stället för att gå mot minus oändligheten.
    /// </summary>
    private const float MinGain = 0.0001f;

    /// <summary>
    /// Sätter volymen med mjuk ramp. Till skillnad från i webbläsaren finns ingen
    /// timer-strypning här, så en vanlig await-loop räcker.
    ///
    /// Interpolerar i dB och inte i amplitud, av samma skäl som <c>gainAt</c> i
    /// media-tap.js: ISimpleAudioVolume tar amplitud, men örat hör logaritmiskt.
    /// Rakt i amplitud lägger nästan hela den upplevda förändringen i rampens första
    /// ögonblick — vilket hörs tydligast på vägen upp, där musiken tycks slås på och
    /// sedan bara kryper sista biten. Låg kvar här efter att webblagret bytt kurva,
    /// så samma fade lät olika beroende på om musiken spelade i en flik eller i en app.
    /// </summary>
    public async Task FadeAsync(uint processId, float target, int fadeMs, CancellationToken ct = default)
    {
        target = Math.Clamp(target, 0f, 1f);
        const int stepMs = 16;
        int steps = Math.Max(1, fadeMs / stepMs);

        var start = GetVolume(processId);
        if (start is null) return;

        float a = Math.Max(start.Value, MinGain);
        float b = Math.Max(target, MinGain);

        for (int i = 1; i <= steps; i++)
        {
            if (ct.IsCancellationRequested) return;
            float p = (float)i / steps;
            float eased = p * p * (3 - 2 * p);   // smoothstep, samma kurva som i webblagret

            // Är målet tystnad ska sista steget bli äkta tystnad, inte -80 dB.
            float v = (i == steps && target <= MinGain) ? 0f : a * MathF.Pow(b / a, eased);
            SetVolume(processId, v);
            if (i < steps) await Task.Delay(stepMs, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <paramref name="duckFactor"/> är en ANDEL av det som spelar, inte en nivå att
    /// sänka till. 0.15 betyder "dämpa till 15 % av processens nuvarande volym".
    ///
    /// Var ett absolut golv fram till 2026-08-14, långt efter att webblagret bytt form
    /// 2026-08-12 — samma tal över protokollet betydde alltså två olika saker beroende
    /// på om musiken spelade i en flik eller i en app. Mot en nedskruvad skrivbordsspelare
    /// gav golvet dessutom exakt det tysta nollanrop som webblagret hade: står Spotify på
    /// 10 % och golvet är 15 % returnerade vi utan åtgärd, och en dämpning som aldrig ägde
    /// rum rapporterades som lyckad. Ju tystare musiken redan var, desto säkrare uteblev
    /// dämpningen.
    ///
    /// Som faktor bär formen sitt eget skydd: den är aldrig över 1, så dämpningen kan
    /// inte gå uppåt och det behövs ingen jämförelse för att hålla det löftet.
    /// </summary>
    public async Task DuckAsync(uint processId, float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        // Redan vår: grunden är mätt och rampen gjord. Med ett golv var en andra
        // dämpning ofarlig — samma tal, samma nivå — men en andel räknas på det som
        // spelar, så den hade multiplicerats med sig själv och krympt musiken ett steg
        // till för varje meddelande. Webblagret har samma spärr i `if (s.duckedByUs)`.
        if (_volumeBeforeDuck.ContainsKey(processId)) return;

        var current = GetVolume(processId);
        if (current is null) return;

        duckFactor = Math.Clamp(duckFactor, 0f, 1f);
        var target = current.Value * duckFactor;

        _volumeBeforeDuck[processId] = current.Value;
        _duckTarget[processId] = target;

        await FadeAsync(processId, target, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Handen flyttade den dämpade nivån: förhållandet mellan dämpat och odämpat står
    /// kvar, grunden flyttar med. Höjer man en källa som ligger på 9 % av sin grund till
    /// 18 % säger man att grunden ska vara dubbelt så hög — och att nästa dämpning ska
    /// räkna sina procent på den nya grunden.
    ///
    /// Vi skriver aldrig tillbaka något här. Nivån är användarens; det enda som ändras
    /// är vad vi tror att den betyder.
    ///
    /// Båda talen flyttas, annars skalar nästa avläsning på samma rörelse igen — först
    /// i återdämpningsloopen, sedan en gång till i <see cref="RestoreAsync"/>.
    /// </summary>
    private float Rebase(uint processId, float before, float target, float now)
    {
        var rebased = Math.Min(1f, before * (now / target));
        _volumeBeforeDuck[processId] = rebased;
        _duckTarget[processId] = now;
        return rebased;
    }

    /// <summary>
    /// Återställer bara källor vi själva dämpat (regel 1A). Har vi ingen sparad
    /// volym för processen rör vi den inte — då var det någon annan som sänkte.
    ///
    /// Vart vi går tillbaka avgörs vid avläsningen, inte av talet vi mätte vid
    /// dämpningen: står källan någon annanstans än där vi lämnade den har någon rört
    /// reglaget, och då flyttar grunden med rörelsen.
    /// </summary>
    public async Task RestoreAsync(uint processId, int fadeMs, CancellationToken ct = default)
    {
        if (!_volumeBeforeDuck.TryRemove(processId, out var before)) return;
        _duckTarget.TryRemove(processId, out var target);

        // Rörde någon reglaget medan turen pågick är det den rörelsen som säger vart vi
        // ska tillbaka, inte talet vi mätte innan. Appen har inga volymhändelser att
        // lyssna på — bara återdämpningsloopen tittar, och den är slut efter drygt en
        // sekund — så det här är det enda stället där en höjning mitt i en lång tur
        // syns över huvud taget. Utan avläsningen fadar vi tillbaka till en volym
        // användaren just höjt sig ifrån.
        //
        // Att stå kvar på sin EGEN grund är däremot inte en hand. En spelare som
        // skriver tillbaka sitt gamla värde hamnar per definition långt från `target`,
        // och fram till 2026-08-15 räckte det för att läsas som en rörelse: uppmätt tre
        // gånger av tre med `flow-probe fight`, som skrev tillbaka 60 % medan
        // dämpningen låg på 9 % och gav `tillbaka till 100 % i stället` utan att någon
        // rört ett reglage. Rampen gick alltså mot en volym HÖGRE än den musiken
        // började på — den riktning som gör felet hörbart i stället för bara fel.
        //
        // Återdämpningsloopen skiljer redan de två fallen åt på exakt det här sättet,
        // men den hinner ta slut medan spelaren fortfarande bråkar. Samma jämförelse
        // här är därför inte en dubblett; det är samma regel på det enda ställe som är
        // kvar när loopen är över. Flyttar handen råkar till precis `before` hoppas
        // ombaseringen över — och då är `before` redan svaret.
        var now = GetVolume(processId);
        if (now is not null && target > 0
            && Math.Abs(now.Value - target) > VolumeEpsilon
            && Math.Abs(now.Value - before) > VolumeEpsilon)
        {
            before = Math.Min(1f, before * (now.Value / target));
            Log($"pid {processId}: nivån flyttad under turen — tillbaka till {before:P0} i stället");
        }

        await FadeAsync(processId, before, fadeMs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Dämpar allt som faktiskt spelar utanför webbläsaren. Webbläsare hoppas över med
    /// flit: deras fliksljud mixas i en gemensam session, så en dämpning här hade
    /// träffat videomöten också. De styrs inifrån sidan av tillägget.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> DuckPlayingAsync(
        float duckFactor, int fadeMs, CancellationToken ct = default)
    {
        // Vakten igång och färsk: dämpa på det den redan mätt. Annars mäts det här och
        // nu, som förut — långsamt, men hellre sent än på fel process.
        var sources = Warmed ?? await ListWithPeakAsync(ct: ct).ConfigureAwait(false);

        var targets = sources.Where(s => s.IsPlaying && !s.IsBrowser).ToList();

        await Task.WhenAll(targets.Select(t => DuckAsync(t.ProcessId, duckFactor, fadeMs, ct)))
            .ConfigureAwait(false);

        return targets;
    }

    /// <summary>
    /// Höll dämpningen? Vissa spelare skriver tillbaka sin egen volym så fort någon
    /// annan rör den, och då är volymvägen stängd för just den källan.
    ///
    /// Vi tar tillbaka värdet ett par gånger innan vi ger upp — en spelare som
    /// synkroniserar sitt tillstånd en gång ska inte kosta oss fallbacken. Samma tak
    /// som i webblagret: tre försök, sedan är dämpningen inte vägen dit.
    ///
    /// **Bara spelarens eget värde räknas.** Ligger volymen någon annanstans än där
    /// den var innan vi dämpade var det användarens hand. Att missa den skillnaden vore
    /// att dra ner volymen igen i samma stund som någon försöker höja den.
    ///
    /// Sedan 2026-08-14 släpper vi inte källan i det läget, vi ombaserar den: vi slutar
    /// försvara nivån, men behåller förhållandet mellan dämpat och odämpat och flyttar
    /// grunden dit handen pekar. Se <see cref="Rebase"/>. Regel 1 gäller fortfarande —
    /// vi skriver aldrig över handen — men "användaren vann" betyder inte längre att
    /// dämpningen är slut för resten av turen.
    ///
    /// Semaforen tas per varv, inte för hela loopen. Loopen tar drygt en sekund, och
    /// att hålla den låst så länge hade fördröjt en `restore` som kommer in mitt i —
    /// alltså musiken tillbaka en sekund för sent, vilket är precis det fel hela
    /// DOM-sensorn finns för att slippa. Mellan varven kan `restore` alltså gå före,
    /// och källan faller då ur av sig själv: dess volym-innan-dämpning är borta.
    /// </summary>
    public async Task<IReadOnlyList<AudioSource>> ReassertAsync(
        IReadOnlyList<AudioSource> ducked,
        SemaphoreSlim? gate = null, CancellationToken ct = default)
    {
        var lost = new List<AudioSource>();
        if (ducked.Count == 0) return lost;

        var attempts = new Dictionary<uint, int>();
        var fighting = ducked.ToList();

        while (fighting.Count > 0)
        {
            try { await Task.Delay(ReassertDelayMs, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return lost; }

            if (gate is not null) await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var still = new List<AudioSource>();
                foreach (var source in fighting)
                {
                    // Ingen sparad volym längre: någon hann återställa källan. Då finns
                    // ingen dämpning kvar att försvara.
                    if (!_volumeBeforeDuck.TryGetValue(source.ProcessId, out var before)) continue;

                    // Nivån räknas per process sedan dämpningen blev en andel: två
                    // spelare på olika volym dämpas till olika tal ur samma faktor.
                    // Ett gemensamt tal här hade försvarat fel nivå på alla utom en.
                    if (!_duckTarget.TryGetValue(source.ProcessId, out var target)) continue;

                    var now = GetVolume(source.ProcessId);
                    if (now is null) continue;                        // källan försvann
                    if (now.Value <= target + VolumeEpsilon) continue; // dämpningen sitter

                    if (Math.Abs(now.Value - before) > VolumeEpsilon)
                    {
                        // Handen på reglaget. Vi slutar försvara nivån — den är hens nu —
                        // men bokföringen står kvar, ombaserad: förhållandet mellan dämpat
                        // och odämpat är detsamma, grunden flyttar med. Fram till
                        // 2026-08-14 släpptes källan i stället, och då fanns ingen dämpning
                        // kvar resten av turen och ingen väg tillbaka till en grund.
                        if (target <= 0)
                        {
                            // Dämpat till tystnad: ingen andel att bevara, ingenting att
                            // räkna baklänges från. Då gäller det gamla — källan är inte vår.
                            _volumeBeforeDuck.TryRemove(source.ProcessId, out _);
                            _duckTarget.TryRemove(source.ProcessId, out _);
                            Log($"{source.ProcessName}: volymen står på {now.Value:P0} — någon annans hand, vi släpper den");
                            continue;
                        }

                        var rebased = Rebase(source.ProcessId, before, target, now.Value);
                        Log($"{source.ProcessName}: volymen står på {now.Value:P0} — någon annans hand, grunden flyttas till {rebased:P0}");
                        continue;
                    }

                    var attempt = attempts.GetValueOrDefault(source.ProcessId) + 1;
                    attempts[source.ProcessId] = attempt;

                    if (attempt > MaxReasserts)
                    {
                        // Vi äger den inte längre: den ligger på sin gamla volym och
                        // stannar där. Bokföringen bort, annars skulle en senare
                        // `restore` fada den mot ett värde den redan står på.
                        _volumeBeforeDuck.TryRemove(source.ProcessId, out _);
                        _duckTarget.TryRemove(source.ProcessId, out _);
                        Log($"{source.ProcessName}: dämpningen biter inte efter {MaxReasserts} försök");
                        lost.Add(source);
                        continue;
                    }

                    SetVolume(source.ProcessId, target);
                    Log($"{source.ProcessName}: skrev tillbaka sin volym (försök {attempt}/{MaxReasserts})");
                    still.Add(source);
                }
                fighting = still;
            }
            finally
            {
                gate?.Release();
            }
        }

        return lost;
    }

    /// <summary>Tar tillbaka allt vi dämpat. Returnerar hur många källor det gällde.</summary>
    public async Task<int> RestoreAllAsync(int fadeMs, CancellationToken ct = default)
    {
        var pids = _volumeBeforeDuck.Keys.ToList();
        await Task.WhenAll(pids.Select(pid => RestoreAsync(pid, fadeMs, ct))).ConfigureAwait(false);
        return pids.Count;
    }

    /// <summary>
    /// Testharness: håller en process på en given volym genom att skriva om värdet i en
    /// tät loop. Härmar en spelare som återställer sin egen volym så fort någon annan
    /// rör den — beteendet hela fallbacken finns för.
    ///
    /// Ingen spelare på utvecklingsmaskinen gör det spontant, och en fallback som aldrig
    /// utlösts är en fallback man inte vet något om. Det här är enda sättet att se den
    /// hela vägen igenom utan att vänta på att rätt spelare ska dyka upp.
    ///
    /// Sessionerna slås upp en gång och behålls. Uppslaget kostar en COM-uppräkning, och
    /// en loop som gjorde om den för varje skrivning hade varit långsammare än det den
    /// ska härma — då hinner dämpningen se sitt eget värde ligga kvar och testet bevisar
    /// ingenting.
    /// </summary>
    public async Task<int> HoldVolumeAsync(uint processId, float volume, int seconds,
        CancellationToken ct = default)
    {
        var sessions = SessionsFor(processId).ToList();
        if (sessions.Count == 0) return 0;

        var until = Environment.TickCount64 + seconds * 1000L;
        var writes = 0;

        while (Environment.TickCount64 < until && !ct.IsCancellationRequested)
        {
            foreach (var session in sessions)
            {
                try
                {
                    if (Math.Abs(session.SimpleAudioVolume.Volume - volume) > 0.005f)
                    {
                        session.SimpleAudioVolume.Volume = volume;
                        writes++;
                    }
                }
                catch { /* sessionen försvann under tiden */ }
            }

            try { await Task.Delay(50, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        return writes;
    }

    public float? GetVolume(uint processId)
    {
        foreach (var session in SessionsFor(processId))
        {
            try { return session.SimpleAudioVolume.Volume; }
            catch { /* sessionen försvann mellan uppslag och läsning */ }
        }
        return null;
    }

    public void SetVolume(uint processId, float volume)
    {
        volume = Math.Clamp(volume, 0f, 1f);
        foreach (var session in SessionsFor(processId))
        {
            try { session.SimpleAudioVolume.Volume = volume; }
            catch (Exception ex) { Log($"kunde inte sätta volym för pid {processId}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// En process kan ha sessioner på flera utenheter samtidigt. Vi styr alla, annars
    /// blir resultatet beroende av vilken enhet som råkar listas först.
    /// </summary>
    private IEnumerable<AudioSessionControl> SessionsFor(uint processId)
    {
        MMDeviceCollection devices;
        try { devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active); }
        catch { yield break; }

        foreach (var device in devices)
        {
            SessionCollection sessions;
            try
            {
                device.AudioSessionManager.RefreshSessions();
                sessions = device.AudioSessionManager.Sessions;
            }
            catch { continue; }

            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionControl session;
                uint pid;
                try
                {
                    session = sessions[i];
                    pid = session.GetProcessID;
                }
                catch { continue; }

                if (pid == processId) yield return session;
            }
        }
    }

    // Cachades en gång på misstanken att uppslaget dominerade kostnaden för ett pass.
    // Mätningen sa noll: 14,6 s mot 14,7 s. Kostnaden ligger i COM-uppräkningen, inte
    // här, så cachen togs bort igen.
    private static string? ProcessName(uint pid)
    {
        if (pid == 0) return null;
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch { return null; }
    }

    /// <summary>
    /// Sessionens identifierare ser ut ungefär så här:
    ///   {0.0.0.00000000}.{guid}|\Device\HarddiskVolume3\...\Spotify.exe%b{guid}
    /// Vi plockar ut filnamnet utan ändelse. Det är det enda vi får när
    /// processuppslaget nekas, vilket händer för Store-appar.
    /// </summary>
    private static string? NameFromIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier)) return null;

        var end = identifier.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (end < 0) return null;

        var start = identifier.LastIndexOf('\\', end);
        if (start < 0) start = -1;

        var name = identifier[(start + 1)..end];
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string Safe(Func<string> f)
    {
        try { return f(); } catch { return "?"; }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[flow/audio] {message}");

    public void Dispose() => _enumerator.Dispose();
}
