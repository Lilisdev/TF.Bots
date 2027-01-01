# Training on received matches

`training/` (a program) and `training/improve.py` (the whole way). Lili's Search (the planner of ORACLE and the other search bots) weighs where a move ends with a small **value network**:
the chance that the enemy dies, and that the archer dies, within the next second. That network is what goes on learning.

1. **Read** the matches of two archers, without teams or variants. Each snapshot is an example from each side, its inputs made by the bots' own
   code; the answer is what happened within 60 updates. After the end of a round nobody won, nothing is known, so nothing is taught.
2. **Learn** from the published network on, held back towards it. One match in five, always the same ones, only judges.
3. **No candidate** without at least 50 matches, nor unless the judging matches are better foreseen (0.5 % at least).
4. **Play** whole matches in the real game, as Quick Play's: 100 against each shipped bot and 100 against the published bot itself (`tools/duel/replace.py`), levels drawn
   anew for each candidate.
5. **Publish** only if it beats the published bot, and does better than it against every other bot ([the rule](../tools/duel/README.md#replacing-a-bot)). The former release stays available.
   Until 28/12/2026 the rule was another one: a single duel, its whole 95 % interval above 50 %. The trainings below were judged by that one.

A duel is long: with `--work DIR --minutes 10`, `improve.py` stops after that long and the same command goes on later, with the same candidate and draws. It publishes
nobody if the published bot changed meanwhile.

Foreseeing better is not playing better: only the duel decides.

Checks: `dotnet run --project tests/Training.Tests`, `python3 tests/Training.Tests/improve_test.py`.

## The first whole training (26/12/2026)

ORACLE's network, 487 matches between bots, 84 of them only to judge. Its error on those fell from 0.10509 to 0.09539 (9 %). In the real game, against the
published ORACLE, 200 pairs: 149 rounds won, 141 lost, 110 drawn, 51.0 % (95 % interval 46.8 to 55.2). Not proven better, so nothing was published.
A smaller error on the judging matches did not show as strength; an effect of a few points would need far more pairs, or other matches, to be seen.

## The second training (27/12/2026)

Same method, 2,430 matches between bots (the first 487 and those of the [Elo table](elo.md)), 472 of them only to judge. The error on those fell from 0.21421 to
0.17340 (19 %; other judging matches than the first time, so the two errors do not compare). In the real game, against the published ORACLE of `ea4eb63`, 200 pairs:
161 rounds won, 142 lost, 97 drawn, 52.4 % (95 % interval 48.0 to 56.7), no round cut by the clock. Not proven better, so nothing was published.
This was the second candidate tried; each has its own duel, never prolonged.

**Why a smaller error did not win** (measured the same day with `Training look A.tfbot B.tfbot --matches DIR`, judging matches only, 60 updates ahead). "Order" is the
chance that a moment before the enemy's death gets a higher value than a moment before the archer's own (0.5: a guess). "Spread" is the standard deviation of the values,
which the search multiplies by a fixed scale.

| Network | Order, first 487 matches | Order, Elo matches | Spread, first / Elo |
|---|---|---|---|
| published ORACLE | 0.63 | 0.59 | 0.047 / 0.050 |
| first candidate | 0.75 | 0.59 | 0.063 / 0.082 |
| second candidate | 0.72 | 0.78 | 0.076 / 0.114 |

The candidates do order these moments better, and their values also weigh up to twice as much in the search. The duels do not tell these two effects apart, and the Elo
matches all have NOVA in them, which a network may simply learn to recognise as the loser. The cause is not known.

## The third training (27/12/2026): proven better

1,214 matches, 215 of them only to judge: ORACLE against WARDEN, BERSERK (now ZEALOT), SWIRL, QUIVER and itself, without NOVA, and the first 487. Three networks were trained,
which differ only by how far ahead they foresee (60, 120 and 240 updates). Before any of them existed, the rules were changed and fixed: 200 pairs prove a true
53 % only 27 times in 100, so one candidate alone plays 860 pairs (80 times in 100). It is chosen out of the game, by its order on the judging matches among good bots
(120 updates: 0.69, the published network 0.57), and its scale is set so that its values spread as the published network's (5,000 to 5,189.4).

In the real game, against the published ORACLE, both on `ea4eb63`, seed 122: 693 rounds won, 604 lost, 423 drawn, **52.6 % (95 % interval 50.5 to 54.6)**, none cut by
the clock. **Proven better, by a little.** It is the third candidate tried, each with its own duel.
**Its matches did not come through the server**: as for the first two trainings, the duel tool wrote them straight into the training folder. That a match sent by the game reaches
the server and is read by the training was checked apart, with single matches; no bot has yet been trained on matches received that way. Not told: which of the changes helped (matches, horizon, scale), nor
how it does against the other bots, people, or on a later version. ORACLE ships with it since (version edca5a), its look unchanged.

## The fourth training (28/12/2026): matches received by the server, no candidate

The first one whose matches all came the way a player's would: the game sent each round won to the TF.Bots server, on the same machine, and only what the server had kept was
used (`duel.py --send`). They were still played by bots, not by people: ORACLE (version edca5a) against WARDEN, BERSERK (now ZEALOT), SWIRL, QUIVER and itself, 100 pairs each,
seeds 171 to 175. 773 rounds were won and 727 matches received; the 46 others were not, most likely the last of each game, which closes without waiting. None is among those of
the third training.

Rules fixed before the first match: one candidate, trained from edca5a, 120 updates ahead, then 860 pairs against edca5a. 590 matches to learn from, 137 to judge. The error on
those went from 0.12744 to 0.12730 at best, 0.1 % less where 0.5 % is asked for: **no candidate, so no duel, and nothing was published**. Why is not known; that network had
already learned from matches of the same kind. At that point no bot trained on matches received by the server had been proven better.

## The fifth training (28/12/2026): matches received by the server, proven better

The same 727 matches received by the server, and no other, for WARDEN: it still had the network ORACLE left behind (version 2025b8). Rules fixed before: this one bot, one
candidate, 120 updates ahead, its scale set so that its values spread as before (5,000 to 4,538), then 860 pairs. 590 matches to learn from, 137 to judge: the error on those
went from 0.14809 to 0.12776.

In the real game, against the shipped WARDEN, seed 191: 608 rounds won, 492 lost, 620 drawn, **53.4 % (95 % interval 51.5 to 55.2)**, one round cut by the clock.
**Proven better, by a little: the first bot trained only on matches the game had sent to the server.** WARDEN ships with it (version e618fe), its look and weights unchanged.

What this does not say: the matches were played by bots on our own machine, not by people, and that server is not open. ORACLE had already gained by leaving that same network,
with other matches. It is the fifth training and the fourth candidate to play a duel. Not compared against the other bots or people.

## WARDEN's network in the other bots (28/12/2026): not proven, then stopped

ZEALOT, SWIRL and RUMBLE still have the network WARDEN left behind. Trained on the same matches from the same network, they would get WARDEN's: it was given to them as it is, with its
scale, and each was to play 860 pairs against its shipped version (seeds 211 to 213), by the rule of that time.

- ZEALOT (version 3.0.3, before its change of style): 766 rounds won, 708 lost, 246 drawn, 51.7 % (95 % interval 49.4 to 53.9), 9 rounds cut by the clock. **Not proven better**, so it
  keeps its network.
- SWIRL was stopped after 290 pairs and RUMBLE never began: the rule for replacing a bot changed that day. Nothing is concluded from them.

## ECHO: a player's matches first

Rule (user, 30/12/2026): **ECHO learns from people's matches before anything else.** Its shipped network did, and from nothing else: 383,276 moments of one strong player's
recorded matches to learn from, 73,306 to choose when to stop, 75,382 never shown, to judge. Whatever is done to it later starts from a network trained that way, and is
kept only if it still plays as that player does: the resemblance counts more than the wins.

## PROTEAN: a network that evolves

`training/protean.py`, [ADR 0016](adr/0016-protean.md).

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
- Tried in the real game (26/12/2026), stopped at its first step: ORACLE with two weights spoilt on purpose (`Death=-3000`, `LineThreat=0`) had to be
  proven weaker than ORACLE before learning. It was not: 46.2 % over 40 pairs (95 % interval 36.3 to 56.5). So nothing is known yet of what a bot learns in the game.
- Tried again the same day with three other starts, 20 pairs each (57.5, 36.2 and 43.8 %). The lowest (`Kill=500`, `WorstWeight=0`) was then played on 40 new
  pairs: 45.0 % (35.6 to 54.9), not proven weaker either, so it did not learn. The 36.2 % came from picking the lowest of three. Two or three weights at
  the end of their range do not weaken ORACLE enough to be seen in 40 pairs.
- Third trial, 27/12/2026, rules fixed before, never prolonged: one start, eight weights at the end of their range. It was weaker than ORACLE (40 pairs, seed 91:
  30.0 %, 95 % interval 20.8 to 41.1), so it learned against ORACLE for 200 pairs (seed 92; it learned from 316 of the 400 rounds). Then what it had become played the
  start it came from, 100 pairs on other draws (seed 93): 95 rounds won, 83 lost, 22 drawn, 53.0 % (45.9 to 59.9). **No progress is proven.** A gain of a few points is not
  ruled out: 100 pairs do not see it. While learning it scored 44.8 % (40.5 to 49.1) against ORACLE; those are other draws than the 30.0 %, and its weights changed all along, so the two do not compare.

## Two styles by settings alone, tried and not shipped (25/12)

ORACLE with other `Strat*` weights against ORACLE, 40 pairs each in the real game (seeds 61 to 64), the rules fixed beforehand:

| Style | Weights | Score | 95 % interval | What had to show | A against B |
|---|---|---|---|---|---|
| Centre | `StratPull` 3, `StratCentre` 1 | 43.8 % | 34.6 to 53.5 | time near the middle of the screen | 15.7 % against 19.6 (difference -13.6 to +5.7) |
| Thief | `StratPull` 3, `StratChest` 1, `StratArrow` 1 | 48.8 % | 38.8 to 58.8 | chests or arrows a minute | 3.1 against 2.9 (-1.5 to +2.0); 3.8 against 4.3 (-2.5 to +1.5) |

Neither style shows, so neither is shipped. A likely reason for the first, not checked: `StratCentre` goes to the cell quickest to reach from the others
(`BotMapInfo.Centre`), not to the middle of the screen that was measured.

## Cutting a dodge short to shoot, tried and not shipped (26/12)

ORACLE that may cut its dodge short to shoot at once, against ORACLE, in the real game: 100 pairs (seed 1401), the rule fixed beforehand (kept only if
the whole 95 % interval is above 50 %). 73 pairs won, 60 drawn, 67 lost: 51.5 %, 45.9 to 57.1. Not proven either way, so it is not shipped; the trial
was not extended. How often the bot used it was not counted.
