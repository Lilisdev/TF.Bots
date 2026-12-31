#!/usr/bin/env python3
"""May this .tfbot play in the league? Its file comes from a stranger: nothing in it is trusted, and nothing of it is run or unpacked on the disk.

Usage: intake.py FILE.tfbot     Says "ok", or why the file is refused (exit 1).
The rules, for people who make bots: docs/bot-developers.md. The mod's own reader (src/TfBot) checks the file once more in the game.
"""
import hashlib
import io
import json
import math
import re
import stat
import struct
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.append(str(ROOT / 'tools'))   # last: queue.py, beside this file, has the name of a module of Python
import check_schema  # noqa: E402

MOST_BYTES, MOST_ENTRIES = 8 << 20, 32          # of the file; of the zip
MOST_ENTRY, MOST_UNPACKED = 8 << 20, 16 << 20   # opened: one entry, all of them
MOST_MANIFEST, MOST_DEPTH = 256 << 10, 16
MOST_PARAMETERS = 2_000_000                     # of one network
KINDS = ('tfbots.search', 'tfbots.neural')
RESERVED = ('lili.', 'hyperfold.')
TEXTS = ('README.md', 'LICENSE')
SCHEMA = json.loads((ROOT / 'docs/tfbot.schema.json').read_text())
# The weights and their ranges, where the reader has them.
WEIGHTS = {n: (float(a), float(b)) for n, a, b in re.findall(r'\("(\w+)", (-?[\d.]+)f, (-?[\d.]+)f\)', (ROOT / 'src/TfBot/TfBotReader.cs').read_text())}
# NeuralObservation: 334 numbers, then any of its blocks (miasma, dodge, navigation, history).
POLICY_INPUTS = {334 + sum(b for i, b in enumerate((7, 12, 9, 50)) if on >> i & 1) for on in range(16)}


class Refused(Exception):
    pass


def plain(text, most=200):
    """A stranger's text, to show as it is: one line, no control or invisible character, not too long."""
    text = ''.join(c for c in str(text)[:4 * most] if c.isprintable()).strip()
    return text if len(text) <= most else text[:most - 3] + '...'


def entries(data):
    """The zip's entries, read in memory only, never more than the limits whatever sizes the zip says."""
    try:
        z = zipfile.ZipFile(io.BytesIO(data))
        listed = z.infolist()
    except Exception as e:
        raise Refused('not a valid zip') from e
    if len(listed) > MOST_ENTRIES:
        raise Refused(f'{len(listed)} entries in the zip, at most {MOST_ENTRIES}')
    if listed and min(e.header_offset for e in listed):
        raise Refused('something comes before the zip in the file')
    out, total = {}, 0
    for e in listed:
        # orig_filename: zipfile cuts filename at a null character.
        name = e.orig_filename
        if name not in TEXTS and (not re.fullmatch(r'[a-z0-9._-]{1,64}', name) or name in ('.', '..')):
            raise Refused(f'entry name {name!r}: only a-z, 0-9, ".", "_" and "-", at most 64 characters, no folder')
        if name in out:
            raise Refused(f'entry {name} is there twice')
        if e.flag_bits & 0x41:
            raise Refused(f'entry {name} is encrypted')
        if e.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED):
            raise Refused(f'entry {name}: only stored or deflated entries are read')
        most = min(MOST_MANIFEST if name == 'bot.json' else MOST_ENTRY, MOST_UNPACKED - total)
        try:
            with z.open(e) as f:
                content = f.read(most + 1) if e.file_size <= most else None
        except Exception as x:
            raise Refused(f'entry {name} is damaged') from x
        if content is None or len(content) > most:
            raise Refused(f'entry {name} is too large once opened (one entry: {MOST_ENTRY >> 20} MiB, bot.json: {MOST_MANIFEST >> 10} KiB, all: {MOST_UNPACKED >> 20} MiB)')
        total += len(content)
        out[name] = content
    return out


def manifest(raw):
    def once(pairs):
        if len(dict(pairs)) != len(pairs):
            raise ValueError('a field is there twice')
        return dict(pairs)

    def number(text):
        if not math.isfinite(float(text)):
            raise ValueError('a number is not finite')
        return float(text)

    def deep(v):
        level = [v]
        for _ in range(MOST_DEPTH):
            level = [x for y in level if isinstance(y, (dict, list)) for x in (y.values() if isinstance(y, dict) else y)]
        return bool(level)
    try:
        m = json.loads(raw.decode('utf-8'), object_pairs_hook=once, parse_float=number, parse_constant=number)
    except (ValueError, RecursionError) as e:
        raise Refused(f'bot.json is not valid JSON: {"nested too deep" if isinstance(e, RecursionError) else e}') from e
    if deep(m):
        raise Refused('bot.json is nested too deep')
    return m


def network(name, data):
    """An HFNN network: its layer sizes and its activations. Its length must be the one its layers need."""
    try:
        magic, form = struct.unpack_from('<4si', data)
        if magic != b'HFNN' or not 1 <= form <= 4:
            raise Refused(f'{name} is not an HFNN network, format 1 to 4')
        at, activations = 8, 0
        if form == 2:
            activations, at = data[at], at + 1
        at += 8 if form == 3 else 4
        count, = struct.unpack_from('<i', data, at)
        if not 2 <= count <= 16:
            raise Refused(f'{name}: {count} layer sizes, 2 to 16 expected')
        sizes = struct.unpack_from(f'<{count}i', data, at + 4)
        at += 4 + 4 * count + (count - 1 if form >= 3 else 0)
    except (struct.error, IndexError) as e:
        raise Refused(f'{name} is cut short') from e
    if not all(1 <= s <= 65536 for s in sizes):
        raise Refused(f'{name}: a layer has 1 to 65536 numbers')
    parameters = sum(a * b + b for a, b in zip(sizes, sizes[1:]))
    if parameters > MOST_PARAMETERS:
        raise Refused(f'{name}: {parameters} parameters, at most {MOST_PARAMETERS}')
    if len(data) - at != 4 * parameters:
        raise Refused(f'{name}: {len(data) - at} bytes of parameters, its layers need {4 * parameters}')
    if not all(map(math.isfinite, (x for x, in struct.iter_unpack('<f', data[at:])))):
        raise Refused(f'{name}: a parameter is not a finite number')
    return sizes, activations


def brain(b, files):
    if b['kind'] not in KINDS:
        raise Refused(f'brain.kind {b["kind"]!r}: the league takes {" and ".join(KINDS)} only, never code')
    if type(b['version']) is not int or b['version'] != 1:
        raise Refused(f'brain.version {b["version"]}: 1 expected')

    def net(field):
        name = b[field]['file']
        if name not in files:
            raise Refused(f'brain.{field}: {name} is not listed in files')
        return name, *network(name, files[name])
    if b['kind'] == 'tfbots.neural':
        if 'policy_net' not in b:
            raise Refused('brain.policy_net: a tfbots.neural bot needs its network')
        name, sizes, activations = net('policy_net')
        if sizes[0] not in POLICY_INPUTS or sizes[-1] not in (12, 16) or activations:
            raise Refused(f'{name}: {sizes[0]} inputs and {sizes[-1]} outputs; a policy network has {min(POLICY_INPUTS)} inputs (or more with the observation blocks), 12 or 16 outputs, and format 1, 3 or 4')
        return
    for name, value in b.get('params', {}).items():
        if name not in WEIGHTS:
            raise Refused(f'brain.params: unknown weight {name!r}')
        low, high = WEIGHTS[name]
        if not low <= value <= high:
            raise Refused(f'brain.params: {name} {value} is outside {low:g} to {high:g}')
    if 'value_net' in b:
        if not 0 < b['value_net']['scale'] <= 1e6:
            raise Refused('brain.value_net.scale: above 0, at most 1000000')
        name, sizes, activations = net('value_net')
        if sizes[0] not in (130, 178) or sizes[-1] not in (1, 2) or activations != 3:
            raise Refused(f'{name}: a value network has 130 or 178 inputs, 1 or 2 outputs, and format 2 with ReLU then sigmoid')


def check(data):
    """(bot.json or None, why it is refused or None)."""
    m = None
    try:
        if len(data) > MOST_BYTES:
            raise Refused(f'the file has {len(data)} bytes, at most {MOST_BYTES} (8 MiB)')
        files = entries(data)
        if 'bot.json' not in files:
            raise Refused('no bot.json in the zip')
        read = manifest(files['bot.json'])
        bad = check_schema.wrong(read, SCHEMA, 'bot.json')
        if bad:
            raise Refused(f'{bad[0]} (docs/tfbot.schema.json)')
        m = read
        for field in ('id', 'name', 'version'):
            # A pattern's $ lets a last line break through.
            if not m.get(field, '').strip() or '\n' in m[field]:
                raise Refused(f'bot.json.{field}: missing, empty or with a line break; the league needs it')
        if m['id'].startswith(RESERVED):
            raise Refused(f'id {m["id"]}: ids that begin with {" or ".join(RESERVED)} are kept for our own bots')
        if 'versus' not in m.get('modes', ['versus']):
            raise Refused('modes: the league is played in versus')
        listed = m.get('files', {})
        for name, sha in listed.items():
            if name not in files or name == 'bot.json' or name in TEXTS:
                raise Refused(f'files: {name} is not an entry of the zip that can be listed')
            if 'sha256:' + hashlib.sha256(files[name]).hexdigest() != sha:
                raise Refused(f'files: the sha256 of {name} is not the one written')
        for name in files:
            if name not in listed and name != 'bot.json' and name not in TEXTS:
                raise Refused(f'entry {name} is not listed in files')
        brain(m['brain'], {n: files[n] for n in listed})
        return m, None
    except Refused as e:
        return m, plain(e)
    except Exception as e:   # made to break this check, or a mistake in it: either way it does not play
        return m, f'the file could not be checked ({type(e).__name__})'


def read(path):
    """The file's bytes, one more than allowed at most. Never through a link."""
    path = Path(path)
    if not stat.S_ISREG(path.lstat().st_mode):
        raise OSError(f'{path.name} is not a plain file')
    with open(path, 'rb') as f:
        return f.read(MOST_BYTES + 1)


if __name__ == '__main__':
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    _, reason = check(read(sys.argv[1]))
    print(f'refused: {reason}' if reason else 'ok')
    raise SystemExit(1 if reason else 0)
