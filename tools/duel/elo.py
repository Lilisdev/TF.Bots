#!/usr/bin/env python3
"""Elo of the bots from finished duels in the real game (duel.py --out). No bot has a fixed rating (user, 31/12): 1000 is the average of all of them,
or of those given with --average.

Usage: elo.py [--average BOT,BOT,...] A:B:FILE.json ...     A and B name the two sides, e.g. ORACLE:RUMBLE:d.json or "ORACLE 50 ms:RUMBLE:d2.json"
A bot at two reaction times is two names. The 95 % intervals come from drawing the pairs again (a pair is one level, both seats).
Refused: a duel not finished, bots no chain of duels links together. A draw is half a win. Each duel also counts one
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


def linked(duels, first):
    seen, more = {first}, True
    while more:
        new = {y for a, b, *_ in duels for x, y in ((a, b), (b, a)) if x in seen} - seen
        seen |= new
        more = bool(new)
    return seen


def fit(results, average):
    """The most likely Elo of each bot, 1000 being the mean of those in average; results: (a, b, points of a, rounds)."""
    elo = {n: 1000.0 for r in results for n in r[:2]}
    held = min(average)   # held while looking for the others only: which one changes nothing
    against = {n: [] for n in elo}   # of each bot: who it met, its points, the rounds
    for a, b, s, n in results:
        against[a].append((b, s + 0.5, n + 1))
        against[b].append((a, n - s + 0.5, n + 1))
    for _ in range(500):
        most = 0.0
        for name in elo:
            if name == held:
                continue
            slope = bend = 0.0
            for foe, s, n in against[name]:
                p = 1 / (1 + 10 ** ((elo[foe] - elo[name]) / 400))
                slope += s - n * p
                bend += n * p * (1 - p)
            move = max(-200.0, min(200.0, slope / bend / STEP))
            elo[name] += move
            most = max(most, abs(move))
        if most < 0.01:
            shift = 1000 - sum(elo[n] for n in average) / len(average)
            return {n: e + shift for n, e in elo.items()}
    raise SystemExit('ERROR: no stable answer')


def table(duels, average=None, draws=1000, seed=1):
    names = {n for d in duels for n in d[:2]}
    average = set(average or names)
    if average - names:
        raise SystemExit(f'ERROR: no duel of {", ".join(sorted(average - names))}')
    missing = names - linked(duels, min(average))
    if missing:
        raise SystemExit(f'ERROR: no duel links {", ".join(sorted(missing))} to {min(average)}')
    best = fit([(a, b, sum(s), 2 * len(s)) for a, b, s in duels], average)
    r = random.Random(seed)
    again = [fit([(a, b, sum(r.choices(s, k=len(s))), 2 * len(s)) for a, b, s in duels], average) for _ in range(draws)]
    rows = []
    for name in sorted(best, key=best.get, reverse=True):
        x = sorted(e[name] for e in again)
        rows.append((name, best[name], x[int(0.025 * draws)], x[int(0.975 * draws)], sum(2 * len(s) for a, b, s in duels if name in (a, b))))
    return rows


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--average', type=lambda s: s.split(','), help='the bots whose average is 1000, separated by commas (all of them)')
    p.add_argument('duels', nargs='+', metavar='A:B:FILE')
    args = p.parse_args()
    print('| Bot | Elo | 95 % interval | rounds |\n|---|---|---|---|')
    for name, elo, low, high, rounds in table([load(d) for d in args.duels], args.average):
        print(f'| {name} | {elo:.0f} | {low:.0f} to {high:.0f} | {rounds} |')


if __name__ == '__main__':
    main()
