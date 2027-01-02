#!/usr/bin/env python3
"""Checks docs/tfbot.schema.json against every bot of this repository, then that it refuses each of a few broken manifests.
Only the words of JSON Schema that file uses are known here; another one is an error, never passed over."""
import copy
import json
import re
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TYPES = {'object': dict, 'array': list, 'string': str, 'boolean': bool}
KNOWN = {'$schema', 'title', 'description', 'type', 'required', 'properties', 'additionalProperties', 'items', 'enum', 'const', 'pattern', 'minimum', 'maximum',
         'maxLength', 'minItems', 'maxItems', 'uniqueItems'}


def wrong(v, s, at=''):
    if set(s) - KNOWN:
        raise SystemExit(f'the schema uses {set(s) - KNOWN}, which this check does not know')
    kind, number = s.get('type'), isinstance(v, (int, float)) and not isinstance(v, bool)
    if kind in TYPES and not isinstance(v, TYPES[kind]) or kind == 'number' and not number or kind == 'integer' and not (number and v == int(v)):
        return [f'{at}: {kind} expected']
    out = []
    if 'const' in s and v != s['const'] or 'enum' in s and v not in s['enum']:
        out.append(f'{at}: {v!r}')
    if 'pattern' in s and not re.search(s['pattern'], v) or len(v if isinstance(v, str) else '') > s.get('maxLength', 1 << 30):
        out.append(f'{at}: {v!r}')
    if number and not s.get('minimum', v) <= v <= s.get('maximum', v):
        out.append(f'{at}: {v}')
    if isinstance(v, list):
        if not s.get('minItems', 0) <= len(v) <= s.get('maxItems', len(v)) or s.get('uniqueItems') and len(set(map(str, v))) != len(v):
            out.append(f'{at}: {len(v)} items')
        out += [e for i, x in enumerate(v) for e in wrong(x, s.get('items', {}), f'{at}[{i}]')]
    if isinstance(v, dict):
        out += [f'{at}.{k}: missing' for k in s.get('required', []) if k not in v]
        for k, x in v.items():
            out += wrong(x, s.get('properties', {}).get(k, s.get('additionalProperties', {})), f'{at}.{k}')
    return out


if __name__ == '__main__':
    schema, failed, seen = json.loads((ROOT / 'docs/tfbot.schema.json').read_text()), 0, 0
    for f in [*sorted((ROOT / 'hyperfold-bots/bots').glob('*.tfbot')), ROOT / 'mod/Core/Default.tfbot', ROOT / 'mod/Core/Pebble.tfbot']:
        with zipfile.ZipFile(f) as z:
            m = json.loads(z.read('bot.json'))
        seen += 1
        bad = wrong(m, schema) + [f'.{k}: not in the schema' for k in m if k not in schema['properties']]
        for e in bad:
            failed += 1
            print(f'{f.name}{e}')
    for what, change in (('no brain', lambda b: b.pop('brain')), ('another format', lambda b: b.update(format='tfbot/2')), ('a name in small letters', lambda b: b.update(name='oracle')),
                         ('an unknown mode', lambda b: b.update(modes=['duel'])), ('no reaction time', lambda b: b.pop('reaction_ms')), ('no CPU', lambda b: b['rules'].pop('nodes_per_second')), ('a weight as a text', lambda b: b['brain'].setdefault('params', {}).update(Kill='x')),
                         ('a colour of five digits', lambda b: b['character'].update(color='FFFFF')), ('four shades', lambda b: b['character'].update(sheets=b['character']['sheets'] * 4))):
        broken = copy.deepcopy(m)
        change(broken)
        if not wrong(broken, schema):
            failed += 1
            print(f'{what}: not refused')
    print(f'{seen} bots read, {failed} errors')
    raise SystemExit(1 if failed else 0)
