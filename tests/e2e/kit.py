#!/usr/bin/env python3
"""Makes the game folder and the launcher of the end-to-end tests, from two things only: a licensed TowerFall and FortRise's own release.

Usage: kit.py --towerfall DIR --fortrise ZIP --dotnet DIR --out DIR [--steamworks DLL]
  --towerfall  a licensed TowerFall for Windows (TowerFall.exe, Content, DarkWorldContent), only read
  --fortrise   FortRise.v5.5.0-linux-x64.zip or FortRise.v5.5.0-beta.4-linux-x64.zip from https://github.com/FortRise/FortRise/releases, checked by its SHA-256
  --out        a folder that does not exist yet, outside the repository: gets game/ and launcher/ (run.py --game OUT/game --launcher OUT/launcher/TfBotsE2E.Launcher.dll)
  --steamworks another Steamworks.NET.dll than FortRise's, brought by whoever runs the tests (README.md)
"""
import argparse
import hashlib
import os
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
# The SHA-256 FortRise publishes with each release tried here.
FORTRISE = {
    'ceb6eb6376d2fb694a069a9448ec757b339725d10136f5622f8438bcb8e8b800': '5.5.0-beta.4',
    '0f66d89f6f0cef1d3c76fe6a59716b22d3a844093c9a56e0f59e8683c1fd4a99': '5.5.0',
}


def main():
    p = argparse.ArgumentParser()
    for name in ('towerfall', 'fortrise', 'dotnet', 'out'):
        p.add_argument('--' + name, required=True, type=lambda v: Path(v).resolve())
    p.add_argument('--steamworks', type=lambda v: Path(v).resolve())
    a = p.parse_args()
    if a.out.exists() or REPO in a.out.parents:
        raise SystemExit('--out: a new folder, outside the repository')
    if hashlib.sha256(a.fortrise.read_bytes()).hexdigest() not in FORTRISE:
        raise SystemExit("--fortrise: not one of FortRise's own releases for Linux tried here: " + ', '.join(FORTRISE.values()))
    part = a.out.with_name(a.out.name + '.part')
    if part.exists():
        raise SystemExit(f'{part} is left from another run')
    try:
        with zipfile.ZipFile(a.fortrise) as z:
            z.extractall(part)
        game = part / 'game'
        (part / 'FortRise').rename(game)
        for lib in game.glob('lib*.so.0'):   # the names the loader asks for
            os.link(lib, lib.with_suffix(''))
        shutil.copy2(a.towerfall / 'TowerFall.exe', game)
        for name in ('Content', 'DarkWorldContent'):
            shutil.copytree(a.towerfall / name, game / name)
        dotnet = str(a.dotnet / 'dotnet')
        env = {**os.environ, 'DOTNET_ROOT': str(a.dotnet)}
        with tempfile.TemporaryDirectory(prefix='tfbots-launcher-') as tmp:   # not in the repository's own bin and obj
            src = Path(tmp) / 'Launcher'
            shutil.copytree(REPO / 'tests/e2e/Launcher', src, ignore=shutil.ignore_patterns('bin', 'obj'))
            subprocess.run([dotnet, 'build', str(src), '-c', 'Release', f'-p:FortRiseDir={game}', '-o', str(part / 'launcher')], check=True, env=env)
        launcher = [dotnet, str(part / 'launcher/TfBotsE2E.Launcher.dll')]
        if a.steamworks:
            shutil.copy2(a.steamworks, game / 'Steamworks.NET.dll')
        subprocess.run([*launcher, str(game), str(game / 'TowerFall.exe'), str(game / 'TowerFall.Patch.dll')], check=True, env=env)
        part.rename(a.out)
    except BaseException:
        shutil.rmtree(part, ignore_errors=True)
        raise
    print(f'ready: {a.out}')


if __name__ == '__main__':
    main()
