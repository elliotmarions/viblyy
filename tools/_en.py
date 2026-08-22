# -*- coding: utf-8 -*-
"""
Hjalpare for steg 2: byter enskilda rader, en in och en ut.

Vakten ar tatare an den forsta versionen. Den slappte igenom `*/` som en vanlig
kommentarsrad, och en overskriven avslutare svalde nasta funktion in i blocket --
`node --check` gick igenom, sviten fangade det. Nu maste en avslutare deklareras.

Raderas nar steg 2 ar klart.
"""
import io


def apply(path, repl, code=None):
    """repl: {radnr: ny text}. code: {radnr: fragment som maste overleva}."""
    code = code or {}
    L = io.open(path, encoding='utf-8').read().split('\n')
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
