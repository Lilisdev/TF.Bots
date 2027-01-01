#!/usr/bin/env python3
"""Two co-op bots in the real game (first Quest): the time of the game's updates, plans made on the game's thread or on another.

Usage: coop.py --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--seconds 60] [--rounds 2]
--one PREVIEW...: matches without the check, --repeat times in turn over each PREVIEW, each --mods NAME=DIR (the built mod's folder, to
alternate two builds at equal code elsewhere) and each --towers; logs coop-LABEL-NAME-TOWER-N.log. E2E_* variables reach the game (E2E_JIT=1: what was
compiled during long updates; E2E_STATS=1 E2E_TOWER=quest:N|dark:N: one tower with the game's own lives, its waves,
deaths by cause and monsters killed, --seconds of game at most).
Build first: mod, tests/e2e/Player1, tests/e2e/Coop. Exit 0 when a plan made on the other thread is always the one the game's
own would have made. The times are printed, not judged: they are this machine's, with its load.
"""
import argparse
import os
import re
import shutil
import sys
import tempfile
from pathlib import Path

import run

COOP = run.REPO / 'tests/e2e/Coop/bin/Release/net10.0'


def play(args, preview, label):
    work = Path(tempfile.mkdtemp(prefix=f'tfbots-coop-{label}-'))
    try:
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        mod = work / 'game/Mods/TfBotsE2E.Coop'
        mod.mkdir()
        for name in ('TfBotsE2E.Coop.dll', 'meta.json'):
            shutil.copy2(COOP / name, mod / name)
        run.settings(work, {'Kind': run.ORACLE, 'Seat3': 'lili.warden', 'SendMatches': False, 'LookForUpdates': False})
        text = run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.limit, {**{k: v for k, v in os.environ.items() if k.startswith('E2E_')}, 'E2E_COOP': str(args.seconds), 'TFBOTS_PREVIEW': preview})
        shutil.copy2(work / 'game.log', f'coop-{label}.log')
        for error in [*(work / 'launcher').glob('*rror*'), *(work / 'game').glob('*rror*')] if '[coop] updates' not in text else []:
            if error.is_file():
                print(error.read_text(errors='replace')[:1500])
    finally:
        shutil.rmtree(work, ignore_errors=True)
    m = re.search(r'\[coop\] (updates .*)', text)
    for line in re.findall(r'\[stats\] (?!kill )(.*)', text):
        print('  ' + line)
    ended = re.search(r'\[stats\] (end: .*)', text)
    m = ended if os.environ.get('E2E_STATS') == '1' else m
    print(f'{label}: {m.group(1) if m else "NOT FINISHED, see coop-" + label + ".log"}')
    bots = [tuple(map(float, x)) for x in re.findall(r'worst plan ([\d.]+) ms, the game waited ([\d.]+) ms and read ([\d.]+) ms', text)]
    if bots:
        print(f'  {len(bots)} seconds of bot: worst plan {max(b[0] for b in bots)} ms, worst wait {max(b[1] for b in bots)} ms, worst reading {max(b[2] for b in bots)} ms')
    bad = [l for l in text.splitlines() if l.startswith('[TF.Bots] bot: ') or '[e2e] FAIL' in l]
    for line in bad[:3]:
        print('  ' + line[:300])
    return text, bool(m) and bool(bots) and not bad


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for name in ('launcher', 'dotnet', 'xvfb'):
        p.add_argument('--' + name, required=True)
    p.add_argument('--game', type=Path, required=True)
    p.add_argument('--seconds', type=int, default=60)
    p.add_argument('--limit', type=int, default=600)
    p.add_argument('--rounds', type=int, default=2)
    p.add_argument('--one', nargs='+', help='TFBOTS_PREVIEW values, each played in turn')
    p.add_argument('--label', default='one')
    p.add_argument('--repeat', type=int, default=1)
    p.add_argument('--mods', action='append', help='NAME=DIR, the built TF.Bots folder')
    p.add_argument('--towers', nargs='+', help='quest:N, dark:N or dark:N:boss (its last level; E2E_BOSS=SECONDS kills the boss then)')
    args = p.parse_args()
    if args.one is not None:
        builds = [m.split('=', 1) for m in args.mods] if args.mods else [('mod', str(run.RELEASE))]
        ok = True
        for n in range(args.repeat):
            for tower in args.towers or [os.environ.get('E2E_TOWER', 'quest:0')]:
                # Turned each round, so that neither build is always the first.
                turns = [(name, release, preview) for name, release in builds for preview in args.one]
                for name, release, preview in turns[::-1] if n % 2 else turns:
                    run.RELEASE = Path(release)
                    os.environ['E2E_TOWER'] = tower
                    ok = play(args, preview, f'{args.label}-{name}{"-" + preview if preview else ""}-{tower.replace(":", "")}-{n + 1}')[1] and ok
                    sys.stdout.flush()
        raise SystemExit(0 if ok else 1)
    text, ok = play(args, 'botcheck', 'check')
    checks = re.findall(r'co-op plan check: (\d+) the same, (\d+) different', text)
    print('  plans made twice:', ' / '.join(checks[-1]) if checks else 'none')
    ok = ok and bool(checks) and int(checks[-1][0]) > 100 and checks[-1][1] == '0'
    # In turn: the machine's load changes with time.
    for n in range(args.rounds):
        for preview, label in (('botold', 'same-thread'), ('', 'other-thread')):
            ok = play(args, preview, f'{label}-{n + 1}')[1] and ok
    print('PASS' if ok else 'FAIL')
    raise SystemExit(0 if ok else 1)


if __name__ == '__main__':
    main()
