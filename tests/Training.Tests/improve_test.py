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


def improve(train, rounds, pairs=30):
    """The real improve.py in a copy of the repository's shape, its dotnet and its duel replaced."""
    with tempfile.TemporaryDirectory() as tmp:
        t = Path(tmp)
        for d in ('training', 'tools/duel', 'mod', 'dn', 'data/matches'):
            (t / d).mkdir(parents=True)
        (t / 'training/improve.py').write_bytes((REPO / 'training/improve.py').read_bytes())
        (t / 'mod/bots').symlink_to(REPO / 'mod/bots')
        (t / 'dn/dotnet').write_text(f'''#!{sys.executable}
import sys, pathlib
a = sys.argv
if 'Training.dll' in a[1]:
    if {train} == 0: pathlib.Path(a[a.index('--out') + 1]).write_bytes(b'candidate')
    sys.exit({train})
pathlib.Path({str(t / 'published')!r}).write_text(a[a.index('--bot') + 1]); print('published')
''')
        os.chmod(t / 'dn/dotnet', 0o755)
        n, mean, low, high = duel.judge(rounds) if rounds else (0, 0, 0, 0)
        result = json.dumps({'pairs': n, 'asked': pairs, 'low': low, 'high': high})
        (t / 'tools/duel/duel.py').write_text(f'import sys\nopen(sys.argv[sys.argv.index("--out") + 1], "w").write({result!r})\nsys.exit(0 if {low} > 0.5 else 1)\n')
        r = subprocess.run([sys.executable, str(t / 'training/improve.py'), '--data', str(t / 'data'), '--bot', 'lili.oracle', '--key', 'k', '--pairs', str(pairs),
                            '--game', 'g', '--launcher', 'l', '--dotnet', str(t / 'dn'), '--xvfb', 'x'], capture_output=True, text=True)
        return r.returncode, (t / 'published').exists()


def rounds(won, lost, drawn=0):
    who = ['a'] * won + ['b'] * lost + ['draw'] * drawn
    return [(k, s, w) for k, w in enumerate(who) for s in (0, 1)]


check(improve(0, rounds(27, 3)) == (0, True), 'a candidate that clearly wins is published')
check(improve(0, rounds(16, 14)) == (1, False), 'one that wins by a little is not')
check(improve(0, rounds(3, 27)) == (1, False), 'one that loses is not')
check(improve(0, rounds(20, 0)) == (1, False), 'a duel stopped before its end publishes nobody, even while winning')
check(improve(1, []) == (1, False) and improve(2, []) == (2, False), 'no candidate, or too few matches: no duel, nobody published')
check(improve(3, []) == (3, False), 'a training that fails is an error')
n, mean, low, high = duel.judge(rounds(4, 0))
check(mean == 1 and low < 0.75, f'four wins out of four are not taken for certainty (from {low:.2f})')
n, mean, low, high = duel.judge(rounds(50, 50))
check(mean == 0.5 and 0.38 < low < 0.42 and 0.58 < high < 0.62, f'half and half over 100 pairs: {low:.2f} to {high:.2f}')
n, mean, low, high = duel.judge([(k, s, 'a' if s == 0 else 'b') for k in range(50) for s in (0, 1)])
check(mean == 0.5 and high - low < 0.1, 'a level that always favours one seat teaches nothing and costs no certainty')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
