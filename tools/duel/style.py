#!/usr/bin/env python3
"""Does a bot's style show? What A and B did in the rounds of a finished duel, from its recorded matches.

Usage: style.py DUEL.json RECORDS [DUEL.json RECORDS]...   (several duels of the same two bots count as one; duel.py --out DUEL.json --record RECORDS --jobs 1, an empty folder for each duel)
For each figure: A's mean, B's, and their difference with its 95 % interval over the pairs. A style shows where that interval leaves out 0.
A recorded match does not say which seat was A: the files are put beside the duel's rounds in the order they were written, and
nothing is said unless every winner and length agree. Rounds without a winner are not recorded, nor the duel's last one (the game closes first).
"""
import gzip
import json
import math
import struct
import sys
from pathlib import Path

FIGURES = [('near the middle of the screen, % of the time', 'middle'), ('distance from the middle column, px', 'column'), ('chests opened a minute', 'chests'),
           ('arrows picked up a minute', 'arrows'), ('distance from the other archer, px', 'gap'),
           ('way travelled, px a second', 'way'), ('turns round the middle, one way less the other, a minute', 'laps')]


def read(path):
    """The first round of a tfmatch/1 file of two seats: its winner, its number of updates, its snapshots."""
    return first_round(path)[:3]


def first_round(path):
    """The same, then its buttons: two bytes per update and seat (docs/tfmatch.md)."""
    b = gzip.decompress(path.read_bytes())
    at = 0

    def take(fmt):
        nonlocal at
        v = struct.unpack_from('<' + fmt, b, at)
        at += struct.calcsize('<' + fmt)
        return v

    def text():
        n, = take('B')
        return take(f'{n}s')[0]
    if take('8s')[0] != b'TFMATCH1':
        raise SystemExit(f'ERROR: {path.name} is not tfmatch/1')
    take('16si')
    text()
    _, _, seats = take('BBB')
    if seats != 2:
        raise SystemExit(f'ERROR: {path.name}: {seats} seats')
    for _ in range(seats):
        _, _, kind = take('BBB')
        if kind == 1:
            text()
            text()
            take('32s')
        if kind != 0:
            take('H')
    take('H')
    _, _, winner, updates = take('96s96sbH')
    buttons, = take(f'{updates * seats * 2}s')
    shots = []
    for _ in range(0, updates, 4):
        archers = []
        for _ in range(seats):
            flags, x, y, _, _, _, arrows, _, _ = take('BhhhhBBBB')
            archers.append((bool(flags & 1), x / 8, y / 8, arrows))
        take('11s' * take('B')[0])
        items = [take('?hh') for _ in range(take('B')[0])]
        take('?hh')
        shots.append((archers, [(c, x / 8, y / 8) for c, x, y in items]))
    return winner, updates, shots, buttons


def far(a, b):
    """Levels wrap: 320 by 240."""
    dx, dy = abs(a[0] - b[0]) % 320, abs(a[1] - b[1]) % 240
    return math.hypot(min(dx, 320 - dx), min(dy, 240 - dy))


def figures(shots, seat):
    alive = middle = column = gap = pairs = chests = arrows = way = turned = 0
    before = None
    for archers, items in shots:
        me, other = archers[seat], archers[1 - seat]
        closed = [i[1:] for i in items if i[0]]
        lying = [i[1:] for i in items if not i[0]]
        if me[0]:
            alive += 1
            middle += math.hypot(me[1] - 160, me[2] - 120) <= 60
            column += abs(me[1] - 160)
            if other[0]:
                gap += far(me[1:3], other[1:3])
                pairs += 1
            if before:
                was, had, lay, at = before
                way += far(me[1:3], at)
                # Not across an edge of the screen: the other side is not half a turn.
                if abs(me[1] - at[0]) < 100 and abs(me[2] - at[1]) < 100:
                    step = math.atan2(me[2] - 120, me[1] - 160) - math.atan2(at[1] - 120, at[0] - 160)
                    turned += (step + math.pi) % (2 * math.pi) - math.pi
                # A chest no longer closed, an arrow no longer lying: this archer's when it was the nearer one, and near.
                for gone in [c for c in had if c not in closed]:
                    chests += far(me[1:3], gone) <= 24 and (not other[0] or far(me[1:3], gone) <= far(other[1:3], gone))
                near = sum(far(me[1:3], a) <= 24 for a in lay if a not in lying)
                arrows += min(near, max(0, me[3] - was))
        before = (me[3], closed, lying, me[1:3]) if me[0] else None
    minutes = max(alive, 1) * 4 / 3600
    return {'middle': 100 * middle / max(alive, 1), 'column': column / max(alive, 1), 'chests': chests / minutes, 'arrows': arrows / minutes, 'gap': gap / max(pairs, 1),
            'way': way / (60 * minutes), 'laps': abs(turned) / (2 * math.pi) / minutes}


def rounds_of(duel, folder):
    """The figures of each pair's rounds, by pair."""
    rounds = [r for r in duel['rounds'] if r[2] != 'draw']
    files = sorted(Path(folder).glob('*.tfmatch'), key=lambda f: f.stat().st_mtime_ns)
    # The game closes before it writes the duel's very last round: that one may be missing, no other.
    if len(files) == len(rounds) - 1 and rounds[-1] is duel['rounds'][-1]:
        rounds = rounds[:-1]
    if len(files) != len(rounds):
        raise SystemExit(f'ERROR: {len(files)} recorded matches for {len(rounds)} rounds won')
    pairs, slowed = {}, 0
    for (pair, side, who, frames, *_), f in zip(rounds, files):
        winner, updates, shots = read(f)
        a = int(side)   # the seats are exchanged in the pair's second round
        # The duel counts time, the record counts updates: a time orb makes more of them than frames (down to half a frame each).
        slow = int(frames) < updates <= 2 * int(frames)
        slowed += slow
        if winner != (a if who == 'a' else 1 - a) or not (slow or 0 <= int(frames) - updates <= 600):
            raise SystemExit(f'ERROR: {f.name} is not round {pair}/{side} (winner {winner}, {updates} updates of {frames})')
        pairs.setdefault(pair, []).append((figures(shots, a), figures(shots, 1 - a)))
    if 2 * slowed > len(files):
        raise SystemExit(f'ERROR: {slowed} rounds of {len(files)} slowed down: too many to be sure which file is which')
    return pairs


def compare(*duels):
    """duels: (duel, folder)...; their pairs together."""
    pairs = {(n, pair): p for n, (duel, folder) in enumerate(duels) for pair, p in rounds_of(duel, folder).items()}
    out = []
    for name, key in FIGURES:
        means = [[sum(r[who][key] for r in p) / len(p) for p in pairs.values()] for who in (0, 1)]
        gaps = [x - y for x, y in zip(*means)]
        n, mean = len(gaps), sum(gaps) / len(gaps)
        half = 1.96 * math.sqrt(sum((g - mean) ** 2 for g in gaps) / (n - 1) / n) if n > 1 else math.inf
        out.append((name, sum(means[0]) / n, sum(means[1]) / n, mean, mean - half, mean + half))
    return len(pairs), out


def main():
    if len(sys.argv) < 3 or len(sys.argv) % 2 == 0:
        raise SystemExit(__doc__)
    n, out = compare(*[(json.loads(Path(d).read_text()), folder) for d, folder in zip(sys.argv[1::2], sys.argv[2::2])])
    print(f'{n} pairs')
    for name, a, b, mean, low, high in out:
        print(f'{name}: A {a:.1f}, B {b:.1f}; difference {mean:+.1f}, 95 % interval {low:+.1f} to {high:+.1f}{"" if low <= 0 <= high else "  shows"}')


if __name__ == '__main__':
    main()
