#!/usr/bin/env python3
"""The bot alone with a level's dangers, in the real game: deaths by cause, before and after a change.

The level is made here (nothing of TowerFall's in it), as TowerFall's editor writes one: 16 granite blocks, THEN 3 crushers and
a sensor block (the blocks after the 16th were not seen), 4 spikeballs, 2 exploding orbs, 2 icicles, hot coals, a jump pad.
Player 1 is shut in a cell, so a death of player 2 is the level's doing, its own arrow's, or the miasma's.

Usage: decor.py --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--before DIR] [--before-preview WORD] [--rounds 40] [--seconds 280]
                [--bot lili.oracle] [--file BOT.tfbot] [--out FILE] [--first before]
       decor.py --sum FILE...
  --before  the TF.Bots build to compare with: a folder with its TF.BotLoader.dll and meta.json (none: only this build)
  --before-preview  TFBOTS_PREVIEW for the "before" half (echoblind: ECHO without its guard; guardflat: the guard without walls)
  --seconds at most for each game: two of them, the lock of the real game is held ten minutes at most
  --out     one line added per game; a long trial is played in several runs, --first before and after in turn
  --sum     the counts of those lines added up, with the probability, per bot
Build first, as README.md says: mod, tests/e2e/Player1, tests/e2e/Decor. Exit 0 when the level kills less often after, by more
than chance (one-sided, 5 %).
"""
import argparse
import collections
import json
import math
import re
import shutil
import tempfile
from pathlib import Path

import run

DECOR = run.REPO / 'tests/e2e/Decor/bin/Release/net10.0'
LEVEL_CAUSES = {'Lava', 'SpikeBall', 'FallingObject', 'Squish', 'Explosion'}


def level():
    grid = [[0] * 32 for _ in range(24)]

    def put(x, y, w, h=1):
        for j in range(y, y + h):
            for i in range(x, x + w):
                grid[j][i] = 1
    put(0, 0, 32); put(0, 22, 32, 2)
    put(0, 0, 1, 6); put(4, 0, 1, 6); put(0, 5, 5)         # the cell: columns 1 to 3, rows 1 to 4
    put(9, 16, 5); put(18, 16, 5); put(13, 10, 6)
    solids = '\n'.join(''.join(map(str, r)) for r in grid)
    out = []

    def add(name, x, y, node=None, **more):
        attrs = ''.join(f' {k}="{v}"' for k, v in more.items())
        out.append(f'<{name} x="{x}" y="{y}"{attrs}>' + (f'<node x="{node[0]}" y="{node[1]}" />' if node else '') + f'</{name}>')
    for k in range(8):                                     # 16 blocks out of the way, first in the level's list
        add('GraniteBlock', 60 + 10 * k, 10, width=10, height=10)
        add('GraniteBlock', 240 + 10 * k, 10, width=10, height=10)
    add('ShiftBlock', 20, 130, (20, 200), width=20, height=20)
    add('ShiftBlock', 280, 200, (280, 130), width=20, height=20)
    add('ShiftBlock', 90, 170, (90, 200), width=20, height=20)
    add('SensorBlock', 190, 170, width=40)
    for x, y in ((60, 130), (160, 130), (250, 130), (160, 30)):
        add('SpikeBallEd', x, y, height=50)
    add('ExplodingOrb', 120, 130); add('ExplodingOrb', 210, 130)
    add('Icicle', 110, 170); add('Icicle', 210, 20)
    add('HotCoals', 130, 220, width=20); add('JumpPad', 150, 100, width=20)
    for x in (120, 200):                                   # the game wants a spawn for each player
        add('PlayerSpawn', x, 210)
    add('Cell', 25, 42)
    for x, y in ((120, 212), (200, 212), (100, 152), (220, 152)):
        add('Open', x, y)
    return ('<level width="320" height="240" Darkness="0" WrapMode="Both" CanUnlockMoonstone="False" CanUnlockPurple="False">'
            f'<BG exportMode="Bitstring"></BG><BGTiles></BGTiles><Solids exportMode="Bitstring">{solids}</Solids><SolidTiles></SolidTiles>'
            '<Entities>' + ''.join(out) + '</Entities></level>')


def play(args, build, label, preview=''):
    work = Path(tempfile.mkdtemp(prefix=f'tfbots-decor-{label}-'))
    try:
        run.RELEASE = build
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        mod = work / 'game/Mods/TfBotsE2E.Decor'
        mod.mkdir()
        for name in ('TfBotsE2E.Decor.dll', 'meta.json'):
            shutil.copy2(DECOR / name, mod / name)
        (work / 'level.xml').write_text(level())
        for file in args.file:
            (work / 'game/Bots').mkdir(exist_ok=True)
            shutil.copy2(file, work / 'game/Bots' / file.name)
        run.settings(work, {'Kind': args.bot})
        text = run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.seconds,
                            {'E2E_DECOR': str(work / 'level.xml'), 'E2E_ROUNDS': str(args.rounds), 'TFBOTS_BOT_CHECK': '1', 'TFBOTS_PREVIEW': preview,
                             # Traces of each death cost time: not when two builds are compared.
                             'TFBOTS_BOT_TRACE': '0' if args.before or args.before_preview else '1'})
        shutil.copy2(work / 'game.log', args.logs / f'decor-{label}-{args.bot}.log')
    finally:
        shutil.rmtree(work, ignore_errors=True)
    rounds = re.findall(r'\[decor\] round (\d+): (\d+) blocks, (\d+) spikeballs', text)
    if not rounds or int(rounds[0][1]) < 20 or int(rounds[0][2]) != 4:
        raise SystemExit(f'ERROR {label}: the level is not the one asked for ({rounds[:1]}), see decor-{label}-{args.bot}.log')
    if '[decor] done' not in text:
        print(f'{label}: stopped before the end ({len(rounds)} rounds)')
    deaths = re.findall(r'\[decor\] bot died: cause (\w+) by (-?\d+) after (\d+) frames', text)
    causes = collections.Counter(c for c, _, _ in deaths)
    # Each second in the level is a chance to die of it.
    lived = re.findall(r'\[decor\] bot lived: (\d+) frames', text)
    seconds = (sum(int(f) for _, _, f in deaths) + sum(map(int, lived))) / 60
    bad = sum(causes[c] for c in LEVEL_CAUSES)
    print(f'{label}: {len(rounds)} rounds ({len(lived)} survived), {seconds:.0f} s alive, {bad} deaths of the level ({60 * bad / max(1, seconds):.1f} a minute); all: {dict(causes)}')
    steps = re.findall(r'\[decor\] steps of the game, in frames: (.*)', text)
    for line in steps + re.findall(r'bot check: (decor .*)', text)[-8:]:
        print('  ' + line)
    side = {'label': label, 'bot': args.bot, 'rounds': len(lived) + len(deaths), 'survived': len(lived), 'seconds': round(seconds, 1),
            'bad': bad, 'causes': dict(causes), 'steps': steps[-1] if steps else ''}
    if args.out:
        with open(args.out, 'a') as out:
            out.write(json.dumps(side) + '\n')
    return side


def chance(b, tb, a, ta):
    """One-sided: as many deaths a second in both, the "after" ones are a binomial share of all."""
    q, n = ta / (ta + tb), a + b
    return sum(math.comb(n, k) * q ** k * (1 - q) ** (n - k) for k in range(a + 1))


def total(files):
    bots = collections.defaultdict(lambda: collections.defaultdict(lambda: collections.Counter()))
    for f in files:
        for line in Path(f).read_text().splitlines():
            side = json.loads(line)
            t = bots[side['bot']][side['label']]
            t.update({'games': 1, 'rounds': side['rounds'], 'survived': side['survived'], 'seconds': side['seconds'], 'bad': side['bad']})
            t.update({f'cause {c}': n for c, n in side['causes'].items()})
    for bot, sides in bots.items():
        for label, t in sorted(sides.items(), reverse=True):
            causes = {k[6:]: v for k, v in t.items() if k.startswith('cause ')}
            print(f"{bot} {label}: {t['games']} games, {t['rounds']} rounds ({t['survived']} survived), {t['seconds']:.0f} s alive, "
                  f"{t['bad']} deaths of the level ({60 * t['bad'] / max(1, t['seconds']):.1f} a minute); all: {causes}")
        b, a = sides.get('before'), sides.get('after')
        if b and a and a['bad'] + b['bad']:
            print(f"{bot}: by chance {chance(b['bad'], b['seconds'], a['bad'], a['seconds']):.4f} (one-sided, deaths a second alive)")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--game', type=Path)
    p.add_argument('--launcher')
    p.add_argument('--dotnet')
    p.add_argument('--xvfb')
    p.add_argument('--before', type=Path, help='default with --before-preview: this build')
    p.add_argument('--before-preview', default='')
    p.add_argument('--file', type=Path, action='append', default=[], help='a .tfbot put in the game\'s Bots folder')
    p.add_argument('--rounds', type=int, default=40)
    p.add_argument('--seconds', type=int, default=280, help='at most, for each of the two')
    p.add_argument('--bot', default=run.ORACLE)
    p.add_argument('--out', type=Path)
    p.add_argument('--logs', type=Path, default=Path('.'), help="the games' logs")
    p.add_argument('--first', choices=('before', 'after'), default='before')
    p.add_argument('--sum', nargs='+', type=Path)
    args = p.parse_args()
    if args.sum:
        return total(args.sum)
    if not (args.game and args.launcher and args.dotnet and args.xvfb):
        p.error('--game, --launcher, --dotnet and --xvfb are needed to play')
    sides = {'after': run.RELEASE}
    if args.before or args.before_preview:
        sides['before'] = args.before.resolve() if args.before else run.RELEASE
    order = sorted(sides, key=lambda side: side != args.first)
    played = {side: play(args, sides[side], side, args.before_preview if side == 'before' else '') for side in order}
    if 'before' not in sides:
        return
    b, tb, a, ta = played['before']['bad'], played['before']['seconds'], played['after']['bad'], played['after']['seconds']
    if a + b == 0:
        raise SystemExit('nothing proved: the level killed nobody')
    by_chance = chance(b, tb, a, ta)
    print(f'{"PASS" if by_chance < 0.05 else "FAIL"}: {b} deaths in {tb:.0f} s before, {a} in {ta:.0f} s after; by chance {by_chance:.3f}')
    raise SystemExit(0 if by_chance < 0.05 else 1)


if __name__ == '__main__':
    main()
