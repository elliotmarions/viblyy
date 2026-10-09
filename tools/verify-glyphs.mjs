/**
 * That the glyphs are Viblyy's own, that the three places which draw them draw the same
 * ones, and that the Windows app can read every one of them.
 *
 * The glyphs are path data on a square of 16, a line of 1.4 with round ends — drawn for
 * Viblyy, not taken from an icon font or a library. They are written out three times,
 * because three things draw them and none can read another's file: the Windows app
 * (desktop/Viblyy/Ui/Theme.cs, `Glyph`), the Mac app (desktop/Viblyy.Mac/Ui/Icons.cs) and
 * the extension's two pages (the `<symbol>` sprites in popup.html and options.html). Copies
 * rot, and a redrawn glyph that reached one of them would give one product two faces.
 *
 * Five claims:
 *
 * 1. A glyph with the same name in the Windows app and the Mac app is the same path.
 *
 * 2. A symbol in a page's sprite that has a namesake in the apps (`g-volume-low` is
 *    `VolumeLow`) is the same path, and a symbol both pages have is the same in both.
 *
 * 3. Every glyph is written in what the Windows app's reader knows (`PathData` in
 *    desktop/Viblyy/Ui/Controls.cs): M L H V C A Z, either case, arcs of circles only, and
 *    every segment naming its command.
 *    Avalonia and a browser read all of SVG's path grammar and GDI+ reads none of it, so
 *    the reader is small and its limits are held here, where a path can be tried without
 *    a Windows machine. A path it could not read would throw while a window paints.
 *
 * 4. Every glyph's ink — the line's half width counted in — stays inside its square. One
 *    that ran over would be cut on Windows, where a glyph is clipped to its control.
 *
 * 5. The Windows app names no icon font and no character from a font's private use area.
 *    That is where its glyphs came from until 2026-10-09 (Segoe Fluent Icons), and a glyph
 *    typed from a font is somebody else's drawing.
 *
 * What is deliberately NOT tested is whether a glyph is good. That is for eyes.
 *
 *   node tools/verify-glyphs.mjs
 */

import { readFileSync, readdirSync } from 'node:fs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');
const problems = [];

const WINDOWS = 'desktop/Viblyy/Ui/Theme.cs';
const MAC = 'desktop/Viblyy.Mac/Ui/Icons.cs';
const PAGES = ['extension/src/ui/popup.html', 'extension/src/ui/options.html'];

// ============================================ reading the three places

// `const string Name = "..." + Other + "...";` inside one class. A glyph is a line, and
// after a bar what is filled rather than drawn.
function constants(path, cls) {
  const source = read(path);
  const from = source.indexOf(`static class ${cls}`);
  if (from < 0) {
    problems.push(`${path}: no class ${cls} — the glyphs moved, and this test did not`);
    return new Map();
  }
  const body = source.slice(from, source.indexOf('\n}', from));
  const out = new Map();
  for (const m of body.matchAll(/const string (\w+) =([^;]+);/g)) {
    const value = m[2].split('+').map((term) => {
      const t = term.trim();
      if (t.startsWith('"')) return t.slice(1, -1);
      if (!out.has(t)) problems.push(`${path}: ${m[1]} is built from ${t}, which is not a glyph above it`);
      return out.get(t) ?? '';
    }).join('');
    out.set(m[1], value);
  }
  if (!out.size) problems.push(`${path}: class ${cls} holds no glyphs`);
  return out;
}

function symbols(path) {
  const out = new Map();
  for (const m of read(path).matchAll(/<symbol id="[gi]-([\w-]+)"[^>]*>([\s\S]*?)<\/symbol>/g)) {
    const other = m[2].match(/<(circle|rect|line|polyline|polygon|ellipse)\b/);
    if (other) {
      problems.push(`${path}: #${m[1]} draws with <${other[1]}> — a glyph is path data, so that it can be held against the apps' copy`);
      continue;
    }
    const paths = [...m[2].matchAll(/<path\b([^>]*)\/>/g)].map((p) => ({
      d: (p[1].match(/\bd="([^"]*)"/)?.[1] ?? '').replace(/\s+/g, ' ').trim(),
      filled: /\bfill="currentColor"/.test(p[1]),
    }));
    const line = paths.filter((p) => !p.filled).map((p) => p.d).join(' ');
    const fill = paths.filter((p) => p.filled).map((p) => p.d).join(' ');
    out.set(m[1], fill ? `${line}|${fill}` : line);
  }
  if (!out.size) problems.push(`${path}: no sprite of symbols`);
  return out;
}

const windows = constants(WINDOWS, 'Glyph');
const mac = constants(MAC, 'Icons');
const pages = PAGES.map((path) => [path, symbols(path)]);

// ============================================ 1: the two apps

for (const [name, path] of windows) {
  if (mac.has(name) && mac.get(name) !== path) {
    problems.push(`${name} is one path in the Windows app and another in the Mac app\n        Windows: ${path}\n        Mac    : ${mac.get(name)}`);
  }
}

// ============================================ 2: the pages

const pascal = (kebab) => kebab.replace(/(^|-)(\w)/g, (_, __, c) => c.toUpperCase());

for (const [page, sprite] of pages) {
  for (const [id, path] of sprite) {
    const theirs = windows.get(pascal(id)) ?? mac.get(pascal(id));
    if (theirs !== undefined && theirs !== path) {
      problems.push(`${page}: #${id} is not the apps' ${pascal(id)}\n        apps: ${theirs}\n        page: ${path}`);
    }
  }
}
const [[firstPage, first], [secondPage, second]] = pages;
for (const [id, path] of first) {
  if (second.has(id) && second.get(id) !== path) {
    problems.push(`#${id} is one path in ${firstPage} and another in ${secondPage}`);
  }
}

// ============================================ 3 and 4: what Windows can read, and where the ink lands

const TOKEN = /[A-Za-z]|[-+]?(?:\d+\.?\d*|\.\d+)/g;

// The centre of a circle's arc and how far round it goes, from the two ends and the two
// flags SVG gives. The same sum as `PathData.Arc` in the Windows app, kept line for line.
export function arc(x0, y0, r, large, sweep, x1, y1) {
  const dx = x1 - x0, dy = y1 - y0, chord = Math.hypot(dx, dy);
  r = Math.max(r, chord / 2);
  const off = Math.sqrt(Math.max(0, r * r - chord * chord / 4)) * (large !== sweep ? 1 : -1);
  const cx = (x0 + x1) / 2 - dy / chord * off, cy = (y0 + y1) / 2 + dx / chord * off;
  const start = Math.atan2(y0 - cy, x0 - cx);
  let turn = Math.atan2(y1 - cy, x1 - cx) - start;
  if (sweep && turn < 0) turn += 2 * Math.PI;
  if (!sweep && turn > 0) turn -= 2 * Math.PI;
  return { cx, cy, r, start, turn };
}

// The points a path passes through, near enough to say where its ink lands. Throws on
// anything the Windows reader would throw on.
export function trace(d) {
  const left = d.replace(TOKEN, '').replace(/[\s,]/g, '');
  if (left) throw new Error(`"${left}" is neither a command nor a number`);
  const tokens = d.match(TOKEN) ?? [];
  const points = [];
  let i = 0, cmd = '', x = 0, y = 0, startX = 0, startY = 0;
  const letter = (t) => /[A-Za-z]/.test(t);
  const num = () => {
    if (i >= tokens.length || letter(tokens[i])) throw new Error(`${cmd} is short of numbers`);
    return parseFloat(tokens[i++]);
  };
  while (i < tokens.length) {
    // SVG lets a command go unsaid when it repeats. The reader does not, and neither do the glyphs.
    if (!letter(tokens[i])) throw new Error(`${tokens[i]} follows ${cmd || 'nothing'} with no command of its own`);
    cmd = tokens[i++];
    const rel = cmd === cmd.toLowerCase();
    const ox = rel ? x : 0, oy = rel ? y : 0;
    switch (cmd.toUpperCase()) {
      case 'M': x = ox + num(); y = oy + num(); startX = x; startY = y; break;
      case 'L': x = ox + num(); y = oy + num(); break;
      case 'H': x = ox + num(); break;
      case 'V': y = oy + num(); break;
      case 'C': {
        const x1 = ox + num(), y1 = oy + num(), x2 = ox + num(), y2 = oy + num(), ex = ox + num(), ey = oy + num();
        for (let s = 1; s < 16; s++) {
          const t = s / 16, u = 1 - t;
          points.push([
            u * u * u * x + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * ex,
            u * u * u * y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * ey]);
        }
        x = ex; y = ey;
        break;
      }
      case 'A': {
        const rx = num(), ry = num(), rotation = num(), large = num(), sweep = num(), ex = ox + num(), ey = oy + num();
        if (rx !== ry || rotation !== 0) throw new Error('an arc of an ellipse — the Windows reader draws arcs of circles');
        if (ex === x && ey === y) throw new Error('an arc that ends where it starts');
        const a = arc(x, y, rx, large, sweep, ex, ey);
        for (let s = 1; s < 32; s++) {
          const at = a.start + a.turn * s / 32;
          points.push([a.cx + a.r * Math.cos(at), a.cy + a.r * Math.sin(at)]);
        }
        x = ex; y = ey;
        break;
      }
      case 'Z': x = startX; y = startY; break;
      default: throw new Error(`${cmd} is not a command the Windows reader knows`);
    }
    points.push([x, y]);
  }
  return points;
}

const SIDE = 16, HALF_LINE = 0.7;

function hold(where, name, glyph) {
  const [line, fill] = glyph.split('|');
  for (const [part, d, reach] of [['line', line, HALF_LINE], ['fill', fill, 0]]) {
    if (d === undefined) continue;
    let points;
    try {
      points = trace(d);
    } catch (e) {
      problems.push(`${where}: ${name}'s ${part} cannot be read by the Windows app — ${e.message}\n        ${d}`);
      continue;
    }
    if (!points.length) {
      problems.push(`${where}: ${name}'s ${part} is empty`);
      continue;
    }
    const xs = points.map((p) => p[0]), ys = points.map((p) => p[1]);
    const box = [Math.min(...xs) - reach, Math.min(...ys) - reach, Math.max(...xs) + reach, Math.max(...ys) + reach];
    if (box[0] < 0 || box[1] < 0 || box[2] > SIDE || box[3] > SIDE) {
      problems.push(`${where}: ${name}'s ${part} leaves its square of ${SIDE} — its ink runs ${box.map((n) => n.toFixed(2)).join(', ')}`);
    }
  }
}

let held = 0;
for (const [where, set] of [[WINDOWS, windows], [MAC, mac], ...pages]) {
  for (const [name, glyph] of set) {
    hold(where, name, glyph);
    held++;
  }
}

// ============================================ 5: no glyph from a font

const APP = 'desktop/Viblyy';
for (const entry of readdirSync(new URL(`../${APP}`, import.meta.url), { recursive: true, withFileTypes: true })) {
  if (!entry.isFile() || !entry.name.endsWith('.cs')) continue;
  const file = `${entry.parentPath ?? entry.path}/${entry.name}`.replace(/\\/g, '/');
  if (/\/(bin|obj)\//.test(file)) continue;
  const source = readFileSync(file, 'utf8');
  const font = source.match(/Segoe (Fluent Icons|MDL2 Assets)/);
  if (font) problems.push(`${file.slice(file.indexOf(APP))}: names the icon font "${font[0]}" — the glyphs are drawn, not typed`);
  const typed = source.match(/\\u[eE][0-9a-fA-F]{3}|\\u[fF][0-8][0-9a-fA-F]{2}|[-]/);
  if (typed) problems.push(`${file.slice(file.indexOf(APP))}: has ${JSON.stringify(typed[0])}, a character from a font's private use area`);
}

// ============================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log(
  `OK — ${windows.size} glyphs in the Windows app, ${mac.size} in the Mac app and ` +
  `${pages.map(([, s]) => s.size).join(' + ')} in the pages' sprites: namesakes are the same path, ` +
  `all ${held} can be read by the Windows app and keep their ink inside the square, and the ` +
  'Windows app takes no glyph from a font');
process.exit(0);
