# Provider: Perplexity (www.perplexity.ai)

Verifierat 2026-08-04 med `tools/inspect-ai-provider.js`, inloggat konto, 3 meddelanden
(kort, långt, avbrutet). Gränssnittet var engelskt trots svensk maskin.

Konversations-ID nedan är utbytt mot `{threadId}`.

## Primärsignal — nätverk

```
POST https://www.perplexity.ai/rest/sse/perplexity_ask
```

Match-mönster:

```
network: *://www.perplexity.ai/rest/sse/perplexity_ask*
abort:   *://www.perplexity.ai/rest/sse/perplexity_terminate*
```

### Mönstret får ALDRIG breddas till `/rest/sse/*`

Det här är providerns viktigaste rad. Prefixet `/rest/sse/` är inte svarets ensamt —
under det ligger också:

| Sökväg | Vad den är |
|---|---|
| `perplexity_ask` | **svaret** — primärsignalen |
| `perplexity_terminate` | **avbrottet** — fyrar när användaren trycker stopp |
| `recent_thread_updates` | långlivad avisering, ingen generering |

`recent_thread_updates` är fällan. I mätningen låg en enda sådan ström öppen i
**47 sekunder**, spände över tre turer och hölls vid liv med `: ping` var femtonde
sekund — luckor på 14712, 15008 och 15011 ms. Ett mönster på `/rest/sse/*` hade läst den
som pågående generering och hållit musiken dämpad kontinuerligt, långt efter att svaren
var klara.

Där ChatGPT behövde `networkExclude` för att skilja syskonvägar åt räcker här den
fullständiga sökvägen. Ingen uteslutning behövs — men bara så länge mönstret nämner
`perplexity_ask` i klartext.

Övrigt brus i samma fönster, allt utanför båda mönstren:

| Request | Metod | Varför den inte är en completion |
|---|---|---|
| `/rest/visitor/ask-complete` | POST | fyrar direkt efter strömmen, annan sökväg |
| `/rest/rate-limit/status` | GET | fyrar före varje send |
| `/rest/thread/list_recent`, `/rest/thread/mark_viewed` | GET/POST | trådlistan |
| `/rest/homepage-widgets/upsell`, `/rest/ping`, `/api/auth/session` | GET | bakgrund |
| `browser-intake-datadoghq.com`, `sdk-api-v1.singular.net` | POST | telemetri |
| `wss://suggest.perplexity.ai/suggest/ws` | WS | skrivförslag, annan värd |

## En tur är en ström

Perplexity söker i flera steg, men **det sker inuti samma SSE-ström** — svansen visar
`"search_implementation_mode": "multi_step"`. Det finns alltså inga separata sök- och
svarsrequests, och därmed ingen risk att musiken studsar mitt i en tur.

Det var den öppna frågan inför mätningen, och den är besvarad åt det enkla hållet.

## Mätvärden

| Meddelande | Enter→request | Ström stängd efter send | Chunks | Längsta lucka | Nätverket före DOM |
|---|---|---|---|---|---|
| kort | 10 ms | 2299 ms | 3 | 362 ms | 109 ms |
| långt | 6 ms | 16428 ms | 77 | **2405 ms** | 274 ms |
| avbrutet | 6 ms | 6971 ms | 19 | 1561 ms | 298 ms |

1. **Pauserna mitt i svar är faktiskt mätta.** Till skillnad från Gemini går strömmen
   över `fetch`, så inspektionsverktygets gap-analys fungerar. Längsta lucka var
   2405 ms — under Claudes 3864 ms, men långt över en sekund. `heuristic` är därför av
   på mätning i stället för på försiktighet.

2. **Enter→request är 6–10 ms**, det stabilaste av alla providers hittills.
   `confirmWithinMs: 10000` står kvar som skydd, men behövs i praktiken aldrig.

3. **Nätverket leder DOM med 109–298 ms**, mätt som `stream:end` till
   `stopbutton:disappear`. Samma ordning som Claude och Gemini, tvärtom mot ChatGPT.

4. **Stopp-knappen dök upp efter 2059 ms i första turen och 1105–1161 ms i de
   följande** — samma uppvärmningsmönster som Claude Code och Gemini.

## Sekundärsignal — DOM

```
input: #ask-input
```

Ett **id**, alltså språkoberoende. Bättre handtag än både Claude (engelskt `aria-label`)
och Gemini (Quill-klass). Composern hade ingen konkurrerande kandidat i fångsten.

**Ingen `stopButton`**, av samma skäl som Gemini. Knappen bär `aria-label`
`"Stop response (Esc)"` och inget `data-testid`; klasserna är Tailwind-verktygsklasser
(`reset interactable select-none …`) som inte identifierar något.

Labelet var **engelskt trots svensk maskin**, vilket antyder att Perplexity inte
lokaliserar sitt gränssnitt — men det är inte verifierat, och fältet läses ändå bara när
`completion === "dom"`. Att skriva in en engelsk sträng som kan visa sig vara lokaliserad
vore samma fälla som Gemini-posten undviker.

## Avbrott

Perplexity har ett **uttryckligt avbrottskommando** på egen sökväg:

| t (ms) | Händelse |
|---|---|
| 62280 | `perplexity_ask` startar |
| 68539 | `stopbutton:click` |
| **68557** | **`POST /rest/sse/perplexity_terminate`** — 18 ms efter klicket |
| 68819 | avbrottet svarar 200 |
| 69245 | `perplexity_ask` stänger |

Strömmen levde 688 ms efter att `terminate` fyrat. Utan `abort` går Flow till IDLE först
när strömmen stängt plus andrummet på 1200 ms — alltså 1888 ms senare än nödvändigt.

**Svansen på en avbruten ström är oskiljbar från en färdig.** Båda slutar med
`"status": "COMPLETED"`, `"final_sse_message": true` och `event: end_of_stream`. En
sentinel-baserad tap hade alltså inte kunnat se skillnad. Utan betydelse i dag — tappen
är av för alla AI-providers — men det är skälet att avbrottet läses på nätverket och
inte på svansen.

Mätt en gång. Till skillnad från Gemini finns ingen anledning att misstro siffran:
sökvägen heter `perplexity_terminate` i klartext, den förekom bara vid stoppklicket, och
den är inte ett ogenomskinligt RPC-id som kan bytas i en utrullning.

## Registerpost

```json
{
  "id": "perplexity",
  "label": "Perplexity",
  "match": ["*://www.perplexity.ai/*"],
  "network": ["*://www.perplexity.ai/rest/sse/perplexity_ask*"],
  "abort": ["*://www.perplexity.ai/rest/sse/perplexity_terminate*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": { "input": "#ask-input" },
  "tap": { "enabled": false, "sentinel": "end_of_stream" },
  "heuristic": { "enabled": false }
}
```

Publicerad i registret som **version 10**, 2026-08-04.

Mönstren är prövade av
[`tools/verify-provider-patterns.mjs`](../../tools/verify-provider-patterns.mjs) mot
registrets egen `patternToRegex`, med URL:erna oförändrade ur rapporten: strömmen
träffar `network`, avbrottet träffar `abort`, `recent_thread_updates` faller utanför
båda, allt brus faller utanför, och mönstren överlappar inte.

## Otestat

**Pro / Research.** Kontot saknade Pro, så resonemangsläget är omätt. Det som mättes var
`pro_search_mode: "auto"` med `subscription_tier: null`. Ett Pro-svar kan ha längre
tysta pauser än de 2405 ms som mättes här, och kan i värsta fall dela upp turen i flera
strömmar — vilket skulle vara det enda som ändrar posten. Mät det innan `heuristic`
någonsin slås på.

**`perplexity.ai` utan `www`.** Mätningen låg på `www.perplexity.ai`, och både
manifestet och posten pinnar den värden. Sajten omdirigerar dit i dag, men det är inte
verifierat att den alltid gör det.

**Sentinel för MAIN-world-tappen.** `end_of_stream` är noterad, men delas med
`recent_thread_updates` och skiljer inte avbrott från färdigt svar. Tappen är avstängd
för alla AI-providers i dag.
