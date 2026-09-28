/**
 * "Allow on <site>": the popup offers the site a playing tab is on, and asks Chrome for
 * that site and nothing wider.
 *
 * Until 1.1.0 a tab playing on a site outside the manifest (SVT Play, 2026-09-28) was a
 * dead end: the popup said it could not reach the tab, and its button opened a settings
 * page with no way to add a site. Checked here, against the real worker and the real popup:
 *
 *   1. the worker names the site of the tab the popup was opened on (`activeSite`), with
 *      the one pattern to request, and says whether it is allowed for good
 *   2. the popup offers it by name, and its button requests exactly that pattern
 *   3. a call site, a silent tab and an allowed site are not offered
 *   4. a playing tab Viblyy cannot see into is not a dead end: the button takes you there
 *   5. the manifest can grant the pattern, and asks for nothing wider at install
 *
 *   node tools/verify-allow-site.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the service worker

const SVT = { id: 5, windowId: 1, url: 'https://www.svtplay.se/video/abc', audible: true, active: true };
let activeTab = SVT;
let allowed = false;

const stores = { local: new Map(), session: new Map() };
function area(store) {
  return {
    async get(key) {
      if (key == null) return Object.fromEntries(store);
      const out = {};
      for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

function autoStub(name) {
  return new Proxy(() => undefined, {
    get(_t, prop) {
      if (prop === 'then') return undefined;
      if (prop === 'addListener') return () => {};
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}
const ns = (name, obj) => new Proxy(obj, { get: (t, p) => (p in t ? t[p] : autoStub(`${name}.${String(p)}`)) });

const messageListeners = [];
let asked = [];

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(stores.local), session: area(stores.session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async ({ origins }) => { asked.push(...origins); return allowed; },
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => (q?.active ? [activeTab] : []),
    get: async () => { throw new Error('no such tab'); },
    sendMessage: async () => ({ ok: true, affected: 0 }),
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

await import('../extension/src/background/index.js');

const ask = cmd => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`no answer to ${cmd}`)), 4000);
  for (const l of messageListeners) {
    l({ channel: 'vibly/control', cmd }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, v => {
      clearTimeout(timer);
      resolve(v);
    });
  }
});

{
  asked = [];
  const site = (await ask('status')).activeSite;
  const want = { tabId: 5, host: 'www.svtplay.se', name: 'svtplay.se', pattern: '*://*.svtplay.se/*', audible: true, call: false, allowed: false };
  if (JSON.stringify(site) !== JSON.stringify(want)) {
    problems.push(`the worker's activeSite for SVT Play was ${JSON.stringify(site)}, not ${JSON.stringify(want)}`);
  }
  if (!asked.includes('*://www.svtplay.se/*')) problems.push('the worker did not ask Chrome whether the site is allowed for good');

  // Without www the name is the host, and so is the grant: nothing wider than the button says.
  activeTab = { ...SVT, url: 'https://open.spotify.com/track/x' };
  const spotify = (await ask('status')).activeSite;
  if (spotify?.name !== 'open.spotify.com' || spotify?.pattern !== '*://open.spotify.com/*') {
    problems.push(`a host without www was named "${spotify?.name}" and asked for as ${spotify?.pattern}`);
  }

  activeTab = { ...SVT, url: 'https://meet.google.com/abc-defg-hij' };
  if ((await ask('status')).activeSite?.call !== true) problems.push('a Meet tab was not marked as a call');

  activeTab = { ...SVT, url: 'chrome://extensions/' };
  if ((await ask('status')).activeSite !== null) problems.push('a chrome:// page was offered as a site');
  activeTab = SVT;
}

// ------------------------------------------------------------ the popup

const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this.style = { setProperty() {}, removeProperty() {}, getPropertyValue: () => '' };
    this._attrs = {};
    this._on = {};
    this.hidden = false;
    this.textContent = '';
    this.className = '';
    this.value = '0';
    this.checked = false;
    this.disabled = false;
  }
  append(...n) { this.children.push(...n); }
  replaceChildren(...n) { this.children = n; }
  setAttribute(k, v) { this._attrs[k] = String(v); }
  getAttribute(k) { return this._attrs[k] ?? null; }
  addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
  querySelectorAll() { return []; }
  get text() {
    const own = this.hidden ? '' : this.textContent;
    return [own, ...this.children.map(c => (c instanceof El ? c.text : ''))].join(' ').trim();
  }
}

const IDLE = { duckedTabs: [], pausedTabs: [] };
const BASE = {
  settings: { enabled: true, mode: 'duck', duckVolume: 0.15 },
  session: IDLE,
  audibleTabs: [],
  blockedTabs: [],
  activeSite: null,
  aiTabs: { tabs: [] },
  detection: {},
  desktop: { linked: false, state: null, owns: false },
};

async function mount(patch) {
  const byId = new Map(ids.map(id => [id, new El()]));
  const calls = { requested: [], updated: [], focused: [], closed: false };
  const payload = { ...BASE, ...patch };

  const context = {
    console: { log() {}, warn() {}, error() {} },
    document: {
      getElementById: id => byId.get(id) ?? new El(),
      querySelectorAll: () => [],
      createElement: tag => new El(tag),
      createElementNS: (_ns, tag) => new El(tag),
      createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
      addEventListener() {},
    },
    chrome: {
      storage: { onChanged: { addListener() {} } },
      runtime: {
        id: 'vibly-test',
        getURL: p => url(`../extension/${p}`).href,
        lastError: null,
        openOptionsPage() {},
        sendMessage: async msg => (msg.cmd === 'status' ? payload : null),
      },
      permissions: { request: async p => { calls.requested.push(p); return true; } },
      tabs: { update: async (id, props) => { calls.updated.push([id, props]); } },
      windows: { update: async (id, props) => { calls.focused.push([id, props]); } },
    },
    requestAnimationFrame: fn => setTimeout(fn, 0),
    setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
  };
  context.window = context;
  context.close = () => { calls.closed = true; };
  vm.createContext(context);
  vm.runInContext(POPUP_JS, context);
  await new Promise(r => setTimeout(r, 300));

  const button = byId.get('status-fix')?.children?.[0] ?? null;
  return { byId, calls, button, line: byId.get('status-line')?.text ?? '' };
}

const svt = { tabId: 5, host: 'www.svtplay.se', name: 'svtplay.se', pattern: '*://*.svtplay.se/*', audible: true, call: false, allowed: false };
const svtAudible = [{ id: 5, origin: 'https://www.svtplay.se', active: true }];

{
  const page = await mount({ activeSite: svt, audibleTabs: svtAudible });
  if (page.button?.textContent !== 'Allow on svtplay.se') {
    problems.push(`opened on SVT Play, the button read "${page.button?.textContent}", not "Allow on svtplay.se" (line: "${page.line}")`);
  } else {
    page.button._on.click[0]();
    await new Promise(r => setTimeout(r, 50));
    const req = JSON.stringify(page.calls.requested);
    if (req !== JSON.stringify([{ origins: ['*://*.svtplay.se/*'] }])) {
      problems.push(`the button asked Chrome for ${req}, not for SVT Play alone`);
    }
  }
}

for (const [what, site] of [
  ['a call site', { ...svt, host: 'meet.google.com', name: 'meet.google.com', pattern: '*://meet.google.com/*', call: true }],
  ['a silent tab', { ...svt, audible: false }],
  ['a site already allowed', { ...svt, allowed: true }],
]) {
  const page = await mount({ activeSite: site, audibleTabs: svtAudible });
  if (page.button?.textContent?.startsWith('Allow')) problems.push(`${what} was offered: "${page.button.textContent}"`);
}

{
  const page = await mount({ blockedTabs: [{ id: 9, windowId: 2, needsPermission: true }] });
  if (page.button?.textContent !== 'Go to the tab') {
    problems.push(`a playing tab Viblyy cannot see into gave the button "${page.button?.textContent}", not "Go to the tab"`);
  } else {
    page.button._on.click[0]();
    if (JSON.stringify(page.calls.updated) !== JSON.stringify([[9, { active: true }]])) problems.push('"Go to the tab" did not bring that tab forward');
    if (JSON.stringify(page.calls.focused) !== JSON.stringify([[2, { focused: true }]])) problems.push('"Go to the tab" did not focus its window');
    if (!page.calls.closed) problems.push('"Go to the tab" left the popup open over the wrong tab');
  }
}

{
  // Opened on a call that is the only sound: said plainly, with nothing to click.
  const meet = { ...svt, host: 'meet.google.com', name: 'meet.google.com', pattern: '*://meet.google.com/*', call: true };
  const page = await mount({ activeSite: meet });
  if (page.line !== 'Viblyy leaves calls on meet.google.com alone') {
    problems.push(`opened on a call, the line read "${page.line}"`);
  }
  if (page.button && !page.button.hidden) problems.push(`opened on a call, a button was offered: "${page.button.textContent}"`);
}

{
  // A tab it cannot see into may be a call, so the way there promises no offer.
  const page = await mount({ blockedTabs: [{ id: 9, windowId: 2, needsPermission: true }] });
  const sub = page.byId.get('status-sub')?.text ?? '';
  if (/allow the site/i.test(sub) || !/calls/i.test(sub)) {
    problems.push(`the way to an unseen tab said "${sub}", which promises an offer a call never gets`);
  }
}

// ------------------------------------------------------------ the manifest

if (JSON.stringify(manifest.optional_host_permissions) !== '["*://*/*"]') {
  problems.push(`optional_host_permissions is ${JSON.stringify(manifest.optional_host_permissions)}; the popup's request needs ["*://*/*"]`);
}
if (!(manifest.permissions ?? []).includes('activeTab')) problems.push('activeTab is missing: the popup cannot read the site it was opened on');
if ((manifest.host_permissions ?? []).some(h => h === '*://*/*' || h.includes('<all_urls>'))) {
  problems.push('host_permissions asks for every site at install');
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error('verify-allow-site: FAIL\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log('verify-allow-site: ok');
  console.log('     the worker names the site the popup was opened on, and whether it is allowed for good');
  console.log('     the popup offers SVT Play by name and asks Chrome for that site alone');
  console.log('     calls, silent tabs and allowed sites are not offered; an unseen tab is one click away');
}
