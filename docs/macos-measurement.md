# macOS — vad som ska köras på en Mac

Två olika saker, och de blandas lätt ihop.

**Golvet** är tillägget ensamt: musik i en flik, AI i en annan. Det är samma
JavaScript som på Windows och behöver inget bygge — men det är aldrig kört på macOS,
och det är det som faktiskt är säljbart där idag. Tio minuter.

**Taket** är desktop-tiern, motsvarigheten till `AudioSessionController.cs`. Den
finns inte, och frågan är om den kan finnas. Tre mätningar, och de kräver riktig
ljudutgång och en inloggad användare. Tjugo minuter, mest musik som ska spela.

Kör golvet först. Det är snabbare, det kan inte tysta något, och faller det spelar
taket ingen roll.

**Kolla `sw_vers` innan du planerar taket.** Process taps kom i macOS 14.4, och under
den versionen finns ingenting att mäta — proben säger ifrån, men först efter att du
byggt den. Maskinen den här filen skrevs för hade macOS 12 och kunde alltså bara köra
golvet. Det är inte en inställning; det är en annan dator.

Är macOS för gammal för att installera senaste Chrome betyder det inte att golvet är
stängt. Manifestet kräver Chrome 116, och äldre versioner går att hämta från
[Chrome for Testing](https://googlechromelabs.github.io/chrome-for-testing/) — ingen
installer, packa upp och kör.

Bakgrunden — varför konstruktionen ser ut som den gör, och vad svaren betyder — står
i [`architecture.md`](architecture.md#plattform). Den här filen är bara körningen.

---

# Golvet — tillägget i Chrome på macOS

`architecture.md` säger att det här redan fungerar. Det är ett rimligt antagande, inte
en mätning: tillägget har aldrig laddats i Chrome på macOS.

Det mesta går att köra i stället för att klickas. Bara sista steget kräver öron.

## Automatiskt — ett kommando

Verifieringen kräver en **Chrome for Testing**, och det gäller på alla plattformar.
Vanliga Chrome duger inte: `--load-extension` togs bort ur branded Chrome i version
137, så flaggan ignoreras tyst — webbläsaren startar, `chrome://extensions` är tom,
och verktyget säger `service workern startade inte`. Det ser ut som ett trasigt
tillägg och är en webbläsare som vägrar. Mätt på Chrome 151 den 2026-08-09.

På macOS 12 löser samma nedladdning dessutom att senaste Chrome inte installeras
där. Hämta från [googlechromelabs.github.io/chrome-for-testing](https://googlechromelabs.github.io/chrome-for-testing/)
— välj `mac-arm64` eller `mac-x64` efter vad `uname -m` säger, packa upp den utanför
repot, och peka verifieringen dit:

```sh
npm ci && npx playwright install chromium

FLOW_CHROME="$PWD/chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing" \
  npm run verify:extension
```

Samma verktyg som CI kör, men mot den webbläsare användarna faktiskt har. Det prövar
att tillägget laddar, att ID:t blir `fkfinomohnahlbcnpfaehlhpmelkhdgo`, att
desktop-raden säger rätt sak på macOS, att **genvägen faktiskt tilldelas** — krockar
Option+Shift+F med något i macOS vägrar Chrome tyst och `shortcut` blir tom — och att
musiken sjunker till `duckVolume` och kommer tillbaka.

Utan `FLOW_CHROME` körs Playwrights egen Chromium, vilket är samma sak som CI gör och
alltså inte säger något nytt om macOS. Den byggen kräver dessutom MSVC-runtimen på
Windows — saknas den startar den inte alls, och Windows svarar "sida vid sida-
konfiguration är felaktig" i stället för något som pekar på en webbläsare.

**Safari går inte alls.** Ett MV3-tillägg måste konverteras med Xcodes
`safari-web-extension-converter` och signeras. Eget projekt, utanför den här körningen.

## För hand — det verktyget inte kan

Två saker återstår, och båda kräver en människa.

1. **Att det låter rätt.** Verktyget läser volymen före och efter. Att rampen glider i
   stället för att klicka hör bara du. Ladda `extension/` okompakterat i vanliga
   Chrome (`chrome://extensions` → utvecklarläge) — den vägen in är opåverkad av det
   som står ovan, det är bara kommandoradsflaggan som är borta. Spela musik i Spotify
   Web och tryck Option+Shift+F fram och tillbaka.

2. **Att det händer vid rätt tillfälle.** Verktyget ger duck-kommandot för hand — det
   finns ingen AI-detektion inblandad. Öppna `claude.ai` i en flik med musiken igång
   och skicka ett meddelande. **Musiken ska sjunka när svaret är färdigskrivet**, inte
   när du skickar. Skicka nästa — den ska komma tillbaka.

   Det här är den enda kvarvarande delen av kärnan som bara är mätt på Windows.

Skriv in utfallet i [`architecture.md`](architecture.md#plattform) — raden som säger
att golvet "behöver verifieras" ska ersättas med vad du såg. Blev det fel är det en
viktigare nyhet än allt nedan.

---

# Taket — mätning på hårdvara

Syftet är att avgöra om macOS får en desktop-tier eller stannar vid webbläsare plus
paus. Tre frågor är öppna, och ingen av dem går att svara på utan en Mac med riktig
ljudutgång och en inloggad användare.

## Innan du börjar

Du behöver Xcode Command Line Tools (`xcode-select --install`) och macOS 14.4 eller
senare. Proben skriver ut versionen och säger till om den är för gammal.

```sh
swiftc -O tools/macos-probe/live.swift \
  -o flow-audio-live \
  -framework CoreAudio \
  -framework AVFoundation
```

`flow-audio-live` hamnar i katalogen du står i och är ignorerad av git bara om du
bygger den i `dist/`. Bygg den var du vill och radera den efteråt — den ska inte
committas.

## Om något hänger

Proben har en absolut tidsgräns som räknas från innan tappen skapas. Löser den ut
skriver den ut det, river riggen och avslutar — och blockerar även rivningen dör
processen efter tre sekunder till, varpå `coreaudiod` städar tappen. Ljudet ska alltså
komma tillbaka av sig självt. Behöver du ändå avbryta: Ctrl-C.

**Sista raden i utskriften är då diagnosen.** Stannar den på `startar enheten…` är det
`AudioDeviceStart` som inte returnerar — det gör den aldrig mot en virtuell utgång
(mätt i CI 2026-08-09), och skulle den göra det mot din riktiga utgång är *det* ett
fynd som hör hemma i arkitekturen.

## Ordningen är inte godtycklig

Fråga 1 kan sänka hela tiern. Fråga 3 tystar ljud. Kör dem i den här ordningen och
sluta om 1 faller — resten är då meningslöst att mäta.

### 1. Flödar ljud genom tappen?

Starta musik i Spotify-appen (**inte** webbspelaren — det är desktop-tiern som mäts).
Låt den spela medan du kör:

```sh
./flow-audio-live list
./flow-audio-live flow --bundle com.spotify.client --seconds 12
```

`list` först, alltid. Spotify och Chrome äger ofta ljudet i en hjälpprocess, och
bundle-ID:t på raden som står som **spelar** är det som ska in i `--bundle`. Står
raden utan bundle-ID — det gällde 2 av 12 processer när `main.swift` kördes — använd
`--pid` i stället.

**Det här är mätningen som avgör allt annat.** En tap som nekats behörighet skapas
utan fel och levererar nollor; det finns ingen felkod att läsa, bara tystnaden.
Proben skriver ut andelen icke-tysta frames och toppnivån, och tolkar dem åt dig.

Notera samtidigt, för hand:

- **Kom det en systemdialog?** Vad stod det i den, exakt? Det är den texten produkten
  måste kunna förklara *innan* den visas, och den frågan finns inte i någon utskrift.
- **Vad heter appen i dialogen?** TCC tillskriver behörigheten programmet du startade
  från — Terminal, iTerm, Xcode — inte `flow-audio-live`. En signerad app kommer att
  fråga i eget namn, och det är ett annat intryck för användaren.
- Kom ingen dialog: titta i Systeminställningar → Integritetsskydd och säkerhet →
  Mikrofon. Ligger terminalen redan där är frågan besvarad sedan tidigare, och du har
  inte sett det första mötet.

Kör med `--ask-tcc` om du vill framkalla frågan i stället för att vänta på den.

### 2. Ger DRM-skyddat ljud tystnad?

Samma kommando, annan process. Spela något i Apple Music-appen:

```sh
./flow-audio-live flow --bundle com.apple.Music --seconds 12
```

Skillnaden mot körning 1 **är** svaret. Ljud i Spotify men tystnad i Apple Music
betyder att DRM-skyddat ljud inte kommer ut ur tappen, och då går den tjänsten inte
att dämpa den här vägen — fallbacken blir paus, och den får bära mer på macOS än på
Windows.

Ljud i båda betyder att frågan är stängd åt det glada hållet. Skriv in vilket det
blev, inte bara att det mättes.

### 3. Glider rampen eller hackar den?

Först nu tystas något. `ramp` sätter tappen i `.mutedWhenTapped`, vilket betyder att
målets ljud går **bara** genom Flow så länge kommandot kör — och att ett hängt program
ger tystnad, inte låg volym. Proben river riggen från tre håll (Ctrl-C, vakthund,
atexit), men kör den inte medan du sitter i ett möte.

Spela musik i Spotify och kör:

```sh
./flow-audio-live ramp --bundle com.spotify.client --seconds 12
```

Musiken ska sjunka mjukt till en fjärdedel, ligga kvar, och komma tillbaka. Tre gånger
under tolv sekunder.

**Lyssna, och skriv ner vad du hörde.** Proben mäter callbackavstånd och gain-hopp och
säger GLIDER eller HACKAR, men den mäter sin egen bokföring. Ett klick vid övergången,
ett kort hål, ett brus som inte fanns före — det finns bara i ditt öra. Utfallet är
båda: talen *och* omdömet.

Standardvärdena går att ändra: `--gain 0.25` är hur långt ner, `--ramp-ms 400` hur
brant. Hackar det vid 400 ms, pröva 800 — svaret "det glider vid 800 men inte vid 400"
är ett användbart svar och inte ett misslyckande.

## Efteråt

Radera binären. Kontrollera att ljudet är tillbaka som vanligt och att det inte ligger
kvar någon enhet vid namn "Flow live" i Ljud-inställningarna — enheten skapas privat
och ska inte synas där ens under körningen, så en synlig enhet efteråt är i sig ett
fynd värt att skriva ner.

**Svaren hör hemma i [`architecture.md`](architecture.md#plattform), inte i en
överlämning.** Överlämningen skrivs över vid nästa session; det här är mätdata som
ska överleva. Skriv in utfallet i samma form som tabellen från 2026-08-04: vad som
mättes, på vilken maskin, och vad det inte svarar på.

Kom inget svar — musiken spelade inte, processen gick inte att hitta, dialogen dök
aldrig upp — skriv in **det** också. Att veta att en mätning misslyckades och varför
är billigare för nästa session än att hitta samma vägg igen.
