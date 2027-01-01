#!/usr/bin/env python3
"""Makes the package of a built mod: NAME-VERSION.zip and its SHA-256, the name and the version read from its meta.json.

Usage: package.py BUILT OUT      BUILT: the mod's output folder (mod/bin/Release/net10.0), or a mod that is only files (hyperfold-bots, tf-bots). OUT: the folder of the packages.

The zip holds meta.json, the mod's DLL if it has one and bots/*.tfbot, to unpack in Mods/<a folder>; for TF.Bots the formats, their schema and the SDK. Built twice from the same files, it is the same zip.
A version names one content for ever: when OUT already has that version with another content, nothing is written and the exit code is 1.
"""
import hashlib
import io
import json
import re
import sys
import zipfile
from pathlib import Path


def shared(built):
    """TF.Bots has no code: the formats, their schema and the SDK, taken where they live in this repository."""
    root = built.resolve().parent
    out = {'README.md': built / 'README.md', 'protocols/tfbot.md': root / 'docs/tfbot.md', 'protocols/tfmatch.md': root / 'docs/tfmatch.md', 'protocols/commands.md': root / 'docs/commands.md',
           'schema/tfbot.schema.json': root / 'docs/tfbot.schema.json', 'sdk/character.py': root / 'tools/character.py', 'sdk/LICENSE': root / 'LICENSE'}
    for part in ('TfBot', 'TfMatch'):
        out.update({f'sdk/{part}/{f.name}': f for f in sorted((root / 'src' / part).iterdir()) if f.suffix in ('.cs', '.csproj')})
    return out


def package(built, out):
    meta = json.loads((built / 'meta.json').read_text())
    name, version = meta['name'], meta['version']
    if not re.fullmatch(r'[A-Za-z0-9.]+', name) or not re.fullmatch(r'\d+\.\d+\.\d+', version):
        raise SystemExit(f'{name} {version}: a name of letters, digits and dots and a version X.Y.Z are expected')
    files = {f.relative_to(built).as_posix(): f for f in (built / 'meta.json', *([built / meta['dll']] if meta.get('dll') else []), *sorted((built / 'bots').glob('*.tfbot')))}
    if name == 'TF.Bots':
        files.update(shared(built))
    # The credit of other authors' bots goes with the mods that hold them (critique 1/1).
    if name in ('TF.BotLoader', 'TF.HyperfoldBots'):
        files['THIRD-PARTY.md'] = Path(__file__).resolve().parents[1] / 'THIRD-PARTY.md'
    made = io.BytesIO()
    with zipfile.ZipFile(made, 'w') as z:
        for at, f in files.items():
            z.writestr(zipfile.ZipInfo(at, (1980, 1, 1, 0, 0, 0)), f.read_bytes(), zipfile.ZIP_DEFLATED)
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
