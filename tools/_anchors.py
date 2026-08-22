# -*- coding: utf-8 -*-
"""
Kontrollerar att varje `](#...)`-lank i docs/ pekar pa en rubrik som finns.

Skrevs for oversattningen: rubriker ar ankare, och att byta sprak pa dem bryter
varje lank som inte flyttas med. En trasig ankarlank ger ingen felutskrift nagonstans
-- den bara tar dig till toppen av sidan, vilket ser ut som att lanken fungerade.

    python tools/_anchors.py
"""
import io
import os
import re
import sys

HEADING = re.compile(r'^#+\s+(.*)$')
LINK = re.compile(r'\]\((?:([A-Za-z0-9_./-]+\.md))?#([^)]+)\)')


def slug(text):
    """GitHubs regel: gemener, ta bort skiljetecken, mellanslag -> bindestreck."""
    t = text.strip().lower()
    t = t.replace('`', '')
    t = re.sub(r'[^\w\s-]', '', t, flags=re.UNICODE)
    # Ett bindestreck per mellanslag, inte per grupp: GitHub tar bort skiljetecknet
    # och gor sedan varje kvarvarande mellanslag till ett bindestreck, sa 'a — b'
    # blir 'a--b'. Kollapsar man dem stammer inte kontrollen med verkligheten.
    t = t.replace(' ', '-')
    return t


def headings(path):
    out = set()
    for line in io.open(path, encoding='utf-8'):
        m = HEADING.match(line)
        if m:
            out.add(slug(m.group(1)))
    return out


def main(roots):
    files = []
    for r in roots:
        if os.path.isfile(r):
            files.append(r)
        else:
            for dp, _d, names in os.walk(r):
                files += [os.path.join(dp, n) for n in names if n.endswith('.md')]

    cache = {}
    bad = 0
    for path in sorted(files):
        for i, line in enumerate(io.open(path, encoding='utf-8'), 1):
            for target, anchor in LINK.findall(line):
                dest = os.path.normpath(
                    os.path.join(os.path.dirname(path), target)) if target else path
                if not os.path.exists(dest):
                    print('%s:%d  filen finns inte: %s' % (path, i, target))
                    bad += 1
                    continue
                if dest not in cache:
                    cache[dest] = headings(dest)
                if anchor not in cache[dest]:
                    print('%s:%d  ankaret finns inte: %s#%s' % (path, i, target or '', anchor))
                    bad += 1

    print('%d trasiga ankare' % bad)
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:] or ['README.md', 'docs']))
