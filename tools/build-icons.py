#!/usr/bin/env python3
"""
Flow — generates the extension's PNG icons from extension/icons/flow.svg.

The Chrome Web Store requires PNG and the manifest cannot point at an SVG. The source
is still vector: the PNGs are build artefacts that happen to be tracked — they have to
sit in the repo because the extension is loaded unpacked, but they must never be edited
by hand. Change flow.svg and re-run this.

The geometry is read from the SVG rather than repeated here. Two sets of coordinates
to keep in sync is one place to forget, and the icon would drift apart between the
source and what is actually shown.

No image toolchain is required, and deliberately no browser either: Chromium exists in
the environment but renders nothing under headless here — even an all-red div gave a
blank screenshot, which is a failure that looks like a working build. The rasterisation
below is deterministic and dependency-free instead.

Every size is rasterised from the vector with coverage, not by scaling down the 128.
Scaling down a finished raster softens the edges, and 16 px is the size that decides —
it is the one the user sees in the toolbar.

Run:  python3 tools/build-icons.py
"""

import re
import struct
import sys
import zlib
from pathlib import Path

SIZES = (16, 32, 48, 128)
SAMPLES = 8  # per axis, i.e. 64 points per pixel

ROOT = Path(__file__).resolve().parent.parent
SVG = ROOT / "extension" / "icons" / "flow.svg"
OUT = ROOT / "extension" / "icons"


def parse_svg(text):
    """Extracts the viewBox and the rectangles. The SVG is ours and deliberately simple."""
    box = re.search(r'viewBox="0 0 (\d+) (\d+)"', text)
    if not box:
        sys.exit("flow.svg has no viewBox starting at 0 0")
    side = int(box.group(1))
    if side != int(box.group(2)):
        sys.exit("the icon is assumed to be square")

    rects = []
    fill = None
    for token in re.finditer(r"<g\b[^>]*>|</g>|<rect\b[^>]*/?>", text):
        tag = token.group(0)
        if tag.startswith("</g"):
            fill = None
        elif tag.startswith("<g"):
            m = re.search(r'fill="([^"]+)"', tag)
            fill = m.group(1) if m else None
        else:
            def num(name, default=0.0):
                m = re.search(rf'\b{name}="([\d.]+)"', tag)
                return float(m.group(1)) if m else default

            own = re.search(r'fill="([^"]+)"', tag)
            colour = own.group(1) if own else fill
            if colour is None:
                sys.exit(f"rect without fill: {tag}")
            rects.append({
                "x": num("x"), "y": num("y"),
                "w": num("width"), "h": num("height"),
                "r": num("rx"), "fill": parse_colour(colour),
            })

    if not rects:
        sys.exit("found no rectangles in flow.svg")
    return side, rects


def parse_colour(text):
    text = text.strip().lstrip("#")
    if len(text) == 3:
        text = "".join(c * 2 for c in text)
    if len(text) != 6:
        sys.exit(f"can only read hex colours, not {text!r}")
    return tuple(int(text[i:i + 2], 16) for i in (0, 2, 4))


def inside(px, py, r):
    """Rounded rectangle: shrink the box by the radius and measure the distance to the corner core."""
    dx = abs(px - (r["x"] + r["w"] / 2)) - (r["w"] / 2 - r["r"])
    dy = abs(py - (r["y"] + r["h"] / 2)) - (r["h"] / 2 - r["r"])
    if dx <= 0 and dy <= 0:
        return True
    dx = max(dx, 0.0)
    dy = max(dy, 0.0)
    return dx * dx + dy * dy <= r["r"] * r["r"]


def render(size, side, rects):
    scale = side / size
    step = 1.0 / SAMPLES
    total = SAMPLES * SAMPLES
    rows = []

    for py in range(size):
        row = bytearray()
        for px in range(size):
            # Coverage per rectangle: how much of the pixel it fills.
            cover = [0] * len(rects)
            for sy in range(SAMPLES):
                v = (py + (sy + 0.5) * step) * scale
                for sx in range(SAMPLES):
                    u = (px + (sx + 0.5) * step) * scale
                    for i, r in enumerate(rects):
                        if inside(u, v, r):
                            cover[i] += 1

            # Paint in document order: later rectangles sit on top of earlier ones.
            acc_r = acc_g = acc_b = 0.0
            alpha = 0.0
            for i, r in enumerate(rects):
                a = cover[i] / total
                if a == 0.0:
                    continue
                cr, cg, cb = r["fill"]
                acc_r = cr * a + acc_r * (1 - a)
                acc_g = cg * a + acc_g * (1 - a)
                acc_b = cb * a + acc_b * (1 - a)
                alpha = a + alpha * (1 - a)

            row += bytes((round(acc_r), round(acc_g), round(acc_b), round(alpha * 255)))
        rows.append(bytes(row))
    return rows


def write_png(path, size, rows):
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    path.write_bytes(
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw, 9))
        + chunk(b"IEND", b"")
    )


def main():
    if not SVG.exists():
        sys.exit(f"saknar {SVG}")
    side, rects = parse_svg(SVG.read_text(encoding="utf-8"))

    for size in SIZES:
        rows = render(size, side, rects)
        path = OUT / f"icon{size}.png"
        write_png(path, size, rows)

        # An empty file is the failure this kind of script most often produces, and it
        # looks like a successful build. Count the pixels instead of hoping.
        opaque = sum(1 for row in rows for x in range(size) if row[x * 4 + 3] > 10)
        if opaque == 0:
            sys.exit(f"{path.name} came out fully transparent — the build is broken")
        print(f"{path.name:14} {size:>3}×{size:<3} {opaque * 100 // (size * size):>3}% covered")

    print(f"done — {OUT}")


if __name__ == "__main__":
    main()
