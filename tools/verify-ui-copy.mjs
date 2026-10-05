/**
 * The words the interface uses for what Viblyy does to an AI tab.
 *
 * Two surfaces describe the same act. The Services section on the options page says
 * what Viblyy does to the AI services it knows about; the picker in the popup says it
 * again about one tab. Written by different hands on different days they drifted apart
 * — the page said "watches", the popup said "controls the music" in its label and
 * "follows" in the line under it. Three verbs, one act, and the reader is left to work
 * out whether they are three behaviours.
 *
 * Copy has no compiler, and the existing tests deliberately measure structure rather
 * than wording: verify-popup-picker.mjs asserts only that the empty and single-tab
 * states differ from each other, so both could say the wrong thing in unison and stay
 * green. This file is the missing half. It reads the shipped markup and the shipped
 * strings — not a copy of them — and holds the contract that the two surfaces name the
 * same act with the same verb.
 *
 * It is deliberately literal about the agreed strings. A label is not refactorable
 * prose: changing it changes the product, and it should take a deliberate edit here
 * rather than happening as a side effect of tidying a file.
 *
 *   node tools/verify-ui-copy.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const read = p => readFileSync(url(p), 'utf8');

const OPTIONS_HTML = read('../extension/src/ui/options.html');
const OPTIONS_JS = read('../extension/src/ui/options.js');
const POPUP_HTML = read('../extension/src/ui/popup.html');
const POPUP_JS = read('../extension/src/ui/popup.js');

const problems = [];

/** Collapses the line wrapping in the sources so a string can span lines in the markup. */
const flat = s => s.replace(/\s+/g, ' ');

const must = (haystack, needle, where) => {
  if (!flat(haystack).includes(flat(needle))) problems.push(`${where}: missing "${needle}"`);
};

// ============================================================ 1: the agreed strings

must(OPTIONS_HTML, 'Resume music I paused myself', 'options.html, the resume toggle');
must(OPTIONS_JS, 'Off: if you pause the music yourself, Viblyy leaves it alone.',
     'options.js, the resume help text');

// Without the colon since 2026-09-26: the popup's rows are Viblyy Desktop's setting rows,
// and a row's name stands on its own there (desktop/Viblyy/Ui/StatusWindow.cs).
must(POPUP_HTML, 'Watch this AI tab</label>', 'popup.html, the picker label');

/*
  THE PICKER SAYS NOTHING UNDER ITSELF.

  Three lines used to sit below the dropdown — one for a locked tab, one for a single
  tab, one for none — and each explained a control that was already showing its own
  state. The dropdown names the tab being watched, and its own "Waiting for an AI tab"
  covers the empty case from inside the control. Removed on report 2026-09-02.

  Asserted as an absence, because a help line is the kind of thing that grows back one
  state at a time: the file it lived in had a lookup with a key per state, so restoring
  any one of them restores the row. The element is checked as well as the strings, since
  an empty <p> is a gap under the picker that nobody reads in the source.
*/
if (/id="controlHelp"/.test(POPUP_HTML)) {
  problems.push('popup.html: the picker has a help paragraph under it again');
}
for (const gone of ['Only one AI tab is open right now',
                    'Only this tab turns the music down',
                    'Nothing controls the music until one is open']) {
  if (flat(POPUP_JS).includes(gone)) {
    problems.push(`popup.js: a help line under the picker is back — "${gone}"`);
  }
}

// The app's words (desktop/Viblyy/Ui/StatusWindow.cs), so the row is the same in both.
must(OPTIONS_HTML, 'When the music goes down</p>', 'options.html, the duckAt label');
if (OPTIONS_HTML.includes('Quiet the music')) {
  problems.push('options.html: "Quiet the music" is back — the row is "When the music goes down", as in the app');
}
must(OPTIONS_HTML, 'As it arrives', 'options.html, the duckAt start option');
must(OPTIONS_HTML, "When it's done", 'options.html, the duckAt end option');
must(OPTIONS_JS, 'Best if you read while the answer is being written.',
     'options.js, the on-response-start help text');
must(OPTIONS_JS, 'The drop tells you the answer is ready',
     'options.js, the on-response-end help text');

/*
  THE POLICY LINK IS A CONDITION OF BEING PUBLISHED, not a piece of copy someone chose.

  The Chrome Web Store requires a reachable privacy policy for any extension that handles
  user data, and it wants the disclosure in the product rather than only in the listing.
  A link that is quietly lost in a redesign takes the extension out of compliance without
  breaking anything a person would notice — which is exactly the kind of loss a test is
  for. The address is asserted too: a link to the wrong place is the same failure with
  more steps.

  It points at the copy on Viblyy's own website rather than at the source in the extension's
  repository, because that repository is private and a policy behind a login is not one.

  This is the ONE place the address is pinned. `check-published-privacy.mjs` reads it back
  out of options.html instead of repeating it, so the assertion below is what keeps the
  link, the published page and the store listing's Privacy policy field pointing at the
  same thing. Changing the literal here is therefore also a dashboard edit — the field is
  not in this repository, and a reviewer opens whichever one was forgotten.
*/
must(OPTIONS_HTML, 'https://viblyy.com/privacy',
     'options.html, the privacy policy address');
must(OPTIONS_HTML, 'Read the privacy policy', 'options.html, the privacy policy link');

/*
  The popup's label had to move with the setting. It used to say "When the answer is
  done:", which stated as fact the thing that is now a choice — and it sits on a
  different surface from the control that makes that choice, so it has to read alone.
*/
const modeLabel = POPUP_HTML.match(/id="mode-label"[^>]*>([^<]*)</)?.[1]?.trim();
if (modeLabel !== 'What to do') {
  problems.push(`popup.html: the mode label is ${JSON.stringify(modeLabel)}, not "What to do"`);
}
// The element, not the file: the comment above it names the old wording in order to
// explain why it went, and a check that read the whole file would forbid the record.
if (/id="mode-label"[^>]*>\s*When the answer is done/.test(POPUP_HTML)) {
  problems.push('popup.html: the mode label still states the timing that duckAt made a choice');
}

must(OPTIONS_HTML, 'Never touch the volume again.', 'options.html, the lead claim');
must(OPTIONS_HTML,
     'Music turns down when the answer is ready, and back up when you send the next one.',
     'options.html, the lead explanation');

// ------------------------------------------------------------ the lead is two lines

// The two sentences carry different jobs — a claim and the mechanism behind it — and the
// second must be able to be styled down without dragging the first with it. One element
// holding both makes that impossible, and the collapse would not be visible in a diff of
// the text alone.
const leadBlock = OPTIONS_HTML.slice(OPTIONS_HTML.indexOf('<header'),
                                     OPTIONS_HTML.indexOf('</header>'));
const leadParas = (leadBlock.match(/<p[^>]*>/g) ?? []).length;
if (leadParas < 2) {
  problems.push(`the lead is ${leadParas} paragraph(s) — the claim and the mechanism must be separate elements`);
}

// ============================================================ 2: one verb for one act

// The anchor. If this sentence is reworded the popup has to move with it, and this is
// the line that says so.
must(OPTIONS_HTML, 'Viblyy watches these to know when an answer arrives.',
     'options.html, the Services note');

/*
  The promise had to move when the sensor started watching the answer container on
  2026-08-28. Observing that text grew is not reading it, but the old sentence — "never
  what it contains" about requests alone — would have been describing a Viblyy that no
  longer existed. The claim that survives is the one that matters and is still true:
  lengths, never content, and nothing leaves the machine.
*/
must(OPTIONS_HTML, 'how much text appeared, never any of it',
     'options.html, the promise about the answer watcher');

/*
  Verbs that describe Viblyy's relation to an AI tab, in text the user reads. Each of
  these was in the interface at some point and means the same thing as "watch" — that
  is exactly what makes them expensive: nothing breaks, the reader simply cannot tell
  whether "follows" and "watches" are the same behaviour.

  The check is scoped to strings mentioning an AI tab so that ordinary prose about the
  music ("turns these up and down") is left alone.
*/
const COMPETING = ['follows the AI', 'listens to the AI', 'monitors the AI', 'tracks the AI'];

for (const [name, src] of [['popup.js', POPUP_JS], ['popup.html', POPUP_HTML],
                           ['options.js', OPTIONS_JS], ['options.html', OPTIONS_HTML]]) {
  for (const verb of COMPETING) {
    if (flat(src).toLowerCase().includes(verb.toLowerCase())) {
      problems.push(`${name}: says "${verb}" where the rest of the interface says "watches"`);
    }
  }
}

// The popup's label must carry the shared verb rather than describing the music side,
// which is what "Which tab controls the music:" did — true, but a second vocabulary.
const labelMatch = POPUP_HTML.match(/<label[^>]*for="aiTabs"[^>]*>([^<]*)</);
if (!labelMatch) {
  problems.push('popup.html: the label for #aiTabs is gone — the picker is unlabelled');
} else if (!/watch/i.test(labelMatch[1])) {
  problems.push(`popup.html: the picker label is "${labelMatch[1].trim()}", which does not use "watch"`);
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — the agreed strings are in place, and both surfaces say "watch"');
process.exit(0);
