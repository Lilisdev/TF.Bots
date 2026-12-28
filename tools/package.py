#!/usr/bin/env python3
"""Makes the package of a built mod: NAME-VERSION.zip and its SHA-256, the name and the version read from its meta.json.

Usage: package.py BUILT OUT      BUILT: the mod's output folder (mod/bin/Release/net10.0), or a mod that is only files (hyperfold-bots). OUT: the folder of the packages.

The zip holds meta.json, the mod's DLL if it has one and bots/*.tfbot, to unpack in Mods/<a folder>. Built twice from the same files, it is the same zip.
A version names one content for ever: when OUT already has that version with another content, nothing is written and the exit code is 1.
"""
import hashlib
import io
import json
import re
import sys
import zipfile
from pathlib import Path


def package(built, out):
    meta = json.loads((built / 'meta.json').read_text())
    name, version = meta['name'], meta['version']
    if not re.fullmatch(r'[A-Za-z0-9.]+', name) or not re.fullmatch(r'\d+\.\d+\.\d+', version):
        raise SystemExit(f'{name} {version}: a name of letters, digits and dots and a version X.Y.Z are expected')
    files = [built / 'meta.json', *([built / meta['dll']] if meta.get('dll') else []), *sorted((built / 'bots').glob('*.tfbot'))]
    made = io.BytesIO()
    with zipfile.ZipFile(made, 'w') as z:
        for f in files:
            z.writestr(zipfile.ZipInfo(f.relative_to(built).as_posix(), (1980, 1, 1, 0, 0, 0)), f.read_bytes(), zipfile.ZIP_DEFLATED)
    data = made.getvalue()
    digest = hashlib.sha256(data).hexdigest()
    target = out / f'{name}-{version}.zip'
    if target.exists():
        if target.read_bytes() != data:
            raise SystemExit(f'{target.name} exists with another content: give the mod a new version')
    else:
        out.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        target.with_suffix('.zip.sha256').write_text(f'{digest}  {target.name}\n')
    print(f'{target.name}: {len(files)} files, {len(data)} bytes, sha256 {digest}')


if __name__ == '__main__':
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    package(Path(sys.argv[1]), Path(sys.argv[2]))
