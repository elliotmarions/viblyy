# -*- coding: utf-8 -*-
"""
Hjalpare for steg 2: byter enskilda rader, en in och en ut.

Vakten ar tatare an den forsta versionen. Den slappte igenom `*/` som en vanlig
kommentarsrad, och en overskriven avslutare svalde nasta funktion in i blocket --
`node --check` gick igenom, sviten fangade det. Nu maste en avslutare deklareras.

Raderas nar steg 2 ar klart.
"""
import io


def _inside_block(L):
    """Radnr (1-baserat) som ligger INUTI ett /* ... */ men inte ar dess kanter.

    Behovs for prosa utan `*` i marginalen. Utan den avvisar vakten rader som ar
    kommentar men inte ser ut som det tecken for tecken.
    """
    inside = set()
    depth = 0
    for i, l in enumerate(L, 1):
        t = l.strip()
        starts = t.startswith('/*')
        ends = t.endswith('*/')
        if depth and not starts:
            inside.add(i)
        if starts and not (ends and len(t) > 3):
            depth = 1
        if ends and depth:
            depth = 0
            inside.discard(i)
    return inside


def apply(path, repl, code=None, prose=None):
    """repl: {radnr: ny text}. code: {radnr: fragment som maste overleva}.

    prose: radnr som ar prosa inuti en kommentar men saknar kommentartecken i
    marginalen -- CSS- och HTML-block. De ar avlasta for hand; vakten kan inte
    avgora saken sjalv utan att kunna bada sprakens kommentarsyntax.
    """
    code = code or {}
    prose = set(prose or ())
    L = io.open(path, encoding='utf-8').read().split('\n')
    inside = _inside_block(L)
    bad = []

    for i, new in repl.items():
        old = L[i - 1]
        t = old.strip()

        if i in code:
            frag = code[i]
            if frag not in old:
                bad.append('%s rad %d: %r saknas i originalet: %s' % (path, i, frag, t[:50]))
            elif frag not in new:
                bad.append('%s rad %d: oversattningen tappar %r' % (path, i, frag))
            continue

        if t.endswith('*/') and not t.startswith('/*'):
            bad.append('%s rad %d ar en blockavslutare — deklarera den i `code`: %s'
                       % (path, i, t[:50]))
            continue

        if i in inside or i in prose:
            continue

        if not (t.startswith('//') or t.startswith('*') or t.startswith('/*')):
            bad.append('%s rad %d ar inte en ren kommentar: %s' % (path, i, t[:60]))

    if bad:
        print('AVBRYTER:')
        for x in bad:
            print('  ' + x)
        raise SystemExit(1)

    for i, new in repl.items():
        L[i - 1] = new

    io.open(path, 'w', encoding='utf-8', newline='\n').write('\n'.join(L))
    return len(repl)
