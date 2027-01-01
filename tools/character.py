#!/usr/bin/env python3
"""Puts a character in a .tfbot (docs/tfbot.md, "character"). The result is a new file: the bot plays the same, its identity changes.

Usage: character.py BOT.tfbot PICTURES RRGGBB OUT.tfbot [NAME [NAME_DARK [NAME_LIGHT]]]
The last three, RRGGBB: the colour of the bot's name with each shade.
PICTURES holds body.png, head.png, head_nohat.png, head_crown.png, bow.png, hat.png, card.png, card_free.png, win.png, lose.png,
gem_menu.png and gem.png, and if you like corpse.png and other shades of some of them (body_dark.png, body_light.png...), for the same bot in several seats: your own drawings, nothing taken from TowerFall. The game's log says what is wrong with a picture.

Usage: character.py --archers BOT.tfbot OUT.tfbot GRAY [DARK [LIGHT]]
Each of the last ones is an ArcherLoader folder (archerData.xml, atlas.xml, atlas.png, menuAtlas.xml, menuAtlas.png) laid out as docs/tfbot.md says.

Usage: character.py --large BOT.tfbot OUT.tfbot CARD.png [CARD_FREE.png]
Adds the bot drawn in 100 x 200, chosen and not chosen yet, for its page in BOT LEAGUE. The rest of its look stays.
"""
import hashlib
import json
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

PARTS = {'body': (80, 60), 'head': (50, 10), 'head_nohat': (50, 10), 'head_crown': (50, 10), 'bow': (48, 10), 'hat': (10, 10),
         'card': (60, 120), 'card_free': (60, 120), 'win': (50, 50), 'lose': (50, 50), 'gem_menu': (180, 20), 'gem': (70, 10)}


OPTIONAL = {'corpse': (72, 20)}
SHADES = ('_dark', '_light')
# The places of the pictures of atlas.xml, then of menuAtlas.xml: x, y, width, height, in this order.
SHEET = [(0, 0, 144, 80), (146, 0, 144, 80), (0, 82, 144, 80), (146, 82, 60, 40), (208, 82, 60, 40), (0, 164, 60, 40), (62, 164, 60, 40), (124, 164, 60, 40),
         (186, 164, 24, 30), (212, 164, 24, 30), (238, 164, 24, 30), (0, 206, 72, 20), (74, 206, 72, 20), (148, 206, 72, 20), (222, 206, 72, 20),
         (296, 206, 20, 20), (0, 228, 20, 20), (22, 228, 40, 20), (64, 228, 30, 10), (96, 228, 8, 4), (106, 228, 8, 4), (116, 228, 8, 4)]
MENU = [(0, 0, 60, 120), (62, 0, 60, 120), (124, 0, 50, 50), (176, 0, 50, 50), (0, 122, 160, 40)]


def pack(bot, pictures, colour, out, names=()):
    """pictures: the PNG bytes of each part, and of its other shades. A shade that is the same picture as another is not written twice."""
    files, seen = {}, {}
    for part, data in sorted(pictures.items(), key=lambda p: p[0] not in PARTS):
        files[part] = f'{part}.png' if part in PARTS else seen.get(data, f'{part}.png')
        seen.setdefault(data, files[part])
    written = {files[part]: data for part, data in pictures.items()}
    write(bot, {'color': colour, **({'name_colors': list(names)} if names else {}), 'pictures': {part: files[part] for part in pictures}}, written, out)


def pack_archers(bot, folders, out, names=()):
    """folders: one ArcherLoader folder for the plain look, then the dark one, then the light one. Their sheets go in as they are."""
    written, sheets, bows, first = {}, [], [], None
    for folder, shade in zip(map(Path, folders), ('', *SHADES), strict=False):
        data = ET.parse(folder / 'archerData.xml').getroot()
        first = data if first is None else first
        for name, want in (('atlas', SHEET), ('menuAtlas', MENU)):
            got = [tuple(int(s.get(k)) for k in ('x', 'y', 'width', 'height')) for s in ET.parse(folder / f'{name}.xml').getroot()]
            if got != want:
                raise SystemExit(f'{folder}/{name}.xml: its pictures are not laid out as docs/tfbot.md says')
            written[f'{name.lower()}{shade}.png'] = (folder / f'{name}.png').read_bytes()
        bows.append(next(int(s.findtext('OriginX')) for s in ET.parse(folder / 'spriteData.xml').getroot() if s.get('id').endswith('Bow')))
        sheets.append({'atlas': f'atlas{shade}.png', 'menu': f'menuatlas{shade}.png'})
    if len(set(bows)) > 1:
        raise SystemExit('the shades do not hold the bow at the same place (OriginX in spriteData.xml)')
    write(bot, {'color': first.findtext('ColorA'), 'light_color': first.findtext('ColorB'), 'gender': first.findtext('Gender').lower(),
                **({'bow_origin': bows[0]} if bows[0] != 2 else {}),
                **({'name_colors': list(names)} if names else {}), 'sheets': sheets}, written, out)


def pack_large(bot, out, pictures):
    written = dict(zip(('large.png', 'large_free.png'), (Path(p).read_bytes() for p in pictures)))
    with zipfile.ZipFile(bot) as z:
        look = json.loads(z.read('bot.json')).get('character')
        if not look:
            raise SystemExit(f'{bot} has no look of its own to add them to')
        kept = {f for f in (*look.get('pictures', {}).values(), *(f for pair in look.get('sheets', []) for f in pair.values()))}
        written = {**{f: z.read(f) for f in kept}, **written}
    write(bot, {**look, 'large': dict(zip(('card', 'card_free'), ('large.png', 'large_free.png')[:len(pictures)]))}, written, out)


def write(bot, look, written, out):
    with zipfile.ZipFile(bot) as z:
        entries = {n: z.read(n) for n in z.namelist()}
    manifest = json.loads(entries.pop('bot.json'))
    # The former look goes whole: a shade left from it would not match.
    before = manifest.get('character', {})
    old = set(before.get('pictures', {}).values()) | {f for pair in before.get('sheets', []) for f in pair.values()} | set(before.get('large', {}).values())
    entries = {n: b for n, b in entries.items() if n not in old}
    entries.update(written)
    manifest['character'] = look
    listed = {n: h for n, h in manifest.get('files', {}).items() if n not in old}
    listed.update({name: 'sha256:' + hashlib.sha256(data).hexdigest() for name, data in written.items()})
    manifest['files'] = listed
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        for name, data in [('bot.json', (json.dumps(manifest, indent=2) + '\n').encode()), *sorted(entries.items())]:
            z.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), data, zipfile.ZIP_DEFLATED)


if __name__ == '__main__':
    if sys.argv[1:2] == ['--archers']:
        if not 5 <= len(sys.argv) <= 7:
            raise SystemExit(__doc__)
        pack_archers(sys.argv[2], sys.argv[4:], sys.argv[3])
        raise SystemExit(0)
    if sys.argv[1:2] == ['--large']:
        if not 5 <= len(sys.argv) <= 6:
            raise SystemExit(__doc__)
        pack_large(sys.argv[2], sys.argv[3], sys.argv[4:])
        raise SystemExit(0)
    if not 5 <= len(sys.argv) <= 8:
        raise SystemExit(__doc__)
    folder = Path(sys.argv[2])
    given = {part: (folder / f'{part}.png').read_bytes() for part in PARTS}
    given.update({part + s: (folder / f'{part}{s}.png').read_bytes() for part in (*PARTS, *OPTIONAL) for s in ('', *SHADES) if part + s not in PARTS and (folder / f'{part}{s}.png').is_file()})
    pack(sys.argv[1], given, sys.argv[3], sys.argv[4], sys.argv[5:])
