#!/usr/bin/env python3
"""Plans asked for in advance, in the real game, on a device made slow on purpose (one plan in ten takes 60 ms more).

One match without the setting, one with it, both recorded by TF.Replay and played again. With it the updates no longer last as long as the
slow plans. In both, player 2 (the bot) uses in the replay the very buttons it used in the match.

Usage: ahead.py --game DIR --launcher DLL --dotnet DIR --xvfb DIR --replay-mods DIR [--only waited|ahead|judge]
  --only         one of the two matches, or "judge": both from the logs they left here (ahead-waited.log, ahead-ahead.log)
  --replay-mods  a folder with DShad.TF.State and DShad.TF.Replay (0.31.0), outside the repository
Build first: mod, tests/e2e/Player1, tests/e2e/Ahead (as README.md says). Exit 0 when every check passes.
"""
import argparse
import re
import shutil
import sys
import tempfile
from pathlib import Path

import run

AHEAD = run.REPO / 'tests/e2e/Ahead/bin/Release/net10.0'
failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what, flush=True)


def match(args, name, preview):
    work = Path(tempfile.mkdtemp(prefix=f'tfbots-ahead-{name}-'))
    try:
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        mods = work / 'game/Mods'
        for mod in ('DShad.TF.State', 'DShad.TF.Replay'):
            shutil.copytree(args.replay_mods / mod, mods / mod)
        (mods / 'TfBotsE2E.Ahead').mkdir()
        for file in ('TfBotsE2E.Ahead.dll', 'meta.json'):
            shutil.copy2(AHEAD / file, mods / 'TfBotsE2E.Ahead' / file)
        run.settings(work, {'Kind': run.ORACLE})
        run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.seconds, {'E2E_AHEAD': '1', 'HYPERFOLD_PREVIEW': preview})
        shutil.copy2(work / 'game.log', f'ahead-{name}.log')
    finally:
        shutil.rmtree(work, ignore_errors=True)


def play(args, name, preview):
    if args.only != 'judge':
        match(args, name, preview)
    text = Path(f'ahead-{name}.log').read_text(errors='replace')
    print(f'-- {name} ({preview})')
    for line in run.lines(text, '[ahead] '):
        print('   ' + line)
    said = run.lines(text, 'frames promised')
    print('   ' + (said[-1] if said else 'no plan in advance'))
    got = {}
    for key, pattern in (('updates', r'updates: (\d+), over 40 ms (\d+)'), ('recorded', r'recorded: (\d+) frames compared, (\d+) with a button, (\d+) different'),
                         ('replayed', r'replayed: (\d+) frames compared, (\d+) with a button, (\d+) different'), ('ahead', r'frames promised, (\d+) plans, (\d+) late, (\d+) frames held')):
        found = re.findall(pattern, text)
        got[key] = tuple(map(int, found[-1])) if found else None
    check(got['updates'] is not None and got['updates'][0] > 200, f'{name}: a match was played ({got["updates"]})')
    check(got['recorded'] is not None and got['recorded'][1] > 50 and got['recorded'][2] == 0, f'{name}: the buttons recorded are the ones the archer used ({got["recorded"]})')
    check(got['replayed'] is not None and got['replayed'][1] > 50 and got['replayed'][2] == 0, f'{name}: in the replay the bot uses the recorded buttons ({got["replayed"]})')
    return got


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--game', type=Path, required=True)
    p.add_argument('--launcher', required=True)
    p.add_argument('--dotnet', required=True)
    p.add_argument('--xvfb', required=True)
    p.add_argument('--replay-mods', type=Path, required=True)
    p.add_argument('--only', choices=('waited', 'ahead', 'judge'))
    p.add_argument('--seconds', type=int, default=320, help='at most, for each match and its replay')
    args = p.parse_args()
    waited = play(args, 'waited', 'botslow') if args.only != 'ahead' else None
    ahead = play(args, 'ahead', 'botslow,botahead') if args.only != 'waited' else None
    if waited:
        check(waited['ahead'] is None, 'without the setting nothing is planned in advance')
    if ahead:
        check(ahead['ahead'] is not None and ahead['ahead'][0] > 30 and ahead['ahead'][1] > 0, f'with it plans are, and the late ones are counted ({ahead["ahead"]})')
    if waited and ahead and waited['updates'] and ahead['updates']:
        a, b = (r['updates'][1] / r['updates'][0] for r in (waited, ahead))
        check(a > 0.03 and b < a / 4, f'updates over 40 ms: {100 * a:.1f} % without, {100 * b:.1f} % with it')
    print('all passed' if not failures else f'{failures} failed')
    sys.exit(1 if failures else 0)


if __name__ == '__main__':
    main()
