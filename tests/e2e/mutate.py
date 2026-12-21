#!/usr/bin/env python3
"""Checks that the end-to-end scenarios catch real faults: each mutant changes one line of TF.Bots,
is rebuilt in a scratch copy of the repository, and must make its target scenario FAIL (not error).

Usage: mutate.py --dotnet DIR --refs DIR <run.py arguments without --only>
The repository is never modified; the mutants are never kept."""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]

# (file, original, replacement, scenario that must fail, label)
MUTANTS = [
    ('mod/TfBotsMod.cs', '        var weights = learners.TryGetValue',
     '        if (plays.Id == "lili.oracle") return;\n        var weights = learners.TryGetValue', 'standalone-load', 'ORACLE never registered'),
    ('mod/Core/BotInput.cs', '            TFGame.PlayerInputs[1] = new BotInput(id);\n            return;',
     '            return;', 'oracle-plays', 'the selected bot is never seated'),
    ('mod/Core/BotInput.cs', '        if (BotHost.Held()) return false;', '        return false;', 'oracle-plays', 'the bot never joins the match'),
    # Same version in the player's folder and the mod: the player's file comes first and must win.
    ('mod/BotFiles.cs', '                if (c <= 0) continue;', '                if (c < 0) continue;', 'player-file', "the player's copy loses to the shipped one"),
    ('mod/BotFiles.cs', '                warn("refused {file}: {why}", path, e.Message);\n', '', 'refused-file', 'a refused file is not reported'),
    ('mod/TfBotsMod.cs', '            try { BotRegistry.Unregister(id); } catch (ArgumentException) { }\n            registered.Remove(id); live.Remove(id); learners.Remove(id);',
     '            continue;', 'removed-file', 'a removed file keeps its bot'),
]


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dotnet', required=True)
    p.add_argument('--refs', required=True, help='TowerFallRefs for building the mod')
    p.add_argument('--player-dir', help='prebuilt tests/e2e/Player1 output to reuse')
    args, run_args = p.parse_known_args()
    survivors = []
    for path, before, after, scenario, label in MUTANTS:
        with tempfile.TemporaryDirectory(prefix='tfbots-mutant-') as tmp:
            copy = Path(tmp) / 'repo'
            shutil.copytree(REPO, copy, ignore=shutil.ignore_patterns('.git', 'bin', 'obj', '.pi'))
            target = copy / path
            code = target.read_text()
            if code.count(before) != 1:
                print(f'MISSING {label}: pattern not found once', flush=True); survivors.append(label); continue
            code = code.replace(before, after)
            target.write_text(code)
            (copy / 'Directory.Build.props').write_text('<Project />')
            env = dict(os.environ, DOTNET_SYSTEM_GLOBALIZATION_INVARIANT='1', TowerFallRefs=args.refs)
            for project in ('mod', 'tests/e2e/Player1'):
                built = subprocess.run([f'{args.dotnet}/dotnet', 'build', project, '-c', 'Release', '-m:1', '-v', 'q'],
                                       cwd=copy, env=env, capture_output=True, text=True)
                if built.returncode != 0:
                    print(f'BUILD-FAIL {label}: {built.stdout[-300:]}', flush=True); survivors.append(label); break
            else:
                result = subprocess.run([sys.executable, str(copy / 'tests/e2e/run.py'), '--only', scenario, '--dotnet', args.dotnet, *run_args],
                                        capture_output=True, text=True)
                line = (result.stdout.strip().splitlines() or [''])[-1]
                if line.startswith(f'FAIL {scenario}:'):
                    print(f'KILLED {label} | {line[:150]}', flush=True)
                elif line.startswith(f'PASS {scenario}'):
                    print(f'SURVIVED {label} | {line[:150]}', flush=True); survivors.append(label)
                else:
                    # An error, a crash or no output is never counted as a detected fault.
                    print(f'ERROR {label} | {(line or result.stderr.strip()[-300:])[:300]}', flush=True); survivors.append(label)
    print('survivors:', survivors)
    sys.exit(1 if survivors else 0)


if __name__ == '__main__':
    main()
