#!/usr/bin/env python3
"""tools/league/intake.py: our own bots under another id pass, and files made to be wrong or to harm are refused for the right reason."""
import hashlib
import io
import json
import struct
import sys
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.dont_write_bytecode = True
sys.path.append(str(ROOT / 'tools/league'))
import intake  # noqa: E402

failures = 0


def check(ok, what):
    global failures
    failures += not ok
    print(('ok   ' if ok else 'FAIL ') + what)


def net(sizes, form=1, activations=0, short=0, value=0.0):
    n = sum(a * b + b for a, b in zip(sizes, sizes[1:]))
    return (struct.pack('<4si', b'HFNN', form) + (bytes([activations]) if form == 2 else b'') + struct.pack('<i', 4) + struct.pack(f'<{len(sizes) + 1}i', len(sizes), *sizes)
            + struct.pack('<f', value) * (n - short))


def zipped(entries):
    out = io.BytesIO()
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        for name, data in entries:
            z.writestr(name, data)
    return out.getvalue()


def bot(change=lambda m: None, files=None, more=(), raw=None):
    files = files or {}
    m = {'format': 'tfbot/1', 'id': 'someone.scout', 'name': 'SCOUT', 'version': '1', 'author': 'Someone', 'modes': ['versus'], 'brain': {'kind': 'tfbots.search', 'version': 1}, 'rules': {'nodes_per_second': 300000}, 'reaction_ms': 67,
         'files': {n: 'sha256:' + hashlib.sha256(d).hexdigest() for n, d in files.items()}}
    change(m)
    return zipped([('bot.json', raw or json.dumps(m)), *files.items(), *more])


def brain(**b):
    return lambda m: m.update(brain={'version': 1, **b})


def policy(data):
    return bot(brain(kind='tfbots.neural', policy_net={'file': 'policy.hfnn'}), {'policy.hfnn': data})


def value(data, scale=5000):
    return bot(brain(kind='tfbots.search', value_net={'file': 'value.hfnn', 'weight': 0.5, 'scale': scale, 'top_k': 6, 'incremental': True}), {'value.hfnn': data})


def refused(what, data, words):
    _, reason = intake.check(data)
    check(bool(reason) and words in reason and len(reason) <= 200 and reason.isprintable(), f'{what}: {reason}')


for f in sorted((ROOT / 'hyperfold-bots/bots').glob('*.tfbot')):
    with zipfile.ZipFile(f) as z:
        inside = [(n, z.read(n)) for n in z.namelist()]
    m = json.loads(dict(inside)['bot.json'])
    refused(f.name, f.read_bytes(), 'kept for our own bots' if m['id'].startswith('lili.') else 'never code')
    m['id'] = 'test.copy'
    reason = intake.check(zipped([(n, json.dumps(m) if n == 'bot.json' else d) for n, d in inside]))[1]
    ours = m['brain']['kind'] in intake.KINDS
    check(reason is None if ours else bool(reason) and 'brain.kind' in reason, f'{f.name} under another id: {reason or "ok"}')

check(intake.check(bot())[1] is None, 'a small bot passes')
check(intake.check(bot(lambda m: m.pop('modes')))[1] is None, 'without modes it is for versus')
check(intake.check(policy(net((343, 8, 12))))[1] is None, 'a policy network passes')
check(len(intake.WEIGHTS) > 50 and intake.WEIGHTS['Kill'] == (500, 5000), f'{len(intake.WEIGHTS)} weights read from the reader')

# What the game's reader refuses is refused here too (1/1): it would only play as a crash.
# User, 1/1: « CPU is something a tfbot MUST declare ».
refused('no reaction time', bot(lambda m: m.pop('reaction_ms')), 'reaction_ms')
refused('no rules', bot(lambda m: m.pop('rules')), 'rules: missing')
refused('no CPU', bot(lambda m: m.update(rules={'tick_hz': 60})), 'nodes_per_second')
refused('tick_hz 0', bot(lambda m: m['rules'].update(tick_hz=0)), 'tick_hz')
refused('decide_hz above 10000', bot(lambda m: m['rules'].update(decide_hz=10001)), 'decide_hz')
refused('a special arrow twice', bot(lambda m: m['brain'].update(models={'specials': ['laser', 'laser']})), 'specials')
refused('a URL with user info', bot(lambda m: m.update(updateCheckUrl='https://a@b.c')), 'updateCheckUrl')
refused('a URL ending in a line break', bot(lambda m: m.update(downloadUrl='https://b.c/x\n')), 'downloadUrl')
_, why = intake.check(bot(lambda m: (m['rules'].update(tick_hz=60), m.update(updateCheckUrl='https://b.c/p@q'), m['brain'].update(models={'specials': ['laser', 'bolt']}))))
check(why is None, f'what the reader takes is still taken: {why}')
refused('not a zip', b'hello', 'not a valid zip')
refused('an empty file', b'', 'not a valid zip')
refused('a zip cut short', bot()[:-30], 'not a valid zip')
refused('too large a file', bytes(intake.MOST_BYTES + 1), 'at most')
refused('something before the zip', b'MZ' + bot(), 'before the zip')
refused('no bot.json', zipped([('a.txt', b'')]), 'no bot.json')
for name in ('../evil', '/etc/passwd', 'a/b.hfnn', '..', 'C:evil', 'Upper.hfnn'):
    refused(f'entry {name!r}', bot(more=[(name, b'x')]), 'entry name')
refused('a null character in a name', bot(more=[('xQ.hfnn', b'x')]).replace(b'xQ.', b'x\0.'), 'entry name')
refused('33 entries', bot(more=[(f'e{i}', b'') for i in range(32)]), 'entries')
refused('an entry twice', zipped([('bot.json', b'{}'), ('bot.jsoQ', b'{}')]).replace(b'jsoQ', b'json'), 'twice')
refused('an entry that swells', bot(more=[('big.hfnn', bytes(50 << 20))]), 'too large once opened')
refused('three that swell together', bot(more=[(f'big{i}', bytes(7 << 20)) for i in range(3)]), 'too large once opened')
lies = bytearray(bot(more=[('big.hfnn', bytes(50 << 20))]))
at = lies.rindex(b'PK\x01\x02')
lies[at + 24:at + 28] = struct.pack('<I', 10)
refused('an entry that lies about its size', bytes(lies), 'big.hfnn')
refused('a huge bot.json', bot(raw=b'{"a": "' + b'x' * (1 << 20) + b'"}'), 'too large')
refused('a deep bot.json', bot(raw=b'[' * 100000), 'bot.json')
refused('a bot.json a little too deep', bot(lambda m: m.update(x=json.loads('[' * 20 + ']' * 20))), 'too deep')
refused('a field twice', bot(raw=b'{"format": "tfbot/1", "format": "tfbot/1"}'), 'twice')
refused('NaN', bot(raw=b'{"x": NaN}'), 'not finite')
refused('a number too large', bot(raw=b'{"x": 1e999}'), 'not finite')
refused('not an object', bot(raw=b'[]'), 'object expected')
refused('an endless whole number', bot(raw=b'{"x": ' + b'9' * 9000 + b'}'), 'bot.json')

refused('a name in small letters', bot(lambda m: m.update(name='scout')), 'bot.json.name')
refused('no version', bot(lambda m: m.pop('version')), 'bot.json.version')
refused('an empty version', bot(lambda m: m.update(version='')), 'bot.json.version')
refused('a version of seven', bot(lambda m: m.update(version='1234567')), 'bot.json.version')
refused('a version with a line break', bot(lambda m: m.update(version='1\n')), 'bot.json.version')
refused('no id', bot(lambda m: m.pop('id')), 'bot.json.id')
refused('hyperfold.x', bot(lambda m: m.update(id='hyperfold.x')), 'our own bots')
refused('co-op only', bot(lambda m: m.update(modes=['coop'])), 'versus')
refused('hidden characters in what is wrong', bot(lambda m: m.update(name='\u202e\x1b[31m' + 'x' * 5000)), 'bot.json.name')

for kind in ('tfbots.echo', 'wasm', 'hyperfold.search'):
    refused(f'kind {kind}', bot(brain(kind=kind)), 'never code')
refused('an unknown weight', bot(brain(kind='tfbots.search', params={'Luck': 1})), 'unknown weight')
refused('a weight out of its range', bot(brain(kind='tfbots.search', params={'Kill': 1e9})), 'outside')
refused('another brain version', bot(brain(kind='tfbots.search', version=2)), 'brain.version')
refused('a file not listed', bot(more=[('extra.bin', b'x')]), 'not listed')
refused('a file missing', bot(lambda m: m.update(files={'gone.hfnn': 'sha256:' + '0' * 64})), 'not an entry')
refused('a wrong hash', bot(lambda m: m['files'].update({'a.hfnn': 'sha256:' + '0' * 64}), {'a.hfnn': b'x'}), 'sha256')
refused('a network not there', bot(brain(kind='tfbots.neural', policy_net={'file': 'policy.hfnn'})), 'not listed')
refused('no network', bot(brain(kind='tfbots.neural')), 'needs its network')
refused('not a network', policy(b'hello there'), 'not an HFNN')
refused('a network cut short', policy(net((343, 8, 12))[:14]), 'cut short')
refused('parameters missing', policy(net((343, 8, 12), short=1)), 'its layers need')
refused('a giant network that is not there', policy(net((343, 60000, 60000, 12), short=343 * 60000 + 60000 + 60000 * 60000 + 60000 + 60000 * 12 + 12)), 'at most 2000000')
refused('a policy of 100 inputs', policy(net((100, 8, 12))), 'inputs')
refused('a parameter that is not a number', policy(net((343, 8, 12), value=float('nan'))), 'finite')
check(intake.check(value(net((130, 8, 1), 2, 3)))[1] is None, 'a value network passes')
refused('a value network with a policy\'s form', value(net((130, 8, 1))), 'value network')
refused('a value network with scale 0', value(net((130, 8, 1), 2, 3), 0), 'scale')

with tempfile.TemporaryDirectory() as t:
    (Path(t) / 'link').symlink_to('/etc/hostname')
    try:
        intake.read(Path(t) / 'link')
        check(False, 'a link is not followed')
    except OSError:
        check(True, 'a link is not followed')

print(f'{failures} failed')
sys.exit(1 if failures else 0)
