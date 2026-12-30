#!/usr/bin/env python3
"""PROTEAN: a policy network that evolves by mutations it remembers (docs/adr/0016-protean.md).

Usage: protean.py --dir DIR --start NET.hfnn --foes A,B,C --player COMMAND [--minutes 9] [--children 3] [--games 40]
COMMAND JOBS RESULTS SECONDS plays each line of JOBS ({"net", "foe", "ms", "map", "seed", "seat"}) and adds one line for each to RESULTS, in any order,
{"job": its number, "score": 1, 0.5 or 0}, or {"job", "out": why} for a round that does not count. It begins no round after SECONDS; what RESULTS
has already is not played again. Lines with "lesson" (a file) and "samples" are played trying things out; once all are over, LESSON.delta holds what
they teach, one float32 a parameter.
DIR keeps everything: state.json (what is alive), mutations.jsonl (every mutation ever tried, forgotten or not), lessons/ID.delta (what the lessons
taught), versions.jsonl (what each past version carried), champions/N.hfnn.
Stopped at any moment, the same command goes on. Exit 4: time is up; 1: something broke.
"""
import argparse
import array
import hashlib
import json
import math
import os
import random
import shlex
import shutil
import struct
import subprocess
import sys
import time
from pathlib import Path

REACTIONS = (0, 0, 50, 100, 150, 200)   # the foe's, in ms: half of the rounds against one of 50 ms or less
TOWERS = 16
GREAT = 0.08        # points of win rate a mutation must bring, twice, to be kept for good
LUCK = 0.05         # chance at most that a mutation worth nothing looks as good on the second try
FORGET = 0.12       # chance that a mutation without a great gain is forgotten, each generation
RECALL = 0.2        # chance that a mutation tried is a forgotten one that had done well
JUDGE_EVERY = 10    # generations between two trials for the title of best version
LESSONS = 0.4       # chance that a new mutation is a lesson
PRIMITIVES = 14     # what a reward of its own may be made of (the player reads them in the network's inputs)


class Net:
    """A policy .hfnn: header kept as it is, parameters as floats."""
    def __init__(self, data):
        magic, kind, _, count = struct.unpack('<4siii', data[:16])
        if magic != b'HFNN' or kind != 1:
            raise ValueError('not a plain policy network (HFNN, format 1)')
        self.sizes = struct.unpack(f'<{count}i', data[16:16 + 4 * count])
        self.head = data[:16 + 4 * count]
        self.p = array.array('f', data[16 + 4 * count:])
        self.offsets, n = [], 0
        for a, b in zip(self.sizes, self.sizes[1:]):
            self.offsets.append((n, n + a * b)); n += a * b + b
        if len(self.p) != n:
            raise ValueError(f'{len(self.p)} parameters, {n} expected')

    def bytes(self):
        return self.head + self.p.tobytes()


def draw(rng):
    """A new mutation: a few numbers from which the same change is always made again."""
    if rng.random() < LESSONS:
        return lesson(rng)
    return {'seed': rng.getrandbits(48), 'kind': rng.choice(['neurons', 'neurons', 'layer', 'scale', 'habit']),
            'size': round(10 ** rng.uniform(-1.7, -0.2), 4), 'part': round(10 ** rng.uniform(-2, 0), 4), 'layer': rng.random()}


def lesson(rng):
    """Its own rewards on the way and its own loss, drawn at random. The kill and the death are in every one, and weigh more than all the rest: the
    player holds the terms of a whole round under half of the least of them."""
    terms = [{'a': rng.randrange(PRIMITIVES), 'b': rng.randrange(PRIMITIVES) if rng.random() < 0.5 else -1, 'change': rng.random() < 0.5,
              'weight': round(rng.gauss(0, 1), 3)} for _ in range(rng.randint(1, 5))]
    return {'seed': rng.getrandbits(48), 'kind': 'lesson', 'kill': round(rng.uniform(1, 3), 3), 'death': round(rng.uniform(1, 3), 3), 'terms': terms,
            'share': round(rng.random(), 3), 'discount': round(1 - 10 ** rng.uniform(-2.3, -0.7), 4), 'loss': rng.choice(['plain', 'clipped', 'copy']),
            'clip': round(rng.uniform(0.1, 1), 3), 'curious': round(10 ** rng.uniform(-4, -1.5), 5), 'rate': round(10 ** rng.uniform(-4.5, -2.8), 6), 'epochs': rng.randint(1, 6)}


def apply(net, m):
    """Adds mutation m to net. Its size is relative to the weights it touches, so it means the same everywhere."""
    if m['kind'] == 'lesson':           # what it taught, once, is kept: it is added again as it was
        delta = array.array('f', Path(m['file']).read_bytes())
        if len(delta) != len(net.p):
            raise ValueError(f'{m["file"]}: {len(delta)} parameters, {len(net.p)} expected')
        for i, d in enumerate(delta):
            net.p[i] += d
        return
    rng = random.Random(m['seed'])
    layers = len(net.offsets)
    layer = layers - 1 if m['kind'] == 'habit' else min(int(m['layer'] * layers), layers - 1)
    n, out = net.sizes[layer], net.sizes[layer + 1]
    w, b = net.offsets[layer]
    chosen = sorted(rng.sample(range(out), out if m['kind'] == 'layer' else max(1, round(m['part'] * out))))
    if m['kind'] == 'habit':            # a button liked more or less, whatever the situation
        for j in chosen:
            net.p[b + j] += rng.gauss(0, 4 * m['size'])
        return
    for j in chosen:
        row = range(w + j * n, w + (j + 1) * n)
        if m['kind'] == 'scale':        # a neuron that counts more or less
            k = math.exp(rng.gauss(0, m['size']))
            for i in row:
                net.p[i] *= k
            net.p[b + j] *= k
            continue
        rms = math.sqrt(sum(net.p[i] ** 2 for i in row) / n) or 0.01
        for i in row:
            net.p[i] += rng.gauss(0, m['size'] * rms)
        net.p[b + j] += rng.gauss(0, m['size'] * rms)


def build(start, mutations):
    net = Net(start)
    # In the order they came: a scale before or after another change is not the same.
    for m in sorted(mutations, key=lambda m: m['id']):
        apply(net, m)
    return net.bytes()


def luck(better, worse):
    """The chance that a change worth nothing is better at least that often among the starts where it changed the result."""
    n = better + worse
    return sum(math.comb(n, k) for k in range(better, n + 1)) / 2 ** n if n else 1.0


def compare(ones, others):
    """Two nets on the same starts: (gain in points of win rate, luck, starts counted)."""
    pairs = [(a, b) for a, b in zip(ones, others) if a is not None and b is not None]
    if not pairs:
        return 0.0, 1.0, 0
    return sum(a - b for a, b in pairs) / len(pairs), luck(sum(a > b for a, b in pairs), sum(a < b for a, b in pairs)), len(pairs)


class OutOfTime(Exception):
    pass


class Evolution:
    def __init__(self, folder, start, foes, player, games, children, end=None):
        self.folder, self.start, self.foes, self.player = Path(folder), start, foes, player
        self.games, self.children, self.end = games, children, end
        (self.folder / 'lessons').mkdir(parents=True, exist_ok=True)
        (self.folder / 'champions').mkdir(parents=True, exist_ok=True)
        self.path, self.book, self.past = self.folder / 'state.json', self.folder / 'mutations.jsonl', self.folder / 'versions.jsonl'
        if self.path.exists():
            self.state = json.loads(self.path.read_text())
        else:
            self.state = {'generation': 0, 'next': 0, 'alive': [], 'champion': 0, 'rounds': 0}
            (self.folder / 'champions/0.hfnn').write_bytes(start)
            self.save()
        # What a generation cut short wrote is not kept: it is played again, with the same draws.
        self.known = {m['id']: m for m in map(json.loads, self.book.read_text().splitlines()) if m['id'] < self.state['next']} if self.book.exists() else {}

    def save(self):
        fresh = self.path.with_suffix('.new')
        fresh.write_text(json.dumps(self.state)); os.replace(fresh, self.path)

    def write_book(self):
        fresh = self.book.with_suffix('.new')
        fresh.write_text(''.join(json.dumps(m) + '\n' for _, m in sorted(self.known.items()))); os.replace(fresh, self.book)

    def file(self, data, end='.hfnn'):
        """A file of this generation, named by what it holds: a generation begun again finds the same ones."""
        work = self.folder / 'work'; work.mkdir(exist_ok=True)
        path = work / (hashlib.sha256(data).hexdigest()[:20] + end)
        if not path.exists():
            path.write_bytes(data)
        return path

    def carry(self, ids):
        return build(self.start, [{**self.known[i], 'file': self.folder / f'lessons/{i}.delta'} for i in ids])

    def panel(self, rng, n):
        """Starts drawn anew: any foe, any reaction time, any tower. PROTEAN's own past versions are foes too, good or not."""
        past = [json.loads(l) for l in self.past.read_text().splitlines()] if self.past.exists() else []
        past = [v['alive'] for v in past if v['generation'] < self.state['generation']] or [[]]
        own = [str(self.file(self.carry(rng.choice(past)))) for _ in range(2)]
        starts = []
        for _ in range(n):
            mine = rng.random() < 0.15
            # A network plays at once in the simulator: a reaction time is for the bots that search.
            foe = rng.choice(own if mine else self.foes); ms = rng.choice(REACTIONS)
            starts.append({'foe': foe, 'ms': ms if foe.endswith('.tfbot') else 0, 'map': rng.randrange(TOWERS), 'seed': rng.getrandbits(31), 'seat': rng.randrange(2)})
        return starts

    def play(self, nets, starts):
        """The scores of each net on each start; None where a round does not count."""
        flat = self.run([{'net': str(self.file(net)), **s} for net in nets for s in starts])
        return [flat[k * len(starts):(k + 1) * len(starts)] for k in range(len(nets))]

    def run(self, jobs):
        """Each round's score. Stopped half way, the same rounds asked again go on from there."""
        path = self.file(''.join(json.dumps(j) + '\n' for j in jobs).encode(), '.jobs'); results = path.with_suffix('.results')

        def read():
            found = {}
            for line in results.read_text().splitlines() if results.exists() else []:
                try:
                    r = json.loads(line)
                except ValueError:
                    continue        # cut by a stop
                found[r['job']] = r.get('score')
            return found
        lessons = {j['lesson'] for j in jobs if 'lesson' in j}
        def over():
            return len(read()) == len(jobs) and all(Path(f + '.delta').exists() for f in lessons)
        if not over():
            left = 1e6 if self.end is None else self.end - time.time()
            if left < 5:
                raise OutOfTime
            before = len(read())
            subprocess.run([*self.player, str(path), str(results), f'{left:.0f}'], check=True)
            if not over():
                if time.time() < (self.end or math.inf) or len(read()) < before:
                    raise RuntimeError(f'{len(read())} results for {len(jobs)} rounds, with time left')
                raise OutOfTime
        found = read(); self.state['rounds'] += len(jobs)
        return [found[k] for k in range(len(jobs))]

    def teach(self, net, m, starts):
        """The lesson m from net: played trying things out, learned from, kept as a change of the parameters."""
        file = self.file(json.dumps({k: v for k, v in m.items() if k not in ('gain', 'great', 'tries')}).encode(), '.lesson')
        self.run([{'net': str(self.file(net)), **s, 'lesson': str(file), 'samples': f'{file}.{k}'} for k, s in enumerate(starts)])
        shutil.copyfile(f'{file}.delta', self.folder / f'lessons/{m["id"]}.delta')

    def generation(self):
        s = self.state; g = s['generation']
        rounds = s['rounds']; known = {k: dict(m) for k, m in self.known.items()}
        try:
            self.evolve(random.Random(f'{g} protean'), g)
        except BaseException:
            s['rounds'], self.known = rounds, known     # nothing of a generation cut short is kept
            raise

    def evolve(self, rng, g):
        s = self.state
        # It forgets some of what it carries, at random; never what made a great difference.
        alive = [i for i in s['alive'] if self.known[i]['great'] or rng.random() >= FORGET]
        forgotten = [i for i in s['alive'] if i not in alive]
        parent = self.carry(alive)
        tried, coming = [], s['next']
        for _ in range(self.children):
            old = [m for m in self.known.values() if m['id'] not in alive and m['gain'] > 0 and m['id'] not in [t['id'] for t in tried]]
            if old and rng.random() < RECALL:
                tried.append(dict(rng.choice(old)))
            else:
                tried.append({'id': coming, **draw(rng), 'born': g, 'gain': None, 'great': False, 'tries': 0}); coming += 1
        for m in tried:
            if m['kind'] == 'lesson' and m['tries'] == 0:
                self.teach(parent, m, self.panel(rng, self.games))
            self.known[m['id']] = m
        nets = [self.carry(alive + [m['id']]) for m in tried]
        base, *scores = self.play([parent, *nets], self.panel(rng, self.games))
        gains = [compare(x, base)[0] for x in scores]
        best = max(range(len(tried)), key=gains.__getitem__)
        kept, great = gains[best] >= 0, False
        if gains[best] >= GREAT and not tried[best]['great']:
            # The best of several is lucky: a great gain has to be seen again, on other starts, before it counts.
            again = self.play([nets[best], parent], self.panel(rng, 2 * self.games))
            gain, chance, _ = compare(*again)
            gains[best], kept, great = gain, gain >= 0, gain >= GREAT and chance <= LUCK
        for m, gain in zip(tried, gains):
            m['gain'], m['tries'] = round(gain, 4), m['tries'] + 1
        tried[best]['great'] |= great
        s['alive'] = sorted(alive + [tried[best]['id']] * kept)
        s['next'], s['generation'] = coming, g + 1
        counted = [x for x in base if x is not None]
        line = f'generation {g}: {100 * sum(counted) / max(1, len(counted)):.0f} % against its foes, ' + (f'keeps {tried[best]["id"]} ({100 * gains[best]:+.0f}{", great" if great else ""})' if kept else 'keeps nothing new') \
            + (f', forgets {len(forgotten)}' if forgotten else '') + f', carries {len(s["alive"])}'
        if (g + 1) % JUDGE_EVERY == 0:
            line += self.judge(rng)
        self.write_book()
        with self.past.open('a') as f:
            f.write(json.dumps({'generation': g, 'alive': s['alive']}) + '\n')
        self.save(); print(line, flush=True)
        shutil.rmtree(self.folder / 'work', ignore_errors=True)

    def judge(self, rng):
        """The version alive against the best one so far, on starts neither has seen."""
        s = self.state
        now = self.carry(s['alive'])
        champion = (self.folder / f'champions/{s["champion"]}.hfnn').read_bytes()
        if now == champion:
            return ''
        gain, chance, n = compare(*self.play([now, champion], self.panel(rng, 5 * self.games)))
        if gain > 0 and chance <= LUCK:
            s['champion'] = s['generation']
            (self.folder / f'champions/{s["generation"]}.hfnn').write_bytes(now)
            return f'; new best version {s["generation"]} ({100 * gain:+.1f} on {n} starts)'
        return f'; best version stays {s["champion"]} ({100 * gain:+.1f} on {n} starts)'


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--dir', type=Path, required=True)
    p.add_argument('--start', type=Path, required=True)
    p.add_argument('--foes', required=True)
    p.add_argument('--player', required=True)
    p.add_argument('--minutes', type=float, default=9)
    p.add_argument('--children', type=int, default=3)
    p.add_argument('--games', type=int, default=40)
    p.add_argument('--generations', type=int, default=0, help='stop after that many (0: when time is up)')
    a = p.parse_args()
    e = Evolution(a.dir, a.start.read_bytes(), a.foes.split(','), shlex.split(a.player), a.games, a.children, time.time() + 60 * a.minutes)
    done = 0
    try:
        while not a.generations or done < a.generations:
            e.generation(); done += 1
    except OutOfTime:
        print(f'time is up: {done} generations, {e.state["rounds"]} rounds in all', flush=True)
        sys.exit(4)


if __name__ == '__main__':
    main()
