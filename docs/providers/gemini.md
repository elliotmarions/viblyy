# Provider: Gemini (gemini.google.com)

Verifierat 2026-08-04 med `tools/inspect-ai-provider.js`, inloggat konto, **svenskt
gränssnitt**, 4 meddelanden (kort, långt, långt, resonemang).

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

## Avbrott — OMÄTT

Posten saknar `abort`. Inget stopp trycktes under sessionen; tidslinjen innehåller
inget `stopbutton:click`.

Följden är begränsad men verklig: ett användaravbrott får det vanliga andrummet på
1200 ms i stället för tystnad direkt. Strömmen stänger ändå, så detektionen håller —
bara skärpan saknas.

**Så här mäts det**, och det är det enda som återstår för den här providern:

1. Öppna `gemini.google.com` inloggad, devtools → Console, `allow pasting` om Chrome frågar
2. Klistra in hela `tools/inspect-ai-provider.js`
3. Skicka `skriv 500 ord om Östersjöns historia` och **tryck stopp efter ett par sekunder**
4. Upprepa en gång till, så det finns två mätpunkter
5. `copy(FLOW.report())` — kör den *före* `FLOW.stop()`, eller använd `copy(FLOW_REPORT)` efteråt

Leta i tidslinjen efter en request som fyrar strax efter `stopbutton:click`. Finns
en sådan blir den `abort`-mönstret. Gör det inte — alltså om Gemini bara stänger XHR:en
klientsidan — är det också ett svar: då finns inget avbrottskommando att lyssna på, och
den här sektionen ska säga det i stället för att stå kvar som en öppen punkt.

## Registerpost

```json
{
  "id": "gemini",
  "label": "Gemini",
  "match": ["*://gemini.google.com/*"],
  "network": ["*://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": { "input": "div.ql-editor" },
  "heuristic": { "enabled": false }
}
```

Publicerad i registret som **version 8**, 2026-08-04.

Mönstret är prövat mot registrets egen `matchesPatterns` med de exakta URL:erna ur
rapporten: strömmen träffar (även med `hl=en-US`), allt brus faller utanför, och en
Gemini-flik landar på rätt provider.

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
