#!/usr/bin/env python3
"""
Flow — genererar tilläggets PNG-ikoner ur extension/icons/flow.svg.

Chrome Web Store kräver PNG och manifestet kan inte peka på en SVG. Källan är ändå
vektor: PNG:erna är byggartefakter som råkar vara spårade — de måste ligga i repot
eftersom tillägget läses in okompakterat, men de ska aldrig redigeras för hand.
Ändra flow.svg och kör om det här.

Geometrin läses ur SVG:n i stället för att upprepas här. Två uppsättningar
koordinater som ska hållas i synk är ett ställe att glömma, och ikonen skulle glida
isär mellan källan och det som faktiskt visas.

Ingen bildkedja krävs, och avsiktligt inte heller en webbläsare: Chromium finns i
miljön men renderar ingenting under headless här — även en helröd div gav en tom
skärmdump, vilket är ett fel som ser ut som en fungerande build. Rasteriseringen
nedan är i stället deterministisk och beroendefri.

Varje storlek rastreras ur vektorn med övertäckning, inte genom att skala ned 128:an.
Nedskalning av en färdig raster mjukar upp kanterna, och 16 px är den storlek som
avgör — det är den användaren ser i verktygsfältet.

Kör:  python3 tools/build-icons.py
"""

import re
import struct
import sys
import zlib
from pathlib import Path

SIZES = (16, 32, 48, 128)
SAMPLES = 8  # per axel, alltså 64 punkter per pixel

ROOT = Path(__file__).resolve().parent.parent
SVG = ROOT / "extension" / "icons" / "flow.svg"
OUT = ROOT / "extension" / "icons"


def parse_svg(text):
    """Plockar ut viewBox och rektanglarna. SVG:n är vår egen och avsiktligt enkel."""
    box = re.search(r'viewBox="0 0 (\d+) (\d+)"', text)
    if not box:
        sys.exit("flow.svg saknar en viewBox som börjar på 0 0")
    side = int(box.group(1))
    if side != int(box.group(2)):
        sys.exit("ikonen förutsätts vara kvadratisk")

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
                sys.exit(f"rect utan fill: {tag}")
            rects.append({
                "x": num("x"), "y": num("y"),
                "w": num("width"), "h": num("height"),
                "r": num("rx"), "fill": parse_colour(colour),
            })

    if not rects:
        sys.exit("hittade inga rektanglar i flow.svg")
    return side, rects


def parse_colour(text):
    text = text.strip().lstrip("#")
    if len(text) == 3:
        text = "".join(c * 2 for c in text)
    if len(text) != 6:
        sys.exit(f"kan bara läsa hexfärger, inte {text!r}")
    return tuple(int(text[i:i + 2], 16) for i in (0, 2, 4))


def inside(px, py, r):
    """Rundad rektangel: krymp lådan med radien och mät avståndet till hörnkärnan."""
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
            # Övertäckning per rektangel: hur stor del av pixeln den fyller.
            cover = [0] * len(rects)
            for sy in range(SAMPLES):
                v = (py + (sy + 0.5) * step) * scale
                for sx in range(SAMPLES):
                    u = (px + (sx + 0.5) * step) * scale
                    for i, r in enumerate(rects):
                        if inside(u, v, r):
                            cover[i] += 1

            # Måla i dokumentordning: senare rektanglar ligger över tidigare.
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

        # En tom fil är det fel den här sortens skript oftast producerar, och den
        # ser ut som en lyckad build. Räkna pixlarna i stället för att hoppas.
        opaque = sum(1 for row in rows for x in range(size) if row[x * 4 + 3] > 10)
        if opaque == 0:
            sys.exit(f"{path.name} blev helt genomskinlig — bygget är trasigt")
        print(f"{path.name:14} {size:>3}×{size:<3} {opaque * 100 // (size * size):>3}% täckt")

    print(f"klart — {OUT}")


if __name__ == "__main__":
    main()
