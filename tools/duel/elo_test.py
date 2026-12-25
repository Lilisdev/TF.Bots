#!/usr/bin/env python3
"""elo.py on duels made up from known Elos, and what it must refuse."""
import json
import random
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True
import elo  # noqa: E402

failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


def refused(what):
    try:
        what()
    except SystemExit as e:
        return str(e)
    return ''


def made(true, a, b, pairs, r):
    p = 1 / (1 + 10 ** ((true[b] - true[a]) / 400))
    return a, b, [float((r.random() < p) + (r.random() < p)) for _ in range(pairs)]


true = {'NOVA': 1000, 'X': 1200, 'Y': 900, 'Z': 1350}
rows = {n: (e, lo, hi) for n, e, lo, hi, _ in elo.table([made(true, a, b, 4000, random.Random(i)) for i, (a, b) in enumerate((('X', 'NOVA'), ('NOVA', 'Y'), ('Z', 'X')))], 'NOVA', 50)}
check(all(abs(rows[n][0] - true[n]) < 25 for n in true), 'known Elos are found again, through a third bot too: ' + ', '.join(f'{n} {rows[n][0]:.0f}' for n in rows))
check(rows['NOVA'] == (1000, 1000, 1000), 'the anchor stays at 1000')
inside = 0
for k in range(100):
    for n, e, lo, hi, _ in elo.table([made(true, 'X', 'NOVA', 100, random.Random(100 + k))], 'NOVA', 200, k):
        inside += n == 'X' and lo <= 1200 <= hi
check(88 <= inside <= 99, f'the 95 % interval holds the true Elo {inside} times out of 100')
swept = {n: e for n, e, *_ in elo.table([('X', 'NOVA', [2.0] * 10)], 'NOVA', 20)}
check(1300 < swept['X'] < 2500, f'a bot that never lost has a finite Elo ({swept["X"]:.0f})')
check('Y' in refused(lambda: elo.table([('X', 'NOVA', [1.0] * 5), ('Y', 'Z', [1.0] * 5)], 'NOVA', 5)), 'a bot nothing links to the anchor is refused')
with tempfile.TemporaryDirectory() as tmp:
    f = Path(tmp) / 'd.json'

    def load(rounds, asked):
        f.write_text(json.dumps({'asked': asked, 'rounds': rounds}))
        return elo.load(f'X:NOVA:{f}')
    whole = [['0', '0', 'a'], ['0', '1', 'draw'], ['1', '0', 'b'], ['1', '1', 'b']]
    check(load(whole, 2) == ('X', 'NOVA', [1.5, 0.0]), 'a duel is read: wins, draws and losses of A')
    check('not finished' in refused(lambda: load(whole, 3)), 'a duel cut short is refused')
    check('not finished' in refused(lambda: load(whole[:3], 1)), 'a pair with one seat only is refused')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
