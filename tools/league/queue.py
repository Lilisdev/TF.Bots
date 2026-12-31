#!/usr/bin/env python3
"""The league's queue: checks each bot sent, plays its rating duels in the real game, rates it. Run again and again: each run goes on from the last.

Usage: queue.py --inbox DIR --states DIR --work DIR --results DIR --average NAME,NAME... --mark NAME:MS:FILE.tfbot [--mark ...] --duel "COMMAND"
                [--pairs 10] [--seed 5132] [--reaction 67] [--minutes 9] [--at-once 1] [--duels N]

INBOX      SHA256.tfbot and SHA256.json, the second written last; only read, never written
STATES     SHA256.json for the website: {"status": "refused", "queued", "playing" or "rated", "reason", "played", "of", "rating", "ecart", "name", "version", "author"}
WORK       this tool's own notes, its copy of the bots accepted, and their duels
RESULTS    the league's finished duels, A--B.json (duel.py --out), its bots named NAME_MS
--average  the bots of RESULTS whose average is 1000
--mark     a bot everybody meets, as RESULTS names it
--duel     what plays a duel: tools/duel/duel.py with all it needs from the machine; what is about the two bots is added here
Exit 0: nothing left to play; 4: some is left; 1: this machine or these arguments are at fault, no bot is blamed.
"""
import argparse
import fcntl
import hashlib
import json
import os
import re
import shlex
import shutil
import signal
import subprocess
import sys
import threading
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
# Last, and not first as Python puts it: this file has the name of a module of Python, which ThreadPoolExecutor needs.
sys.path = [p for p in sys.path if Path(p).resolve() != HERE] + [str(HERE), str(HERE.parent / 'duel')]
from concurrent.futures import ThreadPoolExecutor  # noqa: E402
import elo  # noqa: E402
import intake  # noqa: E402
import style  # noqa: E402

SPREAD = 2          # ratings are twice as far apart as Elo, around 1000 (Glicko.Spread)
MOST_CRASHES = 3
GRACE = 240         # seconds a duel may go on after the run's time: the part it had begun
IDLE = 5            # tfmatch's button byte when nothing is pressed
# What duel.py says when the game ran and the fault may be the bot's. Anything else is the machine's: "does not live long
# enough" is the game killed for want of memory or hung while loading, five times (duel.py), not the bot.
IN_GAME = re.compile(r'\[duel\]|repeats itself for ever|not enough pairs')
UNREAD = 'no bot duel.a'   # the game did not take the file: its reader refused it


def write(path, data):
    """Beside, then renamed: nobody reads half a file."""
    new = path.with_name(path.name + '.new')
    new.write_text(json.dumps(data))
    new.chmod(0o644)
    new.replace(path)


def idle(records):
    """In every recorded round some archer pressed nothing from start to end: True. False: no. None: no round recorded.
    A record does not say who is who, but our own bots never stand still for a round."""
    files = list(records.glob('*.tfmatch'))
    for f in files:
        buttons = style.first_round(f)[3]
        if all(set(buttons[seat * 2::4]) - {IDLE} for seat in (0, 1)):
            return False
    return True if files else None


class Queue:
    def __init__(self, args):
        self.args, self.began, self.lock = args, time.time(), threading.Lock()
        self.left = args.duels if args.duels is not None else 1 << 30
        self.bots = args.work / 'bots'
        for d in (args.states, self.bots):
            d.mkdir(parents=True, exist_ok=True)

    def state(self, sha):
        f = self.args.states / f'{sha}.json'
        return json.loads(f.read_text()) if f.is_file() else None

    def tell(self, sha, about, status, played=0, **more):
        write(self.args.states / f'{sha}.json', {'status': status, 'reason': '', 'played': played, 'of': len(self.args.mark), **about, **more})
        print(f'{time.strftime("%T")} {sha[:12]} {about["name"]} {about["version"]}: {status} {more or f"{played}/{len(self.args.mark)}"}', flush=True)

    def jobs(self):
        return {f.parent.name: json.loads(f.read_text()) for f in self.bots.glob('*/job.json')}

    def take(self):
        """Says of each new file whether it plays."""
        jobs = self.jobs()
        for note in sorted(self.args.inbox.glob('*.json'), key=lambda f: (f.lstat().st_mtime, f.name)):
            sha, state = note.stem, self.state(note.stem)
            file = note.with_suffix('.tfbot')
            if not re.fullmatch(r'[0-9a-f]{64}', sha) or not file.exists() or sha in jobs or state and state['status'] in ('refused', 'rated'):
                continue
            try:
                data = intake.read(file)
            except OSError as e:
                print(f'{sha[:12]}: not read ({e})', flush=True)
                continue
            m, reason = intake.check(data)
            if not reason and hashlib.sha256(data).hexdigest() != sha:
                reason = 'the file is not the one its sha256 names'
            about = {k: intake.plain((m or {}).get(k, ''), 60) for k in ('name', 'version', 'author')}
            # The name shown of who sent it proves nothing. "owner" (beside the file, written by the site: a stable key of the
            # account, never shown nor used as a path) does: an id is its first owner's. Without owners, the versions of an id
            # only go up, whoever sends them.
            try:
                owner = json.loads(note.read_text()).get('owner')
            except (ValueError, OSError, AttributeError):
                owner = None
            owner = owner if isinstance(owner, str) and 0 < len(owner) <= 200 else None
            same = [j for j in jobs.values() if m and j['id'] == m.get('id')]
            first = next((j.get('owner') for j in sorted(same, key=lambda j: j['at']) if j.get('owner')), None)
            # A file without owner never holds an id against a checked account (Hyperfold, 1/1): its versions do not count then.
            before = max((j['version'] for j in same if not owner or j.get('owner') == owner), default=None)
            if not reason and first and owner != first:
                reason = f'{m["id"]} belongs to another author'
            elif not reason and before is not None and m['version'] <= before:
                reason = f'version {m["version"]} of {m["id"]} does not come after {before}, already in the league'
            if reason:
                self.tell(sha, about, 'refused', reason=intake.plain(reason))
                continue
            home = self.bots / sha
            home.mkdir(exist_ok=True)
            (home / 'bot.tfbot').write_bytes(data)
            jobs[sha] = {'id': m['id'], 'version': m['version'], 'about': about, 'at': time.time(), 'crashes': {}, 'acted': False, **({'owner': owner} if owner else {})}
            # The state first: a job without a state would never be told to anybody.
            self.tell(sha, about, 'queued')
            write(home / 'job.json', jobs[sha])

    def out(self, sha, mark):
        return self.bots / sha / f'{mark[0]}_{mark[1]}.json'

    def played(self, sha):
        return sum(self.out(sha, m).is_file() for m in self.args.mark)

    def over(self, sha):
        return self.state(sha)['status'] in ('refused', 'rated')

    def duel(self, item):
        sha, mark = item
        out, args = self.out(sha, mark), self.args
        home, name = out.parent, f'{mark[0]}_{mark[1]}'
        with self.lock:
            minutes = args.minutes - (time.time() - self.began) / 60
            if self.over(sha) or out.is_file():
                return 'done'
            if minutes < 1 or self.left < 1:
                return 'left'
            self.left -= 1
            job = json.loads((home / 'job.json').read_text())
        keep, records, fresh = home / name, home / f'{name}.rounds', out.with_suffix('.out')
        command = [*shlex.split(args.duel), '--a', home / 'bot.tfbot', '--b', mark[2], '--reaction-a', args.reaction, '--reaction-b', mark[1], '--pairs', args.pairs,
                   '--part', min(5, args.pairs), '--seed', args.seed, '--keep', keep, '--minutes', f'{minutes:.1f}', '--out', fresh]
        if not job['acted']:
            records.mkdir(exist_ok=True)
            command += ['--record', records]
        fresh.unlink(missing_ok=True)
        with subprocess.Popen([str(c) for c in command], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors='replace', start_new_session=True) as p:
            try:
                said, _ = p.communicate(timeout=minutes * 60 + args.grace)
                hung = False
            except subprocess.TimeoutExpired:
                os.killpg(p.pid, signal.SIGKILL)
                said, hung = p.communicate()[0], True
        with self.lock:
            return self.judge(sha, mark, fresh, keep, records, said, p.returncode, hung)

    def judge(self, sha, mark, fresh, keep, records, said, code, hung):
        """What a duel that ended leaves: a result, a crash of the bot, or a fault of ours."""
        name, home = f'{mark[0]}_{mark[1]}', self.bots / sha
        if self.over(sha):   # refused meanwhile, by another duel
            return 'done'
        job = json.loads((home / 'job.json').read_text())
        if not hung and code == 4:
            return 'left'
        d = json.loads(fresh.read_text()) if not hung and fresh.is_file() else None
        if d and d['pairs'] >= d['asked']:
            still = None if job['acted'] else idle(records)
            shutil.rmtree(records, ignore_errors=True)
            if still:
                self.tell(sha, job['about'], 'refused', self.played(sha), reason='never acts in game')
                return 'done'
            job['acted'] = job['acted'] or still is False
            write(home / 'job.json', job)
            fresh.replace(self.out(sha, mark))
            self.tell(sha, job['about'], 'playing', self.played(sha))
            return 'done'
        last = ' | '.join(said.strip().splitlines()[-3:])[-400:]
        if 'is from another duel or another build' in said:
            shutil.rmtree(keep)
            print(f'{sha[:12]} {name}: the game changed, this duel begins again', flush=True)
            return 'left'
        # A duel stopped before any round was played hung on the machine (a game that never started), not on the bot.
        if not ((hung and '[duel] round' in said) or d or (not hung and IN_GAME.search(said))) or 'no bot duel.b' in said:
            print(f'FAULT {sha[:12]} {name} (code {code}): {last}', flush=True)
            return 'fault'
        if d:   # rounds are missing in what is kept: from the start
            shutil.rmtree(keep, ignore_errors=True)
        job['crashes'][name] = job['crashes'].get(name, 0) + 1
        write(home / 'job.json', job)
        print(f'CRASH {job["crashes"][name]} {sha[:12]} {name} ({"hung" if hung else f"code {code}"}): {last}', flush=True)
        if job['crashes'][name] < MOST_CRASHES:
            return 'left'
        self.tell(sha, job['about'], 'refused', self.played(sha), reason='the game does not read this file' if UNREAD in said else 'crashed in game')
        return 'done'

    def rate(self, sha):
        """Its Elo among the league's bots, then on the league's scale."""
        league = [elo.load(':'.join((*f.stem.split('--'), str(f)))) for f in sorted(self.args.results.glob('*--*.json'))]
        own = [elo.load(f'sent:{m[0]}_{m[1]}:{self.out(sha, m)}') for m in self.args.mark]
        average = set(self.args.average)
        names = {n for d in league for n in d[:2]}
        if average - names:
            raise SystemExit(f'ERROR: no duel of {", ".join(sorted(average - names))} in the results')
        # Bots no duel links to the others yet have no place on the scale.
        linked = elo.linked(league + own, min(average))
        if not average | {'sent'} <= linked:
            raise SystemExit('ERROR: no duel links the bots of --average and this one')
        rating = elo.fit([(a, b, sum(s), 2 * len(s)) for a, b, s in league + own if a in linked], average)['sent']
        self.tell(sha, json.loads((self.bots / sha / 'job.json').read_text())['about'], 'rated', len(self.args.mark),
                  rating=max(0, min(3000, round(1000 + SPREAD * (rating - 1000)))), ecart=SPREAD)

    def run(self):
        self.take()
        waiting = sorted((s for s in self.jobs() if not self.over(s)), key=lambda s: self.jobs()[s]['at'])
        with ThreadPoolExecutor(self.args.at_once) as pool:
            got = list(pool.map(self.duel, [(s, m) for s in waiting for m in self.args.mark]))
        for sha in waiting:
            if not self.over(sha) and self.played(sha) == len(self.args.mark):
                self.rate(sha)
        print(f'{len(waiting)} bots waited, {got.count("left")} duels left, {got.count("fault")} faults of the machine', flush=True)
        return 1 if 'fault' in got else 4 if 'left' in got else 0


def main(argv=None):
    def mark(text):
        name, ms, file = text.split(':', 2)
        return name, int(ms), Path(file).resolve(strict=True)
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for folder in ('inbox', 'states', 'work', 'results'):
        p.add_argument(f'--{folder}', type=lambda t: Path(t).resolve(), required=True)
    p.add_argument('--average', type=lambda s: s.split(','), required=True)
    p.add_argument('--mark', type=mark, action='append', required=True)
    p.add_argument('--duel', required=True)
    p.add_argument('--pairs', type=int, default=10)
    p.add_argument('--seed', type=int, default=5132)
    p.add_argument('--reaction', type=int, default=67)
    p.add_argument('--minutes', type=float, default=9)
    p.add_argument('--grace', type=float, default=GRACE, help='seconds a duel may go on after that')
    p.add_argument('--at-once', type=int, default=1, help='duels at once')
    p.add_argument('--duels', type=int, help='start no more than that many in this run')
    args = p.parse_args(argv)
    args.work.mkdir(parents=True, exist_ok=True)
    with open(args.work / 'lock', 'w') as alone:
        try:
            fcntl.flock(alone, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            print('another run is playing')
            return 4
        return Queue(args).run()


if __name__ == '__main__':
    raise SystemExit(main())
