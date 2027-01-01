#!/usr/bin/env python3
"""Two bots against each other in the real game, without drawing: is A stronger than B?

A pair is one level and one draw played twice, the seats exchanged; the number of pairs is chosen before, never "until it looks good".
The answer is A's score (win 1, draw 1/2) with its 95 % interval over the pairs. Exit 0: the whole interval is above 50 %.

Usage: duel.py --a FILE.tfbot --b FILE.tfbot --pairs 100 --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--seed 1] [--jobs 1] [--out FILE.json]
Build first: mod, tools/duel/Duel. Run it inside a network namespace, as tests/e2e/README.md says.
"""
import argparse
import contextlib
import fcntl
import hashlib
import json
import math
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
from collections import Counter
import zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / 'tests/e2e'))
import run  # noqa: E402

DUEL = REPO / 'tools/duel/Duel/bin/Release/net10.0'
PORT = 8790


def renamed(src, dst, bot_id, params=None, learns=False):
    """The same bot under another id, so that two versions of one bot can meet. It keeps what it is unless it learns."""
    with zipfile.ZipFile(src) as z:
        entries = {n: z.read(n) for n in z.namelist()}
    m = json.loads(entries['bot.json'])
    m['id'] = bot_id
    m.pop('learning', None)
    m.pop('lineage', None)
    m['modes'] = ['versus']
    if params:
        m['brain'].setdefault('params', {}).update(params)
    if learns:
        m['learning'] = {'mode': 'online', 'save_every_games': 1, 'keep_every': 1000000}
    entries['bot.json'] = json.dumps(m).encode()
    with zipfile.ZipFile(dst, 'w', zipfile.ZIP_DEFLATED) as z:
        for n, b in entries.items():
            z.writestr(n, b)


def received(folder):
    return len(list(folder.glob('matches/*/*.tfmatch')))


@contextlib.contextmanager
def receiving(args):
    """The real server on this machine while the games play, as a player's game would find it. Only its hourly limit is another one."""
    if not args.send:
        yield
        return
    dll = REPO / 'server/bin/Release/net10.0/TfBots.Server.dll'
    if not dll.is_file():
        raise SystemExit('ERROR: build server first')
    args.send.mkdir(parents=True, exist_ok=True)
    before = received(args.send)
    server = subprocess.Popen([f'{args.dotnet}/dotnet', str(dll), 'serve', '--data', str(args.send.resolve()), '--port', str(PORT), '--each-hour', '3000'],
                              env={'PATH': '/usr/bin:/bin', 'HOME': str(args.send.resolve()), 'DOTNET_ROOT': args.dotnet}, start_new_session=True, preexec_fn=run.dies_with_us)
    try:
        for _ in range(60):
            # Its own: another server already on this port would let ours end at once.
            if server.poll() is not None:
                raise SystemExit('ERROR: the server did not start')
            with contextlib.suppress(OSError):
                socket.create_connection(('127.0.0.1', PORT), 1).close()
                break
            time.sleep(0.5)
        else:
            raise SystemExit('ERROR: the server does not answer')
        yield
    finally:
        if server.poll() is None:
            os.killpg(server.pid, signal.SIGTERM)
            server.wait(20)
        print(f'the server received {received(args.send) - before} matches, {received(args.send)} in all', flush=True)


def params(text):
    return {k: float(v) for k, v in (p.split('=') for p in text.split(','))} if text else None


def part(args, first, pairs, number):
    # A part lost to the machine (the game killed for want of memory, or hung while loading) is played again from its first pair,
    # on the same levels and draws: none is dropped, whoever was winning. Any other end is an error.
    for attempt in range(5):
        with open(args.lock or os.devnull, 'a') as turn:
            if args.lock:
                fcntl.flock(turn, fcntl.LOCK_EX)
            played = play(args, first, pairs, number)
        if played is not None:
            rounds, deaths = played
            print(f'pairs {first} to {first + pairs - 1}: {sum(r[2] == "a" for r in rounds)} won, {sum(r[2] == "b" for r in rounds)} lost', flush=True)
            return {'rounds': rounds, 'deaths': deaths}
        print(f'pairs {first} to {first + pairs - 1}: lost to the machine, played again', flush=True)
        time.sleep(30)
    raise SystemExit('ERROR: the game does not live long enough here')


def play(args, first, pairs, number):
    work = Path(tempfile.mkdtemp(prefix='tfbots-duel-'))
    try:
        (work / 'game').mkdir()
        run.copy_game(args.game.resolve(), work / 'game')
        shutil.rmtree(work / 'game/Mods/TfBotsE2E.Player1', ignore_errors=True)
        mod = work / 'game/Mods/TfBotsDuel'
        mod.mkdir()
        for name in ('TfBotsDuel.dll', 'meta.json'):
            shutil.copy2(DUEL / name, mod / name)
        (work / 'game/Bots').mkdir()
        renamed(args.a, work / 'game/Bots/a.tfbot', 'duel.a', params(args.params_a), args.learn)
        # What it learned before this part; a part played again starts from there too, never from half a part.
        before, live = args.keep and args.keep / f'{first - args.part}.live', work / 'game/Bots/.live'
        if args.learn and first:
            shutil.copytree(before, live)
        if args.b_other:
            # Another author's AI, played by his own loader: his published mods go in the game as they are (never in our packages).
            for z in sorted(Path(args.b_mods).glob('*.zip')):
                with zipfile.ZipFile(z) as zz:
                    zz.extractall(work / 'game/Mods' / z.stem)
        else:
            renamed(args.b, work / 'game/Bots/b.tfbot', 'duel.b', params(args.params_b))
        shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
        if args.send:
            # As a player who said yes: the game sends each match itself.
            run.settings(work, {'SendMatches': True, 'LookForUpdates': False})
        order = f'duel.a,{("ebe1kenobi." + args.b_other) if args.b_other else "duel.b"},{first},{pairs},{args.seed},{args.reaction_a},{args.reaction_b}' + (f',{args.matches}' if args.matches else '')
        text = run.run_game(args, work / 'game', work / 'launcher', work / 'game.log', args.seconds,
                            {**({'TFBOTS_RECORD': str(args.record.resolve())} if args.record else {}), **({'TFBOTS_SERVER': f'http://127.0.0.1:{PORT}'} if args.send else {}), 'TFBOTS_DUEL': order, 'TFBOTS_COUNT': os.environ.get('TFBOTS_COUNT', ''), 'TFBOTS_PREVIEW': ','.join(filter(None, ['botsync', args.preview]))}, end='[duel] done', display=100 + number, silence=600)
        if args.log:
            shutil.copy2(work / 'game.log', f'{args.log}.{number}')
        if args.learn and '[duel] done' in text and (live / 'duel.a/current.tfbot').is_file():
            args.keep.mkdir(parents=True, exist_ok=True)
            after = args.keep / f'{first}.live'
            shutil.rmtree(after, ignore_errors=True)
            shutil.copytree(live, after)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    if '[harness] the game was killed by signal 9' in text or ('[harness] nothing said' in text and '[duel] round' not in text):
        return None
    if '[harness] nothing said' in text or '[duel] FAIL' in text or 'No supported FNA3D' in text or '[duel] ' not in text:
        raise SystemExit('ERROR: ' + '\n'.join([l for l in text.splitlines() if '[duel]' in l][-3:] or text.splitlines()[-5:]))
    if args.learn and not (args.keep / f'{first}.live').is_dir():
        raise SystemExit('ERROR: A learned nothing in this part')
    return (re.findall(rf'\[duel\] {"match" if args.matches else "round"} (\d+) ([01]) (a|b|draw) (\d+) (\S+) (\d+)', text),
            re.findall(r'\[duel\] death (\d+) ([01]) (a|b) (\w+) (a|b|-) (\d+)', text))


def judge(rounds):
    pairs = {}
    for pair, side, who, *_ in rounds:
        pairs.setdefault(int(pair), {})[int(side)] = {'a': 1.0, 'b': 0.0, 'draw': 0.5}[who]
    scores = [(p[0] + p[1]) / 2 for p in pairs.values() if len(p) == 2]
    n = len(scores)
    if n < 2:
        raise SystemExit('ERROR: not enough pairs')
    mean = sum(scores) / n
    # Never narrower than one more win and one more loss would make it: ten wins out of ten prove less than they seem.
    more = [*scores, 1.0, 0.0]
    m = sum(more) / len(more)
    half = 1.96 * math.sqrt(sum((s - m) ** 2 for s in more) / (len(more) - 1) / len(more))
    return n, mean, max(0.0, m - half), min(1.0, m + half)


def order(args):
    """What the rounds depend on. A part kept from another duel, or from another build, is never mixed in."""
    def sha(path):
        return hashlib.sha256(Path(path).read_bytes()).hexdigest()
    return {'a': sha(args.a), 'b': ('ebe1kenobi.' + args.b_other + ' ' + ' '.join(sha(z)[:12] for z in sorted(Path(args.b_mods).glob('*.zip')))) if args.b_other else sha(args.b), 'params': [args.params_a, args.params_b], 'reaction': [args.reaction_a, args.reaction_b], 'preview': args.preview, 'learn': args.learn, **({'matches': args.matches} if args.matches else {}),
            'pairs': args.pairs, 'part': args.part, 'seed': args.seed, 'mod': sha(run.RELEASE / 'TF.BotLoader.dll'), 'tool': sha(DUEL / 'TfBotsDuel.dll')}


def kept(args, first, pairs, number):
    """The part from the disk if it was played before, else played now and kept; None: no time left to start it."""
    file = args.keep / f'{first}.json' if args.keep else None
    if file and file.is_file():
        d = json.loads(file.read_text())
        if d['order'] != args.order:
            raise SystemExit(f'ERROR: {file} is from another duel or another build: choose another folder')
    else:
        if args.minutes and time.time() - args.began > args.minutes * 60:
            return None
        d = {'order': args.order, **part(args, first, pairs, number)}
        if file:
            args.keep.mkdir(parents=True, exist_ok=True)
            new = file.with_suffix('.new')
            new.write_text(json.dumps(d))
            new.replace(file)
    return d


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--a', type=Path, required=True)
    p.add_argument('--b', type=Path, help='the .tfbot of B (not with --b-other)')
    p.add_argument('--b-other', default='', help="B is an AI of ebe1kenobi's LoaderAI (Nova, Jimmy, Kepler): --b is then not read")
    p.add_argument('--b-mods', default='', help='with --b-other: a folder of his published zips (LoaderAI and the AI), put in the game as they are')
    p.add_argument('--params-a', default='', help='weights changed in A: Name=value,Name=value')
    p.add_argument('--params-b', default='')
    p.add_argument('--reaction-a', type=int, default=50, help="milliseconds; -1: the bot's own")
    p.add_argument('--reaction-b', type=int, default=50)
    p.add_argument('--preview', default='', help='words added to TFBOTS_PREVIEW, for both')
    p.add_argument('--pairs', type=int, required=True)
    p.add_argument('--seed', type=int, default=1)
    p.add_argument('--jobs', type=int, default=1, help='games at once, about 1 GB of memory each')
    p.add_argument('--matches', type=int, default=0, metavar='GOAL', help="whole matches as Quick Play's instead of rounds: a tower to the first to GOAL rounds, the match to the first to two towers")
    p.add_argument('--part', type=int, help='pairs a game plays before the next one starts (10; of whole matches: 1)')
    p.add_argument('--lock', help='take this lock file for each part: other tests get their turn')
    p.add_argument('--seconds', type=int, default=7200, help='at most')
    p.add_argument('--game', type=Path, required=True)
    p.add_argument('--launcher', required=True)
    p.add_argument('--dotnet', required=True)
    p.add_argument('--xvfb', required=True)
    p.add_argument('--log', help='keep the game logs under this name')
    p.add_argument('--record', type=Path, help='write each round won as a match (tfmatch) in this folder')
    p.add_argument('--send', type=Path, help='each round won is sent by the game to the TF.Bots server, started here with this data folder (build server first)')
    p.add_argument('--out', type=Path)
    p.add_argument('--keep', type=Path, help='a folder that keeps each part played: the same command again goes on from there')
    p.add_argument('--minutes', type=float, default=0, help='with --keep: start no part after that long; exit 4 when some are left, without telling any score')
    p.add_argument('--learn', action='store_true', help='A learns its params from round to round (docs/tfbot.md); with --keep and one job. What it learned: KEEP/LAST.live/duel.a/current.tfbot')
    args = p.parse_args()
    if args.b_other and not args.b_mods: p.error('--b-other needs --b-mods: the folder of his published zips')
    if not args.b_other and args.b is None: p.error('--b is needed (or --b-other with --b-mods)')
    if args.minutes and not args.keep:
        p.error('--minutes needs --keep')
    if args.learn and (not args.keep or args.jobs != 1):
        p.error('--learn needs --keep and one job: each part goes on from what the one before learned')
    if args.send and args.record:
        p.error('--record keeps the matches here: with it the game sends nothing')
    if args.matches and (args.record or args.send or args.learn):
        p.error('--matches only plays: no --record, --send or --learn')
    args.part = args.part or (1 if args.matches else 10)
    args.began, args.order = time.time(), order(args)
    parts = [(k, min(args.part, args.pairs - k), n) for n, k in enumerate(range(0, args.pairs, args.part))]
    with receiving(args), ThreadPoolExecutor(args.jobs) as pool:
        got = list(pool.map(lambda x: kept(args, *x), parts))
    if None in got:
        print(f'{len(got) - got.count(None)} of {len(got)} parts played: the same command again for the others')
        sys.exit(4)
    rounds, deaths = [r for d in got for r in d['rounds']], [x for d in got for x in d['deaths']]
    n, mean, low, high = judge(rounds)
    for (who, cause, by), times in Counter((d[2], d[3], d[4]) for d in deaths).most_common():
        print(f'  {who.upper()} died of {cause} by {"the level" if by == "-" else "itself" if by == who else by.upper()}: {times}')
    wins = sum(r[2] == 'a' for r in rounds), sum(r[2] == 'draw' for r in rounds), sum(r[2] == 'b' for r in rounds)
    print(f'{n} pairs: A {wins[0]} won, {wins[1]} drawn, {wins[2]} lost; score {100 * mean:.1f} %, 95 % interval {100 * low:.1f} to {100 * high:.1f}; {sum(int(r[3]) for r in rounds) / len(rounds) / 60:.1f} s a {"match" if args.matches else "round"}')
    if args.learn:
        now = args.keep / f'{parts[-1][0]}.live/duel.a/current.tfbot'
        with zipfile.ZipFile(now) as z:
            m = json.loads(z.read('bot.json'))
        print(f'A learned from {m["lineage"]["games"]} rounds: ' + ', '.join(f'{k} {v:g}' for k, v in sorted(m['brain']['params'].items())) + f'  ({now})')
    result = {'pairs': n, 'asked': args.pairs, 'score': mean, 'low': low, 'high': high, 'seed': args.seed, 'rounds': rounds, 'deaths': deaths}
    if args.out:
        args.out.write_text(json.dumps(result))
    if n < args.pairs:
        print(f'UNFINISHED: {args.pairs} pairs were asked')
        sys.exit(2)
    print('A is stronger' if low > 0.5 else 'B is stronger' if high < 0.5 else 'not proven either way')
    sys.exit(0 if low > 0.5 else 1)


if __name__ == '__main__':
    main()
