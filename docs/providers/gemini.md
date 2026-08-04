# Provider: Gemini (gemini.google.com)

Verifierat 2026-08-04 med `tools/inspect-ai-provider.js`, inloggat konto, **svenskt
gränssnitt**. Två sessioner: först 4 meddelanden (kort, långt, långt, resonemang), sedan
en avbrottssession — se [Avbrott](#avbrott).

Att gränssnittet var svenskt är inte en detalj — det är det som avslöjade att Gemini
saknar språkoberoende DOM-handtag. Se [DOM](#sekundärsignal--dom).

Konversations-ID nedan är utbytt mot `{convId}`.

## Primärsignal — nätverk

```
POST https://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate
```

Match-mönster:

```
network: *://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate*
```

**Ingen `networkExclude` behövs**, till skillnad från både Claude och ChatGPT. Bruset
ligger visserligen under samma prefix `/_/BardChatUi/data/`, men på `batchexecute` —
och den fullständiga RPC-sökvägen till `StreamGenerate` skiljer dem åt utan hjälp.

Requests i samma fönster som INTE är completions:

| Request | Metod | Varför den inte är en completion |
|---|---|---|
| `/_/BardChatUi/data/batchexecute?rpcids=ESY5D` | POST | fyrar under och efter strömmen |
| `/_/BardChatUi/data/batchexecute?rpcids=VxUbXb` | POST | flera gånger per tur |
| `/_/BardChatUi/data/batchexecute?rpcids=aPya6c` | POST | flera gånger per tur |
| `/_/BardChatUi/data/batchexecute?rpcids=NkpXw` | POST | **inte brus** — det är avbrottet, se [Avbrott](#avbrott) |
| `gemini.gstatic.com/_/boq-bard-web/_/r/*.json` | GET | annan värd, bundle |
| `play.google.com/log` | POST | telemetri, ~40 anrop per session |
| `region1.google-analytics.com/g/collect` | POST | telemetri |

**Mönstret får inte pinna `hl=`.** URL:en bär gränssnittsspråket som query-parameter —
`hl=sv` i mätningen — och en post som låser den fungerar bara för ett språk.

Strömmen går över **XHR**, inte `fetch`. Det spelar ingen roll för `chrome.webRequest`,
men det betyder att inspektionsverktyget inte gör gap-analys på den; se
[Otestat](#otestat).

## Mätvärden

| Meddelande | Enter→request | Ström stängd efter send | Chunks | Nätverket före DOM |
|---|---|---|---|---|
| kort | 30 ms | 3474 ms | 5 | 532 ms |
| långt | 22 ms | 7941 ms | 42 | 778 ms |
| långt | 18 ms | 8793 ms | 37 | 231 ms |
| resonemang | 15 ms | 3572 ms | 8 | 797 ms |

1. **Nätverket leder DOM med 231–797 ms** — samma ordning som Claude, tvärtemot
   ChatGPT där DOM är snabbare. Nätverket är primärsignal här av båda skälen: det är
   både sanningen om när strömmen stängde och det snabbare av de två.

2. **Enter→request är 15–30 ms**, alltså ännu stabilare än ChatGPTs 5–25 ms och långt
   från Claudes spann upp till 4081 ms. Ångerknappen i `noteUserSent` behövs i
   praktiken aldrig, men `confirmWithinMs: 10000` står kvar som skydd.

3. **Stopp-knappen dök upp efter 2500 ms i första turen och 290–299 ms i de tre
   följande.** Samma mönster som Claude Code, där första mätningen togs innan sidan
   var varm. Den är oanvänd här, men värdet är noterat om någon senare överväger
   `completion: "dom"`.

## Sekundärsignal — DOM

```
input: div.ql-editor
```

**Ingen `stopButton`, och det är avsikten.**

Gemini märker stopp-knappen enbart med ett lokaliserat `aria-label` — `"Stoppa svar"`
i mätningen. Det finns inget `data-testid`. Och klasserna går inte att använda, för de
är **identiska** med skicka-knappens:

```
stopp:  mdc-icon-button mat-mdc-icon-button mat-mdc-button-base mat-badge mat-unthemed …
skicka: mdc-icon-button mat-mdc-icon-button mat-mdc-button-base mat-badge mat-unthemed …
```

Det finns alltså ingen språkoberoende selektor att skriva. Fältet läses ändå bara när
`completion === "dom"` ([`ai-sensor.js`](../../extension/src/content/ai-sensor.js)),
och Gemini har nätverkssignal — så att skriva in den svenska strängen vore dött värde
*och* en fälla: den dagen någon växlar `completion` hit skulle detektionen tyst sluta
fungera för alla utom svenska användare.

`input` använder Quills egen klass av samma skäl. Fältets `aria-label` är
`"Ange en prompt för Gemini"`, alltså också lokaliserat. Elementet bär klasserna
`ql-editor ql-blank textarea new-input-ui`, och syskonnoden `div.ql-clipboard` saknar
`ql-editor` — så `.ql-editor` träffar bara det riktiga fältet.

## Avbrott

Gemini **skickar** ett avbrottskommando. Det ligger på `batchexecute` med
`rpcids=NkpXw` — en RPC som förekom exakt en gång i hela fångsten.

```
abort: *://gemini.google.com/_/BardChatUi/data/batchexecute*rpcids=NkpXw*
```

Tidslinjen kring klicket:

| t (ms) | Händelse |
|---|---|
| 9311 | `StreamGenerate` startar |
| 12263 | `stopbutton:click` |
| **12266** | **`batchexecute?rpcids=NkpXw`** — 3 ms efter klicket |
| 12791 | avbrottet svarar 200 |
| 14006 | `StreamGenerate` stänger, 16 chunks |

**Signalen är värd sin egen post.** Strömmen levde 1740 ms efter klicket. Utan `abort`
går Flow till IDLE först när strömmen stängt plus andrummet på 1200 ms — alltså
2940 ms efter att användaren tryckte. Med `abort` hoppas andrummet över helt
([`noteAborted`](../../extension/src/background/ai-detector.js)), och musiken kommer
tillbaka i samma stund som knappen trycks.

Mönstret pinnar inte parameterordningen, så det håller även om `rpcids` flyttas i
query-strängen eller batchas ihop med andra anrop. RPC-id:t är däremot Googles: det kan
ändras med en serverutrullning. Slutar det matcha blir följden bara det gamla andrummet
på 1200 ms — inte trasig detektion.

### Bara en mätpunkt — och varför

Sessionen skulle ge två avbrott. Den gav ett.

Efter det första stoppet **slutade Geminis gränssnitt skicka `StreamGenerate`**. De två
följande sändningarna registrerades som `SEND` (Enter i fältet fångades) men gav noll
requests på 20 sekunder. Stopp-knappen försvann heller aldrig ur DOM:en — det finns
inget enda `stopbutton:disappear` i hela fångsten. Andra stoppklicket träffade alltså en
knapp utan ström bakom sig, och fyrade bara `ESY5D`.

Två följder, och de drar åt olika håll:

1. **`abortRpcId` vilar på n=1** och tål att bekräftas nästa gång någon mäter Gemini.
   Publicerat ändå: RPC-id:t är distinkt, förekom aldrig annars i fångsten, och
   avståndet till klicket är 3 ms.

2. **Det stärker beslutet att inte skriva någon `stopButton`.** En knapp som ligger kvar
   i DOM:en efter att turen tagit slut skulle, med `completion: "dom"`, läsas som att
   Gemini genererar för alltid — och musiken vore dämpad tills fliken stängdes. Skälet
   var tidigare att selektorn är språkberoende; nu finns ett andra, oberoende skäl.

Flow tar ingen skada av det låsta läget: `noteAborted` returnerar utan åtgärd när inga
requests är pågående, så ett avbrott utan ström är en no-op.

Om läget är en Gemini-bugg eller avsiktligt är inte utrett, och det behöver det inte
vara — Flow reagerar på strömmar, inte på att gränssnittet mår bra.

## Registerpost

```json
{
  "id": "gemini",
  "label": "Gemini",
  "match": ["*://gemini.google.com/*"],
  "network": ["*://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate*"],
  "abort": ["*://gemini.google.com/_/BardChatUi/data/batchexecute*rpcids=NkpXw*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": { "input": "div.ql-editor" },
  "heuristic": { "enabled": false }
}
```

Publicerad i registret som **version 9**, 2026-08-04. (Version 8 var samma post utan
`abort`.)

Båda mönstren är prövade av
[`tools/verify-provider-patterns.mjs`](../../tools/verify-provider-patterns.mjs) mot
registrets egen `patternToRegex` — extraherad ur
[`registry.js`](../../extension/src/background/registry.js) i testet, så tolkningen inte
kan glida isär från koden — med de exakta URL:erna ur rapporten:

- strömmen träffar `network`, även med `hl=en-US`
- avbrottet träffar `abort`, även med omkastad parameterordning och i en batch med flera `rpcids`
- allt brus (`ESY5D`, `aPya6c`, `VxUbXb`, bundle, telemetri) faller utanför båda
- `abort` och `network` överlappar inte
- en Gemini-flik landar på rätt provider

## Otestat

**Tysta pauser mitt i svar.** En resonemangsprompt kördes, men Gemini strömmar över
XHR och inspektionsverktyget gör bara gap-analys på `fetch`-strömmar — `xhr:end` bär
varken `maxGapMs`, `longGaps` eller `tail`. Vi vet därför inte om Gemini går tyst i
flera sekunder mitt i ett svar som Claudes extended thinking gör.

Det saknar betydelse så länge `heuristic` är av och nätverkssignalen är strömmens
faktiska stängning. Men heuristiken får aldrig slås på här förrän det är uppmätt, och
att mäta det kräver först att verktyget får gap-analys på XHR.

**Sentinel för MAIN-world-tappen.** Av samma skäl finns ingen `tail` fångad, så posten
har inget `tap.sentinel`. Tappen är avstängd för alla AI-providers i dag.

**`bard.google.com`** ingår inte i mönstret. Den omdirigerar till `gemini.google.com`
i dag, men det är inte verifierat att den alltid gör det.
