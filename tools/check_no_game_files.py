#!/usr/bin/env python3
"""Refuse any TowerFall code or file in this repository (run in CI and before a push).

    tools/check_no_game_files.py [ROOT]

Fails (exit 1) on:
  - game files by name or kind: TowerFall.exe, *.xnb, *.xwb, *.xsb, *.xgs, atlas.xml /
    atlas.png pairs, Content/ or DarkWorldContent/ folders;
  - .NET assemblies or decompiled code of the game: a file that declares
    `namespace TowerFall` or `namespace Monocle`, or a .dll/.exe at all (we ship none);
  - files larger than 5 MB (the runtime is built in CI, never committed); the runtime's
    own dotnet.native*.wasm up to 16 MB;
  - any picture or sound (png, jpg, gif, webp, bmp, ico, wav, ogg, mp3...), and any inline
    picture (data:image/...) in our text files: TowerFall's art may be shown only after the
    player's browser downloaded it (outer screen included), so this repository ships none.
    Our own drawings are code (SVG paths, canvas, pixel strings), never image files.
    One exception: our own logo (Hyperfold.Launcher/home/logo/, not TowerFall art), each file listed with
    its SHA-256 in tools/own-images.json: a changed or added picture fails as before.
"""
import re
import sys
from pathlib import Path

ROOT = Path(sys.argv[1] if len(sys.argv) > 1 else '.').resolve()
NAMES = re.compile(r'(^towerfall\.exe$|\.(xnb|xwb|xsb|xgs|dll|exe|pdb)$|^(atlas|menuatlas|bgatlas|bossatlas)\.(xml|png)$)', re.I)
DIRS = {'content', 'darkworldcontent'}
CODE = re.compile(rb'^\s*namespace\s+(TowerFall|Monocle)\b', re.M)
SKIP = {'.git', 'node_modules', 'bin', 'obj'}
MEDIA = re.compile(r'\.(png|jpe?g|gif|webp|bmp|ico|tga|dds|psd|wav|ogg|mp3|flac|m4a|aac|xm|it|mod)$', re.I)
# An embedded picture or sound: a data: URL with its payload (base64 or plain), not code that
# builds one at run time (emscripten's audio.src="data:audio/x-"+name... carries no sound).
INLINE = re.compile(rb'data:(image|audio)/[a-z0-9.+-]+(;[a-z0-9=.+-]+)*(;base64)?,[A-Za-z0-9+/=%]{32,}', re.I)
# The runtime's own wasm (.NET + FNA + ggrs-ffi, built from our sources) may reach 16 MB.
RUNTIME_WASM = re.compile(r'^dotnet\.native(\.[0-9a-z]+)?\.wasm$')
# The compiled engine (TWM_AOT=1): its runtime wasm is ~75 MB, CoreLib ~6 MB.
import os
AOT = os.environ.get('TWM_AOT') == '1'

bad = []
import hashlib, json
OWN = json.loads((ROOT / 'tools' / 'own-images.json').read_text()) if (ROOT / 'tools' / 'own-images.json').exists() else {}
def own_image(path, rel):
    want = OWN.get(rel.as_posix())
    return want is not None and hashlib.sha256(path.read_bytes()).hexdigest() == want
for path in ROOT.rglob('*'):
    rel = path.relative_to(ROOT)
    if any(part in SKIP for part in rel.parts):
        continue
    if path.is_dir():
        if path.name.lower() in DIRS:
            bad.append(f'{rel}/: game content folder')
        continue
    if NAMES.search(path.name):
        bad.append(f'{rel}: game or binary file')
    elif MEDIA.search(path.name):
        if not own_image(path, rel): bad.append(f'{rel}: picture or sound file (none allowed: TowerFall art only after download)')
    elif path.stat().st_size > ((96 if AOT else 16) if RUNTIME_WASM.match(path.name) else (6 if AOT else 5)) * 1024 * 1024:
        bad.append(f'{rel}: larger than 5 MB')
    elif path.suffix in ('.cs', '.il', '.txt', '.md', '.js') and path.name != Path(__file__).name and CODE.search(path.read_bytes()):
        bad.append(f'{rel}: declares the game\'s namespace (game code)')
    elif path.suffix in ('.js', '.mjs', '.css', '.html', '.svg', '.json') and INLINE.search(path.read_bytes()):
        bad.append(f'{rel}: inline picture or sound (data:)')
if bad:
    print('Game files or code found (never allowed here):')
    print('\n'.join('  ' + b for b in bad))
    sys.exit(1)
print(f'ok: no TowerFall code or file under {ROOT}')
