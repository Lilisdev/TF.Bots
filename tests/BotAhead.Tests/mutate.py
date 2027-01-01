#!/usr/bin/env python3
"""Breaks the planning in advance one line at a time, in a scratch copy: BotAhead.Tests must fail each time, by the check named here
(a build error or a crash does not count). Usage: mutate.py [command that runs dotnet, default: dotnet]"""
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DOTNET = sys.argv[1:] or ['dotnet']
A = 'BotBrain.Ahead.cs'
# file, line, replacement, the check that must fail (part of its text)
MUTANTS = [
    (A, 'internal int Lead = -1;', 'internal int Lead = 2;', 'off by default'),
    (A, 'if (!awaited || Busy) return;', 'if (!awaited) return;', 'never waits'),
    (A, 'if (Busy) return false;', '', 'never waits'),
    (A, 'if (Busy) return false;', 'if (Busy) work!.Wait();', '40 frames played while a plan is stuck'),
    (A, 'first[k] = Taken(inFlight - 1 - k);', 'first[k] = Taken(k);', 'ping 5: the archer is where the plan supposed'),
    (A, 'first.Slice(0, inFlight + promisedCount)', 'first.Slice(0, inFlight)', 'the archer is where the plan supposed'),
    (A, 'var last = Taken(inFlight);', 'var last = Taken(0);', 'as the brain that is waited for'),
    (A, 'FramesHeld++; if (awaited) overdue++;', 'if (awaited) overdue++;', 'frames held'),
    (A, 'if (overdue > 0) PlansLate++;', '', '1 late'),
    (A, 'awaited = true; overdue = 0;', 'awaited = true; overdue = 1;', 'just in time is not late'),
    (A, 'return spent ? default : b;', 'return b;', 'then no button'),
    (A, 'Pick(seed, seat);', 'Pick(seed, seat); if (Clock == 0 && overdue > 0) Clock = 1;', 'starts at its press'),
    ('BotBrain.cs', 'sinceReplan = int.MaxValue / 2; Forget();', 'sinceReplan = int.MaxValue / 2;', 'a voided plan is never played'),
    ('BotBrain.cs', 'return 1;\n    }', 'return 2;\n    }', 'a plan every frame by default'),
    ('BotBrain.cs', 'new[] { ":" + kindId, "" }', 'new[] { "" }', "one kind's alone"),
    ('BotBrain.cs', 'new[] { ":" + kindId, "" }', 'new[] { "", ":" + kindId }', "own word wins"),
    ('BotBrain.cs', 'new[] { 2, 4 }', 'new[] { 2 }', "are every bot's"),
    ('BotBrain.cs', 'sinceReplan >= ReplanEvery ||', 'sinceReplan >= 1 ||', 'a plan every 4'),
    ('BotWork.cs', 'if (!threads) { what(); return; }', 'if (threads) { what(); return; }', '40 frames played while a plan is stuck'),
    ('BotWork.cs', 'catch (Exception e) { failed = e; }', 'catch (Exception) { }', "a plan's failure is told"),
]


def main():
    survivors = 0
    with tempfile.TemporaryDirectory(prefix='botahead-mutants-') as tmp:
        copy = Path(tmp) / 'repo'
        for part in ('src/TfBotEngine', 'tests/BotAhead.Tests'):
            shutil.copytree(REPO / part, copy / part, ignore=shutil.ignore_patterns('bin', 'obj'))
        for name, before, after, check in [(A, '', '', None)] + MUTANTS:
            target = copy / 'src/TfBotEngine' / name
            code = target.read_text()
            if before and code.count(before) != 1:
                print(f'MISSING {name}: {before} ({code.count(before)} times)', flush=True); survivors += 1; continue
            target.write_text(code.replace(before, after) if before else code)
            try:
                run = subprocess.run([*DOTNET, 'run', '--project', str(copy / 'tests/BotAhead.Tests'), '-c', 'Release'], capture_output=True, text=True, timeout=1500)
            except subprocess.TimeoutExpired:
                print(f'SURVIVED {name}: {after.strip() or "(removed) " + before} [no answer]', flush=True); survivors += 1; continue
            finally:
                target.write_text(code)
            fails = [l for l in run.stdout.splitlines() if l.startswith('FAIL ')]
            if check is None:
                print(f'unchanged: exit {run.returncode}', flush=True)
                if run.returncode:
                    raise SystemExit(run.stdout[-2500:] + run.stderr[-500:])
                continue
            caught = 'checks passed' in run.stdout and any(check in l for l in fails)
            survivors += not caught
            why = '' if caught else ' | ' + (fails[0] if fails else (run.stdout + run.stderr)[-300:].replace('\n', ' '))
            print(f'{"caught" if caught else "SURVIVED"} {name}: {after.strip() or "(removed) " + before}  [{len(fails)} failed]{why}', flush=True)
    print(f'{len(MUTANTS) - survivors}/{len(MUTANTS)} caught')
    raise SystemExit(1 if survivors else 0)


if __name__ == '__main__':
    main()
