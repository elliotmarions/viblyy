# macOS — mätning på hårdvara

Frågan är om macOS får en desktop-tier eller stannar vid webbläsare plus paus.
Desktop-tiern är motsvarigheten till `AudioSessionController.cs`: den finns inte på
macOS, och det här är körningen som avgör om den kan finnas. Tre mätningar, tjugo
minuter, mest musik som ska spela.

Golvet — tillägget ensamt, musik i en flik och AI i en annan — är samma JavaScript som
på Windows och mäts med verifieringarna i `tools/`. Det är inte den här filen. Faller
taket spelar det ingen roll: golvet bär produkten på macOS ändå.

**Kolla `sw_vers` innan du planerar körningen.** Process taps kom i macOS 14.4, och
under den versionen finns ingenting att mäta — proben säger ifrån, men först efter att
du byggt den. Maskinen den här filen skrevs för hade macOS 12 och kunde alltså inte
köra någonting av det nedan. Det är inte en inställning; det är en annan dator.

Bakgrunden — varför konstruktionen ser ut som den gör, och vad svaren betyder — står
i [`architecture.md`](architecture.md#platform). Den här filen är bara körningen.

---

## Innan du börjar

Du behöver Xcode Command Line Tools (`xcode-select --install`) och macOS 14.4 eller
senare. Proben skriver ut versionen och säger till om den är för gammal.

```sh
swiftc -O tools/macos-probe/live.swift \
  -o vibly-audio-live \
  -framework CoreAudio \
  -framework AVFoundation
```

`vibly-audio-live` hamnar i katalogen du står i och är ignorerad av git bara om du
bygger den i `dist/`. Bygg den var du vill och radera den efteråt — den ska inte
committas.

`main.swift` i samma katalog är den andra proben: den stannar vid att skapa tappen och
svarar på om konstruktionen alls går att bygga. `live.swift` börjar där den slutar och
läser vad som faktiskt kommer ut.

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
./vibly-audio-live list
./vibly-audio-live flow --bundle com.spotify.client --seconds 12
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
  från — Terminal, iTerm, Xcode — inte `vibly-audio-live`. En signerad app kommer att
  fråga i eget namn, och det är ett annat intryck för användaren.
- Kom ingen dialog: titta i Systeminställningar → Integritetsskydd och säkerhet →
  Mikrofon. Ligger terminalen redan där är frågan besvarad sedan tidigare, och du har
  inte sett det första mötet.

Kör med `--ask-tcc` om du vill framkalla frågan i stället för att vänta på den.

### 2. Ger DRM-skyddat ljud tystnad?

Samma kommando, annan process. Spela något i Apple Music-appen:

```sh
./vibly-audio-live flow --bundle com.apple.Music --seconds 12
```

Skillnaden mot körning 1 **är** svaret. Ljud i Spotify men tystnad i Apple Music
betyder att DRM-skyddat ljud inte kommer ut ur tappen, och då går den tjänsten inte
att dämpa den här vägen — fallbacken blir paus, och den får bära mer på macOS än på
Windows.

Ljud i båda betyder att frågan är stängd åt det glada hållet. Skriv in vilket det
blev, inte bara att det mättes.

### 3. Glider rampen eller hackar den?

Först nu tystas något. `ramp` sätter tappen i `.mutedWhenTapped`, vilket betyder att
målets ljud går **bara** genom Viblyy så länge kommandot kör — och att ett hängt program
ger tystnad, inte låg volym. Proben river riggen från tre håll (Ctrl-C, vakthund,
atexit), men kör den inte medan du sitter i ett möte.

Spela musik i Spotify och kör:

```sh
./vibly-audio-live ramp --bundle com.spotify.client --seconds 12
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
kvar någon enhet vid namn "Vibly live" i Ljud-inställningarna — enheten skapas privat
och ska inte synas där ens under körningen, så en synlig enhet efteråt är i sig ett
fynd värt att skriva ner.

**Svaren hör hemma i [`architecture.md`](architecture.md#platform), inte i en
överlämning.** Överlämningen skrivs över vid nästa session; det här är mätdata som
ska överleva. Skriv in utfallet i samma form som tabellen från 2026-08-04: vad som
mättes, på vilken maskin, och vad det inte svarar på.

Kom inget svar — musiken spelade inte, processen gick inte att hitta, dialogen dök
aldrig upp — skriv in **det** också. Att veta att en mätning misslyckades och varför
är billigare för nästa session än att hitta samma vägg igen.
