#!/usr/bin/env python3
"""improve.py's decisions, with programs that only pretend to train, duel and publish: who is published, and when nobody is."""
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / 'tools/duel'))
import duel  # noqa: E402

failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


def improve(train, answer, pairs=30):
    """The real improve.py in a copy of the repository's shape, its dotnet and its duel replaced."""
    with tempfile.TemporaryDirectory() as tmp:
        t = Path(tmp)
        for d in ('training', 'tools/duel', 'mod', 'dn', 'data/matches'):
            (t / d).mkdir(parents=True)
        (t / 'training/improve.py').write_bytes((REPO / 'training/improve.py').read_bytes())
        (t / 'hyperfold-bots').symlink_to(REPO / 'hyperfold-bots')
        (t / 'dn/dotnet').write_text(f'''#!{sys.executable}
import sys, pathlib
a = sys.argv
if 'Training.dll' in a[1]:
    if {train} == 0: pathlib.Path(a[a.index('--out') + 1]).write_bytes(b'candidate')
    sys.exit({train})
pathlib.Path({str(t / 'published')!r}).write_text(a[a.index('--bot') + 1]); print('published')
''')
        os.chmod(t / 'dn/dotnet', 0o755)
        (t / 'tools/duel/replace.py').write_text(SAYS.format(answer=answer))
        r = subprocess.run([sys.executable, str(t / 'training/improve.py'), '--data', str(t / 'data'), '--bot', 'lili.oracle', '--key', 'k', '--pairs', str(pairs),
                            '--game', 'g', '--launcher', 'l', '--dotnet', str(t / 'dn'), '--xvfb', 'x'], capture_output=True, text=True)
        return r.returncode, (t / 'published').exists()


# A replace.py that only answers. {answer}: what it changes in a yes.
SAYS = """import sys, json, hashlib, pathlib
v = lambda n: sys.argv[sys.argv.index(n) + 1]
sha = lambda n: hashlib.sha256(pathlib.Path(v(n)).read_bytes()).hexdigest()
r = dict(dict(replace=True, pairs=int(v('--pairs')), old=sha('--old'), new=sha('--new')), **{answer!r})
pathlib.Path(v('--out')).write_text(json.dumps(r)); sys.exit(r.get('code', 0 if r['replace'] else 1))
"""


def rounds(won, lost, drawn=0):
    who = ['a'] * won + ['b'] * lost + ['draw'] * drawn
    return [(k, s, w) for k, w in enumerate(who) for s in (0, 1)]


check(improve(0, {}) == (0, True), 'a candidate that replaces the published bot is published')
check(improve(0, {'replace': False}) == (1, False), 'one that does not is not')
check(improve(0, {'pairs': 20}) == (1, False), 'with fewer matches than asked, nobody is published')
check(improve(0, {'new': 'another'}) == (1, False) and improve(0, {'old': 'another'}) == (1, False), 'an answer about other files publishes nobody')
check(improve(0, {'code': 1}) == (1, False), 'a yes that ends as a no publishes nobody')
check(improve(1, {}) == (1, False) and improve(2, {}) == (2, False), 'no candidate, or too few matches: no duel, nobody published')
check(improve(3, {}) == (3, False), 'a training that fails is an error')


def again(runs, change=None):
    """improve.py run several times in one folder: the duel ends at the last run, won. What each run gave, how many trainings, the duels' arguments."""
    with tempfile.TemporaryDirectory() as tmp:
        t = Path(tmp)
        for d in ('training', 'tools/duel', 'mod', 'dn', 'data/matches', 'data/bots/lili.oracle'):
            (t / d).mkdir(parents=True)
        (t / 'training/improve.py').write_bytes((REPO / 'training/improve.py').read_bytes())
        (t / 'data/bots/lili.oracle/1.tfbot').write_text('one')
        # Each training gives another candidate, as new matches would.
        (t / 'dn/dotnet').write_text(f"""#!{sys.executable}
import sys, pathlib
a, t = sys.argv, pathlib.Path({str(t)!r})
if 'Training.dll' in a[1]:
    n = len(list(t.glob('trained*'))); (t / f'trained{{n}}').touch(); pathlib.Path(a[a.index('--out') + 1]).write_text(f'candidate {{n}}')
else: (t / 'published').write_bytes(pathlib.Path(a[a.index('--bot') + 1]).read_bytes())
""")
        os.chmod(t / 'dn/dotnet', 0o755)
        (t / 'tools/duel/replace.py').write_text(f"""import sys, pathlib, json
a, t = sys.argv, pathlib.Path({str(t)!r})
f = t / 'duels'; f.write_text((f.read_text() if f.exists() else '') + a[a.index('--seed') + 1] + ' ' + a[a.index('--keep') + 1] + chr(10))
if len(f.read_text().splitlines()) < {runs}: sys.exit(4)
""" + SAYS.format(answer={}))
        codes = []
        for k in range(runs + 1):
            if change and k == 1:
                change(t)
            codes.append(subprocess.run([sys.executable, str(t / 'training/improve.py'), '--data', str(t / 'data'), '--bot', 'lili.oracle', '--key', 'k', '--pairs', '30', '--work', str(t / 'work'),
                                         '--minutes', '1', '--game', 'g', '--launcher', 'l', '--dotnet', str(t / 'dn'), '--xvfb', 'x'], capture_output=True, text=True).returncode)
        out = t / 'published'
        return codes, len(list(t.glob('trained*'))), set((t / 'duels').read_text().splitlines()), out.read_text() if out.exists() else None


codes, trained, duels, out = again(3)
check(codes[:3] == [4, 4, 0] and out == 'candidate 0', f'in several runs: published at the last one only ({codes[:3]})')
check(trained == 1 and len(duels) == 1, 'in several runs: one candidate, one duel, the same draws')
check(codes[3] == 3, 'once decided, the folder decides nothing more')
codes, _, _, out = again(2, lambda t: (t / 'data/bots/lili.oracle/2.tfbot').write_text('two'))
check(codes[1] == 3 and out is None, 'another release published meanwhile: this duel publishes nobody')
codes, _, _, out = again(2, lambda t: (t / 'work/candidate.tfbot').write_text('swapped'))
check(codes[1] == 3 and out is None, 'a candidate changed meanwhile is not published')

n, mean, low, high = duel.judge(rounds(4, 0))
check(mean == 1 and low < 0.75, f'four wins out of four are not taken for certainty (from {low:.2f})')
n, mean, low, high = duel.judge(rounds(50, 50))
check(mean == 0.5 and 0.38 < low < 0.42 and 0.58 < high < 0.62, f'half and half over 100 pairs: {low:.2f} to {high:.2f}')
n, mean, low, high = duel.judge([(k, s, 'a' if s == 0 else 'b') for k in range(50) for s in (0, 1)])
check(mean == 0.5 and high - low < 0.1, 'a level that always favours one seat teaches nothing and costs no certainty')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
