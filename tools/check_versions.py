#!/usr/bin/env python3
"""Checks that a bot's version number never has two contents, and goes up at each change, through the git history.

Usage: check_versions.py [--json OUT.json] [--since YYYY-MM-DD]
OUT.json lists each bot's versions, oldest first; "plays" is the same for versions that differ only by their look or their name,
so that their results can be counted together. Exit code 1 when a number is wrong (from --since on, 2026-12-27 by default:
before that date a few numbers were used twice, and they stay as they were published).
"""
import argparse
import hashlib
import io
import json
import subprocess
import zipfile
from pathlib import Path

PLACES = ('hyperfold-bots/bots', 'mod/bots', 'mod/Core/Pebble.tfbot', 'mod/Core/Default.tfbot')


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, check=True, cwd=Path(__file__).parent).stdout


def digest(*parts):
    h = hashlib.sha256()
    for p in parts:
        h.update(hashlib.sha256(p).digest())
    return h.hexdigest()[:12]


def history():
    bots, root = {}, git('rev-parse', '--show-toplevel').decode().strip()
    where = [f':(top){p}' for p in PLACES]
    # Along the main line only: a merged branch's own commits may hold files older than the line's (1/1, ECHO's branch).
    for line in git('log', '--first-parent', '--reverse', '--format=%h %cs', '--', *where).decode().splitlines():
        commit, day = line.split()
        for path in git('-C', root, 'ls-tree', '-r', '--name-only', commit, '--', *PLACES).decode().split():
            if not path.endswith('.tfbot'):
                continue
            z = zipfile.ZipFile(io.BytesIO(git('show', f'{commit}:{path}')))
            m, names = json.loads(z.read('bot.json')), sorted(z.namelist())
            # Saying the CPU it had all along changes nothing to how a bot plays (1/1): 300000 is what a search bot had without a word, and the others are not limited by it.
            # The server's histoire.py does the same.
            rules = m.get('rules')
            if rules and (rules.get('nodes_per_second') == 300000 or not m['brain']['kind'].endswith('.search')):
                rules = {k: v for k, v in rules.items() if k != 'nodes_per_second'} or None
            # Nor saying the reaction time it had without a word, 4 frames.
            reaction = None if m.get('reaction_ms') in (50, 67) else m.get('reaction_ms')
            plays = digest(json.dumps({**{k: m.get(k) for k in ('brain', 'modes')}, 'reaction_ms': reaction, 'rules': rules}, sort_keys=True).encode(), *(z.read(n) for n in names if n.endswith('.hfnn')))
            entry = {'version': m['version'], 'name': m['name'], 'plays': plays, 'content': digest(*(z.read(n) for n in names)), 'since': day, 'commit': commit}
            seen = bots.setdefault(m['id'], [])
            if not seen or seen[-1]['content'] != entry['content']:
                seen.append(entry)
    return bots


def wrong(bots, since):
    said = []
    for bot, versions in bots.items():
        for before, now in zip(versions, versions[1:]):
            if now['since'] >= since and now['version'] <= before['version']:
                said.append(f"{bot}: {now['version']} ({now['commit']}) does not come after {before['version']} ({before['commit']})")
    return said


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--json')
    p.add_argument('--since', default='2026-12-27')
    a = p.parse_args()
    bots = history()
    if a.json:
        Path(a.json).write_text(json.dumps(bots, indent=1) + '\n')
    bad = wrong(bots, a.since)
    print('\n'.join(bad) if bad else f'ok: {sum(map(len, bots.values()))} versions of {len(bots)} bots, no number with two contents since {a.since}')
    raise SystemExit(1 if bad else 0)
