#!/usr/bin/env python3
"""How long the game's updates take with two of the same bot in Versus, bot by bot: above all the worst one once they move.

Usage: versus_time.py --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--seconds 30] [--bots ID,ID]
Build first: mod, tests/e2e/Player1, tests/e2e/Coop. Nothing is judged: the times are this machine's, with its load. Exit 1
when a bot could not be timed.
"""
import argparse
import re
import shutil
import tempfile
from collections import Counter
from pathlib import Path

import coop
import run


def play(args, bot):
    work = Path(tempfile.mkdtemp(prefix='tfbots-versus-'))
    try:
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        mod = work / 'game/Mods/TfBotsE2E.Coop'
        mod.mkdir()
        for name in ('TfBotsE2E.Coop.dll', 'meta.json'):
            shutil.copy2(coop.COOP / name, mod / name)
        for file in args.file:
            (work / 'game/Bots').mkdir(exist_ok=True)
            shutil.copy2(file, work / 'game/Bots' / file.name)
        run.settings(work, {'Kind': bot, 'Seat3': args.foe or (run.ORACLE if bot != run.ORACLE else 'lili.warden'), 'Learn': False, 'SendMatches': False, 'LookForUpdates': False})
        text = run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.limit, {'E2E_COOP': str(args.seconds), 'E2E_VERSUS': '1', 'TFBOTS_PREVIEW': args.preview}, silence=150)
        shutil.copy2(work / 'game.log', f'versus-{bot}.log')
    finally:
        shutil.rmtree(work, ignore_errors=True)
    m = re.search(r'\[coop\] (updates .*)', text)
    print(f'{bot}: {m.group(1) if m else "NOT FINISHED"}', flush=True)
    for line in re.findall(r'\[coop\] (long update .*)', text)[:12]:
        if 'before the bots move' not in line:
            print('  ' + line)
    ends = Counter(re.findall(r'echo aim P2 ended: (\w+)', text))
    if ends:
        print(f'  presses of SHOOT {len(re.findall("bot P2 presses SHOOT", text))}, aims ended by {dict(ends)}')
    for line in [l for l in text.splitlines() if l.startswith('[TF.Bots] bot: ') or '[e2e] FAIL' in l][:3]:
        print('  ' + line[:300])
    return bool(m)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for name in ('launcher', 'dotnet', 'xvfb'):
        p.add_argument('--' + name, required=True)
    p.add_argument('--game', type=Path, required=True)
    p.add_argument('--seconds', type=int, default=30)
    p.add_argument('--limit', type=int, default=600)
    p.add_argument('--bots', default=','.join(run.shipped_ids()))
    p.add_argument('--foe', help='the other seat (default: the same bot)')
    p.add_argument('--file', type=Path, action='append', default=[], help='a .tfbot put in the game\'s Bots folder')
    p.add_argument('--preview', default='', help='echodump: also what became of the first seat\'s aims, for ECHO')
    args = p.parse_args()
    raise SystemExit(0 if all([play(args, bot) for bot in args.bots.split(',')]) else 1)


if __name__ == '__main__':
    main()
