#!/usr/bin/env python3
"""Breaks the WebAssembly host one line at a time, in a scratch copy: TfBotWasm.Tests must fail each time, by the check named here (a build error
or a crash does not count). Usage: mutate.py [command that runs dotnet, default: dotnet]"""
import os
import shutil
import signal
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DOTNET = sys.argv[1:] or ['dotnet']
R = 'src/TfBotWasm/WasmBrain.cs'
N = 'tests/TfBotWasm.Tests/NovaInWasm.cs'
# file, line, replacement, the check that must fail (part of its text)
MUTANTS = [
    (R, 'if (wasm.Length < 8 || !wasm.AsSpan(0, 4).SequenceEqual("\\0asm"u8))', 'if (false)', 'text instead of a module'),
    (R, 'wasm.Length < 8 || ', '', 'three bytes'),
    (R, "if (i.ModuleName != \"tfbot\") throw", 'if (false) throw', 'wants the disk'),
    (R, 'WithWasmThreads(false)', 'WithWasmThreads(true)', 'a shared memory'),
    (R, 'if (answer != 0) throw', 'if (false) throw', 'tfbot_init says no'),
    (R, 'if (!Inside(buffer, view.Length))', 'if (false)', "the view's place outside"),
    (R, 'if (!Put(cfg, match))', 'Put(cfg, match); if (false)', "the match's place outside"),
    (R, 'store.SetLimits((long)this.limits.MemoryMiB << 20,', 'store.SetLimits(null,', 'more memory'),
    (R, 'Fuel(this.limits.InitWork);', 'Fuel(1L << 62);', 'never ends starting'),
    (R, 'try { Fuel(limits.CallWork); what(); }', 'try { Fuel(1L << 62); what(); }', 'an endless loop'),
    (R, '(ulong)(limits.Slowest / Tick + 1)', '(ulong)(limits.Slowest / Tick * 30)', 'filling its memory over and over'),
    (R, 'Inside(to, read) && Pay(read) && Put', 'Inside(to, read) && Put', 'reading its files over and over'),
    (R, 'if (Over != null) return false;\n        Call', 'Over = null;\n        Call', 'left alone after'),
    (R, 'if (lines++ < MaxLogs)', 'if (true)', 'its log is bounded'),
    (R, "c is >= ' ' and <= '~' ? c : '?'", 'c', 'its log is bounded'),
    (R, '(uint)at + (long)n <= Bytes', 'true', 'outside'),
    (R, 'if (Over != null || ready != 1) return false;', 'if (Over != null) return false;', 'nothing ready'),
    (R, 'int read = Math.Min(most, data.Length);', 'int read = data.Length;', 'no more than asked'),
    (N, 'scene.DodgeLeft + 25', '25', 'a whole bot'),
    (N, 'f / 700', '0', 'a whole bot'),
]


def tried(command, most=900):
    """One run; past the time, it and what it started are killed: "dotnet run" alone would leave the checks going."""
    p = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, start_new_session=True)
    try:
        out, err = p.communicate(timeout=most)
    except subprocess.TimeoutExpired:
        os.killpg(p.pid, signal.SIGKILL)
        out, err = p.communicate()
        err += f'\nkilled after {most} s'
    return subprocess.CompletedProcess(command, p.returncode, out, err)


def main():
    survivors = 0
    with tempfile.TemporaryDirectory(prefix='tfbot-wasm-mutants-') as tmp:
        copy = Path(tmp) / 'repo'
        for part in ('src', 'mod/Core', 'tests/TfBot.Tests', 'tests/TfBotWasm.Tests'):
            shutil.copytree(REPO / part, copy / part, ignore=shutil.ignore_patterns('bin', 'obj'))
        for name, before, after, check in [(R, '', '', None)] + MUTANTS:
            target = copy / name
            code = target.read_text()
            if before and code.count(before) != 1:
                print(f'MISSING {name}: {before} ({code.count(before)} times)', flush=True)
                survivors += 1
                continue
            target.write_text(code.replace(before, after) if before else code)
            run = tried([*DOTNET, 'run', '--project', str(copy / 'tests/TfBotWasm.Tests'), '-c', 'Release'])
            target.write_text(code)
            if 'killed after' in run.stderr:
                raise SystemExit(f'no answer: {name}, {after or "unchanged"}: {run.stderr.splitlines()[-1]}')  # neither caught nor survived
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
