/**
 * A turn that is running must survive the tab moving under the sensor.
 *
 * Reported 2026-09-10: under "as it arrives" the music came down when the answer was
 * FINISHED, not when it began — exactly what "when it's done" does. The selectors were
 * checked on the live page the same day and all still match: div[data-testid="chat-input"]
 * is the composer, and the answer's paragraphs sit in div.standard-markdown.
 *
 * What changed is the route. A first message sent from /new moves the tab to /chat/<id>
 * (or /cowork/cse_…) without loading a document, and since 2026-09-09 the sensor notices
 * that and asks for its configuration again — verify-sensor-follows-navigation.mjs holds
 * why. But applyConfig began by clearing the answer watcher, and clearing it set
 * `turnActive` and `answerArmed` to false. The Enter that opened the turn had already
 * happened, on the old path, so nothing set them again:
 *
 *   claude   no stop-button watcher (it has a network signal), so turnActive stayed false
 *            for the rest of the turn. The answer grew in a container nobody was allowed
 *            to announce, and index.js ducked at the end through missedTheAnswer — which
 *            is precisely "it goes down when it's done".
 *   cowork   the stop-button watcher is restarted too, and it starts from the button's
 *            CURRENT state. The button was already up, so no change was ever seen and the
 *            turn was never re-armed either.
 *
 * The console behind verify-sensor-follows-navigation.mjs shows the answer being announced
 * on this very route before the navigation watcher existed. The watcher fixed which
 * provider the sensor believed it was, and in doing so threw away the turn it was in.
 *
 *   node tools/verify-turn-survives-navigation.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const problems = [];

const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));
const entry = id => registry.ai.find(p => p.id === id);

/** The worker answers from the tab's url; the stub does the same from the path. */
const configForPath = path =>
  path.startsWith('/cowork') ? entry('cowork') : path.startsWith('/code') ? entry('claude-code') : entry('claude');

function boot({ stopButtonUp = false } = {}) {
  const sent = [];
  const listeners = new Map();
  const observerCbs = new Set();
  const fireObservers = records => { for (const cb of [...observerCbs]) cb(records, null); };

  const location = { origin: 'https://claude.ai', pathname: '/new', href: 'https://claude.ai/new' };

  const composer = {
    tagName: 'DIV',
    isContentEditable: true,
    textContent: 'write me two hundred words about food',
    closest: s => (s === 'div[data-testid="chat-input"]' ? composer : null),
  };
  const container = {
    nodeType: 1,
    textContent: '',
    matches: s => s === '.standard-markdown',
    querySelector: () => null,
    closest: s => (s === '.standard-markdown' ? container : null),
  };
  const stopButton = { tagName: 'BUTTON' };

  const context = {
    console: { log() {}, warn() {} },
    setTimeout,
    clearTimeout,
    location,
    document: {
      addEventListener: (type, fn) => listeners.set(type, fn),
      removeEventListener: () => {},
      querySelector: s => {
        if (s === 'div[data-testid="chat-input"]') return composer;
        if (stopButtonUp && s === 'button[aria-label="Stop response"]') return stopButton;
        return null;
      },
      querySelectorAll: s => (s === '.standard-markdown' ? [container] : []),
      documentElement: {},
    },
    MutationObserver: class {
      constructor(cb) { this.cb = cb; observerCbs.add(cb); }
      observe() {}
      disconnect() { observerCbs.delete(this.cb); }
    },
    chrome: {
      runtime: {
        id: 'vibly-test',
        lastError: null,
        sendMessage(msg, cb) {
          if (msg?.channel === 'vibly/ai-config') { cb?.(configForPath(location.pathname)); return; }
          sent.push(msg);
        },
        onMessage: { addListener() {} },
      },
    },
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

  return {
    sent,
    send() {
      listeners.get('keydown')?.({ key: 'Enter', shiftKey: false, isComposing: false, target: composer });
    },
    /** The SPA routes somewhere else; the next DOM change is when the sensor can notice. */
    moveTo(path) {
      location.pathname = path;
      location.href = location.origin + path;
      fireObservers([]);
    },
    /** One observer callback putting `chars` characters into the answer container. */
    write(chars) {
      fireObservers([{
        type: 'characterData',
        target: { data: 'x'.repeat(chars), parentElement: { closest: s => (s === '.standard-markdown' ? container : null) } },
        oldValue: '',
        addedNodes: [],
        removedNodes: [],
      }]);
    },
  };
}

const wrote = h => h.sent.filter(m => m.channel === 'vibly/ai-writing');

/* ------------------------------------------------------- the control: no navigation */

// Without this the cases below could fail for a reason that has nothing to do with the route.
const still = boot();
still.send();
still.write(1);
if (wrote(still).length !== 1) {
  problems.push(`control: a turn on a tab that never moved announced ${wrote(still).length} answers on the first character, expected 1`);
}

/* ---------------------------------------------- the reported turn: /new to /chat/<id> */

const chat = boot();
chat.send();
chat.moveTo('/chat/16e10e66-6f14-4371-ac38-942800606dcf');
chat.write(1);
if (wrote(chat).length !== 1) {
  problems.push(`claude: a first message sent from /new announced ${wrote(chat).length} answers after the tab moved to /chat, ` +
                'expected 1 — the music would wait for the end of the turn');
}

/* ------------------------------------------- the same route into cowork, button up */

// Ten seconds of Cowork running: the stop button is already visible when the tab arrives.
const cowork = boot({ stopButtonUp: true });
cowork.send();
cowork.moveTo('/cowork/cse_01Va8UZq5wyat1sUvgPJ95dA');
cowork.write(1);
if (wrote(cowork).length !== 1) {
  problems.push(`cowork: a first message sent from /new announced ${wrote(cowork).length} answers after the tab moved to /cowork, ` +
                'expected 1 — the restarted stop-button watcher never sees the button appear, so nothing re-arms the turn');
}

/* ------------------------------------------ and a finished answer is not re-announced */

/*
  Carrying the turn across must not carry it back to the start. An answer that was already
  announced when the tab moved stays announced: a second duck in one turn is the flicker
  every other rule here exists to prevent.
*/
const late = boot();
late.send();
late.write(1);
late.moveTo('/chat/2851dc26-7e24-4d56-a46d-e4f67316dd65');
late.write(40);
if (wrote(late).length !== 1) {
  problems.push(`an answer announced before the tab moved was announced ${wrote(late).length} times in one turn, expected 1`);
}

/* ------------------------------------------------------------------------ verdict */

if (problems.length) {
  console.error('FAIL');
  for (const p of problems) console.error('  - ' + p);
  process.exit(1);
}
console.log('OK — a turn opened on /new keeps its answer signal when the tab moves to /chat or /cowork, and announces once');
