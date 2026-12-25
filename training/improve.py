#!/usr/bin/env python3
"""From received matches to a published bot: train a candidate, make it play the published one in the real game, publish it only if it wins.

Usage: improve.py --data DIR --bot ID --key PRIVATE.pem --pairs 200 --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--jobs 1] [--lock FILE] [--least 50]
  --data   the server's folder: matches/ is read, bots/ is written
  The published bot is the server's latest release of ID, or the one the mod ships.
Build first: mod, server, training, tools/duel/Duel. Each duel draws its own levels: the seed comes from the candidate itself.
Exit 0: published; 1: not better, nothing published; 2: not enough matches; 3: an error.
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
    return next(f for f in sorted((REPO / 'mod/bots').glob('*.tfbot')) if bot_id(f) == wanted)


def better(result, pairs):
    """Every pair asked for was played, and the whole interval is above one half."""
    return result['pairs'] == pairs == result['asked'] and result['low'] > 0.5


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--data', type=Path, required=True)
    p.add_argument('--bot', required=True)
    p.add_argument('--key', type=Path, required=True)
    p.add_argument('--pairs', type=int, required=True)
    p.add_argument('--jobs', type=int, default=1)
    p.add_argument('--lock', help='as duel.py')
    p.add_argument('--least', type=int, default=50)
    for name in ('--game', '--launcher', '--dotnet', '--xvfb'):
        p.add_argument(name, required=True)
    args = p.parse_args()
    now = published(args.data, args.bot)
    dotnet = f'{args.dotnet}/dotnet'
    with tempfile.TemporaryDirectory(prefix='tfbots-improve-') as tmp:
        # What is published is what was trained and judged on: a match received meanwhile waits for the next time.
        candidate, out = Path(tmp) / 'candidate.tfbot', Path(tmp) / 'duel.json'
        trained = subprocess.run([dotnet, str(REPO / 'training/bin/Release/net10.0/Training.dll'), '--bot', str(now), '--matches', str(args.data / 'matches'),
                                  '--out', str(candidate), '--least', str(args.least)])
        if trained.returncode in (1, 2):
            sys.exit(trained.returncode)
        if trained.returncode or not candidate.is_file():
            sys.exit(3)
        seed = int(hashlib.sha256(candidate.read_bytes()).hexdigest()[:6], 16) % 100000
        duel = subprocess.run([sys.executable, str(REPO / 'tools/duel/duel.py'), '--a', str(candidate), '--b', str(now), '--pairs', str(args.pairs), '--seed', str(seed),
                               '--jobs', str(args.jobs), '--out', str(out), '--game', args.game, '--launcher', args.launcher, '--dotnet', args.dotnet, '--xvfb', args.xvfb,
                               *(['--lock', args.lock] if args.lock else [])])
        if not out.is_file():
            sys.exit(3)
        if duel.returncode != 0 or not better(json.loads(out.read_text()), args.pairs):
            print('not proven better: nothing is published')
            sys.exit(1)
        done = subprocess.run([dotnet, str(REPO / 'server/bin/Release/net10.0/TfBots.Server.dll'), 'publish', '--data', str(args.data), '--bot', str(candidate), '--key', str(args.key)])
        sys.exit(0 if done.returncode == 0 else 3)


if __name__ == '__main__':
    main()
