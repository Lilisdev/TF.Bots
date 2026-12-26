#!/usr/bin/env python3
"""Puts a character in a .tfbot (docs/tfbot.md, "character"). The result is a new file: the bot plays the same, its identity changes.

Usage: character.py BOT.tfbot PICTURES RRGGBB OUT.tfbot
PICTURES holds body.png, head.png, head_nohat.png, head_crown.png, bow.png, hat.png, card.png, card_free.png, win.png, lose.png,
gem_menu.png and gem.png: your own drawings, nothing taken from TowerFall. The game's log says what is wrong with a picture.
"""
import hashlib
import json
import sys
import zipfile
from pathlib import Path

PARTS = {'body': (80, 60), 'head': (50, 10), 'head_nohat': (50, 10), 'head_crown': (50, 10), 'bow': (48, 10), 'hat': (10, 10),
         'card': (60, 120), 'card_free': (60, 120), 'win': (50, 50), 'lose': (50, 50), 'gem_menu': (180, 20), 'gem': (70, 10)}


def pack(bot, pictures, colour, out):
    """pictures: the PNG bytes of each part."""
    with zipfile.ZipFile(bot) as z:
        entries = {n: z.read(n) for n in z.namelist()}
    manifest = json.loads(entries.pop('bot.json'))
    entries.update({f'{part}.png': data for part, data in pictures.items()})
    manifest['character'] = {'color': colour, 'pictures': {part: f'{part}.png' for part in pictures}}
    listed = manifest.get('files', {})
    listed.update({f'{part}.png': 'sha256:' + hashlib.sha256(data).hexdigest() for part, data in pictures.items()})
    manifest['files'] = listed
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        for name, data in [('bot.json', (json.dumps(manifest, indent=2) + '\n').encode()), *sorted(entries.items())]:
            z.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), data, zipfile.ZIP_DEFLATED)


if __name__ == '__main__':
    if len(sys.argv) != 5:
        raise SystemExit(__doc__)
    pack(sys.argv[1], {part: (Path(sys.argv[2]) / f'{part}.png').read_bytes() for part in PARTS}, sys.argv[3], sys.argv[4])
