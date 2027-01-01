#!/usr/bin/env python3
"""Two bots in the real game, with arrows and worn items given to them, or on levels nobody made.

Usage: things.py {arrows,triggers,maps,coop,duel,routes,bodies,ghosts,variants,standoff} --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--bots ID,ID] [--rounds N] [--seed N]
  arrows    every kind of arrow, boots and wings: how far the bots' own rules are from the game (TFBOTS_BOT_CHECK=1)
  triggers  six trigger arrows each: detonations, and whom they kill
  maps      a drawn level a round (the shapes of tests/BotCore.Tests/AnyMap.cs, a way dug between the archers, loose decor)
  coop      the same levels with the co-op bot, and the waves of monsters of the first Quest, 40 s on each, lives given back
  standoff  ORACLE against itself without a time limit, --rounds (2) with what it does in a round that drags and the same ones without
            (TFBOTS_PREVIEW=nodrags); a round nobody ended in 7,200 frames is cut and counted;
  duel      ORACLE knowing how the arrows of --kinds fly against ORACLE as it was before (TFBOTS_PREVIEW=oldarrows), half on each seat;
            judged by the rounds only one of them survived, and only if both halves were played to the end without a failure
  routes    on drawn levels, archers that fetch items by the ways BotAnalysis announces: frames announced and frames taken, by shape
  bodies    bodies that blow up (a variant): the winners their victim's body kills, foreseen and not, 100 rounds of each
  ghosts    dead archers come back as ghosts (a variant), the same way
  variants  a match for each variant that changes the archers' rules: how they die; exit 1 if a bot fails, or dies of a curse
Build first: mod, tests/e2e/Player1, tests/e2e/Things. Exit 0 when every match ends, no bot reports a failure, leaves its seat or
stays where it was a whole round. The strength of the bots is not judged.
"""
import argparse
import collections
import json
import math
import random
import re
import shutil
import tempfile
import zipfile
from pathlib import Path

import run

THINGS = run.REPO / 'tests/e2e/Things/bin/Release/net10.0'
SHAPES = ['empty', 'full', 'noise', 'dense', 'wells', 'no floor', 'one tile', 'jump-throughs', 'ordinary']
KINDS = ['Normal', 'Bomb', 'SuperBomb', 'Laser', 'Bramble', 'Drill', 'Bolt', 'Feather', 'Trigger', 'Prism', 'Toy']
W, H = 32, 24
STILL_PX = 12     # an archer that never went farther than this from where it began did not play


SPAWNERS = ['TopLeft', 'TopMid', 'TopRight', 'MidLeft', 'MidRight', 'BotLeft', 'BotLeftMid', 'BotRightMid', 'BotRight']   # the names the Quest's waves ask for


def level(shape, rng, quest=False):
    solid = [[False] * W for _ in range(H)]
    thru = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            solid[y][x] = {'full': True, 'noise': rng.random() < .25, 'dense': rng.random() < .8, 'wells': x % 4 == 0, 'no floor': y in (5, 12) and x % 9 < 4,
                           'one tile': i == 400, 'ordinary': y in (0, 23) or (y % 6 == 0 and x % 11 < 5)}.get(shape, False)
    if shape == 'jump-throughs':
        thru = [(x, y, 6) for y in range(3, H, 4) for x in range(rng.randrange(4), W - 6, 9)]
    # Two places to begin, and a way between them: 2 cells wide, 3 high (an archer is 8 x 14 px).
    spots = [(rng.randrange(2, 12), rng.randrange(5, 19)), (rng.randrange(19, 29), rng.randrange(5, 19))]

    def dig(x, y):
        for j in range(y - 2, y + 1):
            for i in range(x, x + 2):
                solid[j % H][i % W] = False
    (x, y), (tx, ty) = spots
    while (x, y) != (tx, ty):
        dig(x, y)
        if x != tx and (y == ty or rng.random() < .7):
            x += 1 if tx > x else -1
        elif y != ty:
            y += 1 if ty > y else -1
    dig(x, y)
    for x, y in spots:         # a floor to stand on, except where there is nothing at all to stand on elsewhere
        for i in (x, x + 1):
            solid[(y + 1) % H][i] = True
    out = []

    def add(kind, x, y, node=None, /, **more):
        attrs = ''.join(f' {k}="{v}"' for k, v in more.items())
        out.append(f'<{kind} x="{x}" y="{y}"{attrs}>' + (f'<node x="{node[0]}" y="{node[1]}" />' if node else '') + f'</{kind}>')
    for x, y in spots:
        add('PlayerSpawn', x * 10 + 10, y * 10)      # 10 px over its floor
        for team in 'AB':
            add('TeamSpawn' + team, x * 10 + 10, y * 10)
    for x, y, w in thru:
        add('GhostPlatform', x * 10, y * 10, width=w * 10)
    free = [(x, y) for y in range(2, H - 2) for x in range(1, W - 2) if not any(solid[j][i] for j in (y - 1, y) for i in (x, x + 1)) and all(abs(x - a) > 3 or abs(y - b) > 3 for a, b in spots)]
    rng.shuffle(free)
    for name in ('TreasureChest', 'TreasureChest', 'TreasureChest', 'BigTreasureChest'):
        if free:
            x, y = free.pop()
            add(name, x * 10 + 10, y * 10)
    for name in rng.sample(['SpikeBallEd', 'ExplodingOrb', 'Icicle', 'ShiftBlock', 'SensorBlock', 'JumpPad', 'HotCoals'], 4):
        if not free:
            break
        x, y = free.pop()
        if name == 'SpikeBallEd':
            add(name, x * 10, y * 10, height=30)
        elif name == 'ShiftBlock':
            add(name, x * 10, y * 10, (x * 10, min(200, y * 10 + 40)), width=20, height=20)
        elif name == 'SensorBlock':
            add(name, x * 10, y * 10, width=20)
        elif name in ('JumpPad', 'HotCoals'):
            add(name, x * 10, y * 10, width=20)
        else:
            add(name, x * 10, y * 10)
    for n, name in enumerate(SPAWNERS if quest else []):     # out of anywhere, as long as each has a place and a way in
        x, y = free[n % len(free)] if free else spots[n % 2]
        add('Spawner', x * 10 + 5, y * 10, (spots[n % 2][0] * 10 + 10, spots[n % 2][1] * 10), name=name)
    bits = '\n'.join(''.join('01'[c] for c in r) for r in solid)
    return ('<level width="320" height="240" Darkness="0" WrapMode="Both" CanUnlockMoonstone="False" CanUnlockPurple="False">'
            f'<BG exportMode="Bitstring"></BG><BGTiles></BGTiles><Solids exportMode="Bitstring">{bits}</Solids><SolidTiles></SolidTiles>'
            '<Entities>' + ''.join(out) + '</Entities></level>')


def renamed(src, dst, bot_id):
    """The same bot under another id, so that it can meet itself."""
    with zipfile.ZipFile(src) as z, zipfile.ZipFile(dst, 'w', zipfile.ZIP_DEFLATED) as out:
        for name in z.namelist():
            data = z.read(name)
            if name == 'bot.json':
                m = json.loads(data)
                m['id'] = bot_id
                data = json.dumps(m).encode()
            out.writestr(name, data)


def play(args, bot, label, extra, levels=()):
    work = Path(tempfile.mkdtemp(prefix='tfbots-things-'))
    try:
        if args.build:
            run.RELEASE = args.build.resolve()
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        mod = work / 'game/Mods/TfBotsE2E.Things'
        mod.mkdir()
        for name in ('TfBotsE2E.Things.dll', 'meta.json'):
            shutil.copy2(THINGS / name, mod / name)
        if levels:
            (work / 'levels').mkdir()
            for n, (shape, xml) in enumerate(levels):
                (work / 'levels' / f'{n:03} {shape}.xml').write_text(xml)
            extra = {**extra, 'E2E_LEVELS': str(work / 'levels')}
        if args.file:
            (work / 'game/Bots').mkdir(exist_ok=True)
            for file in args.file:
                shutil.copy2(file, work / 'game/Bots' / file.name)
        if args.what == 'duel':
            (work / 'game/Bots').mkdir(exist_ok=True)
            for name in ('new', 'old'):
                renamed(run.REPO / 'hyperfold-bots/bots/oracle.tfbot', work / f'game/Bots/{name}.tfbot', 'duel.' + name)
        run.settings(work, {'Kind': bot, 'Seat3': args.against or (run.ORACLE if bot != run.ORACLE else 'lili.warden'), 'Learn': False, 'SendMatches': False, 'LookForUpdates': False})
        text = run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.limit, {'E2E_THINGS': str(args.rounds), 'E2E_HZ': str(args.hz), **extra}, silence=150)
        shutil.copy2(work / 'game.log', f'things-{label}.log')
        for log in work.rglob('error_log.txt'):
            shutil.copy2(log, f'things-{label}-error.log')
            print('  the game wrote an error: ' + ' | '.join(l.strip() for l in log.read_text(errors='replace').splitlines() if l.strip())[:1500], flush=True)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    rounds = re.findall(r'\[things\] round (\d+) seat (\d) \((\w+)\) arrows (\w+): (\d+) frames, went (\d+) px over (\d+) cells, moved (\d+), shot (\d+), detonated (\d+), end (.*)', text)
    failures = [l for l in text.splitlines() if re.search(r'^\[TF\.Bots\].*Exception|^Unhandled exception|\[e2e\] FAIL|^\s+at TF\.Bots|killed by signal|\[things\] STUCK', l) or l.startswith('[TF.Bots] bot: ')]
    still = [r for r in rounds if int(r[5]) <= STILL_PX]
    left = [r for r in rounds if r[2] != 'BotInput']
    whole = '[things] done' in text and len(rounds) == 2 * args.rounds
    ends = collections.Counter(r[10] for r in rounds)
    print(f'{label}: {len(rounds) // 2} rounds of {args.rounds}, {sum(int(r[4]) for r in rounds) / 120:.0f} s, {sum(int(r[8]) for r in rounds)} shots; least gone {min((int(r[5]) for r in rounds), default=0)} px; '
          f'{len(failures)} failures, {len(still)} still, {len(left)} left; ends {dict(ends)}', flush=True)
    if args.hz != 60:
        print(f'  at {args.hz} Hz: {len(re.findall(r"bot search P", text))} lines of search in the log (0: the old steering played)')
    for line in failures[:4]:
        print('  ' + line.strip()[:250])
    names = [m.strip() for m in re.findall(r'\[things\] level (.*)', text)]
    for r in still:
        print(f'  still: round {r[0]} seat {r[1]} on {names[int(r[0]) - 1] if int(r[0]) <= len(names) else "a level of the game"}, {r[4]} frames, moved {r[7]}, end {r[10]}')
    if not whole:
        print('  NOT FINISHED:', ' | '.join(text.splitlines()[-3:])[-400:])
    return text, rounds, whole and not failures and not still and not left


# Trips that say whether what was announced is right: the others were cut short by something else (item gone or moved, round over, slowed down).
JUDGED = ('arrived', 'too long', 'no plan')


def right(trips):
    """Trips (announced, planned, taken, off, new plans, end) -> how many say something, how many came in the frames announced (6 more or a
    tenth), and the 95 % interval of that share (Wilson's)."""
    some = [t for t in trips if t[5] in JUDGED]
    n, k = len(some), sum(t[5] == 'arrived' and t[2] - t[0] <= max(6, t[0] / 10) for t in some)
    if not n:
        return 0, 0, 0., 1.
    z, share = 1.96, k / n
    middle, half = (share + z * z / 2 / n) / (1 + z * z / n), z * math.sqrt(share * (1 - share) / n + z * z / 4 / n / n) / (1 + z * z / n)
    return n, k, middle - half, middle + half


def routes(args):
    args.rounds = args.rounds or 2 * len(SHAPES)
    rng = random.Random(f'routes {args.seed}')
    names = [SHAPES[(args.seed + n) % len(SHAPES)] for n in range(args.rounds)]
    # An archer with nothing to fetch may stand still: that is no failure here.
    text, rounds, _ = play(args, 'routewalk', f'routes-{args.seed}', {'TFBOTS_PREVIEW': 'routewalk'}, [(s, level(s, rng)) for s in names])
    shape, trips, ends = '?', collections.defaultdict(list), collections.Counter()
    for line in text.splitlines():
        if m := re.search(r'\[things\] level \d+ (.*)', line):
            shape = m[1].strip()
        if m := re.search(r'way P\d: (\w+) announced (\d+), planned (-?\d+), took (\d+), off ([\d.]+) px, (\d+) new plans, (.*)', line):
            ends[m[7]] += 1
            trips[shape].append((int(m[2]), int(m[3]), int(m[4]), float(m[5]), int(m[6]), m[7]))
    everything = [t for v in trips.values() for t in v]
    for name, some in [*sorted(trips.items()), ('all', everything)]:
        n, k, low, high = right(some)
        print(f'  {name}: {k} of {n} came in time ({100 * low:.0f} to {100 * high:.0f} %), {sum(t[5] in JUDGED[1:] for t in some)} never came, {len(some) - n} cut short')
        came = [t for t in some if t[5] == 'arrived']
        late = sorted(t[2] - t[0] for t in came)
        if not came:
            print(f'  {name}: {len(some)} trips, none arrived')
            continue
        near = sum(abs(t[2] - t[0]) <= max(6, t[0] / 10) for t in came)
        print(f'  {name}: {len(some)} trips, {len(came)} arrived; taken minus announced: half {late[len(late) // 2]} frames, one in ten over {late[len(late) * 9 // 10]}; '
              f'{near} within 6 frames or a tenth; {sum(t[4] > 0 for t in came)} lost their way and found another')
    print('  ends:', dict(ends))
    # Fixed before the first match: right if the interval is above 80 % over 100 trips at least, wrong if it is under; the shapes are only shown.
    n, k, low, high = right(everything)
    print('  announced frames:', 'not enough trips' if n < 100 else 'RIGHT' if low > .8 else 'WRONG' if high < .8 else 'not settled')
    whole = '[things] done' in text and not re.search(r'^\[TF\.Bots\].*Exception', text, re.M)
    print('PLAYED' if whole and everything else 'FAIL')
    raise SystemExit(0 if whole and everything else 1)


def bodies(args):
    """Bodies that blow up, or dead archers back as ghosts (variants): the winners their victim kills so, foreseen and not, in turn, plain arrows."""
    blind, extra, said, how = {'bodies': ('bodyblind', 'E2E_BODIES', '[things] bodies blow up: True', 'blast'), 'ghosts': ('ghostblind', 'E2E_GHOSTS', '[things] ghosts: True', 'Enemy')}[args.what]
    # Fixed before the first match: proven if fewer winners die of it, one-sided, under 5 % by chance (Fisher), every round played.
    args.rounds, counts, ok = args.rounds or 25, {}, True
    if args.sum:
        for file in args.sum:
            found = re.findall(rf'^\s*match (\d) of {args.what}: (seen|{blind}), (\d+) killed of (\d+) rounds, (whole|not whole)$', Path(file).read_text(errors='replace'), re.M)
            for at, word, a, n, whole in found:
                if at in counts:
                    raise SystemExit(f'FAIL: match {at} is there twice')
                counts[at] = (word, int(a), int(n), whole)
        ok = len(counts) == 8 and all(c[3] == 'whole' for c in counts.values())
        got = list(counts.values())
        counts = {w: tuple(sum(c[i] for c in got if c[0] == (w or 'seen')) for i in (1, 2)) for w in ('', blind)}
        return verdict(args, counts, blind, ok)
    off = collections.defaultdict(list)
    for part in range(4):
        for half, word in enumerate((('', blind), (blind, ''))[part % 2]):
            if args.only and args.only != str(2 * part + half):
                continue
            text, rounds, whole = play(args, args.bots or run.ORACLE, f'{args.what}-{word or "seen"}-{part}', {extra: '1', 'E2E_ARROWS': 'Normal', 'TFBOTS_BOT_CHECK': '1', 'TFBOTS_PREVIEW': word})
            fine = whole and said in text
            ok = ok and fine
            for left, px, late in re.findall(r'bot check: body (\d+) frames ahead: ([\d.]+) px away, (-?\d+) frames late', text):
                off[int(left)].append((float(px), int(late)))
            both = collections.defaultdict(list)
            for r in rounds:
                both[r[0]].append(r)
            killed = sum(any(re.fullmatch(rf'{how} by seat {o[1]}', r[10]) for r, o in ((p[0], p[1]), (p[1], p[0]))) for p in both.values() if len(p) == 2)
            won = sum(any(r[10] != 'alive' for r in p) for p in both.values())
            a, n = counts.get(word, (0, 0))
            counts[word] = a + killed, n + won
            print(f'  match {2 * part + half} of {args.what}: {word or "seen"}, {killed} killed of {won} rounds, {"whole" if fine else "not whole"}', flush=True)
    for left, seen in sorted(off.items()):
        px = sorted(p for p, _ in seen)
        print(f'  {left} frames before: {len(px)} bodies, {px[len(px) // 2]:.0f} px off (median), {px[len(px) * 9 // 10]:.0f} (nine in ten), {px[-1]:.0f} at worst; late by {min(l for _, l in seen)} to {max(l for _, l in seen)} frames')
    if args.only:
        raise SystemExit(0 if ok else 1)
    verdict(args, counts, blind, ok)


def verdict(args, counts, blind, ok):
    (a, n), (b, m) = counts[''], counts[blind]
    chance = sum(math.comb(n, k) * math.comb(m, a + b - k) for k in range(max(0, a + b - m), a + 1)) / math.comb(n + m, a + b)
    print(f'winners killed by their victim ({args.what}): {a} of {n} rounds foreseen, {b} of {m} not; by chance {chance:.4f} ->', 'NOT FINISHED' if not ok else 'nothing to prove' if not b else 'PROVEN' if chance < .05 else 'not proven')
    raise SystemExit(0 if ok else 1)


RULES = ['NoDodging', 'CursedDodges', 'CursedBows', 'SuperDodging', 'SlipperyFloors', 'NoSlipping', 'Encumbrance', 'DoubleJumping', 'SuperSeekingArrows', 'ClumsyArchers', 'InfiniteLasers', 'InfiniteDrills']


def variants(args):
    """Fixed before the first match: every variant on in its match, all its rounds played, no bot failing, none dead of a curse."""
    args.rounds, bad = args.rounds or 10, []
    for name in args.only.split(',') if args.only else RULES:
        text, rounds, whole = play(args, args.bots or run.ORACLE, f'variant-{name}', {'E2E_VARIANTS': name})
        cursed = sum(r[10].startswith('Curse') for r in rounds)
        if not whole or f'[things] variant {name}: True' not in text or cursed:
            bad.append(name)
        print(f'  {name}: {cursed} dead of a curse')
    print('variants:', 'all right' if not bad else 'NOT RIGHT: ' + ', '.join(bad))
    raise SystemExit(1 if bad else 0)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('what', choices=['arrows', 'triggers', 'maps', 'coop', 'duel', 'routes', 'bodies', 'ghosts', 'variants', 'standoff'])
    for name in ('launcher', 'dotnet', 'xvfb'):
        p.add_argument('--' + name, default='')
    p.add_argument('--game', type=Path)
    p.add_argument('--bots', default='')
    p.add_argument('--against', default='', help='the bot of the other seat (default: the same)')
    p.add_argument('--build', type=Path, help="another TF.Bots build's folder")
    p.add_argument('--file', type=Path, action='append', default=[], help="a .tfbot put in the game's Bots folder")
    p.add_argument('--rounds', type=int, default=0)
    p.add_argument('--seed', type=int, default=1)
    p.add_argument('--limit', type=int, default=560)
    p.add_argument('--hz', type=int, default=60, help='the screen pretended')
    p.add_argument('--only', default='', help='bodies, ghosts: one of the 8 matches (0 to 7); variants: these ones; the server allows 15 minutes a job')
    p.add_argument('--sum', nargs='+', help='bodies, ghosts: the verdict from the logs of the 8 matches; nothing is played')
    p.add_argument('--kinds', default=','.join(KINDS))
    args = p.parse_args()
    if not args.sum and not (args.game and args.launcher and args.dotnet and args.xvfb):
        p.error('--game, --launcher, --dotnet and --xvfb are needed to play')
    if args.what == 'routes':
        routes(args)
    if args.what == 'variants':
        variants(args)
    if args.what in ('bodies', 'ghosts'):
        bodies(args)
    if args.what == 'standoff':
        args.rounds = args.rounds or 2
        fine, both, ways = True, {}, {}
        for old in ((0, 1) if args.seed % 2 else (1, 0)):
            name = 'without' if old else 'with'
            text, rounds, whole = play(args, run.ORACLE, f'standoff-{name}-{args.seed}', {'E2E_CUT': '7200', 'E2E_DRAW': str((args.seed - 1) * args.rounds), 'TFBOTS_PREVIEW': 'botsync' + (',nodrags' if old else '')})
            frames = sorted(int(r[4]) for r in rounds[::2])
            print(f'standoff {name}: {sum(r[10] == "cut" for r in rounds[::2])} cut of {len(rounds) // 2}, {sum(n > 3300 for n in frames)} past 3300 frames; frames {frames}', flush=True)
            fine = fine and whole
            ways[name] = {(int(r), int(s)): w for r, s, w in re.findall(r'\[things\] way (\d+) (\d+) (\w+)', text)}
            both[name] = [(int(r[4]), r[10] == 'cut', r[4:] + s[4:]) for r, s in zip(rounds[::2], rounds[1::2])]
        # Until 3,300 frames of the level nothing differs: both must be the same round, step by step.
        for n, (a, b) in enumerate(zip(both['with'], both['without'])):
            same = a[2] == b[2]
            print(f'pair {(args.seed - 1) * args.rounds + n}: with {a[0]}{" cut" if a[1] else ""}, without {b[0]}{" cut" if b[1] else ""}, {"the same round" if same else "not the same"}', flush=True)
            seen = [{s: w for (r, s), w in ways[k].items() if r == n + 1} for k in ('with', 'without')]
            first = min((s for s in seen[0].keys() | seen[1].keys() if seen[0].get(s) != seen[1].get(s)), default=None)
            print(f'  the same way for {len(seen[0].keys() & seen[1].keys()) * 300} frames' if first is None else f'  FAIL: not the same way within {first} frames')
            if first is not None or (not seen[0] and not same):
                fine = False
        raise SystemExit(0 if fine else 1)
    if args.what == 'duel':
        args.rounds = args.rounds or 15
        won = collections.Counter()
        for seat, (bot, args.against) in enumerate((('duel.new', 'duel.old'), ('duel.old', 'duel.new'))):
            _, rounds, fine = play(args, bot, f'duel-{seat}-{args.seed}', {'E2E_ARROWS': args.kinds, 'TFBOTS_PREVIEW': 'oldarrows:duel.old'})
            if not fine:
                raise SystemExit('FAIL: a half was not played to the end, or a bot failed: no score')
            for a, b in zip(rounds[::2], rounds[1::2]):
                if a[0] != b[0] or a[1] == b[1]:
                    raise SystemExit(f'FAIL: round {a[0]} has no line for each seat: no score')
                dead = [r for r in (a, b) if r[10] != 'alive']
                if len(dead) == 1:       # both dead, or neither: nobody won it
                    won['new' if (int(dead[0][1]) == 2) == (bot == 'duel.old') else 'old'] += 1
                else:
                    won['neither'] += 1
        n, k = won['new'] + won['old'], max(won['new'], won['old'])
        chance = min(1, 2 * sum(math.comb(n, i) for i in range(k, n + 1)) / 2 ** n) if n else 1
        print(f'{args.kinds}: rounds won by the new {won["new"]}, by the old {won["old"]}, by neither {won["neither"]}; two-sided chance {chance:.4f}')
        raise SystemExit(0)
    ok = True
    for bot in (args.bots or (','.join(run.shipped_ids()) if args.what == 'maps' else run.ORACLE)).split(','):
        label = f'{args.what}-{bot}-{args.seed}'
        if args.what in ('maps', 'coop'):
            args.rounds = args.rounds or len(SHAPES)
            rng = random.Random(f'{bot} {args.seed}')
            names = [SHAPES[(args.seed + n) % len(SHAPES)] for n in range(args.rounds)]
            quest = args.what == 'coop'
            ok = play(args, bot, label, {'E2E_QUEST': '40'} if quest else {}, [(s, level(s, rng, quest)) for s in names])[2] and ok
            continue
        args.rounds = args.rounds or 11
        extra = {'E2E_ARROWS': args.kinds, 'E2E_WORN': '-,boots,wings,-,wings+boots', 'TFBOTS_BOT_CHECK': '1'} if args.what == 'arrows' else {'E2E_ARROWS': 'Trigger'}
        text, rounds, fine = play(args, bot, label, extra)
        ok = ok and fine
        last = {}
        for line in re.findall(r'bot check: ((?:flight|archer|steps) .*)', text):
            last[line.split(':')[0]] = line
        for line in last.values():
            print('  ' + line)
        if args.what == 'triggers':
            blast = [r for r in rounds if r[10].startswith('trigger blast')]
            own = [r for r in blast if r[10].endswith('by itself')]
            print(f'  {sum(int(r[9]) for r in rounds)} detonations; {len(blast)} deaths by a trigger arrow, {len(own)} of them the shooter\'s own')
    print('PASS' if ok else 'FAIL')
    raise SystemExit(0 if ok else 1)


if __name__ == '__main__':
    main()
