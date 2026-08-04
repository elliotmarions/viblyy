# Steg 0 — inspektion av AI-providers

Syftet är att fylla provider-registret med **verifierade** endpoints och selektorer.
Inget i registret får komma från gissningar.

## Så här kör du

1. Öppna AI-tjänsten i Chrome (börja med `claude.ai`).
2. Öppna devtools (`F12`) → fliken **Console**.
3. Chrome blockerar inklistrad kod första gången. Skriv `allow pasting` + Enter om den frågar.
4. Klistra in hela innehållet i [`tools/inspect-ai-provider.js`](../tools/inspect-ai-provider.js).
5. Skicka **tre meddelanden**, och variera dem — det är variationen som avslöjar
   var signalen är svag:
   - ett kort ("hej") → kort ström
   - ett långt ("skriv 500 ord om X") → lång ström
   - ett där du **trycker stopp** halvvägs → visar hur avbrott ser ut
   - om tjänsten har extended thinking: ett som utlöser det → visar hur långa
     tysta pauser mitt i ett svar ser ut. Det är det farligaste fallet för oss.
6. Kör `FLOW.summary()` för en snabbkoll att fångsten blev vettig.
7. Kör `copy(FLOW.report())` — rapporten hamnar i urklipp. Klistra in den till mig.
8. `FLOW.stop()` när du är klar.

`summary()` är inte rapporten. Den skriver en översikt i konsolen för att du ska se
att fångsten blev vettig, men den innehåller varken URL:er eller tidslinje — alltså
inget av det registerposten byggs av. En skärmbild av `summary()` går inte att göra
en provider av.

Kör du `stop()` utan att ha kört `report()` läggs rapporten undan i `FLOW_REPORT`, så
`copy(FLOW_REPORT)` fungerar efteråt. Det gällde inte före 2026-08-04: då tog `stop()`
med sig enda referensen till mätningen, och en session på åtta meddelanden gick
förlorad i ett anrop.

Det som *inte* går att rädda är en omladdad sida. Scriptet lever bara i den laddade
sidan.

Ladda inte om sidan mellan meddelandena; scriptet lever bara i den laddade sidan.

## Vad scriptet gör

Wrappar `fetch`, `XMLHttpRequest` och `WebSocket` och tidsstämplar när en ström
**stängs** — det är den signal vi bygger på. Parallellt letar en MutationObserver
efter stopp-knappskandidater och loggar när de dyker upp och försvinner.

Det observerar bara. Requests, svar och DOM lämnas orörda; svarsströmmar läses via
en klon så sidan får sitt original intakt. Allt går att rulla tillbaka med `FLOW.stop()`.

## Vad jag läser ut ur rapporten

| Ur rapporten | Vad det blir i registret |
|---|---|
| `stream:end` med högst `chunks` efter varje SEND | `network`-mönstret (primärsignal) |
| Andra requests i samma fönster | uteslutningsmönster, så titel-/telemetri-requests inte räknas |
| `tail` — sista bytes i strömmen | sentinel för MAIN-world-tappen (`message_stop`, `[DONE]`) |
| `stopbutton:appear` / `:disappear` mot SEND-tiden | `dom.stopButton` (sekundärsignal) |
| `composerCandidates` | `dom.input` |
| `ws:*` om de dyker upp | avgör om providern behöver tier 1.5 istället för webRequest |

## Sekretess

Rapporten innehåller URL:er, selektorer och de **sista ~400 tecknen** av varje
**strömmande** svar (det är där avslutningsmarkören sitter). Prompttexten fångas inte,
men svarssvansen kan innehålla delar av AI:ns svar. Skicka därför inte en rapport från
en konversation med känsligt innehåll — testa med harmlösa prompter.

Svansar sparades tidigare för *alla* svar, även vanliga JSON-anrop. En verklig
rapport från 2026-07-31 innehöll därför användarens minnesanteckningar, konversations-
text och konto-uppgifter — hämtade från `/memory`, `/chat_conversations/…` och
`/current_user_access`, ingen av dem en ström. Nu behålls svansen bara när svaret
faktiskt strömmade, vilket är exakt de svar markören kan sitta i.

URL:er förkortas men rensas inte. Ett org- eller konversations-UUID följer med, och
det är avsiktligt: mönstren i registret byggs av just de URL:erna. Läs igenom
rapporten innan du skickar den vidare.
