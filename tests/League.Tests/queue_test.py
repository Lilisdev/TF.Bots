#!/usr/bin/env python3
"""tools/league/queue.py without the game: a made-up player of duels whose answer depends on the bot's name."""
import contextlib
import gzip
import hashlib
import importlib.util
import io
import json
import math
import os
import shlex
import struct
import subprocess
import sys
import tempfile
import time
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


def record(folder, buttons):
    """A tfmatch of one round where the two archers held these buttons."""
    b = struct.pack('<8s16siB3sBBB', b'TFMATCH1', b'', 0, 3, b'0.1', 0, 0, 2) + struct.pack('<BBBH', 0, 255, 2, 67) + struct.pack('<BBBH', 1, 255, 2, 67)
    b += struct.pack('<H96s96sbH', 1, b'', b'', 0, 4) + bytes([buttons[0], 0, buttons[1], 0]) * 4 + struct.pack('<BhhhhBBBB', *[0] * 9) * 2 + struct.pack('<BB?hh', 0, 0, False, 0, 0)
    (folder / f'{len(list(folder.iterdir()))}.tfmatch').write_bytes(gzip.compress(b))


def made_up_duel(args):
    o = dict(zip(args[::2], args[1::2]))
    with zipfile.ZipFile(o['--a']) as z:
        name = json.loads(z.read('bot.json'))['name']
    with open(os.environ['CALLS'], 'a') as f:
        f.write(f'{name} {Path(o["--b"]).stem} {o["--reaction-a"]} {o["--reaction-b"]} {o["--pairs"]}\n')
    if name == 'CRASH':
        raise SystemExit('ERROR: [duel] FAIL no bot duel.a')
    if name == 'HANG':
        print('[duel] round 1 of 10', flush=True)
        time.sleep(60)
    if name == 'NOSTART':
        time.sleep(60)
    if name == 'MEMORY':
        raise SystemExit('ERROR: the game does not live long enough here')
    if name == 'NOGAME':
        raise SystemExit('unshare: not allowed')
    if name == 'BADMARK':
        raise SystemExit('ERROR: [duel] FAIL no bot duel.b')
    if name == 'SLOW':
        raise SystemExit(4)
    if name == 'REBUILT' and Path(o['--keep']).is_dir():
        raise SystemExit('ERROR: 0.json is from another duel or another build: choose another folder')
    if '--record' in o:
        record(Path(o['--record']), (5, 21) if name == 'IDLE' else (6, 21))
    n = int(o['--pairs'])
    won = {'STRONG': 'a', 'IDLE': 'b'}.get(name)
    rounds = [[str(p), str(s), won or 'ab'[s], '600', '00', '1'] for p in range(n) for s in (0, 1)]
    Path(o['--out']).write_text(json.dumps({'pairs': n - (name == 'PARTIAL'), 'asked': n, 'score': 0.5, 'rounds': rounds, 'deaths': []}))
    raise SystemExit(1)   # duel.py: "not proven"


if len(sys.argv) > 1:
    made_up_duel(sys.argv[1:])

sys.dont_write_bytecode = True
found = importlib.util.spec_from_file_location('league_queue', ROOT / 'tools/league/queue.py')
queue = importlib.util.module_from_spec(found)
found.loader.exec_module(queue)
failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


def packed(name, version='1', author='Someone'):
    out = io.BytesIO()
    with zipfile.ZipFile(out, 'w') as z:
        z.writestr('bot.json', json.dumps({'format': 'tfbot/1', 'id': f'someone.{name.lower()}', 'name': name, 'version': version, 'author': author,
                                           'brain': {'kind': 'tfbots.search', 'version': 1}}))
    return out.getvalue()


class League:
    """A folder for each part, two marks, and results where both are worth 1000."""

    def __init__(self, t):
        self.t, self.n = Path(t), 0
        for d in ('inbox', 'results'):
            (self.t / d).mkdir()
        for m in ('one', 'two'):
            (self.t / f'{m}.tfbot').write_bytes(b'')
        rounds = [[str(p), str(s), 'ab'[s], '600', '00', '1'] for p in range(10) for s in (0, 1)]
        (self.t / 'results/one_67--two_0.json').write_text(json.dumps({'pairs': 10, 'asked': 10, 'rounds': rounds}))
        os.environ['CALLS'] = str(self.t / 'calls')
        (self.t / 'calls').touch()

    def send(self, data, sha=None, note=True, owner=None):
        sha = sha or hashlib.sha256(data).hexdigest()
        (self.t / f'inbox/{sha}.tfbot').write_bytes(data)
        if note:
            (self.t / f'inbox/{sha}.json').write_text(json.dumps({'uploader': '../../x', 'at': '2026-12-31T00:00:00Z', **({'owner': owner} if owner else {})}))
            self.n += 1
            os.utime(self.t / f'inbox/{sha}.json', (self.n, self.n))
        return sha

    def run(self, *more):
        said = io.StringIO()
        with contextlib.redirect_stdout(said):
            code = queue.main(['--inbox', f'{self.t}/inbox', '--states', f'{self.t}/states', '--work', f'{self.t}/work', '--results', f'{self.t}/results', '--average', 'one_67,two_0',
                               '--mark', f'one:67:{self.t}/one.tfbot', '--mark', f'two:0:{self.t}/two.tfbot', '--duel', shlex.join([sys.executable, '-I', __file__]), *more])
        self.said = said.getvalue()
        return code

    def state(self, sha):
        f = self.t / f'states/{sha}.json'
        return json.loads(f.read_text()) if f.is_file() else None

    def calls(self):
        return (self.t / 'calls').read_text().splitlines()


@contextlib.contextmanager
def league():
    with tempfile.TemporaryDirectory() as t:
        yield League(t)


for how in ([], ['-I']):
    r = subprocess.run([sys.executable, *how, ROOT / 'tools/league/queue.py', '--help'], capture_output=True, text=True)
    check(r.returncode == 0, f'python3 {" ".join(how)} queue.py starts, though Python has a module of that name')

with league() as l:
    sha = l.send(packed('EVEN'))
    before = sorted((f.name, f.stat().st_mtime_ns) for f in (l.t / 'inbox').iterdir())
    check(l.run('--duels', '0') == 4 and l.state(sha) == {'status': 'queued', 'reason': '', 'played': 0, 'of': 2, 'name': 'EVEN', 'version': '1', 'author': 'Someone'}, f'queued: {l.state(sha)}')
    check(l.run('--duels', '1') == 4 and (l.state(sha)['status'], l.state(sha)['played']) == ('playing', 1), 'one duel, then playing 1/2')
    check(l.run() == 0 and l.state(sha)['status'] == 'rated' and l.state(sha)['rating'] == 1000 and l.state(sha)['ecart'] == 2, f'an even bot is worth 1000: {l.state(sha)}')
    check(l.run() == 0 and l.calls() == ['EVEN one 67 67 10', 'EVEN two 67 0 10'], f'each duel once, as asked: {l.calls()}')
    check(sorted((f.name, f.stat().st_mtime_ns) for f in (l.t / 'inbox').iterdir()) == before, 'nothing is written in the inbox')
    check((l.t / f'states/{sha}.json').stat().st_mode & 0o777 == 0o644 and len(list((l.t / 'states').iterdir())) == 1, 'a state everybody may read, nothing beside it')
    again = l.send(packed('EVEN', author='Other'))
    newer = l.send(packed('EVEN', '2'))
    l.run('--duels', '0')
    check(l.state(again)['status'] == 'refused' and 'does not come after' in l.state(again)['reason'], f'the same version twice: {l.state(again)["reason"]}')
    check(l.state(newer)['status'] == 'queued', 'a higher version is queued')

with league() as l:
    blocker = l.send(packed('EVEN', '~~~~~~'))
    l.run('--duels', '0')
    real = l.send(packed('EVEN', '1'), owner='account-1')
    l.run('--duels', '0')
    check(l.state(real)['status'] == 'queued', f'a file without owner does not hold the id against a checked account: {l.state(real)}')

with league() as l:
    mine = l.send(packed('EVEN', '1'), owner='account-1')
    l.run('--duels', '0')
    theirs = l.send(packed('EVEN', '~~~~~~'), owner='account-2')
    nobody = l.send(packed('EVEN', '~~~~~'))
    again = l.send(packed('EVEN', '2'), owner='account-1')
    l.run('--duels', '0')
    check(l.state(theirs)['status'] == 'refused' and 'another author' in l.state(theirs)['reason'], f'an id is its first owner: {l.state(theirs)}')
    check(l.state(nobody)['status'] == 'refused' and 'another author' in l.state(nobody)['reason'], 'nor anybody without an owner')
    check(l.state(again)['status'] == 'queued', 'its owner sends a new version')
    check('account' not in json.dumps(l.state(again)), 'the owner is never shown')

with league() as l:
    strong = l.send(packed('STRONG'))
    check(l.run('--at-once', '2') == 0, 'two duels at once')
    # 40 rounds won, and one drawn round that was not played for each of the two duels.
    x = l.state(strong)['rating']
    check(abs(x - 1000 - 2 * 400 * math.log10(41 / 1)) < 3, f'who wins all of 40 rounds: {x}')

with league() as l:
    broken = l.send(b'PK, but no zip')
    wrong = l.send(packed('WRONG'), '0' * 64)
    alone = l.send(packed('ALONE'), note=False)
    check(l.run() == 0 and l.state(broken)['reason'] == 'not a valid zip' and l.state(broken)['status'] == 'refused', f'a broken zip: {l.state(broken)}')
    check(l.state(wrong)['status'] == 'refused' and 'sha256' in l.state(wrong)['reason'], 'a file that is not its sha256')
    check(l.state(alone) is None and l.calls() == [], 'without its .json a file waits')
    long = l.send(packed('LONG', author='A\u202e\n' + 'b' * 500))
    l.run('--duels', '0')
    check(l.state(long)['author'].startswith('Abbb') and len(l.state(long)['author']) == 60, 'the author is one short line')

with league() as l:
    sha = l.send(packed('CRASH'))
    got = [(l.run(), l.state(sha)['status']) for _ in range(3)]
    check(got == [(4, 'queued'), (4, 'queued'), (0, 'refused')] and l.state(sha)['reason'] == 'the game does not read this file', f'three crashes, the file unread: {got} {l.state(sha)["reason"]}')
    n = len(l.calls())
    check(l.run() == 0 and len(l.calls()) == n, 'then it plays no more')

with league() as l:
    sha = l.send(packed('HANG'))
    l.run('--minutes', '1.01', '--grace', '-60', '--duels', '1')
    check('CRASH 1' in l.said and 'hung' in l.said, 'a duel that hangs after its first round is stopped and counts')

with league() as l:
    sha = l.send(packed('NOSTART'))
    l.run('--minutes', '1.01', '--grace', '-60', '--duels', '1')
    check('CRASH' not in l.said and 'FAULT' in l.said and l.state(sha)['status'] == 'queued', 'a duel stopped before any round: the machine, not the bot')

for name, code in (('NOGAME', 1), ('BADMARK', 1), ('SLOW', 4), ('MEMORY', 1)):
    with league() as l:
        sha = l.send(packed(name))
        check({l.run() for _ in range(4)} == {code} and l.state(sha)['status'] == 'queued', f'{name}: exit {code}, the bot is not blamed')

with league() as l:
    sha = l.send(packed('PARTIAL'))
    l.run()
    check('CRASH 1' in l.said and l.state(sha)['status'] == 'queued', 'rounds missing: not a result')

with league() as l:
    sha = l.send(packed('REBUILT'))
    keep = l.t / f'work/bots/{sha}/one_67'
    l.run('--duels', '0')
    keep.mkdir()
    check(l.run() == 4 and not keep.is_dir() and 'CRASH' not in l.said and l.run() == 0 and l.state(sha)['status'] == 'rated', 'a new build: the duel begins again, no crash')

with league() as l:
    sha = l.send(packed('IDLE'))
    check(l.run() == 0 and l.state(sha)['status'] == 'refused' and l.state(sha)['reason'] == 'never acts in game', f'a bot that never acts: {l.state(sha)}')

with league() as l:
    sha = l.send(packed('EVEN'))
    (l.t / 'results/one_67--two_0.json').unlink()
    try:
        l.run()
        check(False, 'no rating without the league')
    except SystemExit as e:
        check('no duel of' in str(e) and l.state(sha)['status'] == 'playing', f'no rating without the league: {e}')

print(f'{failures} failed')
sys.exit(1 if failures else 0)
