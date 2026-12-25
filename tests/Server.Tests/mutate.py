#!/usr/bin/env python3
"""Breaks the match format or the server one line at a time, in a scratch copy: Server.Tests must fail each time, by the check named
here (a build error or a crash does not count). Usage: mutate.py [command that runs dotnet, default: dotnet]"""
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DOTNET = sys.argv[1:] or ['dotnet']
F, M, P = 'src/TfMatch/TfMatch.cs', 'server/Matches.cs', 'server/Program.cs'
# file, line, replacement, the check that must fail (part of its text)
MUTANTS = [
    (F, 'if (n > b.Length - at) throw new TfMatchException("cut short");', '', 'cut anywhere'),
    (F, 'if (to.Length + n > MaxOpened) throw', 'if (false) throw', 'a bomb'),
    (F, 'if (!r.AtEnd) throw', 'if (false) throw', 'a byte after the end'),
    (F, 'Must(Enum.IsDefined(m.Mode), "mode");', '', 'an unknown mode'),
    (F, 'if (c is <= 32 or > 126) throw', 'if (false) throw', 'a control character'),
    (F, 's.Index > m.Seats[i - 1].Index', 'true', 'seats out of order'),
    (F, ': s.Team == 255', ': true', 'a team outside a team match'),
    (F, 'm.Scores.Length == 4 && Plays(m, m.Winner)', 'm.Scores.Length == 4', 'a winner who does not play'),
    (F, 'Plays(m, i) ? m.Scores[i] <= m.Scores[m.Winner] : m.Scores[i] == 0', 'Plays(m, i) || m.Scores[i] == 0', 'a winner with a lower score'),
    (F, 'Must(m.Rounds.Any(r => r.Winner == m.Winner), "a winner without a round won");', '', 'who won no round'),
    (F, 'Must(m.Seats.Any(s => s.Kind != SeatKind.Human), "no bot in the match");', '', 'without a bot'),
    (F, 'Must(s.BotId == "" && s.BotVersion == "" && s.BotIdentity == "", "a name on a seat that is not a published bot");', '', 'can carry no name'),
    (M, 'hashes.Contains(hash) || ids.Contains(id)', 'hashes.Contains(hash)', 'under the same id'),
    (M, 'hashes.Add(n[0]); ids.Add(n[1]); used +=', 'used +=', 'known after a restart'),
    (M, 'if (used + bytes.Length > quota)', 'if (false)', 'over its quota'),
    (M, 'm.Day > today.AddDays(1) || ', '', 'a day to come'),
    (M, '|| day >= oldest)', '|| day >= oldest.AddDays(-9))', 'then deleted'),
    (M, 'total >= all || ', '', 'everyone together'),
    (M, 'b.Length == 16 ? b[..8] : b', 'b', 'a /64 is one address'),
    (P, 'k.Listen(IPAddress.Loopback, o.Port);', 'k.Listen(IPAddress.Any, o.Port);', 'this machine only'),
    (P, 'if (!limits.Allow(http.Connection.RemoteIpAddress))', 'if (false)', 'past the limit'),
]


def main():
    survivors = 0
    with tempfile.TemporaryDirectory(prefix='server-mutants-') as tmp:
        copy = Path(tmp) / 'repo'
        for part in ('src', 'server', 'tests/Server.Tests'):
            shutil.copytree(REPO / part, copy / part, ignore=shutil.ignore_patterns('bin', 'obj'))
        for name, before, after, check in [(F, '', '', None)] + MUTANTS:
            target = copy / name
            code = target.read_text()
            if before and code.count(before) != 1:
                print(f'MISSING {name}: {before} ({code.count(before)} times)', flush=True); survivors += 1; continue
            target.write_text(code.replace(before, after) if before else code)
            run = subprocess.run([*DOTNET, 'run', '--project', str(copy / 'tests/Server.Tests'), '-c', 'Release'], capture_output=True, text=True)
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
