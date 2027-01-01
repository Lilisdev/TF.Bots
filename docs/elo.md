# How strong the shipped bots are

NOVA, by ebe1kenobi, was the yardstick of this measure (it was out of TF.Bots from 0.3.2 to 0.4.28, and is back as a ported .tfbot since then). The figures here stay as they were measured; BOT LEAGUE's ratings are in bot-league/ranks.json.

Elo in the real game, NOVA held at 1000. Last Man Standing, one against one, 27/12/2026, TF.Bots at commit `691332b`; TRACE at `d72a0fe`.

Each bot, at three reaction times, played 50 pairs of rounds (a pair: one level, both seats; 100 rounds) against NOVA at 0 ms, all on the same 50 draws
(seed 61). The number of pairs was fixed before. None of the 2,100 rounds was cut by the clock. TRACE's guard against the
level's dangers changed afterwards (`d72a0fe`), so it played its three duels again, the same way on 50 other draws (seed 141): its row is that of the new duels.

| Bot | 0 ms | 50 ms | 100 ms |
|---|---|---|---|
| QUIVER | 1606 (1465 to 1921) | 1465 (1365 to 1606) | 1365 (1278 to 1496) |
| ORACLE | 1513 (1404 to 1729) | 1384 (1284 to 1533) | 1496 (1393 to 1678) |
| WARDEN | 1513 (1404 to 1678) | 1374 (1284 to 1513) | 1332 (1254 to 1438) |
| ZEALOT (then BERSERK) | 1496 (1393 to 1678) | 1451 (1332 to 1678) | 1426 (1340 to 1554) |
| SWIRL | 1496 (1384 to 1678) | 1356 (1278 to 1480) | 1332 (1248 to 1438) |
| TRACE | 1243 (1162 to 1332) | 1243 (1171 to 1332) | 1212 (1150 to 1297) |
| RUMBLE | 1189 (1122 to 1278) | 1130 (1063 to 1203) | 1088 (1014 to 1171) |
| NOVA | 1000 (fixed) | not played | not played |

In brackets, the 95 % interval.

- **Every bot is stronger than NOVA**, at each of the three reaction times.
- **The order of the first five is not known**: their intervals overlap widely. They win 87 to 98 % of the rounds against NOVA, too many for it to tell them apart.
  TRACE and RUMBLE are below all five at 0 ms.
- TRACE's new guard shows no change in strength: 1260, 1180 and 1232 before it, well inside the new intervals. A small change would not be seen.
- ORACLE has a new network since (version edca5a): its row is that of the former one, not measured again. Against that one the new network scored 52.6 % of 860 pairs ([training.md](training.md)).
- So has WARDEN (version e618fe): its row is that of the former network. Against that one the new one scored 53.4 % of 860 pairs.
- **What a reaction time costs one bot is not proven either**: the intervals of a row overlap, and ORACLE scores better at 100 ms than at 50, which is chance.
- Only duels against NOVA: a bot that beats NOVA by more may still lose to another. SWIRL and WARDEN, for instance, were even against each other (50.5 % of 100 pairs).
- Not a measure against people, nor of Headhunters, teams, three or four archers.

How it is worked out, and how to play it again: [tools/duel](../tools/duel/README.md), `duel.py` then `elo.py`.
