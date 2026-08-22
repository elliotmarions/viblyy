# Provider: Claude Code (claude.ai/code)

Verifierat 2026-07-31, kompletterat 2026-08-03. Chrome 150.

Den här filen bär sajtfakta. **Mekanismen bakom posten står i
[`../architecture.md`](../architecture.md#when-tier-1-doesnt-exist-at-all)** och hör hemma
där, för den handlar om SignalStack och inte om claude.ai: varför tier 2 finns när
`webRequest` inte ser transporten, varför `confirmWithinMs: 0` följer av det, och
varför idempotensen sitter på turen i stället för på klockan. Copilot ärvde hela den
formen 2026-08-09 utan att vara samma sajt.

## Ordningen i registret är inte kosmetisk

```json
"match": ["*://claude.ai/code", "*://claude.ai/code?*", "*://claude.ai/code/*"]
```

Posten ligger **före** `claude` med flit. `providerForTabUrl` tar första träffen, och
claudes `*://claude.ai/*` matchar även `/code/`. Kastas ordningen om blir Claude Code
tyst behandlad som vanliga Claude — med en nätverkssignal som inte finns för den.

Alla tre mönstren behövs:

| Mönster | Varför |
|---|---|
| `/code` | ingången utan session, där man landar innan man väljer en |
| `/code?*` | samma ingång med query |
| `/code/*` | en vald session — och den matchar **inte** `/code` |

## Transporten

```
wss://claude.ai/v1/sessions/ws/…/subscribe
```

Hela svaret går över WebSocket. `chrome.webRequest` ser den inte, så det finns ingen
completion-endpoint att lyssna på och ingen `network`-rad i posten. Claude Code var
den **första** providern i det läget; Copilot blev den andra.

Följdriktigt saknas också `abort`: det finns ingen request att matcha.

## Selektorer — och deras svaghet

```
stopButton: button[aria-label="Stop"]
input:      div[aria-label="Prompt"]
```

**Båda** är `aria-label`, alltså engelska strängar. Det är sämre ställt än hos vanliga
Claude, som åtminstone har `data-testid` på inmatningsfältet — se
[`claude.md`](claude.md). Byter Claude Code UI-språk slutar båda matcha samtidigt, och
eftersom stopp-knappen *är* completion-signalen här slutar detektionen fungera helt,
inte bara tappa skärpa.

Att det går att laga med en registeruppdatering utan ominstallation är hela skälet att
sajtspecifik kunskap bor i registret.

## Mätvärden

| | ms |
|---|---|
| Stopp-knappen syns efter send | 3639, 261, 262 |
| Stopp-knappen borta efter send | 14986, 28741 |
| Knappen borta efter avbrottsklick | 208 |

**Det första värdet är inte representativt.** 3639 ms mättes medan miljön startade —
provisionering och clone. De två följande, 261 och 262 ms, är vad en varm session ger.
Samma uppvärmningsmönster syns hos Gemini (2500 → 290–299) och Perplexity
(2059 → 1105–1161).

Just det värdet är däremot inte harmlöst, och det är skälet att dubbel-restore-buggen
blev allvarlig i stället för kosmetisk. Se arkitekturavsnittet.

## Knappen ligger kvar genom verktygsanrop

Genom hela turen, inklusive verktygsanrop. **Ingen flimmerrisk mellan verktyg** — en
Code-tur kan innehålla många, och hade knappen försvunnit mellan dem hade varje
verktygsanrop lästs som ett färdigt svar.

Det är värt att ställa mot Copilot, som har samma tier och samma sorts signal men
**flimrar** vid turens början när en hashcash-utmaning slår till — se
[`copilot.md`](copilot.md). Två providers med identisk arkitektur och motsatt
stabilitet i just den detalj signalen vilar på. Det är också därför
`STOP_SETTLE_MS`-kommentaren i `ai-sensor.js` refererar Claude Code: fönstret sattes
med Code som förebild, och Copilot är det första fallet som prövar det.

## Vad som inte mättes

**Pauser mitt i strömmen.** Transporten är WebSocket, och inspektionsscriptet fick
sin gap-analys för sockets först 2026-08-09. Mätningen här är äldre än så, så
`maxGapMs` finns inte för Claude Code. Utan betydelse i dag — heuristiken är av och
completion är DOM — men luckan är densamma som Copilot hade före omkörningen, och den
går att stänga med en ny körning av `tools/inspect-ai-provider.js`.

**Sentinel för en tier 1.5-tap.** `tap` saknas i posten. Vanliga Claude har
`message_stop` uppmätt; vad Code skickar på sin socket är inte inspekterat.
