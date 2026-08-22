# -*- coding: utf-8 -*-
"""
Hittar svenska rader ocksa nar de saknar a-ring och umlaut.

Sokningen pa [aao] ensam missade rader som "Samma platta stubb som i ..." och
"lyssnare kastade" -- helt svenska, helt utan diakriter. Ordlistan nedan ar vald
sa att inget ord ar ett vanligt engelskt ord: "men" och "under" ar med flit
uteslutna. Raderas nar steg 2 ar klart.

    python tools/_sv.py [sokvag ...]
"""
import io
import os
import re
import sys

WORDS = [
    'och', 'inte', 'att', 'som', 'inga', 'ingen', 'sedan', 'eftersom', 'alltsa',
    'darfor', 'varje', 'bara', 'utan', 'finns', 'gick', 'blev', 'hade', 'kunde',
    'skulle', 'borde', 'maste', 'samma', 'hela', 'egen', 'egna', 'detta', 'dessa',
    'vilken', 'vilket', 'medan', 'lyssnare', 'flik', 'flikar', 'sidan', 'raden',
    'rader', 'provet', 'testet', 'koden', 'felet', 'musiken', 'volymen',
]
RX = re.compile(r'[åäöÅÄÖ]|\b(' + '|'.join(WORDS) + r')\b', re.I)

SKIP = {'.git', 'node_modules', 'dist', 'icons'}
EXTS = ('.js', '.mjs', '.css', '.html', '.json', '.md', '.ps1', '.py', '.yml', '.swift')


def scan(root):
    hits = {}
    for dirpath, dirs, names in os.walk(root):
        dirs[:] = [d for d in dirs if d not in SKIP]
        for n in names:
            if not n.endswith(EXTS):
                continue
            p = os.path.join(dirpath, n)
            try:
                L = io.open(p, encoding='utf-8').read().split('\n')
            except Exception:
                continue
            found = [(i, l) for i, l in enumerate(L, 1) if RX.search(l)]
            if found:
                hits[p] = found
    return hits


if __name__ == '__main__':
    roots = sys.argv[1:] or ['extension', 'tools']
    total = 0
    for r in roots:
        for p, found in sorted(scan(r).items()):
            print('%-46s %d' % (p, len(found)))
            total += len(found)
    print('SUMMA %d rader' % total)
