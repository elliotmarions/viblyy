#!/usr/bin/env node
/**
 * Viblyy — generates the extension's PNG icons from tools/vibly.svg.
 *
 * The Chrome Web Store requires PNG and the manifest cannot point at an SVG. The source
 * is still vector: the PNGs are build artefacts that happen to be tracked — they have to
 * sit in the repo because the extension is loaded unpacked, but they must never be edited
 * by hand. Change vibly.svg and re-run this.
 *
 * The geometry is read from the SVG rather than repeated here. Two sets of coordinates
 * to keep in sync is one place to forget, and the icon would drift apart between the
 * source and what is actually shown.
 *
 * Node rather than Python, which is what this was until the mark became a stroked path.
 * Two reasons, and the second decided it: the old rasteriser understood <rect> and
 * nothing else, so it had to be rewritten either way — and every other tool in tools/ is
 * already .mjs on the Node the workflow installs, while Python is not installed on the
 * machine the icons actually get rebuilt on. A build step you cannot run is one that rots.
 *
 * No image toolchain is required, and deliberately no browser either: Chromium exists in
 * the environment but renders nothing under headless here — even an all-red div gave a
 * blank screenshot, which is a failure that looks like a working build. The rasterisation
 * below is deterministic and dependency-free instead.
 *
 * Every size is rasterised from the vector with coverage, not by scaling down the 128.
 * Scaling down a finished raster softens the edges, and 16 px is the size that decides —
 * it is the one the user sees in the toolbar.
 *
 * A stroke is drawn as distance, not as an outline: a point is painted when it lies
 * within half the stroke width of the path. Round caps and round joins are what that
 * definition gives for free, which is also exactly what the mark asks for — an outline
 * solver would be more code and would have to special-case both.
 *
 * Run:  node tools/build-icons.mjs
 */

import { deflateSync } from "node:zlib";
import { writeFileSync, readFileSync, existsSync, mkdirSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join, basename, resolve } from "node:path";

const SIZES = [16, 32, 48, 128];

/**
 * The store's listing icon, which is not one of the four above and does not live with
 * them.
 *
 * It must not sit in extension/icons/: build-store-package.mjs copies that directory
 * whole, and an icon nothing in the manifest names would ride into every user's
 * installation as dead weight. This is a marketing asset, so it goes with the other
 * marketing assets, beside the document that describes them.
 *
 * vibly.svg used to make exactly that mistake and no longer does — it is a build input,
 * so it sits here beside the tool that reads it. verify-icons.mjs now holds the general
 * rule that only manifest-named files may live in extension/icons/, so the next file to
 * drift in is caught by a check rather than by somebody happening to look.
 *
 * Google's dimensions: a 128 px canvas with the artwork at 96 and 16 px of transparency
 * on every side.
 */
const LISTING = { size: 128, art: 96, pad: 16, file: 'listing-icon-128.png' };

/**
 * The store's promotional tiles, which are further crops of the same vector.
 *
 * Google's dimensions are 440x280 for the small tile and 1400x560 for the marquee, and
 * both — alone among the assets here — must carry no alpha channel. A tile with
 * transparency is refused, so these are composited onto an opaque ground and written as
 * RGB rather than RGBA.
 *
 * Each is the icon unfolded: the plate becomes the whole field and the volume curve is
 * drawn across it at that tile's own scale. Same vector, same two colours, and no second
 * piece of artwork to keep in step with the first. Neither carries a wordmark, because
 * there is no font in this rasteriser and inventing one would put another copy of the
 * brand somewhere to rot — the store sets the name beside the tile in every placement
 * that shows it.
 *
 * They are one list and one code path rather than two blocks that differ by four
 * numbers. That is the same argument the renderer makes about itself: a second copy of
 * this would eventually disagree with the first about the mark, somewhere only an eye
 * could catch.
 *
 * `art` is the 128-unit viewBox mapped to that many pixels, and it is the only number
 * here chosen by eye. At 300 on the small tile the curve's painted extent is 262 of the
 * 440 across and 122 of the 280 down. At 720 on the marquee it is 630 of the 1400 and
 * 292 of the 560 — proportionally a smaller mark, because the marquee is 2.5:1 against
 * the small tile's 1.57:1, and matching one proportion would have broken the other. The
 * curve's own extent is about 2.15:1, which is why it sits comfortably on both.
 *
 * The offsets are derived rather than typed, so the mark cannot drift off centre. padY
 * comes out negative on the small tile because the artwork is taller than the canvas;
 * the parts of the viewBox that fall outside simply go unsampled, the same arithmetic
 * that leaves the listing icon's border empty.
 */
const TILES = [
  { w: 440, h: 280, art: 300, file: 'promo-tile-440x280.png' },
  { w: 1400, h: 560, art: 720, file: 'marquee-tile-1400x560.png' },
  // The Microsoft Store's own: 1:1 box art (its main logo on Windows 10/11 when there is
  // no poster) and 9:16 poster art, both at the larger of the sizes it lists.
  { w: 2160, h: 2160, art: 1500, file: 'msstore-box-art-2160.png' },
  { w: 1440, h: 2160, art: 1100, file: 'msstore-poster-art-1440x2160.png' },
].map((t) => ({ ...t, padX: (t.w - t.art) / 2, padY: (t.h - t.art) / 2 }));
const SAMPLES = 8; // per axis, i.e. 64 points per pixel
const FLATTEN = 24; // line segments per cubic

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SVG = join(ROOT, "tools", "vibly.svg");
const OUT = join(ROOT, "extension", "icons");
const STORE = join(ROOT, "store");

/**
 * The Windows app's icon: the exe's own icon and the one in the notification area.
 *
 * Every size Windows asks for at the common scale factors, each rasterised from the vector
 * like the toolbar icons. The tray is 16 px at 100 %, 20 at 125 %, 24 at 150 % and 32 at
 * 200 %; Explorer and the taskbar take 32, 48 and 256. A size missing here is one Windows
 * scales from its neighbour, and that is the blur this file exists to avoid.
 *
 * The small sizes are stored as uncompressed bitmaps and only 256 as PNG. Windows reads
 * PNG at any size, but System.Drawing's Icon — which the tray loads through — does not
 * read a PNG frame reliably, and the tray is the size that is looked at all day.
 */
const ICO = {
  sizes: [16, 20, 24, 32, 40, 48, 64, 256],
  png: 256,
  file: join(ROOT, "desktop", "Viblyy", "viblyy.ico"),
};

/**
 * The MSIX package's logos (desktop/Package/Assets), which the Store and Windows show for
 * the installed app: the Start menu tile (150), the app list and taskbar (44, and the
 * target sizes Windows picks for the taskbar and Explorer), and the Store's own (50).
 * The target sizes are "altform-unplated", so Windows draws the mark itself rather than
 * on a coloured plate of its own; the plate is already in the mark.
 */
const MSIX = {
  dir: join(ROOT, "desktop", "Package", "Assets"),
  files: [
    ["Square150x150Logo.png", 150],
    ["Square44x44Logo.png", 44],
    ["StoreLogo.png", 50],
    ...[16, 24, 32, 48, 256].map((t) => [`Square44x44Logo.targetsize-${t}_altform-unplated.png`, t]),
  ],
};

/**
 * The macOS app's icons (desktop/Viblyy.Mac/Assets). The app icon at 1024, which
 * tools/pack-macos.sh turns into an .icns with sips and iconutil on the Mac runner; the mark
 * sits at 824 of 1024, the margin Apple's icon grid keeps around a macOS app icon. And the
 * menu bar's icon at 36, the 18-point bar at twice the pixels.
 */
const MAC = {
  dir: join(ROOT, "desktop", "Viblyy.Mac", "Assets"),
  icon: { size: 1024, art: 824, pad: 100, file: "AppIcon-1024.png" },
  tray: { size: 36, file: "TrayIcon.png" },
};

function die(message) {
  console.error(message);
  process.exit(1);
}

function parseColour(text) {
  let hex = text.trim().replace(/^#/, "");
  if (hex.length === 3) hex = [...hex].map((c) => c + c).join("");
  if (hex.length !== 6) die(`can only read hex colours, not ${JSON.stringify(text)}`);
  return [0, 2, 4].map((i) => parseInt(hex.slice(i, i + 2), 16));
}

function attr(tag, name) {
  const m = tag.match(new RegExp(`\\b${name}="([^"]*)"`));
  return m ? m[1] : null;
}

function num(tag, name, fallback = 0) {
  const value = attr(tag, name);
  return value === null ? fallback : parseFloat(value);
}

/** Cubic bezier flattened to points. Uniform steps: our curves are short and gentle. */
function flattenCubic(p0, c0, c1, p1, out) {
  for (let i = 1; i <= FLATTEN; i++) {
    const t = i / FLATTEN;
    const u = 1 - t;
    const a = u * u * u;
    const b = 3 * u * u * t;
    const c = 3 * u * t * t;
    const d = t * t * t;
    out.push([
      a * p0[0] + b * c0[0] + c * c1[0] + d * p1[0],
      a * p0[1] + b * c0[1] + c * c1[1] + d * p1[1],
    ]);
  }
}

/** Absolute M/L/C only — the SVG is ours and deliberately simple. */
function parsePath(d) {
  const tokens = d.trim().match(/[MLC]|-?[\d.]+/g) || [];
  const points = [];
  let index = 0;
  let command = null;
  let cursor = null;

  const take = () => {
    const value = parseFloat(tokens[index++]);
    if (Number.isNaN(value)) die(`could not read a number in the path data near token ${index}`);
    return value;
  };

  while (index < tokens.length) {
    if (/^[MLC]$/.test(tokens[index])) {
      command = tokens[index++];
      continue;
    }
    if (command === "M" || command === "L") {
      cursor = [take(), take()];
      points.push(cursor);
    } else if (command === "C") {
      if (!cursor) die("the path starts with C before any M");
      const c0 = [take(), take()];
      const c1 = [take(), take()];
      const p1 = [take(), take()];
      flattenCubic(cursor, c0, c1, p1, points);
      cursor = p1;
    } else {
      die("only the M, L and C path commands are handled");
    }
  }
  if (points.length < 2) die("the path has fewer than two points");

  const segments = [];
  for (let i = 0; i + 1 < points.length; i++) segments.push([points[i], points[i + 1]]);
  return segments;
}

function parseSvg(text) {
  const box = text.match(/viewBox="0 0 (\d+) (\d+)"/);
  if (!box) die("vibly.svg has no viewBox starting at 0 0");
  const side = parseInt(box[1], 10);
  if (side !== parseInt(box[2], 10)) die("the icon is assumed to be square");

  const shapes = [];
  let groupFill = null;

  for (const match of text.matchAll(/<g\b[^>]*>|<\/g>|<rect\b[^>]*?\/?>|<path\b[^>]*?\/?>/gs)) {
    const tag = match[0];

    if (tag.startsWith("</g")) {
      groupFill = null;
      continue;
    }
    if (tag.startsWith("<g")) {
      groupFill = attr(tag, "fill");
      continue;
    }

    if (tag.startsWith("<rect")) {
      const colour = attr(tag, "fill") ?? groupFill;
      if (colour === null || colour === "none") die(`rect without a usable fill: ${tag}`);
      shapes.push({
        kind: "rect",
        x: num(tag, "x"),
        y: num(tag, "y"),
        w: num(tag, "width"),
        h: num(tag, "height"),
        r: num(tag, "rx"),
        fill: parseColour(colour),
      });
      continue;
    }

    const stroke = attr(tag, "stroke");
    if (!stroke || stroke === "none") die("a path has no stroke, and only stroked paths are drawn");
    const width = num(tag, "stroke-width", 0);
    if (!(width > 0)) die("a path has no positive stroke-width");
    const cap = attr(tag, "stroke-linecap");
    if (cap !== "round") die(`only round caps are implemented, not ${JSON.stringify(cap)}`);
    const d = attr(tag, "d");
    if (!d) die("a path has no d attribute");
    shapes.push({
      kind: "stroke",
      segments: parsePath(d),
      half: width / 2,
      fill: parseColour(stroke),
    });
  }

  if (!shapes.length) die("found no shapes in vibly.svg");
  return { side, shapes };
}

/** Rounded rectangle: shrink the box by the radius and measure the distance to the corner core. */
function inRect(px, py, s) {
  let dx = Math.abs(px - (s.x + s.w / 2)) - (s.w / 2 - s.r);
  let dy = Math.abs(py - (s.y + s.h / 2)) - (s.h / 2 - s.r);
  if (dx <= 0 && dy <= 0) return true;
  dx = dx > 0 ? dx : 0;
  dy = dy > 0 ? dy : 0;
  return dx * dx + dy * dy <= s.r * s.r;
}

/** Within half the stroke width of any segment — this is what makes caps and joins round. */
function inStroke(px, py, s) {
  const limit = s.half * s.half;
  for (const segment of s.segments) {
    const ax = segment[0][0];
    const ay = segment[0][1];
    const bx = segment[1][0];
    const by = segment[1][1];
    if (px < Math.min(ax, bx) - s.half || px > Math.max(ax, bx) + s.half) continue;
    if (py < Math.min(ay, by) - s.half || py > Math.max(ay, by) + s.half) continue;
    const vx = bx - ax;
    const vy = by - ay;
    const length = vx * vx + vy * vy;
    let t = length === 0 ? 0 : ((px - ax) * vx + (py - ay) * vy) / length;
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    const dx = px - (ax + t * vx);
    const dy = py - (ay + t * vy);
    if (dx * dx + dy * dy <= limit) return true;
  }
  return false;
}

function covers(px, py, s) {
  return s.kind === "rect" ? inRect(px, py, s) : inStroke(px, py, s);
}

/**
 * Could this shape paint anywhere inside the box u0..u1, v0..v1? Conservative: it may say
 * yes and be wrong, never no and be wrong, so the picture is unchanged either way.
 *
 * This exists because of the marquee tile. At 1400x560 the sampler would otherwise take
 * 64 points in every one of 784,000 pixels and walk all 74 flattened segments at each —
 * about twenty seconds, paid twice on every run of the gate, to establish that most of a
 * promotional tile is empty field. Asked once per pixel instead of once per sample, the
 * same question skips those pixels whole.
 *
 * The segment test is the one already inside inStroke, so it cannot disagree with it.
 */
function touches(u0, v0, u1, v1, s) {
  if (s.kind === "rect") {
    return !(u1 < s.x || u0 > s.x + s.w || v1 < s.y || v0 > s.y + s.h);
  }
  for (const [a, b] of s.segments) {
    if (u1 < Math.min(a[0], b[0]) - s.half || u0 > Math.max(a[0], b[0]) + s.half) continue;
    if (v1 < Math.min(a[1], b[1]) - s.half || v0 > Math.max(a[1], b[1]) + s.half) continue;
    return true;
  }
  return false;
}

/**
 * `art`, the two offsets and `ground` exist for the two store assets and change nothing
 * for the four toolbar sizes, which pass none of them.
 *
 * The toolbar wants the mark full-bleed: Chrome draws it in a slot it has already sized,
 * and a margin baked into the file is a smaller icon beside everyone else's. The store's
 * listing grid wants the opposite — 128 px of canvas with the artwork at 96 and 16 px of
 * transparency around it — because the grid adds its own frame and shadow, and a
 * full-bleed square collides with them. Same vector, two crops, and neither can serve
 * both places.
 *
 * The padding needs no clipping. A pixel in the border maps outside the SVG's viewBox,
 * and nothing there covers it, so it stays at alpha 0 by the same arithmetic that draws
 * the rest. That is checked rather than assumed — verify-icons.mjs measures the ring.
 *
 * The canvas is width x height rather than one number because the promotional tile is
 * 440x280. A second rasteriser for the wide asset was the obvious alternative and the
 * wrong one: it is the same vector, and two renderers would eventually disagree about it
 * somewhere only an eye could catch. `ground` is what makes that asset opaque — every
 * shape composites over it instead of over transparency.
 */
function render(width, height, side, shapes, { art = width, padX = 0, padY = 0, ground = null } = {}) {
  const scale = side / art;
  const step = 1 / SAMPLES;
  const total = SAMPLES * SAMPLES;
  const rows = [];

  for (let py = 0; py < height; py++) {
    const row = Buffer.alloc(width * 4);
    for (let px = 0; px < width; px++) {
      // Coverage per shape: how much of the pixel it fills.
      const cover = new Array(shapes.length).fill(0);

      // The pixel's own box in the SVG's coordinates. A shape that cannot reach it is
      // not sampled at all — see touches().
      const u0 = (px - padX) * scale;
      const u1 = (px + 1 - padX) * scale;
      const v0 = (py - padY) * scale;
      const v1 = (py + 1 - padY) * scale;
      const near = [];
      for (let i = 0; i < shapes.length; i++) {
        if (touches(u0, v0, u1, v1, shapes[i])) near.push(i);
      }

      for (let sy = 0; sy < SAMPLES; sy++) {
        const v = (py - padY + (sy + 0.5) * step) * scale;
        for (let sx = 0; sx < SAMPLES; sx++) {
          const u = (px - padX + (sx + 0.5) * step) * scale;
          for (const i of near) {
            if (covers(u, v, shapes[i])) cover[i]++;
          }
        }
      }

      // Paint in document order: later shapes sit on top of earlier ones.
      let r = ground ? ground[0] : 0;
      let g = ground ? ground[1] : 0;
      let b = ground ? ground[2] : 0;
      let alpha = ground ? 1 : 0;
      for (let i = 0; i < shapes.length; i++) {
        const a = cover[i] / total;
        if (a === 0) continue;
        const fill = shapes[i].fill;
        r = fill[0] * a + r * (1 - a);
        g = fill[1] * a + g * (1 - a);
        b = fill[2] * a + b * (1 - a);
        alpha = a + alpha * (1 - a);
      }

      row[px * 4] = Math.round(r);
      row[px * 4 + 1] = Math.round(g);
      row[px * 4 + 2] = Math.round(b);
      row[px * 4 + 3] = Math.round(alpha * 255);
    }
    rows.push(row);
  }
  return rows;
}

// Written out rather than taken from zlib so the script does not depend on which Node
// minor first exported zlib.crc32.
const CRC_TABLE = (() => {
  const table = new Int32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    table[n] = c;
  }
  return table;
})();

function crc32(buffer) {
  let c = 0xffffffff;
  for (const byte of buffer) c = CRC_TABLE[(c ^ byte) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

/**
 * `alpha: false` writes colour type 2 (RGB) instead of 6 (RGBA), for the promotional
 * tile — the store refuses one with an alpha channel. `rows` is RGBA either way; the
 * channel is dropped here rather than in the renderer, so there is still exactly one
 * pixel format in flight and only the file on disk differs.
 */
function encodePng(width, height, rows, { alpha = true } = {}) {
  const channels = alpha ? 4 : 3;
  const raw = Buffer.concat(rows.map((row) => {
    const line = Buffer.alloc(1 + width * channels); // the leading zero is the filter byte
    for (let x = 0; x < width; x++) {
      line[1 + x * channels] = row[x * 4];
      line[1 + x * channels + 1] = row[x * 4 + 1];
      line[1 + x * channels + 2] = row[x * 4 + 2];
      if (alpha) line[1 + x * channels + 3] = row[x * 4 + 3];
    }
    return line;
  }));

  const chunk = (kind, data) => {
    const body = Buffer.concat([Buffer.from(kind, "ascii"), data]);
    const length = Buffer.alloc(4);
    length.writeUInt32BE(data.length);
    const crc = Buffer.alloc(4);
    crc.writeUInt32BE(crc32(body));
    return Buffer.concat([length, body, crc]);
  };

  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(width, 0);
  ihdr.writeUInt32BE(height, 4);
  ihdr[8] = 8; // bit depth
  ihdr[9] = alpha ? 6 : 2; // colour type: RGBA, or RGB when the alpha channel is dropped
  // compression, filter and interlace all stay 0

  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk("IHDR", ihdr),
    chunk("IDAT", deflateSync(raw, { level: 9 })),
    chunk("IEND", Buffer.alloc(0)),
  ]);
}

/**
 * An .ico with one frame per size: a PNG for `ICO.png`, a 32-bit bitmap for the rest.
 *
 * The bitmap frame is what the format has always been: a BITMAPINFOHEADER whose height is
 * doubled (the colour rows and the mask rows are counted together), the pixels bottom-up
 * in BGRA, and then a 1-bit AND mask. With 32-bit colour the alpha channel decides and the
 * mask is ignored, but it must still be there and the right length, or some readers
 * reject the frame.
 */
function encodeIco(side, shapes) {
  const frames = ICO.sizes.map((size) => {
    const rows = render(size, size, side, shapes);
    if (size === ICO.png) return { size, data: encodePng(size, size, rows) };

    const header = Buffer.alloc(40);
    header.writeUInt32LE(40, 0);
    header.writeInt32LE(size, 4);
    header.writeInt32LE(size * 2, 8);
    header.writeUInt16LE(1, 12); // planes
    header.writeUInt16LE(32, 14); // bits per pixel
    // compression 0 (BI_RGB); the image size may be 0 for it, the rest stays 0

    const pixels = Buffer.alloc(size * size * 4);
    for (let y = 0; y < size; y++) {
      const row = rows[size - 1 - y];
      for (let x = 0; x < size; x++) {
        const at = (y * size + x) * 4;
        pixels[at] = row[x * 4 + 2];
        pixels[at + 1] = row[x * 4 + 1];
        pixels[at + 2] = row[x * 4];
        pixels[at + 3] = row[x * 4 + 3];
      }
    }
    const maskStride = Math.ceil(size / 32) * 4; // each mask row is padded to 4 bytes
    const mask = Buffer.alloc(maskStride * size);
    return { size, data: Buffer.concat([header, pixels, mask]) };
  });

  const directory = Buffer.alloc(6 + 16 * frames.length);
  directory.writeUInt16LE(0, 0);
  directory.writeUInt16LE(1, 2); // 1 = icon
  directory.writeUInt16LE(frames.length, 4);
  let offset = directory.length;
  frames.forEach(({ size, data }, i) => {
    const at = 6 + 16 * i;
    directory[at] = size >= 256 ? 0 : size; // 0 means 256
    directory[at + 1] = size >= 256 ? 0 : size;
    directory.writeUInt16LE(1, at + 4); // planes
    directory.writeUInt16LE(32, at + 6); // bits per pixel
    directory.writeUInt32LE(data.length, at + 8);
    directory.writeUInt32LE(offset, at + 12);
    offset += data.length;
  });
  return Buffer.concat([directory, ...frames.map((f) => f.data)]);
}

// Exported so verify-icons.mjs can render the SVG in memory and compare the result with
// the tracked PNGs. That test is the reason encodePng returns a buffer rather than
// writing one: a check that had to write first could only ever confirm what it had just
// overwritten, which is not a check.
export { parseSvg, render, encodePng, encodeIco, SIZES, SVG, OUT, LISTING, TILES, ICO, MSIX };

function main() {
  if (!existsSync(SVG)) die(`missing ${SVG}`);
  const { side, shapes } = parseSvg(readFileSync(SVG, "utf8"));

  for (const size of SIZES) {
    const rows = render(size, size, side, shapes);
    const path = join(OUT, `icon${size}.png`);
    writeFileSync(path, encodePng(size, size, rows));

    // An empty file is the failure this kind of script most often produces, and it
    // looks like a successful build. Count the pixels instead of hoping.
    let opaque = 0;
    for (const row of rows) {
      for (let x = 0; x < size; x++) if (row[x * 4 + 3] > 10) opaque++;
    }
    if (opaque === 0) die(`${basename(path)} came out fully transparent — the build is broken`);

    // The mark is the light stroke, not the plate. A plate that renders on its own is the
    // other blank build: the file is full, the icon says nothing. Count it separately.
    let mark = 0;
    for (const row of rows) {
      for (let x = 0; x < size; x++) {
        const light = row[x * 4] > 160 && row[x * 4 + 1] > 160 && row[x * 4 + 2] > 160;
        if (row[x * 4 + 3] > 10 && light) mark++;
      }
    }
    if (mark === 0) die(`${basename(path)} has a plate but no stroke — the build is broken`);

    const pct = (n) => String(Math.floor((n * 100) / (size * size))).padStart(3);
    const name = `icon${size}.png`.padEnd(14);
    console.log(`${name} ${String(size).padStart(3)}x${String(size).padEnd(3)} ${pct(opaque)}% covered, ${pct(mark)}% stroke`);
  }

  // The listing icon, on its own because it is a different asset for a different surface
  // and the loop above is about the toolbar. Same vector, same rasteriser, inset.
  const listing = render(LISTING.size, LISTING.size, side, shapes, {
    art: LISTING.art, padX: LISTING.pad, padY: LISTING.pad,
  });
  mkdirSync(STORE, { recursive: true });
  writeFileSync(join(STORE, LISTING.file), encodePng(LISTING.size, LISTING.size, listing));

  // The border is the whole reason this file exists, so it is counted rather than
  // trusted. A ring that came out opaque would be a full-bleed icon under a name that
  // promises padding — and it would be found in the listing grid, weeks later.
  let inBorder = 0;
  for (let y = 0; y < LISTING.size; y++) {
    for (let x = 0; x < LISTING.size; x++) {
      const edge = x < LISTING.pad || y < LISTING.pad
        || x >= LISTING.size - LISTING.pad || y >= LISTING.size - LISTING.pad;
      if (edge && listing[y][x * 4 + 3] !== 0) inBorder++;
    }
  }
  if (inBorder) die(`${LISTING.file} paints ${inBorder} pixels in the 16 px border — the inset is wrong`);

  console.log(`${LISTING.file}  ${LISTING.size}x${LISTING.size} with the mark at ${LISTING.art}, border clean`);

  // The promotional tiles. The plate is pulled out of the vector to serve as the ground
  // and the stroke is drawn over it, rather than rendering the icon whole — a plate
  // painted onto a field of its own colour is an invisible rectangle, and a tile would
  // come out as the curve floating on nothing.
  const plate = shapes.find((s) => s.kind === 'rect');
  if (!plate) die('vibly.svg has no filled rect, so the tiles have no ground colour to take');
  const curve = shapes.filter((s) => s.kind === 'stroke');
  if (!curve.length) die('vibly.svg has no stroked path, so the tiles would be bare rectangles');

  for (const tile of TILES) {
    const rows = render(tile.w, tile.h, side, curve, {
      art: tile.art, padX: tile.padX, padY: tile.padY, ground: plate.fill,
    });
    writeFileSync(join(STORE, tile.file), encodePng(tile.w, tile.h, rows, { alpha: false }));

    // Three ways this writes a file that is wrong: a hole in the ground, which is the
    // rejection; a tile with no curve on it; and a curve scaled up until it has eaten
    // the field. Counted here, because all three produce a full and valid PNG.
    let clear = 0;
    let stroke = 0;
    for (let y = 0; y < tile.h; y++) {
      for (let x = 0; x < tile.w; x++) {
        if (rows[y][x * 4 + 3] !== 255) clear++;
        if (rows[y][x * 4] > 160 && rows[y][x * 4 + 1] > 160 && rows[y][x * 4 + 2] > 160) stroke++;
      }
    }
    if (clear) die(`${tile.file} has ${clear} pixels that are not fully opaque — the store refuses a tile with alpha`);
    const curvePct = (stroke * 100) / (tile.w * tile.h);
    if (curvePct < 2) die(`${tile.file} is ${curvePct.toFixed(1)}% curve — the mark did not render`);
    if (curvePct > 40) die(`${tile.file} is ${curvePct.toFixed(1)}% curve — the mark has swallowed the field`);

    console.log(`${tile.file} ${tile.w}x${tile.h} ${curvePct.toFixed(1)}% curve, opaque, no alpha channel`);
  }
  writeFileSync(ICO.file, encodeIco(side, shapes));
  console.log(`viblyy.ico     ${ICO.sizes.join(", ")} px, ${ICO.png} as PNG`);

  mkdirSync(MSIX.dir, { recursive: true });
  for (const [file, size] of MSIX.files) {
    const rows = render(size, size, side, shapes);
    let opaque = 0;
    for (const row of rows) for (let x = 0; x < size; x++) if (row[x * 4 + 3] > 10) opaque++;
    if (opaque === 0) die(`${file} came out fully transparent — the build is broken`);
    writeFileSync(join(MSIX.dir, file), encodePng(size, size, rows));
  }
  console.log(`MSIX assets    ${MSIX.files.length} logos`);

  mkdirSync(MAC.dir, { recursive: true });
  {
    const { size, art, pad, file } = MAC.icon;
    writeFileSync(join(MAC.dir, file), encodePng(size, size, render(size, size, side, shapes, { art, padX: pad, padY: pad })));
    const tray = MAC.tray;
    writeFileSync(join(MAC.dir, tray.file), encodePng(tray.size, tray.size, render(tray.size, tray.size, side, shapes)));
  }
  console.log(`macOS assets   ${MAC.icon.file}, ${MAC.tray.file}`);

  console.log(`done — ${OUT}`);
  console.log(`     — ${STORE}`);
  console.log(`     — ${dirname(ICO.file)}`);
  console.log(`     — ${MSIX.dir}`);
  console.log(`     — ${MAC.dir}`);
}

// Only when run, not when imported: verify-icons.mjs imports this file, and a build that
// fired on import would rewrite the very files that test exists to check.
if (process.argv[1] && fileURLToPath(import.meta.url) === resolve(process.argv[1])) main();
