# How strong the shipped bots are

Elo in the real game, NOVA held at 1000. Last Man Standing, one against one, 27/12/2026, TF.Bots at commit `691332b`.

Each bot, at three reaction times, played 50 pairs of rounds (a pair: one level, both seats; 100 rounds) against NOVA at 0 ms, all on the same 50 draws
(seed 61). The number of pairs was fixed before. 2,100 rounds, 53 of them drawn, none cut by the clock.

| Bot | 0 ms | 50 ms | 100 ms |
|---|---|---|---|
| SHIMMER | 1606 (1465 to 1921) | 1465 (1365 to 1606) | 1365 (1278 to 1496) |
| ORACLE | 1513 (1404 to 1729) | 1384 (1284 to 1533) | 1496 (1393 to 1678) |
| WARDEN | 1513 (1404 to 1678) | 1374 (1284 to 1513) | 1332 (1254 to 1438) |
| BERSERK | 1496 (1393 to 1678) | 1451 (1332 to 1678) | 1426 (1340 to 1554) |
| SWIRL | 1496 (1384 to 1678) | 1356 (1278 to 1480) | 1332 (1248 to 1438) |
| SYNAPSE | 1260 (1189 to 1356) | 1180 (1110 to 1266) | 1232 (1171 to 1325) |
| SLEDGE | 1189 (1122 to 1278) | 1130 (1063 to 1203) | 1088 (1014 to 1171) |
| NOVA | 1000 (fixed) | not played | not played |

In brackets, the 95 % interval.

- **Every bot is stronger than NOVA**, at each of the three reaction times.
- **The order of the first five is not known**: their intervals overlap widely. They win 87 to 98 % of the rounds against NOVA, too many for it to tell them apart.
  SYNAPSE and SLEDGE are below all five at 0 ms.
- SYNAPSE's guard against the level's dangers changed after these duels (`d72a0fe`): its three figures are those of the former one, not measured again yet.
- **What a reaction time costs one bot is not proven either**: the intervals of a row overlap, and ORACLE scores better at 100 ms than at 50, which is chance.
- Only duels against NOVA: a bot that beats NOVA by more may still lose to another. SWIRL and WARDEN, for instance, were even against each other (50.5 % of 100 pairs).
- Not a measure against people, nor of Headhunters, teams, three or four archers.

How it is worked out, and how to play it again: [tools/duel](../tools/duel/README.md), `duel.py` then `elo.py`.
