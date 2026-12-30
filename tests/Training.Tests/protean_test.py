#!/usr/bin/env python3
"""training/protean.py without the game: a made-up player whose rounds are won the more the network looks like a hidden one. Exit 0 when all passes."""
import array
import json
import math
import random
import struct
import sys
import tempfile
import time
from pathlib import Path

HERE = Path(__file__).resolve()
sys.path.insert(0, str(HERE.parents[2] / 'training'))
import protean

SIZES = (6, 5, 12)
COUNT = sum(a * b + b for a, b in zip(SIZES, SIZES[1:]))
bad = 0
FAR = 1.0     # as far as this from the hidden network, half of the rounds are lost


def net(p):
    return struct.pack('<4siii', b'HFNN', 1, 4, len(SIZES)) + struct.pack(f'<{len(SIZES)}i', *SIZES) + array.array('f', p).tobytes()


START = net([random.Random(1).gauss(0, 1) for _ in range(COUNT)])
HIDDEN = [random.Random(2).gauss(0, 1) for _ in range(COUNT)]


def fake(jobs, results, most):
    """At most `most` rounds a call, as a player stopped by the clock."""
    jobs = [json.loads(l) for l in Path(jobs).read_text().splitlines()]
    results = Path(results); done = {json.loads(l)['job'] for l in results.read_text().splitlines()} if results.exists() else set()
    todo = [k for k in range(len(jobs)) if k not in done][:most]
    with results.open('a') as f:
        for k in todo:
            j = jobs[k]; p = protean.Net(Path(j['net']).read_bytes()).p
            far = sum((a - b) ** 2 for a, b in zip(p, HIDDEN)) / COUNT
            luck = random.Random(f'{j["seed"]} {j["foe"][-6:]} {j["seat"]}').random()
            f.write(json.dumps({'job': k, 'out': 'made up'} if j['seed'] % 29 == 0 else {'job': k, 'score': float(luck > 1 / (1 + math.exp(-12 * (far - FAR))))}) + '\n')
    if len(done) + len(todo) == len(jobs):
        for lesson in {j['lesson'] for j in jobs if 'lesson' in j}:
            l = json.loads(Path(lesson).read_text()); r = random.Random(l['seed'])
            Path(lesson + '.delta').write_bytes(array.array('f', [r.gauss(0, 0.05) for _ in range(COUNT)]).tobytes())


def check(ok, what):
    global bad
    bad += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


def evolve(folder, generations, most=10 ** 9, foes=('a.tfbot', 'b.tfbot', 'nova')):
    """Until that many generations are over, begun again each time the made-up clock stops it."""
    stops = 0
    while True:
        end = time.time() + (3600 if most > 10 ** 8 else 0.0)
        e = protean.Evolution(folder, START, list(foes), [sys.executable, '-I', str(HERE), 'play', str(most)], 40, 3, end)
        try:
            while e.state['generation'] < generations:
                e.generation()
            return e, stops
        except protean.OutOfTime:
            stops += 1


def main():
    rng = random.Random(4); seen = set()
    for _ in range(400):
        m = {'id': 0, **protean.draw(rng)}; seen.add(m['kind'])
        if m['kind'] == 'lesson':
            if not (m['kill'] >= 1 and m['death'] >= 1 and 1 <= len(m['terms']) <= 5):
                check(False, f'a lesson without its kill and death: {m}')
            continue
        if protean.build(START, [m]) != protean.build(START, [m]) or protean.build(START, [m]) == START:
            check(False, f'a mutation is made again as it was, and changes something: {m}')
    check(seen == {'neurons', 'layer', 'scale', 'habit', 'lesson'}, f'every kind of mutation is drawn ({sorted(seen)})')
    ms = [{'id': k, **protean.draw(random.Random(k))} for k in range(40)]; ms = [m for m in ms if m['kind'] != 'lesson']
    check(protean.build(START, ms) == protean.build(START, ms[::-1]), 'what it carries is added in the order it came, however listed')
    check(protean.luck(0, 0) == 1 and protean.luck(5, 0) == 1 / 32 and abs(protean.luck(2, 1) - 0.5) < 1e-12, 'the chance of a lucky gain')
    check(protean.compare([1, 1, None, 0], [0, 1, 1, 0])[0::2] == (1 / 3, 3), 'rounds that do not count are left out for both')

    with tempfile.TemporaryDirectory() as d:
        d = Path(d); e, _ = evolve(d / 'whole', 40)
        again, _ = evolve(d / 'again', 40)
        same = lambda f: (d / 'whole' / f).read_bytes() == (d / 'again' / f).read_bytes()
        check(same('mutations.jsonl') and same('state.json'), 'the same evolution twice')
        book = [json.loads(l) for l in (d / 'whole/mutations.jsonl').read_text().splitlines()]
        check([m['id'] for m in book] == list(range(e.state['next'])), 'it remembers every mutation, forgotten or not')
        versions = [json.loads(l) for l in (d / 'whole/versions.jsonl').read_text().splitlines()]
        check(len(versions) == 40, 'and what each version carried')
        lost = [i for a, b in zip(versions, versions[1:]) for i in a['alive'] if i not in b['alive']]
        check(lost and not [i for i in lost if e.known[i]['great']], f'it forgets some ({len(lost)}), never a great one')
        check(any(m['tries'] > 1 for m in book), 'a forgotten one may come back')
        check(any(m['kind'] == 'lesson' and m['id'] in e.state['alive'] for m in book) or any(m['kind'] == 'lesson' and m['gain'] > 0 for m in book), 'lessons are tried')
        check(not (d / 'whole/work').exists(), 'nothing is left of a generation')
        far = lambda b: sum((x - y) ** 2 for x, y in zip(protean.Net(b).p, HIDDEN)) / COUNT
        best = (d / f'whole/champions/{e.state["champion"]}.hfnn').read_bytes()
        check(e.state['champion'] > 0 and far(best) < far(START), f'its best version is better than its start ({far(START):.2f} then {far(best):.2f} from the hidden one)')

        starts = e.panel(random.Random(3), 600)
        kinds = {s['foe'] for s in starts}
        check({'a.tfbot', 'b.tfbot', 'nova'} < kinds and len(kinds) == 5, 'it meets every bot, and two of its own past versions')
        check({s['ms'] for s in starts if s['foe'].endswith('.tfbot')} == set(protean.REACTIONS) and {s['ms'] for s in starts if not s['foe'].endswith('.tfbot')} == {0}, 'at every reaction time')

        # A great one stays however often it could be forgotten.
        g = e.state['alive'][0]; e.known[g]['great'] = True
        for _ in range(30):
            e.generation()
        check(g in e.state['alive'], 'a great mutation is never forgotten')

        # Stopped again and again in the middle of a generation: the same evolution.
        cut = protean.Evolution(d / 'cut', START, ['a.tfbot', 'b.tfbot', 'nova'], [sys.executable, '-I', str(HERE), 'play', '53'], 40, 3, None)
        stops = 0
        while cut.state['generation'] < 6:
            try:
                cut.generation()
            except RuntimeError as x:       # no clock here: a player that stops early is told as such
                stops += 1
                if 'with time left' not in str(x):
                    raise
                cut = protean.Evolution(d / 'cut', START, cut.foes, cut.player, 40, 3, None)
        whole, _ = evolve(d / 'six', 6)
        texts = [[{k: v for k, v in json.loads(l).items()} for l in (d / f / 'mutations.jsonl').read_text().splitlines()] for f in ('cut', 'six')]
        check(stops > 8 and texts[0] == texts[1] and cut.state == whole.state, f'stopped {stops} times, it goes on as if it had not been')
    print(f'{bad} failed'); return bad > 0


if __name__ == '__main__':
    if sys.argv[1:2] == ['play']:
        fake(sys.argv[3], sys.argv[4], int(sys.argv[2]))
    else:
        sys.exit(main())
