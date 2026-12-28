#!/usr/bin/env python3
"""From received matches to a published bot: train a candidate, and publish it only if tools/duel/replace.py says that it replaces the published one.

Usage: improve.py --data DIR --bot ID --key PRIVATE.pem --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--jobs 1] [--lock FILE] [--least 50] [--work DIR --minutes 10]
  --data   the server's folder: matches/ is read, bots/ is written
  The published bot is the server's latest release of ID, or the one the mod ships.
Build first: mod, server, training, tools/duel/Duel. Each duel draws its own levels: the seed comes from the candidate itself.
  --work   an empty folder that keeps the candidate and the duel's parts: with --minutes, the same command again goes on from there
Exit 0: published; 1: not better, nothing published; 2: not enough matches; 3: an error; 4: the duel goes on at the next run.
"""
import argparse
import hashlib
import json
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]


def bot_id(path):
    with zipfile.ZipFile(path) as z:
        return json.loads(z.read('bot.json'))['id']


def published(data, wanted):
    """The latest release on the server, else the shipped file."""
    releases = sorted((data / 'bots' / wanted).glob('*.tfbot'), key=lambda f: int(f.stem))
    if releases:
        return releases[-1]
    return next(f for f in sorted((REPO / 'hyperfold-bots/bots').glob('*.tfbot')) if bot_id(f) == wanted)


def better(result, old, new, pairs):
    """The rule was played to its end, for these two files, and says yes."""
    return result['replace'] is True and result['pairs'] == pairs and (result['old'], result['new']) == (sha(old), sha(new))


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--data', type=Path, required=True)
    p.add_argument('--bot', required=True)
    p.add_argument('--key', type=Path, required=True)
    p.add_argument('--pairs', type=int, default=50, help='against each bot: a pair is two matches')
    p.add_argument('--jobs', type=int, default=1)
    p.add_argument('--lock', help='as duel.py')
    p.add_argument('--least', type=int, default=50)
    p.add_argument('--work', type=Path)
    p.add_argument('--minutes', type=float, default=0)
    for name in ('--game', '--launcher', '--dotnet', '--xvfb'):
        p.add_argument(name, required=True)
    args = p.parse_args()
    if args.minutes and not args.work:
        p.error('--minutes needs --work')
    if args.work:
        args.work.mkdir(parents=True, exist_ok=True)
        sys.exit(improve(args, args.work))
    with tempfile.TemporaryDirectory(prefix='tfbots-improve-') as tmp:
        sys.exit(improve(args, Path(tmp)))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def improve(args, work):
    now, dotnet = published(args.data, args.bot), f'{args.dotnet}/dotnet'
    # What is published is what was trained and judged on: a match received meanwhile waits for the next time.
    candidate, out, state, verdict = (work / n for n in ('candidate.tfbot', 'duel.json', 'state.json', 'verdict.txt'))
    if verdict.exists():
        print(f'decided already: {verdict.read_text().strip()}. Another folder for another candidate')
        return 3
    if not state.exists():
        trained = subprocess.run([dotnet, str(REPO / 'training/bin/Release/net10.0/Training.dll'), '--bot', str(now), '--matches', str(args.data / 'matches'),
                                  '--out', str(candidate), '--least', str(args.least)])
        if trained.returncode in (1, 2):
            return trained.returncode
        if trained.returncode or not candidate.is_file():
            return 3
        new = state.with_suffix('.new')
        new.write_text(json.dumps({'bot': args.bot, 'against': sha(now), 'candidate': sha(candidate), 'pairs': args.pairs}))
        new.replace(state)
    if json.loads(state.read_text()) != {'bot': args.bot, 'against': sha(now), 'candidate': sha(candidate), 'pairs': args.pairs}:
        print('this folder is about another bot, another published release, another candidate or another number of pairs: nothing is published')
        return 3
    seed = int(sha(candidate)[:6], 16) % 100000
    out.unlink(missing_ok=True)
    duel = subprocess.run([sys.executable, str(REPO / 'tools/duel/replace.py'), '--new', str(candidate), '--old', str(now), '--bots', str(REPO / 'hyperfold-bots/bots'), '--pairs', str(args.pairs), '--seed', str(seed),
                           '--jobs', str(args.jobs), '--out', str(out), '--game', args.game, '--launcher', args.launcher, '--dotnet', args.dotnet, '--xvfb', args.xvfb,
                           *(['--lock', args.lock] if args.lock else []),
                           '--keep', str(work / 'duel'), *(['--minutes', str(args.minutes)] if args.minutes else [])])
    if duel.returncode == 4 and args.minutes:
        return 4
    if not out.is_file():
        return 3
    if duel.returncode != 0 or not better(json.loads(out.read_text()), now, candidate, args.pairs):
        print('it does not replace the published bot: nothing is published')
        verdict.write_text('not published\n')
        return 1
    done = subprocess.run([dotnet, str(REPO / 'server/bin/Release/net10.0/TfBots.Server.dll'), 'publish', '--data', str(args.data), '--bot', str(candidate), '--key', str(args.key)])
    if done.returncode:
        return 3
    verdict.write_text('published\n')
    return 0

if __name__ == '__main__':
    main()
