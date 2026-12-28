#!/usr/bin/env python3
"""Elo of the bots from finished duels in the real game (duel.py --out), one of them held at 1000.

Usage: elo.py --anchor BOT A:B:FILE.json ...     A and B name the two sides, e.g. ORACLE:SLEDGE:d.json or "ORACLE 50 ms:SLEDGE:d2.json"
A bot at two reaction times is two names. The 95 % intervals come from drawing the pairs again (a pair is one level, both seats).
Refused: a duel not finished, a bot no chain of duels links to the anchor. A draw is half a win. Each duel also counts one
drawn round that was not played: a bot that never lost has a finite Elo, a little too close to its opponent's.
"""
import argparse
import json
import math
import random

STEP = math.log(10) / 400


def load(spec):
    a, b, file = spec.split(':', 2)
    if not a or not b or a == b:
        raise SystemExit(f'ERROR: {spec}: two different names are needed')
    with open(file) as f:
        d = json.load(f)
    pairs = {}
    for pair, side, who, *_ in d['rounds']:
        pairs.setdefault(int(pair), {})[int(side)] = {'a': 1.0, 'draw': 0.5, 'b': 0.0}[who]
    scores = [p[0] + p[1] for p in pairs.values() if len(p) == 2]
    if len(scores) < d['asked'] or len(scores) != len(pairs):
        raise SystemExit(f'ERROR: {file}: {len(scores)} whole pairs of {d["asked"]}: not finished')
    return a, b, scores


def linked(duels, anchor):
    seen, more = {anchor}, True
    while more:
        new = {y for a, b, *_ in duels for x, y in ((a, b), (b, a)) if x in seen} - seen
        seen |= new
        more = bool(new)
    return seen


def fit(results, anchor):
    """The most likely Elo of each bot; results: (a, b, points of a, rounds)."""
    elo = {n: 1000.0 for r in results for n in r[:2]}
    results = [(a, b, s + 0.5, n + 1) for a, b, s, n in results]
    for _ in range(500):
        most = 0.0
        for name in elo:
            if name == anchor:
                continue
            slope = bend = 0.0
            for a, b, s, n in results:
                if name in (a, b):
                    p = 1 / (1 + 10 ** ((elo[b] - elo[a]) / 400))
                    slope += (s - n * p) * (1 if name == a else -1)
                    bend += n * p * (1 - p)
            move = max(-200.0, min(200.0, slope / bend / STEP))
            elo[name] += move
            most = max(most, abs(move))
        if most < 0.01:
            return elo
    raise SystemExit('ERROR: no stable answer')


def table(duels, anchor, draws=1000, seed=1):
    missing = {n for d in duels for n in d[:2]} - linked(duels, anchor)
    if missing or not any(anchor in d[:2] for d in duels):
        raise SystemExit(f'ERROR: no duel links {", ".join(sorted(missing)) or anchor} to {anchor}')
    best = fit([(a, b, sum(s), 2 * len(s)) for a, b, s in duels], anchor)
    r = random.Random(seed)
    again = [fit([(a, b, sum(r.choices(s, k=len(s))), 2 * len(s)) for a, b, s in duels], anchor) for _ in range(draws)]
    rows = []
    for name in sorted(best, key=best.get, reverse=True):
        x = sorted(e[name] for e in again)
        rows.append((name, best[name], x[int(0.025 * draws)], x[int(0.975 * draws)], sum(2 * len(s) for a, b, s in duels if name in (a, b))))
    return rows


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--anchor', required=True, help='the bot held at 1000')
    p.add_argument('duels', nargs='+', metavar='A:B:FILE')
    args = p.parse_args()
    print('| Bot | Elo | 95 % interval | rounds |\n|---|---|---|---|')
    for name, elo, low, high, rounds in table([load(d) for d in args.duels], args.anchor):
        print(f'| {name} | {elo:.0f} | {"fixed" if name == args.anchor else f"{low:.0f} to {high:.0f}"} | {rounds} |')


if __name__ == '__main__':
    main()
