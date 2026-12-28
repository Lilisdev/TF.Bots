#!/usr/bin/env python3
"""style.py on made-up matches, without the game. Exit 0 when every check passes."""
import gzip
import os
import struct
import tempfile
from pathlib import Path

import style


def match(path, order, winner, middle_seat, frames=400):
    """One archer stands in the middle and opens the chest beside it, the other stays in a corner and picks an arrow up."""
    b = b'TFMATCH1' + bytes(16) + struct.pack('<i', 1) + b'\x050.3.0' + bytes([0, 0, 2])
    for i in range(2):
        b += bytes([i, 255, 2]) + struct.pack('<H', 0)
    b += struct.pack('<H', 1) + bytes(192) + struct.pack('<bH', winner, frames) + bytes([5, 0]) * (frames * 2)
    for t in range(0, frames, 4):
        late = t >= frames // 2
        for i in range(2):
            x, y, arrows = (160, 120, 3) if i == middle_seat else (20, 220, 4 if late else 3)
            b += struct.pack('<BhhhhBBBB', 1, x * 8, y * 8, 0, 0, 0, arrows, 0, 0)
        items = [] if late else [(True, 170, 120), (False, 24, 220)]
        b += bytes([1]) + bytes(11) + bytes([len(items)]) + b''.join(struct.pack('<?hh', c, x * 8, y * 8) for c, x, y in items) + struct.pack('<?hh', False, 0, 0)
    path.write_bytes(gzip.compress(b + struct.pack('<b4h', winner, *[int(i == winner) for i in range(4)])))
    os.utime(path, ns=(order, order))


def refused(duel, folder):
    try:
        style.compare((duel, folder))
    except SystemExit as e:
        return 'ERROR' in str(e)
    return False


def main():
    checks = []
    with tempfile.TemporaryDirectory() as tmp:
        folder, rounds = Path(tmp), []
        for pair in range(3):
            for side in (0, 1):
                # A is the one in the middle, on seat 0 then on seat 1; names go against the order of writing.
                who = 'a' if pair else 'b'
                match(folder / f'{9 - 2 * pair - side}.tfmatch', 1000 + 2 * pair + side, side if who == 'a' else 1 - side, side)
                rounds.append([str(pair), str(side), who, '410', 'level', '0'])
        n, out = style.compare(({'rounds': rounds}, folder))
        got = {name: (a, b, low, high) for name, a, b, _, low, high in out}
        middle, column, chests, arrows, gap, way, laps = [got[name] for name, _ in style.FIGURES]
        checks += [('three pairs', n == 3), ('A is in the middle, B is not', middle[:2] == (100, 0) and middle[2] > 0), ('columns', column[:2] == (0, 140)),
                   ('the chest is A\'s', chests[0] > 0 and chests[1] == 0), ('the arrow is B\'s', arrows[0] == 0 and arrows[1] > 0), ('the same gap for both', gap[0] == gap[1] and gap[2] == gap[3] == 0)]
        checks.append(('nobody moves, nobody turns', way[:2] == (0, 0) and laps[:2] == (0, 0)))
        # A square round the middle, twice; then the same way back.
        ring = [(60, 40), (260, 40), (260, 200), (60, 200)]
        corners = [ring[k % 4] for k in range(9)]
        twice = [(ax + (bx - ax) * i / 10, ay + (by - ay) * i / 10) for (ax, ay), (bx, by) in zip(corners, corners[1:]) for i in range(10)]
        there, back = (style.figures([([(True, x, y, 3), (True, 160, 120, 3)], []) for x, y in points], 0) for points in (twice, twice + twice[::-1]))
        minutes = len(twice) * 4 / 3600
        checks.append(('two turns are two turns', abs(there['laps'] * minutes - 2) < 0.05 and there['way'] > 0))
        checks.append(('there and back is no turn', back['laps'] * minutes < 0.05))
        checks.append(('borders wrap', abs(style.far((5, 10), (315, 230)) - math_hypot(10, 20)) < 1e-6))
        checks.append(('a wrong winner is refused', refused({'rounds': [[*rounds[0][:2], 'a', *rounds[0][3:]], *rounds[1:]]}, folder)))
        def lasting(frames, many=1):
            return {'rounds': [[*r[:3], frames, *r[4:]] if k < many else r for k, r in enumerate(rounds)]}
        # 400 updates recorded: a time orb makes them last less than 400 frames, never less than 200.
        checks.append(('a round slowed by an orb is read', not refused(lasting('300'), folder)))
        checks.append(('half a frame an update is the least', not refused(lasting('200'), folder) and refused(lasting('199'), folder)))
        checks.append(('a round far longer than its record is refused', refused(lasting('1001'), folder)))
        checks.append(('mostly slowed rounds are refused', not refused(lasting('300', 3), folder) and refused(lasting('300', 4), folder)))
        checks.append(('the last round may have no match', not refused({'rounds': [*rounds, ['3', '0', 'a', '50', 'level', '0']]}, folder)))
        checks.append(('two missing matches are refused', refused({'rounds': [*rounds, rounds[0], rounds[1]]}, folder)))
        checks.append(('a missing match before the end is refused', refused({'rounds': [rounds[1], *rounds]}, folder)))
        checks.append(('nor one before a last draw', refused({'rounds': [*rounds, rounds[0], ['9', '0', 'draw', '9', 'level', '0']]}, folder)))
        checks.append(('a draw has no match', style.compare(({'rounds': [['9', '0', 'draw', '9', 'level', '0'], *rounds]}, folder))[0] == 3))
        two = style.compare(({'rounds': rounds}, folder), ({'rounds': rounds}, folder))
        checks.append(('two duels add their pairs up, the same numbers being other pairs', two[0] == 6 and [r[:4] for r in two[1]] == [r[:4] for r in out]))
    for name, ok in checks:
        print(('ok   ' if ok else 'FAIL ') + name)
    print(f'{sum(ok for _, ok in checks)}/{len(checks)} checks passed')
    raise SystemExit(0 if all(ok for _, ok in checks) else 1)


def math_hypot(x, y):
    return (x * x + y * y) ** 0.5


if __name__ == '__main__':
    main()
