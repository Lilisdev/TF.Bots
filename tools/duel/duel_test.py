#!/usr/bin/env python3
"""duel.py's parts, with a game that is only pretended: kept, gone on with, never mixed."""
import contextlib
import io
import json
import sys
import tempfile
import zipfile
from pathlib import Path

sys.dont_write_bytecode = True
import duel  # noqa: E402

failures, played, clock, fails = 0, [], [1e9], []   # a zip knows no date before 1980


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


real_play = duel.play


def play(args, first, pairs, number):
    played.append(first)
    clock[0] += 60
    if fails:
        return fails.pop()
    return ([[str(p), str(s), 'a' if s else 'b', '100', 'x', '0'] for p in range(first, first + pairs) for s in (0, 1)], [[str(first), '0', 'a', 'Arrow', 'b', '9']])


def go(*more):
    """The parts played by this run, its exit code, what it said."""
    played.clear()
    said = io.StringIO()
    sys.argv = ['duel.py', '--a', str(t / 'a'), '--b', str(t / 'b'), '--game', 'g', '--launcher', 'l', '--dotnet', 'd', '--xvfb', 'x', *more]
    with contextlib.redirect_stdout(said):
        try:
            duel.main()
            code = 0
        except SystemExit as e:
            code = e.code
    return list(played), code, said.getvalue()


with tempfile.TemporaryDirectory() as tmp:
    t = Path(tmp)
    for name in ('a', 'b', 'TF.BotLoader.dll', 'TfBotsDuel.dll'):
        (t / name).write_text(name)
    duel.play, duel.DUEL, duel.run.RELEASE = play, t, t
    duel.time.time, duel.time.sleep = (lambda: clock[0]), (lambda s: None)
    base = ['--pairs', '45', '--part', '10', '--keep', str(t / 'k'), '--out', str(t / 'o.json')]
    first = go(*base, '--minutes', '1.5')
    check(first[0] == [0, 10] and first[1] == 4 and 'score' not in first[2] and not (t / 'o.json').exists(), f'out of time: it stops between two parts and tells no score ({first[0]}, {first[1]})')
    second = go(*base, '--minutes', '1.5')
    check(second[0] == [20, 30] and second[1] == 4, f'the same command goes on from there ({second[0]})')
    last = go(*base, '--minutes', '1.5')
    d = json.loads((t / 'o.json').read_text())
    check(last[0] == [40] and last[1] == 1 and d['pairs'] == 45 and len(d['rounds']) == 90 and len(d['deaths']) == 5, f'the last part ends it, every round there once ({last[0]}, {len(d["rounds"])} rounds)')
    check([int(r[0]) for r in d['rounds']] == [p for p in range(45) for _ in (0, 1)], 'the rounds are in order')
    check(go(*base)[0] == [], 'nothing is played twice')
    for what, change in (('weights', ['--params-a', 'Kill=1']), ('draws', ['--seed', '2']), ('trial', ['--preview', 'x'])):
        got = go(*base, *change)
        check(not got[0] and 'another duel' in str(got[1]), f'parts of other {what} are refused')
    (t / 'TF.BotLoader.dll').write_text('another build')
    check('another duel' in str(go(*base)[1]), 'parts of another build are refused')
    fails.append(None)
    lost = go('--pairs', '10', '--keep', str(t / 'k2'))
    check(lost[0] == [0, 0] and lost[1] == 1, 'a part lost to the machine is played again')
    check(go('--pairs', '10', '--minutes', '5')[1] == 2, '--minutes without --keep is refused')

# --learn, with the real play() around a pretended game that adds a line to what A knows.
with tempfile.TemporaryDirectory() as tmp:
    t = Path(tmp)
    (t / 'launcher').mkdir()
    for name in ('b.txt', 'TF.BotLoader.dll', 'TfBotsDuel.dll', 'meta.json', 'launcher/l.dll'):
        (t / name).write_text(name)
    for name in ('a', 'b'):
        with zipfile.ZipFile(t / name, 'w') as z:
            z.writestr('bot.json', json.dumps({'id': 'x.y', 'brain': {'params': {'Kill': 1}}, 'learning': {'mode': 'online'}, 'lineage': {'games': 9}}))
    duel.play, duel.DUEL, duel.run.RELEASE = real_play, t, t
    duel.run.copy_game = lambda a, b: (b / 'Mods').mkdir()
    ends, knew, placed = [], [], []

    def run_game(args, game, launcher, log, seconds, env, end, **_):
        first, pairs = (int(x) for x in env['TFBOTS_DUEL'].split(',')[2:4])
        for bot in ('a', 'b'):
            with zipfile.ZipFile(game / f'Bots/{bot}.tfbot') as z:
                placed.append((bot, 'learning' in json.loads(z.read('bot.json'))))
        now = game / 'Bots/.live/duel.a/current.tfbot'
        games = 0
        if now.is_file():
            with zipfile.ZipFile(now) as z:
                games = json.loads(z.read('bot.json'))['lineage']['games']
        knew.append((first, games))
        if 'mute' not in ends and ends != ['mute after']:
            now.parent.mkdir(parents=True, exist_ok=True)
            with zipfile.ZipFile(now, 'w') as z:
                z.writestr('bot.json', json.dumps({'lineage': {'games': games + 2 * pairs}, 'brain': {'params': {'Kill': 7}}}))
        if ends and ends[-1] == 'killed':
            ends.pop()
            return '[harness] the game was killed by signal 9'
        return ''.join(f'[duel] round {p} {s} a 100 x 0\n' for p in range(first, first + pairs) for s in (0, 1)) + '[duel] done'
    duel.run.run_game = run_game
    learn = ['--pairs', '25', '--part', '10', '--learn', '--keep', str(t / 'k')]
    one = go(*learn)
    check(knew == [(0, 0), (10, 20), (20, 40)] and 'learned from 50 rounds: Kill 7' in one[2], f'each part goes on from what the one before learned ({knew})')
    check(set(placed) == {('a', True), ('b', False)}, 'only A learns')
    knew.clear()
    ends.append('killed')
    go(*learn[:-1], str(t / 'k2'))
    check(knew == [(0, 0), (0, 0), (10, 20), (20, 40)], f'a part lost to the machine teaches nothing ({knew})')
    ends.append('mute')
    check('learned nothing' in str(go(*learn[:-1], str(t / 'k3'))[1]), 'a bot that does not learn is an error')
    ends[:] = ['mute after', 'killed']
    check('learned nothing' in str(go(*learn[:-1], str(t / 'k4'))[1]), 'what a killed game wrote does not pass for what the next one learned')
    ends.clear()
    knew.clear()
    go('--pairs', '10')
    check(knew == [(0, 0)] and placed[-2:] == [('a', False), ('b', False)], 'without --learn nobody learns')
    check(go('--pairs', '10', '--learn')[1] == 2 and go(*learn, '--jobs', '2')[1] == 2, '--learn without --keep, or with two jobs, is refused')
print(f'{failures} failed')
sys.exit(1 if failures else 0)
