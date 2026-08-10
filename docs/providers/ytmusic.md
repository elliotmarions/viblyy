# Provider: YouTube Music (music.youtube.com)

Verifierat 2026-08-03, samma dag som [`youtube.md`](youtube.md) och med samma metod.
Mätdatan har fram till nu bara funnits i registrets `verified`-block.

Registerpost:

```json
{
  "id": "ytmusic",
  "label": "YouTube Music",
  "match": ["*://music.youtube.com/*"],
  "strategy": "generic",
  "reassertWhileDucked": true
}
```

## Samma familj, samma signatur

Samma spelarfamilj som YouTube — `#movie_player` finns här också — och samma
grundbeteende: **skriver tillbaka sitt eget sparade värde i ett enda hopp**, inte det
värde som gällde före dämpningen. Därav samma flagga, och hela resonemanget bakom den
står i [`youtube.md`](youtube.md).

Skillnaden är *när* det sker.

## Mätningen: åtta försök, tre utfall

Mätt isolerat med Flow utanför bilden — volymen sattes till 0.15 direkt på elementet,
och sedan observerades vem som rörde den.

| Utfall | Antal | |
|---|---|---|
| Skrev tillbaka | 3 | alltid till **1.0**, spelarens sparade värde, aldrig till värdet före ändringen |
| Ingen åtgärd alls | 3 | inom 35–40 s |
| Förkastade | 2 | spårbyte under mätningen |

Fördröjningen för de tre som skrev:

```
21002 ms   25801 ms   26832 ms
```

Långsammare och tätare samlade än YouTubes 1416–14161 ms — men det viktiga är inte
talen, det är att tre av sex giltiga försök inte gav något alls.

### De två förkastade är en egen lärdom

YouTube Music **byter media-element vid spårbyte**, och volymen börjar då om på 1.0.
Det ser ut som en återskrivning och är det inte. Räknas det som en får man en
signatur som inte finns.

Att skilja dem åt kräver att man vet vilket element man tittar på — vilket är precis
vad `media-tap`s register gör, och vilket en mätning för hand måste göra medvetet.

## Varför intermittent är skäl att flagga, inte att avvakta

Hälften av försöken gav ingen åtgärd. Frestelsen är att kalla det "fungerar oftast" och
vänta på mer data.

Motargumentet står i registret och är värt att upprepa: **en dämpning som släpper
ibland är svårare att förstå än en som alltid gör det.** Ett fel som går att återskapa
blir rapporterat och fixat. Ett som slår var tredje gång blir "Flow är buggigt".

Samma resonemang gäller Copilots flimrande stopp-knapp — se
[`copilot.md`](copilot.md), där utmaningen som orsakar flimret bara inträffade i en av
två körningar.

## Vad som inte mättes

**Vad som avgör om spelaren skriver tillbaka eller inte.** Tre av sex gjorde det, tre
gjorde det inte, och det finns ingen observation om vad som skilde dem åt. Cykeltiden
är alltså inte känd här heller — vilket är samma skäl som på YouTube att flaggan är en
boolean och inte en siffra.

**Hålet i fallback-kedjan gäller även här.** En flaggad tjänst når aldrig pausen,
eftersom `s.reasserts` bara räknas upp av återskrivningar snabbare än
`RAPID_REASSERT_MS` (1000 ms) och de uppmätta ligger på 21 sekunder och uppåt. Rätt så
länge dämpningen fungerar, vilket den gör — men det är ingen väg vidare om den slutar.
