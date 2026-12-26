#!/usr/bin/env python3
"""Breaks the tfbot/2 records one line at a time, in a scratch copy: TfBot.Tests must fail each time, by the check named here (a build error
or a crash does not count). Usage: mutate.py [command that runs dotnet, default: dotnet]"""
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DOTNET = sys.argv[1:] or ['dotnet']
R = 'src/TfBot/BrainRecords.cs'
C = 'src/TfBot/TfBotCharacter.cs'
# file, line, replacement, the check that must fail (part of its text)
MUTANTS = [
    (R, 'w.I(seat); w.I(players);', 'w.I(players); w.I(seat + 1 - 1);', 'the match record'),
    (R, 'float.IsFinite(v) ? v : 0f', 'v', 'not finite is written as 0'),
    (R, 'archers = Most(archers, MaxArchers);', 'archers = Most(archers, MaxArchers - 1);', 'cut at the limits'),
    (R, 'a.Arrows[k] : (byte)None', 'a.Arrows[a.Arrows.Count - 1 - k] : (byte)None', 'the next arrow first'),
    (R, ': (byte)None);', ': (byte)0);', 'the next arrow first'),
    (R, 'w.I(a.Stuck ? 1 : 0); w.I(a.BlastIn);', 'w.I(a.BlastIn); w.I(a.Stuck ? 1 : 0);', 'v2: an arrow'),
    (R, 'if (at > memory.Length || memory.Length - at < PlanHeader)', 'if (at > memory.Length)', 'no exception'),
    (R, 'if (version != PlanVersion)', 'if (false)', 'another version'),
    (R, 'if (first < 0)', 'if (false)', 'a frame before 0'),
    (R, 'count is < 1 or > MaxInputs', 'count is < 1', 'too many'),
    (R, 'if (b.Length < PlanHeader + count * InputBytes)', 'if (false)', 'no exception'),
    (R, 'x is < -1 or > 1 || ', '', 'a move of 2'),
    (R, 'i[2] > 31 || again', 'i[2] > 31', 'JUMP again, not held'),
    (R, 'aim > 255 && aim != FacingAim', 'false', 'an aim past the turn'),
    (R, 'i[3] != 0 || i[6] != 0 || i[7] != 0', 'i[3] != 0', 'a reserved byte'),
    (R, 'if (next is { } n && frame >= n.First)', 'if (next is { } n)', 'goes on until the new'),
    (R, 'return last = p.Inputs[frame - p.First];', 'return last = p.Inputs[held];', 'taken at the frame it is for'),
    (R, '{ held = 0; return last', '{ return last', 'held anew'),
    (R, 'if (held++ < holdMax)', 'if (held++ <= holdMax)', 'a plan that runs out'),
    (R, ' & ~(BrainButtons.JumpAgain | BrainButtons.DodgeAgain)', '', 'without a new press'),
    (R, 'now = next = null; ', '', 'a new round keeps nothing'),
    (R, 'if (frame <= played) throw', 'if (false) throw', 'a frame is played once'),
    (C, 'catch (Exception x) when (x is TfBotException or InvalidOperationException)', 'catch (Exception x) when (x is InvalidOperationException)', 'costs the look, not the seat'),
    (C, 'b.Length > MaxPictureBytes', 'b.Length >= MaxPictureBytes', 'at both limits'),
    (C, 'if (b.Length > MaxPictureBytes)', 'if (false)', 'one byte over'),
    (C, 'b.Length < 33 || ', '', 'cut in its header'),
    (C, 'width is 0 or > MaxPictureSide', 'width is 0', '1,025 px wide'),
    (C, 'height is 0 or > MaxPictureSide', 'height is 0', '4 billion px high'),
    ('mod/BotFiles.cs', 'if (f.CharacterWhy != null) warn', 'if (false) warn', 'told in the log'),
    (C, 'if (pictures.Count == 0)', 'if (false)', 'empty pictures'),
]


def main():
    survivors = 0
    with tempfile.TemporaryDirectory(prefix='tfbot-mutants-') as tmp:
        copy = Path(tmp) / 'repo'
        for part in ('src', 'mod', 'docs', 'tests/TfBot.Tests'):
            shutil.copytree(REPO / part, copy / part, ignore=shutil.ignore_patterns('bin', 'obj'))
        for name, before, after, check in [(R, '', '', None)] + MUTANTS:
            target = copy / name
            code = target.read_text()
            if before and code.count(before) != 1:
                print(f'MISSING {name}: {before} ({code.count(before)} times)', flush=True)
                survivors += 1
                continue
            target.write_text(code.replace(before, after) if before else code)
            run = subprocess.run([*DOTNET, 'run', '--project', str(copy / 'tests/TfBot.Tests'), '-c', 'Release'], capture_output=True, text=True)
            target.write_text(code)
            fails = [l for l in run.stdout.splitlines() if l.startswith('FAIL ')]
            if check is None:
                print(f'unchanged: exit {run.returncode}', flush=True)
                if run.returncode:
                    raise SystemExit(run.stdout[-1500:] + run.stderr[-500:])
                continue
            caught = 'checks passed' in run.stdout and any(check in l for l in fails)
            survivors += not caught
            why = '' if caught else ' | ' + (fails[0] if fails else (run.stdout + run.stderr)[-250:].replace('\n', ' '))
            print(f'{"caught" if caught else "SURVIVED"} {name}: {after or "(removed) " + before[:60]}  [{len(fails)} failed]{why}', flush=True)
    print(f'{len(MUTANTS) - survivors}/{len(MUTANTS)} caught')
    raise SystemExit(1 if survivors else 0)


if __name__ == '__main__':
    main()
