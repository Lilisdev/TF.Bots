#!/usr/bin/env python3
"""TF.Bots end-to-end scenarios (tests/e2e/README.md).

Each scenario builds a disposable copy of a licensed FortRise game OUTSIDE the repository, installs
TF.Bots exactly as released (its folder from `mod/bin/Release/net10.0`), TF.HyperfoldBots (`hyperfold-bots`) and the test
player 1, sets the scenario's inputs (files in Bots/, the mod's settings), runs the game under a
virtual display and judges only observable output: the game log and files written for the player.

Usage: run.py --game DIR --launcher DLL --dotnet DIR --xvfb DIR [--only NAME] [--keep]
  --game      a FortRise-patched game folder (TowerFall.exe, TowerFall.Patch.dll, FortRise)
  --launcher  the FortRise launcher DLL that runs the patched game (made by kit.py); its folder
              is copied per scenario because FortRise keeps Saves/ next to it
Exit 0 only when every scenario passes.
"""
import argparse
import ctypes
import gzip
import hashlib
import http.server
import io
import json
import struct
import zlib
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import threading
import time
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
RELEASE = REPO / 'mod/bin/Release/net10.0'
PLAYER1 = REPO / 'tests/e2e/Player1/bin/Release/net10.0'
ORACLE = 'lili.oracle'
PROTEAN = 'lili.protean'


class Failed(AssertionError):
    pass


def require(what, ok):
    if not ok:
        raise Failed(what)


def copy_game(src, dst):
    # Hard links keep the copy cheap. Not for the patched game: the launcher writes it again in place at each start,
    # through a link into the original and every other copy, even one being read.
    skip = {'Mods', 'Bots', 'Saves', '_RelinkerCache'}
    for item in src.iterdir():
        if item.name in skip:
            continue
        target = dst / item.name
        if item.is_dir():
            shutil.copytree(item, target, copy_function=os.link, symlinks=True)
        elif item.name.startswith('TowerFall.Patch.'):
            shutil.copy2(item, target)
        else:
            try:
                os.link(item, target)
            except OSError:
                shutil.copy2(item, target)
    mods = dst / 'Mods'
    mods.mkdir()
    # FortRise's own content mods, from the source game when present.
    for item in (src / 'Mods').iterdir() if (src / 'Mods').is_dir() else []:
        if item.name.startswith('FortRise.'):
            shutil.copytree(item, mods / item.name)
    install(RELEASE, mods)
    shutil.copytree(REPO / 'tf-bots', mods / 'Lili.TF.Bots')
    shutil.copytree(REPO / 'hyperfold-bots', mods / 'Lili.TF.HyperfoldBots')
    p1 = mods / 'TfBotsE2E.Player1'
    p1.mkdir()
    for name in ('TfBotsE2E.Player1.dll', 'meta.json'):
        shutil.copy2(PLAYER1 / name, p1 / name)


def install(built, mods):
    """A built mod, as its package holds it."""
    meta = json.loads((built / 'meta.json').read_text())
    to = mods / ('Lili.' + meta['name'])
    to.mkdir()
    for name in (meta['dll'], 'meta.json'):
        shutil.copy2(built / name, to / name)


def settings(work, data, mod='TF.BotLoader'):
    path = work / f'launcher/Saves/{mod}/{mod}.settings.json'
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data))


def dies_with_us():
    """In the child: the kernel kills it when the thread that started it ends, even if this tool is killed outright."""
    ctypes.CDLL(None).prctl(1, signal.SIGKILL)


# A game that repeats itself for ever filled the disk with 1 GB, and reading it back got this tool killed (25/12/2026).
MOST_LOG = 50 << 20


def threads(group):
    """What a silent game's threads do, looked at twice 2 s apart: name, state (R runs, S waits, D disk), time on a core between the two. Linux only."""
    def look():
        found = {}
        for stat in Path('/proc').glob('[0-9]*/task/[0-9]*/stat'):
            try:
                name, rest = stat.read_text().split('(', 1)[1].rsplit(')', 1)
                rest = rest.split()
                if int(rest[2]) == group:
                    found[stat.parent.name] = (name, rest[0], int(rest[11]) + int(rest[12]))
            except (OSError, IndexError, ValueError):
                pass   # a thread that ended meanwhile
        return found
    first = look(); time.sleep(2); ticks = os.sysconf('SC_CLK_TCK')
    return ''.join(f'[harness] thread {k} {name}: {state}, {(took - first[k][2]) / ticks:.2f} s of 2 on a core\n' for k, (name, state, took) in look().items() if k in first)


def run_game(args, game, launcher, log, seconds, extra=None, end='[e2e] exit', display=91, silence=None):
    """One game start; returns the log text. Kills the game and the display at the end."""
    # The software renderer's drivers come from the toolchain, for the game and for the display.
    gl = {'LIBGL_DRIVERS_PATH': f'{args.xvfb}/root/usr/lib/x86_64-linux-gnu/dri'}
    env = {
        'PATH': '/usr/bin:/bin', 'HOME': str(launcher.parent),
        'E2E_PLAYER1': '1', 'DISPLAY': f':{display}', 'XAUTHORITY': '/dev/null', 'SDL_AUDIODRIVER': 'dummy',
        'DOTNET_ROOT': args.dotnet, 'DOTNET_ROLL_FORWARD': 'Major', 'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT': '1',
        'LD_LIBRARY_PATH': f'{game}:{args.xvfb}/root/usr/lib/x86_64-linux-gnu', 'FNA3D_FORCE_DRIVER': 'OpenGL', **gl, 'LIBGL_ALWAYS_SOFTWARE': '1',
        **(extra or {}),
    }
    # The virtual display. Its keyboard maps come from the toolchain when the system has none.
    xdir = launcher.parent / 'xvfb'
    xdir.mkdir(exist_ok=True)
    if not (xdir / 'xkbbin').exists():
        (xdir / 'xkbbin').symlink_to(Path(args.xvfb) / 'xkbbin')
    xkb = [] if Path('/usr/share/X11/xkb').is_dir() else ['-xkbdir', f'{args.xvfb}/root/usr/share/X11/xkb']
    xlog = open(xdir / 'xvfb.log', 'w')
    xvfb = subprocess.Popen([f'{args.xvfb}/Xvfb-local', f':{display}', *xkb, '-nolock', '-screen', '0', '640x480x24', '-nolisten', 'tcp', '-ac'],
                            cwd=xdir, env={'LD_LIBRARY_PATH': f'{args.xvfb}/root/usr/lib/x86_64-linux-gnu', **gl},
                            stdout=xlog, stderr=subprocess.STDOUT, start_new_session=True, preexec_fn=dies_with_us)
    for _ in range(30):
        if Path(f'/tmp/.X11-unix/X{display}').exists() or xvfb.poll() is not None:
            break
        time.sleep(0.2)
    if xvfb.poll() is not None or not Path(f'/tmp/.X11-unix/X{display}').exists():
        if xvfb.poll() is None:
            os.killpg(xvfb.pid, signal.SIGKILL)
            xvfb.wait(5)
        raise RuntimeError('the virtual display did not start: ' + (xdir / 'xvfb.log').read_text()[-400:])
    with open(log, 'w') as out:
        proc = subprocess.Popen(['nice', '-n', '19', f'{args.dotnet}/dotnet', str(launcher / Path(args.launcher).name), str(game), str(game / 'TowerFall.exe'),
                                 str(game / 'TowerFall.Patch.dll'), '--run'],
                                cwd=launcher, env=env, stdout=out, stderr=subprocess.STDOUT, start_new_session=True, preexec_fn=dies_with_us)
        limit = time.time() + seconds
        size, since = 0, time.time()
        try:
            while time.time() < limit and proc.poll() is None:
                time.sleep(2)
                if Path(log).stat().st_size != size:
                    size, since = Path(log).stat().st_size, time.time()
                elif silence and time.time() - since > silence:
                    out.write(f'\n[harness] nothing said for {silence} s: stopped\n')
                    out.write(threads(proc.pid))
                    break
                if size > MOST_LOG:
                    # Its end only: read whole, it takes the memory this guard is here to save.
                    with open(log, 'rb') as f:
                        f.seek(-600, os.SEEK_END)
                        text = f.read(600).decode(errors='replace')
                    raise SystemExit('ERROR: the game repeats itself for ever, the last lines:\n' + text)
                if end in Path(log).read_text(errors='replace'):
                    time.sleep(3)
                    break
        finally:
            if (proc.poll() or 0) < 0:
                out.write(f'\n[harness] the game was killed by signal {-proc.returncode}\n')
                out.flush()
            for p in (proc, xvfb):
                if p.poll() is None:
                    os.killpg(p.pid, signal.SIGTERM)
            for p in (proc, xvfb):
                try:
                    p.wait(5)
                except subprocess.TimeoutExpired:
                    os.killpg(p.pid, signal.SIGKILL)
    return Path(log).read_text(errors='replace')


def in_menu(text):
    """The mods load before the window opens: a game that dies there has loaded its bots too, and proves nothing."""
    if 'No supported FNA3D driver' in text:
        raise RuntimeError('the game has no graphics driver here')
    require('the game reached its main menu', any('[e2e] scene MainMenu' in l for l in text.splitlines()))
    require('no unhandled exception', 'Unhandled exception' not in text)


def lines(text, prefix):
    return [l for l in text.splitlines() if prefix in l]


def manifests():
    out = []
    for f in sorted((REPO / 'hyperfold-bots/bots').glob('*.tfbot')):
        with zipfile.ZipFile(f) as z:
            out.append(json.loads(z.read('bot.json')))
    return out


def shipped_ids():
    ids = []
    for f in sorted((REPO / 'hyperfold-bots/bots').glob('*.tfbot')):
        with zipfile.ZipFile(f) as z:
            ids.append(json.loads(z.read('bot.json'))['id'])
    return ids


def shipped_names(mode):
    names = []
    for f in sorted((REPO / 'hyperfold-bots/bots').glob('*.tfbot')):
        with zipfile.ZipFile(f) as z:
            m = json.loads(z.read('bot.json'))
            names += [m['name'] + ('**' if m.get('learning', {}).get('mode') == 'online' else '*')] if mode in m.get('modes', ['versus']) else []
    return names


def mod_messages(text, mod='TF.BotLoader'):
    """A mod's log messages. Browser logs: '[TF.Bots] Information: message'. Desktop console logs put
    the category on its own line ('info: TF.Bots[0]') and the message, indented, on the next."""
    out, lines_ = [], text.splitlines()
    for i, l in enumerate(lines_):
        m = re.search(r'\[' + re.escape(mod) + r'\] \w+: (.*)', l)
        if m:
            out.append(m.group(1))
        elif re.match(r'(info|warn|fail|crit|dbug): ' + re.escape(mod) + r'\[\d+\]$', l.strip()) and i + 1 < len(lines_):
            out.append(lines_[i + 1].strip())
    return out


def registered(text):
    """Bots TF.Bots reported as registered: '<id>: <NAME> <version> (<brain>, <modes>, identity <hash>) from <file>'."""
    out = {}
    for message in mod_messages(text):
        m = re.match(r'(\S+): (\S+) (\S+) \((\S+), [^)]*\) from (\S+)', message)
        if m:
            out[m.group(1)] = m.group(5)
    return out


# ------------------------------------------------------------------ scenarios

def standalone_load(args, work):
    settings(work, {'Kind': None})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 150)
    in_menu(text)
    loaded = [l.strip() for l in text.splitlines() if l.strip().endswith('has been loaded.')]
    require('FortRise loads the loader, its bots and the package', all(any(l.startswith(m) for l in loaded) for m in ('TF.BotLoader ', 'TF.HyperfoldBots ', 'TF.Bots ')))
    ours = ('FortRise', 'TF.Bots ', 'TF.BotLoader ', 'TF.BotLoader.dll ', 'TF.HyperfoldBots ', 'E2E ', 'TfBotsE2E')
    require(f'no other gameplay mod ({loaded})', all(l.startswith(ours) for l in loaded))
    got = registered(text)
    require(f'every shipped bot registered ({len(got)} of {len(shipped_ids())})', set(shipped_ids()) <= set(got))
    require('no refused file', not [m for m in mod_messages(text) if m.startswith('refused ')])


def loader_alone(args, work):
    """TF.BotLoader without any mod of bots: the game starts, and only the player's own file is there."""
    for mod in ('Lili.TF.HyperfoldBots', 'Lili.TF.Bots'):
        shutil.rmtree(work / 'game/Mods' / mod)
    (work / 'game/Bots').mkdir()
    shutil.copy2(REPO / 'hyperfold-bots/bots/swirl.tfbot', work / 'game/Bots/mine.tfbot')
    settings(work, {'Kind': None})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 150)
    in_menu(text)
    got = registered(text)
    require(f"the player's bot alone ({got})", list(got) == ['lili.ricochet'] and got['lili.ricochet'].endswith('/Bots/mine.tfbot'))


def oracle_plays(args, work):
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900)
    in_menu(text)
    seat2 = [l.split('[e2e] seat 2 controller: ', 1)[1] for l in lines(text, '[e2e] seat 2 controller: ')]
    require(f'seat 2 is played by a bot ({seat2})', len(seat2) == 1 and seat2[0].startswith('BotInput '))
    over = [l for l in lines(text, '[e2e] match over: ')]
    require('the match reached a winner', bool(over))
    m = re.search(r'winner seat (\d), scores (\d+)/(\d+), rounds (\d+), seat 2 cells (\d+), seat 2 arrows (\d+)', over[0])
    require('readable result', m is not None)
    _, s1, s2, rounds, cells, arrows = map(int, m.groups())
    require(f'seat 2 scored ({s2})', s2 > 0)
    require(f'seat 2 moved around the level ({cells} cells)', cells >= 20)
    require(f'seat 2 shot arrows ({arrows})', arrows >= 3)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))


def player_file(args, work):
    bots = work / 'game/Bots'
    bots.mkdir()
    copy = bots / 'my-oracle.tfbot'
    shutil.copy2(REPO / 'hyperfold-bots/bots/oracle.tfbot', copy)
    settings(work, {'Kind': None})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 150)
    in_menu(text)
    require("the player's copy is the one registered", registered(text).get(ORACLE, '').endswith('/Bots/my-oracle.tfbot'))


def refused_file(args, work):
    bots = work / 'game/Bots'
    bots.mkdir()
    data = bytearray((REPO / 'hyperfold-bots/bots/oracle.tfbot').read_bytes())
    data[len(data) // 2] ^= 0xFF   # corrupt one byte inside the archive
    (bots / 'broken.tfbot').write_bytes(bytes(data))
    settings(work, {'Kind': None})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 150)
    in_menu(text)
    require('the broken file is refused with its name', any(m.startswith('refused ') and 'broken.tfbot' in m for m in mod_messages(text)))
    require('the shipped bots still load', set(shipped_ids()) <= set(registered(text)))


def drawn(size, n):
    """A picture of the test's own: one colour a frame of 10 px, a clear border."""
    w, h = size
    rows = b''.join(b'\0' + b''.join(bytes((60 + 40 * (x // 10 % 5), 60 + 40 * (y // 10 % 5), 20 * n, 255)) if x % 10 and y % 10 else bytes(4) for x in range(w)) for y in range(h))
    chunk = lambda name, data: struct.pack('>I', len(data)) + name + data + struct.pack('>I', zlib.crc32(name + data))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(rows)) + chunk(b'IEND', b'')


def looked(args):
    """The manifest of --look's bot."""
    with zipfile.ZipFile(args.look) as z:
        return json.loads(z.read('bot.json'))


def dressed(args, work, spoil=None, **options):
    """A match against ORACLE, its file bringing a look (one picture replaced: spoil)."""
    (work / 'game/Bots').mkdir()
    sys.path.insert(0, str(REPO / 'tools'))
    import character
    pictures = {part: drawn(size, k) for k, (part, size) in enumerate({**character.PARTS, **character.OPTIONAL}.items())}
    if args.look and not spoil:
        shutil.copy2(args.look, work / 'game/Bots/my-oracle.tfbot')
        bot = looked(args)['id']
    else:
        bot = ORACLE
        character.pack(REPO / 'hyperfold-bots/bots/oracle.tfbot', {**pictures, **(spoil or {})}, 'B9A3F0', work / 'game/Bots/my-oracle.tfbot')
    settings(work, {'Kind': bot, **options})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900, {'E2E_SHOTS': str(args.shots)} if args.shots else {})
    in_menu(text)
    require("the player's copy is the one registered", registered(text).get(bot, '').endswith('/Bots/my-oracle.tfbot'))
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))
    return text, [l.split('seat 2 archer: ', 1)[1] for l in lines(text, '[e2e] seat 2 archer: ')]


def doings(text, seat):
    """Places a seat went to and arrows it shot in the first twenty seconds."""
    m = re.search(rf'\[e2e\] seat {seat} so far: places (\d+), arrows (\d+)', text)
    require(f'what seat {seat} did was seen', m is not None)
    return int(m[1]), int(m[2])


def carried_bot(args, work):
    """A netplay engine holds the bot's seat with a controller of its own, 4 frames late: the bot, told its seat (BotHost.Sit), plays."""
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 400, {'E2E_CARRIED': '1'}, end='[e2e] the archers were seen')
    in_menu(text)
    require('the seat is given', bool(lines(text, '[e2e] seat 2 carried: True')))
    held = [l.split(' controller: ', 1)[1] for l in lines(text, '[e2e] seat 2 controller: ')]
    require(f'the seat is the one of the engine ({held})', held == ['Carrier CARRIER'])
    places, arrows = doings(text, 2)
    require(f'the bot plays: {places} places, {arrows} arrows', places >= 20 and arrows >= 1)


def own_look(args, work):
    text, worn = dressed(args, work)
    require(f'the bot wears its own look ({worn})', worn == [(looked(args)['name'] if args.look else 'ORACLE') + ' BOT'])


def shipped_looks(args, work):
    """Every shipped bot that brings a look, three a match: each wears its own from the seats to the level."""
    dressed_ones, aimed = [], 0
    for f in sorted((REPO / 'hyperfold-bots/bots').glob('*.tfbot')):
        with zipfile.ZipFile(f) as z:
            m = json.loads(z.read('bot.json'))
        dressed_ones += [(m['id'], m['name'])] if 'character' in m else []
    require('shipped bots bring looks', bool(dressed_ones))
    for k in range(0, len(dressed_ones), 3):
        table = dressed_ones[k:k + 3]
        settings(work, dict(zip(('Kind', 'Seat3', 'Seat4'), (i for i, _ in table))))
        shots = args.shots / str(k // 3) if args.shots else None
        if shots:
            shots.mkdir(parents=True, exist_ok=True)
        text = run_game(args, work / 'game', work / 'launcher', work / f'game-{k // 3}.log', 280, {'E2E_SHOTS': str(shots)} if shots else {}, end='[e2e] the archers were seen')
        in_menu(text)
        require('no bot plays without its look', not [m for m in mod_messages(text) if 'without its own look' in m])
        for seat, (_, name) in enumerate(table, 2):
            worn = [l.split(' archer: ', 1)[1] for l in lines(text, f'[e2e] seat {seat} archer: ')]
            require(f'seat {seat} wears the look of {name} ({worn})', worn == [name + ' BOT'])
            places, arrows = doings(text, seat)
            print(f'  {name}: {places} places, {arrows} arrows', flush=True)
            # Alive, not good: PROTEAN's network hardly leaves its place (1/1), but it jumps and shoots.
            require(f'{name} plays: it went to {places} places and shot {arrows} arrows', places >= 5 or arrows >= 1)
        # Who aims depends on the match: whoever did had an arrow in its archer's own two colours, and no other.
        for said in lines(text, ' aims in '):
            shown, own = said.split(' aims in ', 1)[1].split(', its archer in ')
            require(f'it aims mostly in its own colour ({said})', shown.split('/')[0] == own.split('/')[0])
            aimed += 1
    require('some bots were seen aiming', aimed > 0)


def alike_bots(args, work):
    """Three bots without an archer of their own in one match: DEFAULT BOT (user, 2/1), in three greys."""
    default_bots(args, work, ('ebe1kenobi.nova', 'ebe1kenobi.jimmy', 'ebe1kenobi.kepler'))


def default_alt(args, work):
    """PEBBLE wears the alt of DEFAULT BOT (user, 2/1), beside two bots that wear it plain."""
    default_bots(args, work, ('lili.pebble', 'ebe1kenobi.nova', 'lili.protean'))


def default_bots(args, work, table):
    settings(work, dict(zip(('Kind', 'Seat3', 'Seat4'), table)))
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 280, {'E2E_SHOTS': str(args.shots)} if args.shots else {}, end='[e2e] the archers were seen')
    in_menu(text)
    for seat, bot in enumerate(table, 2):
        worn = [l.split(' archer: ', 1)[1] for l in lines(text, f'[e2e] seat {seat} archer: ')]
        require(f'seat {seat}, {bot}, wears DEFAULT BOT ({worn})', worn == ['DEFAULT BOT'])
    greys = [l.split(' portrait: ', 1)[1] for l in lines(text, ' portrait: ')]
    require(f'three portraits, all different ({greys})', len(greys) == 3 and len(set(greys)) == 3)


def same_bot(args, work):
    """The same bot saved on seats 2, 3 and 4 sits once (user, 1/1: « 2 same bots cannot be added in the same versus game »); the others say TAKEN and stay empty."""
    settings(work, {'Kind': ORACLE, 'Seat3': ORACLE, 'Seat4': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900, {'E2E_OPTIONS': 'TF.BotLoader|WAIT=4', **({'E2E_SHOTS': str(args.shots)} if args.shots else {})})
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    shown = lines(text, '[e2e] options shown: ')[0]
    for title in ('PLAYER 2 BOT = ORACLE* |', 'PLAYER 3 BOT = ORACLE* TAKEN', 'PLAYER 4 BOT = ORACLE* TAKEN'):
        require(f'the page shows {title}', title in shown)
    require('two seats only', bool(lines(text, '[e2e] seats joined: 1100')))
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))


def bots_only(args, work):
    """A player scrolls through every archer: no bot's look is offered (user, 1/1), and the bot still wears its own."""
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 400, {'E2E_ARCHERS': '40'}, end='[e2e] the archers were seen')
    in_menu(text)
    offered = lines(text, '[e2e] archers offered: ')[0].split('offered: ', 1)[1].split('/')
    require(f'the game archers are offered, none of a bot ({offered})', len(offered) >= 4 and not any(o.endswith(' BOT') for o in offered))
    worn = [l.split(' archer: ', 1)[1] for l in lines(text, '[e2e] seat 2 archer: ')]
    require(f'the bot wears its own look ({worn})', worn == ['ORACLE BOT'])


def quest_look(args, work):
    """In Quest a bot seat is PEBBLE, whatever bot the options name: it wears that look from the seats to the level."""
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 280, {'E2E_QUEST': '1', **({'E2E_SHOTS': str(args.shots)} if args.shots else {})}, end='[e2e] the archers were seen')
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    require('Quest was chosen', bool(lines(text, '[e2e] selection of Quest')))
    worn = [l.split(' archer: ', 1)[1] for l in lines(text, '[e2e] seat 2 archer: ')]
    require(f'seat 2 wears DEFAULT BOT, its alt ({worn})', worn == ['DEFAULT BOT'])
    named = [l.split(' controller: ', 1)[1] for l in lines(text, '[e2e] seat 2 controller: ')]
    require(f'its card says PEBBLE ({named})', named == ['BotInput PEBBLE'])
    places, arrows = doings(text, 2)
    require(f'it plays the Quest: {places} places, {arrows} arrows', places >= 10 and arrows >= 1)


def wrong_look(args, work):
    """A picture whose header is right and whose pixels are not."""
    text, worn = dressed(args, work, {'body': drawn((80, 60), 1)[:60] + bytes(20)})
    require('the log says why', any('plays without its own look: ' in m and 'body.png' in m for m in mod_messages(text)))
    require(f'the bot wears DEFAULT BOT ({worn})', worn == ['DEFAULT BOT'])


def look_off(args, work):
    text, worn = dressed(args, work, Looks=False)
    require('the look is there', any(m.endswith('has its own look') for m in mod_messages(text)))
    require(f'the option is off: a free archer ({worn})', len(worn) == 1 and 'ORACLE' not in worn[0])


def removed_file(args, work):
    bots = work / 'game/Bots'
    bots.mkdir()
    shutil.copy2(REPO / 'hyperfold-bots/bots/oracle.tfbot', bots / 'my-oracle.tfbot')
    settings(work, {'Kind': None})
    first = run_game(args, work / 'game', work / 'launcher', work / 'first.log', 150)
    in_menu(first)
    require('first start uses the copy', registered(first).get(ORACLE, '').endswith('/Bots/my-oracle.tfbot'))
    (bots / 'my-oracle.tfbot').unlink()
    second = run_game(args, work / 'game', work / 'launcher', work / 'second.log', 150)
    in_menu(second)
    require('second start falls back to the shipped bot', '/Lili.TF.HyperfoldBots/bots/' in registered(second).get(ORACLE, ''))


class Server:
    """The real TF.Bots server on this machine, with a key of its own and a newer ORACLE published."""
    DLL = REPO / 'server/bin/Release/net10.0/TfBots.Server.dll'

    def __init__(self, args, work, version=None):
        """Without a version: the data folder of --trained, as training/improve.py left it, and its own key."""
        if not self.DLL.is_file():
            raise RuntimeError('build server first')
        self.data = work / 'server'
        self.run = [f'{args.dotnet}/dotnet', str(self.DLL)]
        self.env = {'PATH': '/usr/bin:/bin', 'HOME': str(work), 'DOTNET_ROOT': args.dotnet}
        if version is None:
            shutil.copytree(args.trained, self.data)
            releases = sorted((self.data / 'bots' / args.trained_bot).glob('*.tfbot'), key=lambda f: int(f.stem))
            if not releases:
                raise RuntimeError(f'nothing was published for {args.trained_bot} in {args.trained}')
            self.bot, key = releases[-1], args.trained_key.read_text().strip()
        else:
            self.data.mkdir()
            self.bot, key = self.newer(work, version)
        with zipfile.ZipFile(self.bot) as z:
            manifest = z.read('bot.json')
            self.identity = hashlib.sha256(manifest + b''.join(z.read(n) for n in sorted(json.loads(manifest)['files']))).hexdigest()
        self.client = {'TFBOTS_SERVER': 'http://127.0.0.1:8790', 'TFBOTS_SERVER_KEY': key}

    def newer(self, work, version):
        """ORACLE under another version, published with a new key."""
        pem = work / 'private.pem'
        key = subprocess.run([*self.run, 'key', '--out', str(pem)], env=self.env, capture_output=True, text=True, check=True).stdout.strip()
        with zipfile.ZipFile(REPO / 'hyperfold-bots/bots/oracle.tfbot') as z:
            entries = {n: z.read(n) for n in z.namelist()}
        manifest = json.loads(entries['bot.json'])
        manifest['version'] = version
        entries['bot.json'] = json.dumps(manifest).encode()
        bot = work / 'newer.tfbot'
        with zipfile.ZipFile(bot, 'w', zipfile.ZIP_DEFLATED) as z:
            for n, b in entries.items():
                z.writestr(n, b)
        subprocess.run([*self.run, 'publish', '--data', str(self.data), '--bot', str(bot), '--key', str(pem)], env=self.env, capture_output=True, check=True)
        return bot, key

    def __enter__(self):
        self.proc = subprocess.Popen([*self.run, 'serve', '--data', str(self.data), '--port', '8790'], env=self.env, start_new_session=True, preexec_fn=dies_with_us)
        for _ in range(60):
            try:
                socket.create_connection(('127.0.0.1', 8790), 1).close()
                return self
            except OSError:
                time.sleep(0.5)
        raise RuntimeError('the server did not start')

    def __exit__(self, *_):
        os.killpg(self.proc.pid, signal.SIGTERM)
        self.proc.wait(10)

    def matches(self):
        return [gzip.decompress(f.read_bytes()) for f in self.data.glob('matches/*/*.tfmatch')]


def server_yes(args, work):
    """A match played here reaches the server, and a newer bot reaches the game: both only after a yes."""
    accepted(args, work, 'e2e2')


def trained_bot(args, work):
    """The whole way: the bot that training published after its duel is offered, installed and played, and the training reads that match."""
    if not (args.trained and args.trained_key):
        raise RuntimeError('--trained and --trained-key are needed')
    before = len(list(args.trained.glob('matches/*/*.tfmatch')))
    server = accepted(args, work, None)
    require('the server still has every match it had', len(server.matches()) == before + 1)
    # The new match alone: enough to be read, whatever comes out of so little.
    alone = work / 'alone'
    alone.mkdir()
    new = max(server.data.glob('matches/*/*.tfmatch'), key=lambda f: f.stat().st_mtime_ns)
    shutil.copy2(new, alone / new.name)
    said = subprocess.run([f'{args.dotnet}/dotnet', str(REPO / 'training/bin/Release/net10.0/Training.dll'), '--bot', str(server.bot), '--matches', str(alone),
                           '--out', str(work / 'next.tfbot'), '--least', '2'], env=server.env, capture_output=True, text=True)
    require(f'the training reads the match just played ({(said.stdout + said.stderr).strip()[-200:]})', said.returncode == 2 and re.search(r'\b1 match', said.stdout))


def accepted(args, work, version):
    kind = ORACLE if version else args.trained_bot
    settings(work, {'Kind': kind})
    with Server(args, work, version) as server:
        had = server.matches()
        text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900,
                        {**server.client, 'E2E_ANSWERS': 'SEND,INSTALL,OK', 'E2E_WAIT': '900'})
        in_menu(text)
        got = server.matches()
    require('the player was told, once', len(lines(text, '[e2e] answered SEND')) == 1)
    require('the newer bot was offered and accepted', len(lines(text, '[e2e] answered INSTALL')) == 1)
    installed = work / 'game/Bots/.updates' / kind / 'current.tfbot'
    require('the file installed is the one published', installed.is_file() and installed.read_bytes() == server.bot.read_bytes())
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))
    new = [m for m in got if m not in had]
    require(f'the server has the match ({len(new)})', len(new) == 1)
    require('it was played by the new bot', bytes.fromhex(server.identity) in new[0])
    saved = json.loads((work / 'launcher/Saves/TF.BotLoader/TF.BotLoader.settings.json').read_text())
    require('the answer is kept', saved.get('SendMatches') is True)
    require('nothing waits any more', not list((work / 'game/Bots').glob('.waiting/*.tfmatch')))
    return server


def server_no(args, work):
    """After a no, nothing leaves and nothing is kept to leave later; the update refused is not installed."""
    settings(work, {'Kind': ORACLE})
    with Server(args, work, 'e2e2') as server:
        text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900,
                        {**server.client, 'E2E_ANSWERS': 'DO NOT SEND,LATER,OK', 'E2E_WAIT': '900'})
        in_menu(text)
        got = server.matches()
    require('the player said no', len(lines(text, '[e2e] answered DO NOT SEND')) == 1)
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))
    require('the server has nothing', not got)
    require('nothing waits', not list((work / 'game/Bots').glob('.waiting/*')))
    require('the update was refused, the shipped bot stays', len(lines(text, '[e2e] answered LATER')) == 1 and not (work / 'game/Bots/.updates' / ORACLE / 'current.tfbot').exists())


def options(args, work):
    """TF.Bots' page of options, walked with the pad: what it shows, what it saves, and the match that follows obeys it."""
    settings(work, {'Kind': ORACLE})
    swirl = 'SWIRL*'
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900,
                    {'E2E_OPTIONS': f'TF.BotLoader|WAIT=4|PLAYER 2 BOT={swirl}|PLAYER 2 VERSION=6 FRAMES~|BOTS LEARN=OFF|PLAYER 3 BOT=ORACLE*|PLAYER 3 BOT=OFF'})
    in_menu(text)
    require('an ordinary computer sees no warning', bool(lines(text, '[TF.Bots] ORACLE is fast enough')) and 'may be slow' not in text and '[TF.Bots] shown: MAY BE' not in text)
    shown = lines(text, '[e2e] options shown: ')
    require('the page opens', bool(shown))
    for title in ('PLAYER 2 BOT = ORACLE* |', 'PLAYER 3 BOT = OFF', 'PLAYER 4 BOT = OFF', 'PLAYER 2 VERSION = 4 FRAMES', 'PLAYER 3 VERSION = -', 'BOT CPU = 300K A SECOND', 'BOTS OWN LOOKS = ON', 'BOTS LEARN = ON', 'SEND MY MATCHES = ON', 'UPDATE BOTS = ON'):
        require(f'it shows {title}', title in shown[0])
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    offered = [m for m in re.findall(r'PLAYER 3 BOT = ([^|]*) \|', '\n'.join(shown))]
    # The bot of seat 2 is passed over (user, 1/1: never the same bot twice).
    require(f'every bot is offered once, by its name, but the one of seat 2 ({offered})', sorted(set(offered)) == sorted({'OFF', *shipped_names('versus')} - {swirl}))
    saved = json.loads((work / 'launcher/Saves/TF.BotLoader/TF.BotLoader.settings.json').read_text())
    require(f'the choices are saved ({saved})', (saved['Kind'], saved['KindMs'], saved['Learn'], saved['Seat3'], saved['SendMatches']) == ('lili.ricochet', 100, False, None, None))
    require('SWIRL plays, 6 frames late, without a restart', bool(lines(text, 'bot P2 SWIRL plays with a reaction time of 100 ms, 6 frames')))
    require('two seats only', bool(lines(text, '[e2e] seats joined: 1100')))
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))


def options_rated(args, work):
    """With BOT LEAGUE installed the options say the CPU and the rating of a bot's version (user, 1/1)."""
    install(LEAGUE, work / 'game/Mods')
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 300, {'E2E_OPTIONS': 'TF.BotLoader|WAIT=4|PLAYER 2 VERSION=6 FRAMES~|WAIT=4', **({'E2E_SHOTS': str(args.shots)} if args.shots else {})}, end='[e2e] seats joined')
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    shown = lines(text, '[e2e] options shown: ')
    for r in json.loads((REPO / 'bot-league/ranks.json').read_text()):
        if r['id'] == ORACLE and 'version' not in r and r['reactionMs'] in (67, 100):
            n = r.get('instructions')
            cpu = '' if not n else f'{round(n / 1e6)}M/S  ' if n < 999_500_000 else f'{n / 1e9:.1f}G/S  '
            said = f"PLAYER 2 VERSION = {round(r['reactionMs'] * 60 / 1000)} FRAMES  {cpu}{r['rating'] / 100:.1f} |"
            require(f'it shows {said} ({shown})', any(said in s for s in shown))


def removed_bot(args, work):
    """A bot seated in its own look, then removed in the options: its seat gives the look back and takes a free archer."""
    settings(work, {'Kind': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 280, {'E2E_SEATED_FIRST': '1', 'E2E_OPTIONS': 'TF.BotLoader|PLAYER 2 BOT=OFF'})
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    before, after = ([l.split(said, 1)[1] for l in lines(text, said)] for said in ('seat 2 seated as: ', 'seat 2 left with: '))
    require(f'the bot was seated in its look ({before})', before == ['ORACLE BOT'])
    require('it was removed', bool(lines(text, '[e2e] option PLAYER 2 BOT is OFF')))
    require(f'its seat takes a free archer ({after})', len(after) == 1 and not after[0].endswith(' BOT'))
    shown, others = (lines(text, said)[0].split(said, 1)[1] for said in ('seat 2 shows: ', 'other seats show: '))
    require(f'an archer no other seat shows ({shown}, beside {others})', shown not in others.split('/'))


def slow_device(args, work):
    """On a device that plans 40 times slower: a warning beside the bot chosen, and another one can still be chosen and played."""
    settings(work, {'Kind': ORACLE})
    # "Slow" is said after 60 plans and 3 s at least: a busy computer took more than 5 s, and ORACLE was no longer the bot chosen.
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900,
                    {'TFBOTS_PREVIEW': 'slowdevice', 'E2E_OPTIONS': 'TF.BotLoader|WAIT=20|PLAYER 2 BOT=TRACE*|WAIT=5', **({'E2E_SHOTS': str(args.shots)} if args.shots else {})})
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    require('ORACLE is timed, and said slow', bool(lines(text, '[TF.Bots] ORACLE may be slow on this device: ')))
    require(f'the warning is drawn for ORACLE alone ({lines(text, "[TF.Bots] shown: ")})', [l for l in text.splitlines() if l.startswith('[TF.Bots] shown: MAY BE SLOW')] == ['[TF.Bots] shown: MAY BE SLOW ON THIS DEVICE for ORACLE'])
    require('TRACE was chosen after it', bool(lines(text, '[e2e] option PLAYER 2 BOT is TRACE*')))
    require('the match reached a winner', bool(lines(text, '[e2e] match over: ')))


class Author:
    """The web page of a bot's author, on this machine: what it serves can change, what the game asked is kept."""

    def __init__(self):
        self.pages, self.asked = {}, []
        author = self

        class Page(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                author.asked.append(self.path)
                page = author.pages.get(self.path)
                self.send_response(200 if page else 404)
                self.send_header('Content-Length', str(len(page or b'')))
                self.end_headers()
                self.wfile.write(page or b'')

            def log_message(self, *_):
                pass
        self.http = http.server.ThreadingHTTPServer(('127.0.0.1', 8791), Page)

    def publishes(self, release, version, file, sha256=None):
        self.asked.clear()
        self.pages = {f'/scout-{release}.tfbot': file, '/scout.json': json.dumps({
            'format': 'tfbot-update/1', 'id': 'e2e.scout', 'release': release, 'version': version, 'size': len(file),
            'sha256': sha256 or hashlib.sha256(file).hexdigest(), 'url': f'https://bots.example/scout-{release}.tfbot'}).encode()}

    def __enter__(self):
        threading.Thread(target=self.http.serve_forever, daemon=True).start()
        return self

    def __exit__(self, *_):
        self.http.shutdown()
        self.http.server_close()


def scout(version, **fields):
    """SWIRL under another name, as an author's own file."""
    with zipfile.ZipFile(REPO / 'hyperfold-bots/bots/swirl.tfbot') as z:
        entries = {n: z.read(n) for n in z.namelist()}
    manifest = {**json.loads(entries['bot.json']), 'id': 'e2e.scout', 'name': 'SCOUT', 'version': version, **fields}
    entries['bot.json'] = json.dumps(manifest).encode()
    made = io.BytesIO()
    with zipfile.ZipFile(made, 'w', zipfile.ZIP_DEFLATED) as z:
        for n, b in entries.items():
            z.writestr(n, b)
    return made.getvalue()


def bot_updates(args, work):
    """A bot whose file says where its updates are keeps itself up to date (NAME*); one whose file does not never changes, and has no star."""
    link = {'updateCheckUrl': 'https://bots.example/scout.json'}
    first, second, third = scout('1', **link), scout('2', **link), scout('3', **link)
    bots = work / 'game/Bots'
    bots.mkdir()
    (bots / 'scout.tfbot').write_bytes(first)
    (bots / 'fixed.tfbot').write_bytes(scout('7', id='e2e.fixed', name='FIXED'))
    installed = bots / '.updates/e2e.scout/current.tfbot'

    def start(name, **options):
        settings(work, {'Kind': None, 'SendMatches': False, **options})
        text = run_game(args, work / 'game', work / 'launcher', work / f'{name}.log', 200, {
            'TFBOTS_UPDATES': 'http://127.0.0.1:8791', 'E2E_OPTIONS': 'TF.BotLoader|WAIT=4|PLAYER 2 BOT=FIXED 7|PLAYER 2 BOT=SCOUT*'}, end='[e2e] option PLAYER 2 BOT is SCOUT*')
        in_menu(text)
        require(f'{name}: the lists say SCOUT* and FIXED 7', bool(lines(text, '[e2e] option PLAYER 2 BOT is SCOUT*')) and bool(lines(text, '[e2e] option PLAYER 2 BOT is FIXED 7')))
        return text

    with Author() as author:
        author.publishes(2, '2', second)
        start('newer')
        require(f'the page was asked once, then the file ({author.asked})', author.asked == ['/scout.json', '/scout-2.tfbot'])
        require('the new version is in place, without a question', installed.is_file() and installed.read_bytes() == second)
        require("the player's own file is untouched", (bots / 'scout.tfbot').read_bytes() == first)
        author.publishes(3, '3', third, sha256='0' * 64)
        text = start('spoilt')
        require('a file that is not the one announced is refused, and the log says why', bool(lines(text, '[TF.Bots] update: e2e.scout: refused: the file is not the one announced')) and installed.read_bytes() == second)
        require('the version installed before plays at the next start', bool(lines(text, 'e2e.scout: SCOUT 2 ')))
        author.publishes(3, '3', third)
        start('off', LookForUpdates=False)
        require(f'with the option off nothing is asked ({author.asked})', not author.asked and installed.read_bytes() == second)


def former_bot(args, work):
    """FORMER NAME goes back to the version before an update, and the update left is not installed again."""
    link = {'updateCheckUrl': 'https://bots.example/scout.json'}
    first, second = scout('1', **link), scout('2', **link)
    bots = work / 'game/Bots'
    bots.mkdir()
    (bots / 'scout.tfbot').write_bytes(first)
    installed = bots / '.updates/e2e.scout/current.tfbot'

    def start(name, page, end):
        settings(work, {'Kind': None, 'SendMatches': False})
        text = run_game(args, work / 'game', work / 'launcher', work / f'{name}.log', 200, {'TFBOTS_UPDATES': 'http://127.0.0.1:8791', 'E2E_OPTIONS': 'TF.BotLoader|WAIT=4|' + page}, end=end)
        in_menu(text)
        require(f'{name}: {end}', bool(lines(text, end)))
        return text

    with Author() as author:
        author.publishes(2, '2', second)
        start('newer', 'PLAYER 2 BOT=SCOUT*', '[e2e] option PLAYER 2 BOT is SCOUT*')
        require('the new version is in place', installed.is_file() and installed.read_bytes() == second)
        text = start('back', 'PRESS=FORMER SCOUT|WAIT=2|PLAYER 2 BOT=SCOUT*', '[e2e] option PLAYER 2 BOT is SCOUT*')
        require('it played the new one until then', bool(lines(text, 'e2e.scout: SCOUT 2 ')))
        require('the version before is back at once', bool(lines(text, 'e2e.scout: SCOUT 1 ')) and not installed.exists())
        text = start('after', 'PLAYER 2 BOT=SCOUT*', '[e2e] option PLAYER 2 BOT is SCOUT*')
        require(f'the next start asks, and does not install again what the player left ({author.asked})', '/scout.json' in author.asked and not installed.exists() and not lines(text, 'e2e.scout: SCOUT 2 '))
        require('FORMER SCOUT is gone from the page', 'FORMER SCOUT' not in text)


def bot_learns(args, work):
    """PROTEAN changes by itself from match to match, in its own file, and goes on where it was after a restart."""
    with zipfile.ZipFile(REPO / 'hyperfold-bots/bots/protean.tfbot') as z:
        entries = {n: z.read(n) for n in z.namelist()}
    manifest = json.loads(entries['bot.json'])
    # One match a side, not three: a try is judged after two matches.
    entries['bot.json'] = json.dumps({**manifest, 'learning': {**manifest['learning'], 'games_per_side': 1}}).encode()
    made = io.BytesIO()
    with zipfile.ZipFile(made, 'w', zipfile.ZIP_DEFLATED) as z:
        for n, b in entries.items():
            z.writestr(n, b)
    bots = work / 'game/Bots'
    bots.mkdir()
    (bots / 'protean.tfbot').write_bytes(made.getvalue())
    current = bots / '.live' / PROTEAN / 'current.tfbot'

    def match(name, **options):
        settings(work, {'Kind': PROTEAN, **options})
        text = run_game(args, work / 'game', work / 'launcher', work / f'{name}.log', 900)
        in_menu(text)
        require(f'{name}: the match reached a winner', bool(lines(text, '[e2e] match over: ')))
        with zipfile.ZipFile(current) as z:
            return text, json.loads(z.read('bot.json'))['lineage'], json.loads(z.read('learn.json')) if 'learn.json' in z.namelist() else None, z.read('policy.hfnn')

    _, line, state, net = match('first')
    require(f'after one match: one generation, a mutation under try ({line})', line['generation'] == line['games'] == 1 and state['step'] == 0 and len(state['trial']) == 1 and state['with']['games'] == 1)
    require('the network in the file is still the one it was: the try is not judged', net == entries['policy.hfnn'])
    tried = state['trial'][0]['seed']
    text, line, state, net = match('second')
    require(f'after a restart it goes on ({line})', line['generation'] == line['games'] == 2 and bool(lines(text, '(restored)')))
    if state['again']:
        require('a great gain is tried again before it is believed', state['trial'][-1]['seed'] == tried)
    else:
        require(f"the mutation is judged, and remembered ({state['step']})", state['step'] == 1 and tried in [m['seed'] for m in state['carried'] + state['forgotten']])
        require('kept, the network in the file changed; not kept, it did not', (net != entries['policy.hfnn']) == bool(state['carried']))
    require("the player's own file is untouched", (bots / 'protean.tfbot').read_bytes() == made.getvalue())
    was = current.read_bytes()
    match('off', Learn=False)
    require('with the option off nothing changes', current.read_bytes() == was)


def learns_in_teams(args, work):
    """PROTEAN and a strong mate against player 1, who does nothing: their points are PROTEAN's own, not the other side's (1/1)."""
    settings(work, {'Kind': PROTEAN, 'Seat3': ORACLE})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900, {'E2E_TEAMS': '1'})
    in_menu(text)
    require('a match in teams', bool(lines(text, '[e2e] starts a match in teams')))
    over = lines(text, '[e2e] match over: ')
    scores = re.search(r'scores (\d+)/(\d+)', over[0]) if over else None
    require(f'the two bots won it ({over})', bool(scores) and int(scores[2]) > int(scores[1]))
    with zipfile.ZipFile(work / 'game/Bots/.live' / PROTEAN / 'current.tfbot') as z:
        state = json.loads(z.read('learn.json'))
    share = int(scores[2]) / (int(scores[1]) + int(scores[2]))
    require(f"its share of the points is its team's ({state['with']}, {share:.2f})", state['with']['games'] == 1 and abs(state['with']['score'] - share) < 0.001)


def former_options(args, work):
    """What the player chose when the loader was TF.Bots: still there, and the former file untouched."""
    settings(work, {'Kind': 'lili.ricochet', 'ReactionMs': 50}, mod='TF.Bots')
    old = work / 'launcher/Saves/TF.Bots/TF.Bots.settings.json'
    was = old.read_bytes()
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 280, end='[e2e] the archers were seen')
    in_menu(text)
    require('SWIRL plays 50 ms late, as 4 frames', any(', 4 frames for dashes' in l for l in lines(text, 'bot P2 SWIRL plays with a reaction time of')))
    require('the former file is untouched', old.read_bytes() == was)


def style_rules(args, work):
    """DRIFT never jumps; SWIRL dodges only into a hyperdash, or to catch an arrow. Counted by the game itself, over six rounds."""
    settings(work, {'Kind': 'lili.vanguard', 'Seat3': 'lili.ricochet'})
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 800, {'E2E_ROUNDS': '6'})
    in_menu(text)
    require('six rounds were played, or the match won', bool(lines(text, '[e2e] enough rounds') or lines(text, '[e2e] match over: ')))
    said = [l.split('[e2e] ', 1)[1] for l in lines(text, '[e2e] moves of seat ')]
    print('  ' + ' | '.join(said), flush=True)
    for l in (lines(text, '[e2e] plain dodge of seat 3') + lines(text, '[e2e] jump of seat 2'))[:40]:
        print('  ' + l.split('[e2e] ', 1)[1], flush=True)
    seen = {int(m.group(1)): list(map(int, m.groups()[1:])) for m in (re.match(r'moves of seat (\d): jumps (\d+), bounces \d+, dodges (\d+), hyperdashes (\d+), catches (\d+), plain (\d+), cut (\d+)', l) for l in said) if m}
    require('both bots were counted', set(seen) == {2, 3})
    require(f'DRIFT never jumped ({said[0]})', seen[2][0] == 0 and seen[2][1] > 0)
    jumps, dodges, hypers, catches, plain, cut = seen[3]
    # A catch the bot expected may be missed: the arrow met something else on its way.
    require(f'SWIRL dodges for a hyperdash or a catch ({said[1]})', hypers > 0 and plain <= max(2, dodges // 10))


LEAGUE = REPO / 'bot-league/bin/Release/net10.0'


def league(args, work, end, saved=None, env=()):
    """BOT LEAGUE: chosen in the main menu, a match at once; the level of the player changes at its end."""
    install(LEAGUE, work / 'game/Mods')
    settings(work, {'Kind': None})
    if saved:
        f = work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json'
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(json.dumps(saved))
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900, {'E2E_LEAGUE': end, **dict(env), **({'E2E_SHOTS': str(args.shots)} if args.shots else {})})
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    said = mod_messages(text, 'TF.HyperfoldBotLeague')
    starts = [re.match(r'player 1, rating (\S+), against (\S+) at (\d+) ms, rating (\S+), on seat (\d)', m) for m in said]
    starts = [m for m in starts if m]
    require(f'a new player starts at 0, against a bot at 50 ms or slower ({said})', bool(starts) and starts[0].group(1) == '0.0' and all(int(m.group(3)) >= 50 for m in starts))
    rounds = [m for m in (re.match(r'rounds (\d) - (\d) against \S+, first to (\d)$', x) for x in said) if m]
    if end != 'leave': require(f'the match is one tower, best of nine: to the first to five rounds ({said})', bool(rounds) and all(m.group(3) == '5' and max(m.group(1), m.group(2)) == '5' and m.group(1) != m.group(2) for m in rounds))
    pages = [m for m in said if m.startswith('page: ')]
    ranks = json.loads((REPO / 'bot-league/ranks.json').read_text())
    best = {}
    for r in ranks:
        if r['reactionMs'] >= 50 and 'version' not in r:
            best[r['id']] = max(r['rating'], best.get(r['id'], 0))
    first = re.match(r'page: next match \S+ at \d+ ms, rating ([\d.]+), cpu \d[\d.]*[mg]/s; placement 0/10; to find your level; win streak 0  best 0; won 0 of 0; top bots (.+); top humans (?:not connected|100); roster (\d+); versions (.*)$', pages[0]) if pages else None
    require(f'the page: the player, its next match, the best bots, the roster ({pages})', bool(first) and int(first.group(3)) >= len(best))
    # A bot whose older versions are rated says how many (user, 1/1): as many as ranks.json rates for it, each bot once.
    counted = dict((x.rsplit(' ', 1)[0], int(x.rsplit(' ', 1)[1])) for x in first.group(4).split(', ') if x) if first else {}
    require(f'the roster: how many versions the league rates ({counted})', bool(counted) and all(n > 1 for n in counted.values()))
    middle = [r['rating'] for r in ranks if r['reactionMs'] >= 50 and 'version' not in r]
    require('the next match of a new player is a bot of the middle of the league', abs(float(first.group(1)) * 100 - 1000) <= min(abs(r - 1000) for r in middle) + 156)   # the log shows the rating to a tenth: 992 is 9.9
    shown = [float(b.rsplit(' ', 1)[1]) for b in first.group(2).split(', ')]
    require(f'the best bots, a hundred at most, best first ({shown})', len(shown) == min(100, len(best)) and shown == sorted(shown, reverse=True) and abs(shown[0] * 100 - max(best.values())) <= 6)
    top = [b.rsplit(' ', 1)[0] for b in first.group(2).split(', ')]
    walk = [f'page: on top bots {top[0]}', 'page: on next match', f'page: on roster {top[0]}', f'page: on roster {top[1]}', f'page: on roster {top[6]}', 'page: back']
    require(f'the D-pad goes over the panels, BACK leaves the page ({pages})', [p for p in pages[1:] if not p.startswith('page: next match')][:6] == walk)
    sheets = [m for m in said if m.startswith('bot sheet: ')]
    opened = [m for m in sheets if m.startswith('bot sheet: ') and ' by ' in m]
    require(f'CONFIRM opens the sheet of a bot: who made it, its versions with their ratings, the matches against it ({sheets})', len(opened) >= 2 and sheets.count('bot sheet: back') == 2
            and all(re.match(r'bot sheet: \S+ by [^;]+(; version \S+( installed)?, reaction [0246], cpu (?:\d[\d.]*[mg]/s|-), rating \d+\.\d)+; you \d+ - \d+ against it; on version \S+ installed, reaction [46], cpu \d[\d.]*[mg]/s, rating \d+\.\d$', m) for m in opened)
            and opened[0].startswith(f'bot sheet: {top[0]} by lili;') and opened[1].startswith(f'bot sheet: {top[6]} by lili;'))
    # A version has one reaction time (user, 1/1: « there should not be a version with multiple reaction times in an array »): a line each, none twice.
    require('a line for each version: a number, one reaction time, one CPU, one rating', all(len(set(v)) == len(v) >= 2 for v in (re.findall(r'; version (\S+(?: installed)?, reaction \d, cpu \S+),', m) for m in opened)))
    # The CPU (user, 1/1: « I want raw CPU measure »): the instructions measured for the installed version, at the reaction time shown.
    names = {m['name'].lower(): m['id'] for m in manifests()}
    said_cpu = lambda n: f'{round(n / 1e6)}m/s' if n < 999_500_000 else f'{n / 1e9:.1f}g/s'
    asks = {(r['id'], round(r['reactionMs'] * 60 / 1000)): said_cpu(r['instructions']) for r in ranks if 'version' not in r and 'instructions' in r}
    seen_cpu = [(names[re.match(r'bot sheet: (\S+)', m)[1]], int(f), c) for m in opened for f, c in re.findall(r'installed, reaction (\d), cpu ([^,]+),', m)]
    near = re.match(r'page: next match (\S+) at (\d+) ms, rating [\d.]+, cpu ([^;]+);', pages[0])
    seen_cpu.append((names[near[1]], round(int(near[2]) * 60 / 1000), near[3]))
    require(f'the sheet and the next match say the CPU measured ({seen_cpu})', all(asks.get((i, f)) == c for i, f, c in seen_cpu))
    require('no screen between the menu and the match', not lines(text, '[e2e] scene MapScene') and 'page Rollcall' not in text)
    ends = [m for m in (re.match(r'(won|lost) against \S+: rating (\S+) to (\S+), (\d) won of 1, streak (\d), placement 1 of 10$', s) for s in said) if m]
    require(f'the level changed once ({said})', len(ends) == 1 and (float(ends[0].group(3)) > float(ends[0].group(2))) == (ends[0].group(1) == 'won'))
    return text, starts, ends[0]


def bot_league(args, work):
    text, starts, end = league(args, work, 'quit')
    require('one match, against the bot of the page', len(starts) == 1 and any(m.startswith(f'page: next match {starts[0].group(2).lower()} at {starts[0].group(3)} ms') for m in mod_messages(text, 'TF.HyperfoldBotLeague')))
    require('BOT LEAGUE is between VERSUS and CO-OP, both ways', bool(lines(text, '[e2e] league: between FightButton and CoOpButton, back by BotLeagueButton and BotLeagueButton')))
    require('BOT LEAGUE is confirmed with the flashes of the other modes', bool(lines(text, "[e2e] league: confirmed, as the game's modes, by BotLeagueButton")))
    require('back in the main menu, on BOT LEAGUE', bool(lines(text, '[e2e] league: back, selected BotLeagueButton, bots left 0')))
    saved = json.loads((work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json').read_text())
    require(f'the level is saved ({saved})', saved['Matches'] == 1 and f"{saved['Rating'] / 100:.1f}" == end.group(3))


def league_touch(args, work):
    """The touch pad has a rating of its own (user, 1/1): somebody placed on the keyboard starts again there, and a match on it leaves the other rating alone."""
    keys = {'Rating': 643.0, 'Deviation': 210.0, 'Volatility': 0.06, 'Matches': 12, 'Wins': 7, 'Streak': 2, 'BestStreak': 4, 'BestRating': 700.0, 'Against': {ORACLE: [1, 2]}, 'Scale': 2, 'Split': True}
    text, starts, end = league(args, work, 'quit', keys, {'E2E_DEVICES': 'TOUCH GAMEPAD'})
    now = json.loads((work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json').read_text())
    require(f'the keyboard keeps its rating and matches ({now})', all(now[k] == keys[k] for k in ('Rating', 'Matches', 'Wins', 'Streak', 'BestRating')))
    require('the match counts on the touch pad', now['Touch']['Matches'] == 1 and f"{now['Touch']['Skill']['Rating'] / 100:.1f}" == end.group(3))


def bot_league_next(args, work):
    text, starts, end = league(args, work, 'next')
    sheets = [m for m in mod_messages(text, 'TF.HyperfoldBotLeague') if m.startswith('bot sheet: ')]
    sheet, chosen = sheets[-2:]
    # The two ladders (user, 1/1: « it should be top100 »): past the ten rows seen at once; of 120 people, a hundred.
    pages = [m for m in mod_messages(text, 'TF.HyperfoldBotLeague') if m.startswith('page: ')]
    best = [b.rsplit(' ', 1)[0] for b in re.search(r'; top bots (.+?); top humans 100;', pages[0])[1].split(', ')]
    require('the eleventh bot of the ladder is reached with the pad', len(best) > 10 and f'page: on top bots {best[10]}' in pages)
    require('the hundredth person too, and none after', 'page: on top humans 100' in pages and 'page: on top humans 101' not in pages)
    require(f'CONFIRM on a sheet fights its bot ({sheet})', sheet.startswith(f'bot sheet: {starts[0].group(2).lower()} by ') and bool(re.fullmatch(rf'bot sheet: on version \S+ installed, reaction {round(int(starts[0].group(3)) * 60 / 1000)}, cpu \d[\d.]*[mg]/s, rating {re.escape(starts[0].group(4))}', chosen)))
    require(f'the version chosen on it, not the one offered first ({chosen})', not sheet.endswith(chosen.removeprefix('bot sheet: ')))
    # The next bot is named before it is chosen (critique 1/1).
    menu = re.search(r'end menu: NEXT: (\S+) ([\d.]+), QUIT', text)
    require(f'the end of the match names the next bot ({menu and menu.group(0)})', bool(menu) and len(starts) == 2 and (menu.group(1), menu.group(2)) == (starts[1].group(2), starts[1].group(4)) and menu.group(1) != starts[0].group(2))
    require('the next bot starts another match at once, at the new level', len(starts) == 2 and starts[1].group(1) == end.group(3) and bool(lines(text, '[e2e] league: next match')))


def league_left(args, work):
    """Leaving a match after a round is a defeat, said before (critique 1/1)."""
    text, starts, end = league(args, work, 'leave')
    require('the pause menu says it', bool(lines(text, '[e2e] pause menu: RESUME, SETTINGS, QUIT: A LOSS')))
    require('the match left is lost', end.group(1) == 'lost')
    saved = json.loads((work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json').read_text())
    require(f'it is saved ({saved})', saved['Matches'] == 1 and saved['Wins'] == 0 and saved['Streak'] == 0)
    require('back in the main menu, on BOT LEAGUE', bool(lines(text, '[e2e] league: back, selected BotLeagueButton, bots left 0')))


def league_closed(args, work):
    """The game closed on the first screen of the end: the match counts all the same."""
    text, starts, end = league(args, work, 'close')
    require('closed before anything was pressed there', bool(lines(text, '[e2e] league: closed on the end screen')) and not lines(text, '[e2e] end menu'))
    saved = json.loads((work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json').read_text())
    require(f'it is saved ({saved})', saved['Matches'] == 1 and f"{saved['Rating'] / 100:.1f}" == end.group(3))


def league_as_given(args, work):
    """A bot that changes by itself is met as its file gives it, the one that was rated, and learns nothing there."""
    install(LEAGUE, work / 'game/Mods')
    settings(work, {'Kind': None})
    saved = work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json'
    saved.parent.mkdir(parents=True, exist_ok=True)
    # Worth nearly nothing: PROTEAN alone is of this level.
    saved.write_text(json.dumps({'Rating': 5.0, 'Deviation': 210.0, 'Volatility': 0.06, 'Matches': 12, 'Wins': 0, 'Scale': 2}))
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 900, {'E2E_LEAGUE': 'leave'})
    in_menu(text)
    require('PROTEAN is met', any(re.match(r'player 1, .* against PROTEAN ', m) for m in mod_messages(text, 'TF.HyperfoldBotLeague')))
    require('as its file gives it', bool(lines(text, f'{PROTEAN} plays as its file gives it')))
    with zipfile.ZipFile(work / 'game/Bots/.live' / PROTEAN / 'current.tfbot') as z:
        line = json.loads(z.read('bot.json'))['lineage']
    require(f'it learned nothing ({line})', line['generation'] == line['games'] == 0)


def league_drawn_large(args, work):
    """ECHO's page shows the drawings its file brings for it (user, 1/1), the second one once chosen, then the match starts."""
    install(LEAGUE, work / 'game/Mods')
    settings(work, {'Kind': None})
    best = {}
    for r in json.loads((REPO / 'bot-league/ranks.json').read_text()):
        if r['reactionMs'] >= 50 and 'version' not in r:
            best[r['id']] = max(r['rating'], best.get(r['id'], 0))
    down = sorted(best, key=lambda i: -best[i]).index('lili.echo')
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 300, {'E2E_LEAGUE': 'sheet', 'E2E_DOWN': str(down), **({'E2E_SHOTS': str(args.shots)} if args.shots else {})}, end='player 1, rating')
    in_menu(text)
    require('no failure from player 1', not lines(text, '[e2e] FAIL'))
    said = [m for m in mod_messages(text, 'TF.HyperfoldBotLeague') if m.startswith(('bot sheet: ', 'player 1, '))]
    require(f'the page of ECHO is drawn large, then ECHO is chosen and met ({said})', len(said) == 4 and said[0] == 'bot sheet: echo drawn large' and said[1].startswith('bot sheet: echo by ')
            and said[2] == 'bot sheet: echo chosen' and bool(re.match(r'player 1, rating \S+, against ECHO ', said[3])))


def league_comes_back(args, work):
    """A player who quit the game finds its progress again: the save of an earlier version, read as it was written."""
    install(LEAGUE, work / 'game/Mods')
    settings(work, {'Kind': None})
    saved = work / 'launcher/Saves/TF.HyperfoldBotLeague/TF.HyperfoldBotLeague.saveData.json'
    saved.parent.mkdir(parents=True, exist_ok=True)
    saved.write_text(json.dumps({'Rating': 643.0, 'Deviation': 210.0, 'Volatility': 0.06, 'Matches': 12, 'Wins': 7, 'Streak': 2, 'ProbeRating': 700.0, 'ProbeDeviation': 220.0,
                                 'ProbeVolatility': 0.06, 'BestStreak': 4, 'Against': {ORACLE: [1, 2]}, 'Scale': 2}))
    text = run_game(args, work / 'game', work / 'launcher', work / 'game.log', 300, {'E2E_LEAGUE': 'quit', 'E2E_DEVICES': 'KEYBOARD,TOUCH GAMEPAD,XINPUT', **({'E2E_SHOTS': str(args.shots)} if args.shots else {})}, end='[e2e] league: Challenge, Back')
    in_menu(text)
    page = [m for m in mod_messages(text, 'TF.HyperfoldBotLeague') if m.startswith('page: ')]
    require(f'the page shows the rating, the streaks and the matches saved ({page})', bool(page) and '; rating 6.4  best 6.4; human rank -; win streak 2  best 4; won 7 of 12; top bots ' in page[0])
    # The device used last is shown (user, 1/1): this player takes another at each press. A save from before the touch pad had its own rating shows the same on each.
    shown = [re.match(r'you on (\S+): (.*)', m).groups() for m in mod_messages(text, 'TF.HyperfoldBotLeague') if m.startswith('you on ')]
    require(f'the device used last: touch pad, keyboard, controller ({shown})', {d for d, _ in shown} == {'touch', 'keyboard', 'controller'} and all(a[0] != b[0] for a, b in zip(shown, shown[1:])) and len({w for _, w in shown}) == 1)
    near = re.match(r'page: next match \S+ at \d+ ms, rating ([\d.]+), cpu', page[0])
    require(f'the next bot is of its level, not of a new player ({near and near.group(1)})', near is not None and abs(float(near.group(1)) - 6.4) < 3)


SCENARIOS = {f.__name__.replace('_', '-'): f for f in (standalone_load, loader_alone, oracle_plays, player_file, refused_file, removed_file, carried_bot, own_look, shipped_looks, alike_bots, default_alt, same_bot, bots_only, quest_look, wrong_look, look_off, options, removed_bot, slow_device, bot_updates, former_bot, options_rated, bot_learns, learns_in_teams, server_yes, server_no, trained_bot, former_options, style_rules, bot_league, bot_league_next, league_left, league_closed, league_as_given, league_drawn_large, league_comes_back, league_touch)}


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--game', type=Path, required=True)
    p.add_argument('--launcher', required=True)
    p.add_argument('--dotnet', required=True)
    p.add_argument('--xvfb', required=True)
    p.add_argument('--only', choices=sorted(SCENARIOS))
    p.add_argument('--trained', type=Path, help='trained-bot: the data folder where training/improve.py published (copied, never written)')
    p.add_argument('--trained-bot', default=ORACLE, help='trained-bot: the id of the bot published there (default: %(default)s)')
    p.add_argument('--trained-key', type=Path, help='trained-bot: a file with the public key of its publications')
    p.add_argument('--shots', type=Path, help='slow-device, own-look: a folder for pictures of the screen')
    p.add_argument('--look', type=Path, help='own-look: a .tfbot with its pictures, instead of those the test draws')
    p.add_argument('--keep', action='store_true', help='keep the work folders (logs) after the run')
    args = p.parse_args()
    game = args.game.resolve()
    if game.is_relative_to(REPO):
        p.error('the game folder must be outside the repository: game files are never stored in it')
    for need in (RELEASE / 'TF.BotLoader.dll', PLAYER1 / 'TfBotsE2E.Player1.dll'):
        if not need.is_file():
            p.error(f'build first: {need.relative_to(REPO)} is missing')
    failures = 0
    for name, scenario in SCENARIOS.items():
        if name != args.only and (args.only or name == 'trained-bot' and not args.trained or 'league' in name and not LEAGUE.is_dir()):
            continue
        work = Path(tempfile.mkdtemp(prefix=f'tfbots-e2e-{name}-'))
        try:
            (work / 'game').mkdir()
            copy_game(game, work / 'game')
            # The launcher's folder, without its saves: FortRise writes Saves/ next to it.
            shutil.copytree(Path(args.launcher).resolve().parent, work / 'launcher', ignore=shutil.ignore_patterns('Saves', 'Mods'))
            started = time.time()
            scenario(args, work)
            print(f'PASS {name} ({time.time() - started:.0f} s)', flush=True)
        except Failed as e:
            failures += 1
            print(f'FAIL {name}: {e} (log: {work})', flush=True)
            args.keep = True
        except RuntimeError as e:
            # An environment problem (no display, no game) is not a test result.
            failures += 1
            print(f'ERROR {name}: {e} (log: {work})', flush=True)
            args.keep = True
        finally:
            if not args.keep:
                shutil.rmtree(work, ignore_errors=True)
    sys.exit(1 if failures else 0)


if __name__ == '__main__':
    main()
