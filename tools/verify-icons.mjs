/**
 * That the icons on disk are the icon in the source, and that the mark is actually in them.
 *
 * This test exists because of a specific afternoon. The extension was loaded from a folder
 * that had been packaged days earlier, the icon in the toolbar was the old one, and the
 * question "did I forget to push?" had no answer anywhere in the repo — the PNGs are
 * generated from vibly.svg, nothing checked that they still matched it, and a stale pair
 * looks exactly like a fresh one. Four binary files that only a human eye could audit.
 *
 * Four claims:
 *
 * 1. Every tracked PNG — the four toolbar icons and the three store assets — is
 *    byte-for-byte what vibly.svg renders to right now. The
 *    rasteriser is deterministic — same source, same zlib level, same bytes — so an
 *    inequality means one thing: vibly.svg was edited and build-icons.mjs was not re-run.
 *    That is the whole failure mode, and it is caught here rather than in the toolbar.
 *
 * 2. Both of the manifest's icon lists — `icons` and `action.default_icon` — name every
 *    size that exists, name only sizes that exist, and name the same files as each other.
 *    Chrome silently falls back when an icon is missing or when the action declares none,
 *    so either kind of gap degrades without saying anything.
 *
 * 3. The mark renders at every size, not just the plate. `build-icons.mjs` already
 *    refuses to write a fully transparent file, but a plate with no stroke is the harder
 *    failure: the file is full, the icon is a coloured square, and every automatic check
 *    that counts bytes or opaque pixels passes. 16 px is the size that decides — it is
 *    the one in the toolbar — so the floor is checked there hardest.
 *
 * 4. The two inline copies of the mark — the headers of the popup and the settings page
 *    draw it as markup, not as a PNG — carry the same shapes and colours as vibly.svg.
 *    They are copies, and copies rot: both sat on the old three-bar mark and its indigo
 *    plate after the icon had already been redrawn.
 *
 * What is deliberately NOT tested is whether the icon is *good*. Curvature, weight and
 * balance are eyes-only, and a test that pinned the path data would fail on every
 * deliberate redraw while catching nothing.
 *
 *   node tools/verify-icons.mjs
 */

import { readFileSync, existsSync, readdirSync } from 'node:fs';
import { basename, dirname, join } from 'node:path';
import { parseSvg, render, encodePng, encodeIco, SIZES, SVG, OUT, LISTING, TILES, ICO } from './build-icons.mjs';
const STORE = join(dirname(OUT), '..', 'store');

const problems = [];

const MANIFEST = JSON.parse(readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

// ============================================ 1: the PNGs are what the SVG renders to

const { side, shapes } = parseSvg(readFileSync(SVG, 'utf8'));

const rendered = new Map();
for (const size of SIZES) {
  const rows = render(size, size, side, shapes);
  rendered.set(size, { rows, png: encodePng(size, size, rows) });
}

for (const size of SIZES) {
  const path = join(OUT, `icon${size}.png`);
  if (!existsSync(path)) {
    problems.push(`icon${size}.png does not exist — run: node tools/build-icons.mjs`);
    continue;
  }
  const onDisk = readFileSync(path);
  const fresh = rendered.get(size).png;
  if (!onDisk.equals(fresh)) {
    problems.push(
      `icon${size}.png is not what vibly.svg renders to (${onDisk.length} bytes on disk, ` +
      `${fresh.length} fresh) — the source was edited without rebuilding. ` +
      `Run: node tools/build-icons.mjs`
    );
  }
}

// ============================================ 1b: the store's listing icon

/*
  A fifth PNG, from the same vector, and the only one Chrome never loads: it is uploaded
  to the dashboard rather than shipped. Two things about it can go wrong silently.

  The border. Full-bleed is right for the toolbar and wrong for the listing grid, which
  draws its own frame — so the artwork sits at 96 with 16 px of transparency around it.
  If the inset were ever lost, the file would still be a valid 128 px icon and would look
  correct everywhere except the one place it is used.

  The location. It must stay out of extension/icons/, because build-store-package.mjs
  copies that directory whole and would ship a marketing asset to every installation.
*/
const listingPath = join(STORE, LISTING.file);
if (!existsSync(listingPath)) {
  problems.push(`store/${LISTING.file} does not exist — run: node tools/build-icons.mjs`);
} else {
  const listingRows = render(LISTING.size, LISTING.size, side, shapes, {
    art: LISTING.art, padX: LISTING.pad, padY: LISTING.pad,
  });
  const fresh = encodePng(LISTING.size, LISTING.size, listingRows);
  if (!readFileSync(listingPath).equals(fresh)) {
    problems.push(
      `store/${LISTING.file} is not what vibly.svg renders to at ${LISTING.art} px inset ` +
      `— run: node tools/build-icons.mjs`);
  }

  let painted = 0;
  let inBorder = 0;
  for (let y = 0; y < LISTING.size; y++) {
    for (let x = 0; x < LISTING.size; x++) {
      const alpha = listingRows[y][x * 4 + 3];
      if (alpha === 0) continue;
      painted++;
      const edge = x < LISTING.pad || y < LISTING.pad
        || x >= LISTING.size - LISTING.pad || y >= LISTING.size - LISTING.pad;
      if (edge) inBorder++;
    }
  }
  if (inBorder) problems.push(`store/${LISTING.file} paints ${inBorder} pixels inside the ${LISTING.pad} px border`);
  if (!painted) problems.push(`store/${LISTING.file} is fully transparent`);
}

if (existsSync(join(OUT, LISTING.file))) {
  problems.push(
    `${LISTING.file} is in extension/icons/, where build-store-package.mjs would ship it ` +
    'to every installation. It belongs in store/.');
}

// ============================================ 1c: the store's promotional tiles

/*
  The last two PNGs, and the only ones written without an alpha channel — the store
  refuses a promotional tile that carries transparency. That rejection arrives days into
  a review rather than at upload, so the absence of alpha is read out of each file's own
  header here instead of being trusted to whatever wrote it.

  Both take their ground from the plate in vibly.svg rather than naming a colour of their
  own. That is the drift this guards: recolour the icon, forget the tiles, and three
  marketing assets sit in one listing in two different indigos.

  Sizes are checked implicitly and exactly. A byte comparison against a render at the
  declared dimensions fails if either ever moves, and the dimensions are the one thing
  about these assets the store checks before a human ever sees them.
*/
const plate = shapes.find((s) => s.kind === 'rect');
const curve = shapes.filter((s) => s.kind === 'stroke');

for (const tile of TILES) {
  const tilePath = join(STORE, tile.file);

  if (!existsSync(tilePath)) {
    problems.push(`store/${tile.file} does not exist — run: node tools/build-icons.mjs`);
  } else if (!plate || !curve.length) {
    problems.push(`vibly.svg no longer has both a filled rect and a stroked path, so ${tile.file} cannot be rebuilt to compare against`);
  } else {
    const rows = render(tile.w, tile.h, side, curve, {
      art: tile.art, padX: tile.padX, padY: tile.padY, ground: plate.fill,
    });
    const onDisk = readFileSync(tilePath);
    if (!onDisk.equals(encodePng(tile.w, tile.h, rows, { alpha: false }))) {
      problems.push(
        `store/${tile.file} is not what vibly.svg renders to at ${tile.w}x${tile.h} ` +
        '— run: node tools/build-icons.mjs');
    }

    // Byte 25 of a PNG is the colour type: 2 is RGB, 6 is RGBA. The header is 8 bytes of
    // signature, then a 4-byte length and "IHDR", then width, height and the bit depth.
    if (onDisk.length > 25 && onDisk[25] !== 2) {
      problems.push(
        `store/${tile.file} is PNG colour type ${onDisk[25]}, not 2 — it carries an alpha ` +
        'channel, and the store refuses a promotional tile that does');
    }

    let notOpaque = 0;
    let stroke = 0;
    for (let y = 0; y < tile.h; y++) {
      for (let x = 0; x < tile.w; x++) {
        if (rows[y][x * 4 + 3] !== 255) notOpaque++;
        if (rows[y][x * 4] > 160 && rows[y][x * 4 + 1] > 160 && rows[y][x * 4 + 2] > 160) stroke++;
      }
    }
    if (notOpaque) problems.push(`store/${tile.file} has ${notOpaque} pixels that are not fully opaque`);

    // The curve is 6-7% of either tile. Crossing a bound means the artwork was rescaled
    // without anyone looking at the result: too little and the tile is a plain indigo
    // rectangle, too much and the mark has run off the edges.
    const pct = (stroke * 100) / (tile.w * tile.h);
    if (pct < 2) problems.push(`store/${tile.file} is ${pct.toFixed(1)}% curve — the mark is not on the tile`);
    if (pct > 40) problems.push(`store/${tile.file} is ${pct.toFixed(1)}% curve — the mark has swallowed the field`);
  }

  if (existsSync(join(OUT, tile.file))) {
    problems.push(
      `${tile.file} is in extension/icons/, where build-store-package.mjs would ship it ` +
      'to every installation. It belongs in store/.');
  }
}

// ============================================ 2: the manifest and the folder agree

/*
  There are two icon lists, not one, and they are read by different parts of Chrome.
  `icons` is the extension's identity — the management page, the Store listing, the
  permissions prompt. `action.default_icon` is the button in the toolbar, which is the
  one that is actually looked at all day. Chrome falls back to `icons` when the action
  has none, so a divergence between them is invisible until the two are different
  pictures. They are the same four files here, and this checks that they stay so.
*/
const lists = [
  ['icons', MANIFEST.icons],
  ['action.default_icon', MANIFEST.action?.default_icon],
];

for (const [where, list] of lists) {
  const declared = Object.entries(list ?? {}).map(([size, file]) => [Number(size), file]);

  if (!declared.length) {
    problems.push(`manifest.json: ${where} declares no icons at all`);
    continue;
  }

  for (const [size, file] of declared) {
    if (!existsSync(new URL(`../extension/${file}`, import.meta.url))) {
      problems.push(`manifest.json: ${where} points at ${file}, which is not on disk`);
    }
    if (!SIZES.includes(size)) {
      problems.push(`manifest.json: ${where} asks for ${size}px, which build-icons.mjs does not generate`);
    }
  }

  for (const size of SIZES) {
    if (!declared.some(([s]) => s === size)) {
      problems.push(`icon${size}.png is generated but ${where} never asks for it`);
    }
  }

  // The 128 is the one the Chrome Web Store submission requires. It was the original
  // reason any of these files exist, and losing it is a hard stop rather than a blemish.
  if (!declared.some(([s]) => s === 128)) {
    problems.push(`manifest.json: ${where} has no 128px icon — the Store will not take a submission without one`);
  }
}

/*
  The other direction, and the one that lets a file ride along unnoticed: extension/icons/
  must hold nothing the manifest does not name. build-store-package.mjs copies the
  directory whole and filters nothing — that is its stated design — so anything sitting
  here goes out to every installation whether Chrome ever loads it or not.

  The two checks in 1b and 1c say this about the listing icon and the tiles by name. This
  says it about everything else, so the next file to appear here is caught by a rule
  rather than by somebody happening to look. The source vector is the first thing it
  catches: it is a build input, not a shipped file.
*/
const named = new Set(
  lists.flatMap(([, list]) => Object.values(list ?? {})).map(file => basename(file)));

for (const file of readdirSync(OUT)) {
  if (named.has(file)) continue;
  problems.push(
    `extension/icons/${file} is not named by the manifest, and build-store-package.mjs ` +
    'copies that directory whole — it would ship to every installation as dead weight.');
}

// The toolbar and the management page must not be able to show different pictures.
const [, identity] = lists[0];
const [, toolbar] = lists[1];
if (identity && toolbar && JSON.stringify(identity) !== JSON.stringify(toolbar)) {
  problems.push('manifest.json: icons and action.default_icon name different files — the toolbar and the management page would show different marks');
}

// ============================================ 3: the mark is in the pixels, not just the plate

for (const size of SIZES) {
  const { rows } = rendered.get(size);

  let opaque = 0;
  let mark = 0;
  for (const row of rows) {
    for (let x = 0; x < size; x++) {
      if (row[x * 4 + 3] <= 10) continue;
      opaque++;
      // The stroke is the light half of a two-colour icon. Anything this bright is not
      // the plate, whatever the plate's colour becomes.
      if (row[x * 4] > 160 && row[x * 4 + 1] > 160 && row[x * 4 + 2] > 160) mark++;
    }
  }

  if (opaque === 0) {
    problems.push(`icon${size}.png renders fully transparent`);
    continue;
  }

  // A plate alone would land near 100% opaque and 0% light. The floor is deliberately
  // low — the mark is a thin stroke, about 8-9% of the square at these sizes — but a
  // mark that has thinned to nothing crosses it long before the eye forgives it.
  const pct = (mark * 100) / (size * size);
  if (pct < 4) {
    problems.push(`icon${size}.png is ${pct.toFixed(1)}% stroke — the mark has thinned to a plate`);
  }
}

// ============================================ 4: the inline copies are the same mark

/*
  The header of both pages draws the mark inline rather than loading a PNG — no request,
  crisp at any zoom. The cost is that the geometry now exists in three files, and the
  two copies are the kind that rot silently: the icon gets redrawn, the toolbar updates,
  and the mark next to the word "Viblyy" stays whatever it was. That happened. Both copies
  sat on the three-bar mark and its indigo plate long enough to ship in a package.

  So the copies are held against the source here — shape for shape, colour for colour.
  Not a picture comparison: the point is that nobody can change the icon and leave a
  page behind, and an attribute-level check says exactly which page and which attribute.
*/

const shapeOf = (svg) => {
  const rect = svg.match(/<rect\b[^>]*>/);
  const path = svg.match(/<path\b[^>]*>/s);
  if (!rect || !path) return null;
  const pick = (tag, names) => names.map((n) => {
    const m = tag.match(new RegExp(`\\b${n}="([^"]*)"`));
    // Whitespace inside path data is free to differ; the numbers are not.
    return `${n}=${m ? m[1].replace(/\s+/g, ' ').trim() : '(absent)'}`;
  }).join(' ');
  return {
    rect: pick(rect[0], ['width', 'height', 'rx', 'fill']),
    path: pick(path[0], ['d', 'stroke', 'stroke-width', 'stroke-linecap', 'stroke-linejoin']),
  };
};

const source = shapeOf(readFileSync(SVG, 'utf8'));
if (!source) {
  problems.push('vibly.svg no longer has one <rect> and one <path> — this test cannot read it');
} else {
  const pages = [
    ['popup.html', readFileSync(new URL('../extension/src/ui/popup.html', import.meta.url), 'utf8')],
    ['options.html', readFileSync(new URL('../extension/src/ui/options.html', import.meta.url), 'utf8')],
  ];

  for (const [name, html] of pages) {
    const inline = html.match(/<svg\b[^>]*class="brand-mark"[\s\S]*?<\/svg>/);
    if (!inline) {
      problems.push(`${name}: no svg.brand-mark — the header lost its mark, or the class was renamed`);
      continue;
    }
    const copy = shapeOf(inline[0]);
    if (!copy) {
      problems.push(`${name}: svg.brand-mark is not one <rect> plus one <path> like vibly.svg is`);
      continue;
    }
    for (const part of ['rect', 'path']) {
      if (copy[part] !== source[part]) {
        problems.push(
          `${name}: the inline ${part} has drifted from vibly.svg\n` +
          `        vibly.svg: ${source[part]}\n` +
          `        ${name.padEnd(8)}: ${copy[part]}`
        );
      }
    }
  }
}

// ============================================ the Windows app's icon

/*
  desktop/Viblyy/viblyy.ico is the exe's icon and the one in the notification area. It is
  generated like everything above, so it is held to the vector the same way: byte for
  byte. A redrawn mark that reached the extension and not the app would give one product
  two faces, and nobody looks at both on the same day.
*/
if (!existsSync(ICO.file)) {
  problems.push('desktop/Viblyy/viblyy.ico does not exist — run: node tools/build-icons.mjs');
} else if (!readFileSync(ICO.file).equals(encodeIco(side, shapes))) {
  problems.push('desktop/Viblyy/viblyy.ico is not what vibly.svg renders to — run: node tools/build-icons.mjs');
}

// ============================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log(
  `OK — ${SIZES.length} icons match vibly.svg byte for byte, the store's listing icon ` +
  `matches it at a ${LISTING.pad} px inset, the ${TILES.length} promotional tiles ` +
  `(${TILES.map((t) => `${t.w}x${t.h}`).join(', ')}) match it on an opaque ground with no ` +
  'alpha channel, both inline copies match it, the Windows app icon matches it, the manifest agrees, and the mark renders ' +
  'at every size');
process.exit(0);
