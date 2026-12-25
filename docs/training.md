# Training on received matches

`training/` (a program) and `training/improve.py` (the whole way). ORACLE's search weighs where a move ends with a small **value network**:
the chance that the enemy dies, and that the archer dies, within the next second. That network is what goes on learning.

1. **Read** the matches of two archers, without teams or variants. Each snapshot is an example from each side, its inputs made by the bots' own
   code; the answer is what happened within 60 updates. After the end of a round nobody won, nothing is known, so nothing is taught.
2. **Learn** from the published network on, held back towards it. One match in five, always the same ones, only judges.
3. **No candidate** without at least 50 matches, nor unless the judging matches are better foreseen (0.5 % at least).
4. **Duel** in the real game against the published bot (`tools/duel`), the number of pairs fixed before, levels drawn anew for each candidate.
5. **Publish** only if every pair was played and the whole 95 % interval is above 50 %. About one useless candidate in forty still passes by chance:
   the former release stays available, and the next duels are played against the new one.

A duel is long: with `--work DIR --minutes 10`, `improve.py` stops after that long and the same command goes on later, with the same candidate and draws. It publishes
nobody if the published bot changed meanwhile.

Foreseeing better is not playing better: only the duel decides.

Checks: `dotnet run --project tests/Training.Tests`, `python3 tests/Training.Tests/improve_test.py`.

## Learning at home, from one player's matches

A `.tfbot` may also learn its search weights by itself ([tfbot.md](tfbot.md), "Learning the search weights"). **No shipped bot does.** What to expect of it,
from a model only (25/12/2026: made-up bots whose strength falls with the distance to their best weights, 1,000 draws each; not the game):

| Weights learned | Shipped this far under its best | Mean change after 48 / 200 / 1,000 matches | Weaker than shipped after 200 |
|---|---|---|---|
| 2 | 30 Elo | +6 / +12 / +21 | 17 % |
| 2 | 150 Elo | +36 / +87 / +135 | 2 % |
| 5 | 30 Elo | 0 / -1 / +6 | 46 % |
| 5 | 150 Elo | +12 / +37 / +88 | 11 % |

- A bot already well tuned gains next to nothing in the matches one person plays, and may lose a little. Few weights, badly tuned, is where it helps.
- A guard was modelled too: half of the matches with the shipped weights, the learned ones kept only when they score clearly better. The bot is then weaker in 0 to 4 %
  of the draws after 200 matches, but nearly all the gain is gone too (+0 to +11). It is not written in the mod.
- So the way to better bots is the server's: many players' matches, then a duel.

## Two styles by settings alone, tried and not shipped (25/12)

ORACLE with other `Strat*` weights against ORACLE, 40 pairs each in the real game (seeds 61 to 64), the rules fixed beforehand:

| Style | Weights | Score | 95 % interval | What had to show | A against B |
|---|---|---|---|---|---|
| Centre | `StratPull` 3, `StratCentre` 1 | 43.8 % | 34.6 to 53.5 | time near the middle of the screen | 15.7 % against 19.6 (difference -13.6 to +5.7) |
| Thief | `StratPull` 3, `StratChest` 1, `StratArrow` 1 | 48.8 % | 38.8 to 58.8 | chests or arrows a minute | 3.1 against 2.9 (-1.5 to +2.0); 3.8 against 4.3 (-2.5 to +1.5) |

Neither style shows, so neither is shipped. A likely reason for the first, not checked: `StratCentre` goes to the cell quickest to reach from the others
(`BotMapInfo.Centre`), not to the middle of the screen that was measured.
