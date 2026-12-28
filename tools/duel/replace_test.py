#!/usr/bin/env python3
"""replace.py's answer, with a duel.py that only pretends to play."""
import json
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


# Scores by "bot A:bot B"; each duel played is written down with its seed. "late": the first run stops there.
FAKE = """import sys, json, zipfile, pathlib
t = pathlib.Path({t!r}); v = lambda n: sys.argv[sys.argv.index(n) + 1]
name = lambda n: json.loads(zipfile.ZipFile(v(n)).read('bot.json'))['version']
key = name('--a') + ':' + name('--b'); s = json.loads((t / 'scores').read_text())
with open(t / 'played', 'a') as f: f.write(key + ' ' + v('--seed') + ' ' + v('--matches') + ' ' + v('--pairs') + '\\n')
late = t / 'late'
if late.exists() and late.read_text() == key: late.unlink(); sys.exit(4)
if s[key] == 'broken': sys.exit(2)
pathlib.Path(v('--out')).write_text(json.dumps(dict(pairs=int(v('--pairs')) - (s[key] == 'short'), score=1 if s[key] == 'short' else s[key]))); sys.exit(0 if s[key] != 'short' and s[key] > .6 else 1)
"""


def run(scores, late=None, times=1, new_id='x.me'):
    with tempfile.TemporaryDirectory() as tmp:
        t = Path(tmp)
        (t / 'bots').mkdir()

        def bot(path, bot_id, version):
            with zipfile.ZipFile(path, 'w') as z:
                z.writestr('bot.json', json.dumps({'id': bot_id, 'version': version}))
        bot(t / 'old', 'x.me', 'old')
        bot(t / 'new', new_id, 'new')
        for n, i in (('me', 'x.me'), ('p', 'x.p'), ('q', 'x.q')):
            bot(t / f'bots/{n}.tfbot', i, n)
        (t / 'replace.py').write_bytes((HERE / 'replace.py').read_bytes())
        (t / 'duel.py').write_text(FAKE.format(t=str(t)))
        (t / 'scores').write_text(json.dumps(scores))
        if late:
            (t / 'late').write_text(late)
        codes = [subprocess.run([sys.executable, str(t / 'replace.py'), '--old', str(t / 'old'), '--new', str(t / 'new'), '--bots', str(t / 'bots'), '--keep', str(t / 'k'), '--out', str(t / 'o.json'),
                                 '--game', 'g', '--launcher', 'l', '--dotnet', 'd', '--xvfb', 'x', *(['--minutes', '5'] if late else [])], capture_output=True, text=True).returncode for _ in range(times)]
        played = (t / 'played').read_text().splitlines() if (t / 'played').exists() else []
        return codes, played, json.loads((t / 'o.json').read_text()) if (t / 'o.json').exists() else None


good = {'new:old': .55, 'old:p': .7, 'new:p': .71, 'old:q': .4, 'new:q': .5}
codes, played, out = run(good)
check(codes == [0] and out['replace'] is True and [r['against'] for r in out['table']] == ['itself', 'x.p', 'x.q'], 'better than the old one against everyone: it replaces it')
check(played == ['new:old 1 5 50', 'old:p 2 5 50', 'new:p 2 5 50', 'old:q 3 5 50', 'new:q 3 5 50'], f'every other bot, never its own shipped file, the same draws for both, 100 matches each ({played})')
check(run({**good, 'new:q': .39})[0] == [1], 'worse against one bot alone: it does not')
check(run({**good, 'new:p': .7})[0] == [1], 'equal is not better')
check(run({**good, 'old:p': 1, 'new:p': 1})[0] == [0], 'both won everything: nothing more could be asked')
codes, played, out = run({**good, 'new:old': .5})
check(codes == [1] and len(played) == 1 and out['replace'] is False, 'half against the old one is not enough, and the others are not played for nothing')
check(run({**good, 'new:p': 'broken'})[0] == [3] and run({**good, 'new:p': 'broken'})[2] is None, 'a duel that fails is an error, not an answer')
check(run({**good, 'new:p': 'short'})[0] == [3], 'a duel with fewer matches than asked is an error')
codes, _, out = run(good, late='new:p', times=2)
check(codes == [4, 0] and out['replace'] is True, 'out of time: the same command goes on')
check(run(good, late='new:p')[2] is None, 'out of time: no answer is written')
check(run(good, new_id='x.other')[0] == [2], 'two different bots are refused')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
