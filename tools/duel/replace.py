#!/usr/bin/env python3
"""Does a new version of a bot replace the old one? Whole matches as Quick Play's, in the real game, against every bot (README.md, "Replacing a bot").

The new version must score more than half against the old one, and more than the old one did, on the same draws, against every other bot.

Usage: replace.py --old OLD.tfbot --new NEW.tfbot --bots hyperfold-bots/bots --keep DIR --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--pairs 50] [--minutes 10] [--out FILE.json]
Build first: mod, tools/duel/Duel. The same command goes on from what DIR keeps.
Exit 0: it replaces the old one; 1: it does not; 3: an error; 4: matches are left for the next run.
"""
import argparse
import hashlib
import json
import subprocess
import sys
import time
import zipfile
from pathlib import Path

GOAL = 5   # rounds to take a tower, as Quick Play's


def bot_id(path):
    with zipfile.ZipFile(path) as z:
        return json.loads(z.read('bot.json'))['id']


def passes(new, old=None):
    """Against the old version (old is None), more than half; against another bot, more than the old version, or everything as it did."""
    if old is None:
        return new > 0.5
    return new > old or new == old == 1


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--old', type=Path, required=True)
    p.add_argument('--new', type=Path, required=True)
    p.add_argument('--bots', type=Path, required=True, help='the folder of every bot; the one of the same id is left out')
    p.add_argument('--keep', type=Path, required=True)
    p.add_argument('--pairs', type=int, default=50, help='against each bot: a pair is two matches, the seats exchanged')
    p.add_argument('--seed', type=int, default=1)
    p.add_argument('--jobs', type=int, default=1)
    p.add_argument('--minutes', type=float, default=0)
    p.add_argument('--lock')
    p.add_argument('--out', type=Path)
    for name in ('--game', '--launcher', '--dotnet', '--xvfb'):
        p.add_argument(name, required=True)
    args = p.parse_args()
    began = time.time()
    who = bot_id(args.old)
    if bot_id(args.new) != who:
        p.error('--old and --new are two different bots')
    others = {bot_id(f): f for f in sorted(args.bots.glob('*.tfbot'))}
    others.pop(who, None)
    if not others:
        p.error('no other bot in --bots')
    args.keep.mkdir(parents=True, exist_ok=True)

    def score(name, a, b, seed):
        """A's score against B, or None: matches are left."""
        left = args.minutes and args.minutes - (time.time() - began) / 60
        if args.minutes and left <= 0:
            return None
        out = args.keep / f'{name}.json'
        out.unlink(missing_ok=True)
        code = subprocess.run([sys.executable, str(Path(__file__).with_name('duel.py')), '--a', str(a), '--b', str(b), '--matches', str(GOAL), '--pairs', str(args.pairs), '--seed', str(seed),
                               '--jobs', str(args.jobs), '--keep', str(args.keep / name), '--out', str(out), '--game', args.game, '--launcher', args.launcher, '--dotnet', args.dotnet, '--xvfb', args.xvfb,
                               *(['--minutes', f'{left:.2f}'] if args.minutes else []), *(['--lock', args.lock] if args.lock else [])], stdout=subprocess.DEVNULL).returncode
        if code == 4 and args.minutes:
            return None
        result = json.loads(out.read_text()) if out.is_file() else None
        if code not in (0, 1) or not result or result['pairs'] != args.pairs:
            raise SystemExit(3)
        return result['score']

    table, answer = [], True
    for k, (name, rival) in enumerate([('itself', args.old), *others.items()]):
        old = None
        if name != 'itself':
            old = score(f'old-{name}', args.old, rival, args.seed + k)
            if old is None:
                sys.exit(4)
        new = score(f'new-{name}', args.new, rival, args.seed + k)
        if new is None:
            sys.exit(4)
        ok = passes(new, old)
        table.append({'against': name, 'new': new, 'old': old, 'passes': ok})
        print(f'against {name}: new {100 * new:.1f} %' + ('' if old is None else f', old {100 * old:.1f} %') + ('' if ok else ': not better'), flush=True)
        if not ok:
            answer = False
            break
    if args.out:
        args.out.write_text(json.dumps({'replace': answer, 'pairs': args.pairs, 'old': hashlib.sha256(args.old.read_bytes()).hexdigest(), 'new': hashlib.sha256(args.new.read_bytes()).hexdigest(), 'table': table}))
    print(f'{who}: ' + ('the new version replaces the old one' if answer else 'the old version stays'))
    sys.exit(0 if answer else 1)


if __name__ == '__main__':
    main()
