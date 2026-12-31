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


true = {'W': 850, 'X': 1050, 'Y': 750, 'Z': 1350}   # 1000 on average
rows = {n: (e, lo, hi) for n, e, lo, hi, _ in elo.table([made(true, a, b, 4000, random.Random(i)) for i, (a, b) in enumerate((('X', 'W'), ('W', 'Y'), ('Z', 'X')))], None, 50)}
check(all(abs(rows[n][0] - true[n]) < 25 for n in true), 'known Elos are found again, through a third bot too: ' + ', '.join(f'{n} {rows[n][0]:.0f}' for n in rows))
check(abs(sum(r[0] for r in rows.values()) / 4 - 1000) < 1e-6, '1000 is the average of all the bots')
check(all(lo < e < hi for e, lo, hi in rows.values()), 'no bot has a fixed rating: each has its interval')
duels = [made(true, a, b, 200, random.Random(9)) for a, b in (('X', 'W'), ('W', 'Y'), ('Z', 'X'))]
two, four = ({n: e for n, e, *_ in elo.table(duels, a, 5)} for a in (['X', 'Y'], None))
check(abs(two['X'] + two['Y'] - 2000) < 1e-6 and all(abs(two[n] - two['X'] - four[n] + four['X']) < .1 for n in true), 'another average moves every rating by as much')
check('NOBODY' in refused(lambda: elo.table(duels, ['X', 'NOBODY'], 5)), 'an average with a bot that has not played is refused')
inside = 0
for k in range(100):
    for n, e, lo, hi, _ in elo.table([made(true, 'X', 'W', 100, random.Random(100 + k))], ['W'], 200, k):
        inside += n == 'X' and lo <= 1200 <= hi
check(88 <= inside <= 99, f'the 95 % interval holds the true Elo {inside} times out of 100')
swept = {n: e for n, e, *_ in elo.table([('X', 'W', [2.0] * 10)], ['W'], 20)}
check(1300 < swept['X'] < 2500, f'a bot that never lost has a finite Elo ({swept["X"]:.0f})')
check('Y' in refused(lambda: elo.table([('X', 'W', [1.0] * 5), ('Y', 'Z', [1.0] * 5)], None, 5)), 'bots nothing links together are refused')
with tempfile.TemporaryDirectory() as tmp:
    f = Path(tmp) / 'd.json'

    def load(rounds, asked):
        f.write_text(json.dumps({'asked': asked, 'rounds': rounds}))
        return elo.load(f'X:W:{f}')
    whole = [['0', '0', 'a'], ['0', '1', 'draw'], ['1', '0', 'b'], ['1', '1', 'b']]
    check(load(whole, 2) == ('X', 'W', [1.5, 0.0]), 'a duel is read: wins, draws and losses of A')
    check('not finished' in refused(lambda: load(whole, 3)), 'a duel cut short is refused')
    check('not finished' in refused(lambda: load(whole[:3], 1)), 'a pair with one seat only is refused')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
