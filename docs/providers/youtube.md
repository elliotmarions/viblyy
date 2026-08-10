# Provider: YouTube (www.youtube.com)

Verifierat 2026-08-03. Mätdatan har fram till nu bara funnits i registrets
`verified`-block och i kommentarerna i `media-tap.js`.

Registerpost:

```json
{
  "id": "youtube",
  "label": "YouTube",
  "match": ["*://www.youtube.com/*"],
  "strategy": "generic",
  "reassertWhileDucked": true
}
```

## Fyndet: spelaren skriver tillbaka sitt EGET värde

Det generiska lagret räknar med två signaturer när någon rör volymen under en
dämpning. Den ena är en spelare som lägger tillbaka exakt det värde vi sparade undan
— den känns igen på värdet. YouTube gör något annat:

| | |
|---|---|
| Volym före dämpning | 0.96 |
| Vi dämpade till | 0.15 |
| YouTube skrev | **0.32** |

Varken vårt dämpade värde eller det vi dämpade från, utan spelarens eget minne. Den
matchar därför ingen känd signatur, läses som att användaren höjde volymen, och
**dämpningen släpps tyst**.

En isolerad mätning gjorde det värre innan det blev bättre: där skrevs 0.95 efter en
ändring från 0.95, vilket först fick de två signaturerna att se identiska ut. Det är
skälet att den skarpa körningen med 0.96 → 0.15 → 0.32 är den som gäller.

## Varför det blev en flagga och inte en siffra

Fördröjningen till återskrivningen:

```
1416 ms   5812 ms   7254 ms   14161 ms
```

Spridningen är hela poängen. Ett tidsfönster provades först och räckte inte: satt till
12000 ms släppte dämpningen ändå, eftersom återskrivningen den gången kom efter
14161 ms.

Mönstret ser ut att bero på **var i en periodisk avstämning på ~15 s vår ändring
landar**, inte på en debounce. Och en cykeltid som inte är uppmätt ska inte gissas
till ett tal i registret. Därför `reassertWhileDucked: true` och ingen siffra.

`PLAYER_FIGHT_WINDOW_MS` (1500 ms) gäller alltså bara den värdebaserade signaturen.
Den håller inte för den här sortens spelare, och det står utskrivet i koden.

## Vad som skyddar användaren i stället: tempot

Flaggan säger åt tappen att räkna **varje** höjning under en pågående dämpning som
spelaren, oavsett värde. Skyddet ligger då helt på hur tätt ändringarna kommer:

```js
const RAPID_REASSERT_MS = 1000;   // media-tap.js
```

Tröskeln måste ligga **under** den snabbaste uppmätta återskrivningen — 1416 ms — annars
räknas spelarens rättelser som krig och taket löser ut ändå. Ett finger på reglaget ger
events tiotals millisekunder isär och slår i taket direkt; spelarens rättelse kommer
ensam.

### Klättrings-grenen, och vad som händer utan den

Tempot räcker inte ensamt. En dragrörelse *är* tät. Skillnaden görs på om värdet
klättrar mellan två höjningar:

- **Klättrar det** — hand på reglaget. Handen vinner, ingen uppgivning.
- **Samma tal om och om igen** — spelarens eget minne.

Utan den grenen hamnar användarens egen höjning i uppgivningsvägen, och eftersom
uppgivning betyder att fliken **pausas** blir följden att man drar upp volymen och får
tystnad. Mätt 2026-08-03 innan grenen fanns: **tio steg på 30 ms räckte för att pausa
musiken.**

## Hålet i fallback-kedjan

En flaggad tjänst rättar spelaren i stället för att ge upp — och når därför aldrig
pausen.

`s.reasserts` räknas bara upp när återskrivningen kommer snabbare än
`RAPID_REASSERT_MS`. YouTubes kommer efter 1416 ms och uppåt, alltså långsammare.
Räknaren står därmed still, `MAX_REASSERTS` (3) nås aldrig, och `ducking-unsupported`
utlöses aldrig.

Det är rätt för YouTube, där dämpningen faktiskt fungerar. Men det betyder att kedjan
har ett hål: **en flaggad tjänst som ändå inte går att dämpa har ingen väg vidare.**
Se [`../architecture.md`](../architecture.md) om värdeagnostisk igenkänning.

## Detaljer som hör till samma sida

`media-tap` håller elementen i `WeakRef` och inte som direkta referenser, just för att
sidor som YouTube skapar och släpper element vid varje navigering. Ett `Set` med starka
referenser hade hindrat dem från att städas så länge fliken lever.

När vi väl gett upp om en spelare fortsätter den skriva. Den grenen är
värdeagnostisk av samma skäl som spärren ovan: en spelare som lägger tillbaka sitt eget
värde träffar aldrig `volumeBeforeDuck`. Utan den bokförs en envis spelare som en
människa vid reglaget — mätt 2026-08-03 till tio gånger på 600 ms, ett meddelande var
60:e ms som väcker service workern för något den ändå inte hanterar.

## Systertjänsten

`music.youtube.com` är samma spelarfamilj och samma signatur, men skriver tillbaka
intermittent i stället för på en jämn cykel. Se [`ytmusic.md`](ytmusic.md).
