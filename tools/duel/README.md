# Duels in the real game

`duel.py` makes two `.tfbot` files play rounds of Last Man Standing in the real game: its own rules, levels and chests, one update per 60 Hz
frame, nothing drawn. About 7 s a round on our small server (25/12/2026), one process.

- A **pair** is one level and one draw, played twice with the seats exchanged. The levels are drawn among all the Versus ones.
- The number of pairs is fixed before. A is called stronger only if the whole 95 % interval of its score is above 50 %.
- `--params-a Name=value` changes weights, `--reaction-a 50` the reaction time, `--preview chestrace` a trial of both.
  Racing for the central chest (`chestrace`) stays off: ORACLE with it against ORACLE, 200 pairs, 49.8 % (95 % interval 45.4 to 54.1), 27/12/2026.
- Plans are made on the game's own thread (`botsync`): a slow machine does not make a bot late.
- **The same seed gives the same rounds** since 26/12/2026: three pairs of ORACLE against NOVA played twice, the 6 rounds were the same step by step
  (on one machine; no other bots were tried). Before, none was: the game draws the archers' places, the treasures and the way the spiked balls turn on
  the clock, and the tool now fixes those draws. Playing a pair again therefore proves nothing new: take another seed. Duels played before that date
  cannot be replayed.
- `--keep DIR --minutes 10` plays a long duel in several runs: each part is kept, the same command again goes on, no score is told before the end.
  Parts of another build, other weights or other draws are refused. Checks: `python3 tools/duel/duel_test.py`.
- `--learn` (with `--keep`): A learns the weights its file lists, from round to round and part to part, as a learning bot does at home; its score is
  then that of a bot still trying things. To know what it gained, play `KEEP/LAST.live/duel.a/current.tfbot` against the file it began as, on other draws.
- `--send DIR`: the game sends each round won to the TF.Bots server, as a player's game does after a yes. The real server runs on this machine meanwhile, with DIR as
  its data and a higher hourly limit; the tool says how many matches it received. The last ones of a game may be lost: it closes without waiting. Build `server` first.
- A round longer than three minutes is a draw; one that does not start stops the duel with an error.

Not the same as a match at home: no human, one round at a time (the first round's chests), two players, no variant.

## Replacing a bot

A shipped bot is replaced by its new version only by this rule (28/12/2026), which `replace.py --old OLD.tfbot --new NEW.tfbot --bots hyperfold-bots/bots --keep DIR` plays:

- Whole matches as Quick Play's (`duel.py --matches 5`): Last Man Standing, a tower to the first to 5 rounds, the match to the first to 2 towers, each tower drawn, the tournament's rules.
- 100 matches (50 pairs, seats exchanged) of the new version against each other bot of the folder, and against the old version. The old version plays the others too, on the same draws.
- The new one replaces the old one if it scores more than half against it, **and** more than the old one did against every other bot. Equal is not better, except when both won everything.

It stops at the first bot against which this fails: the answer is no already. 100 matches tell a small gain from chance badly: against one bot, an equal version does better about once in two.
All the bots together make it rare for an equal version, and hard for one that is only a little better.

## The league's games

"A bot in the league must have at least 100 games versus any other bot in the league" (user, 2 January 2027). A game is a round of `duel.py`, half of them with the seats exchanged, both bots
at 4 frames of reaction time (0 for a bot rated at 0 only). A new bot, or a version that plays otherwise, plays its 100 games against each of the others. All the pairs go forward together,
20 games at a time; the number is fixed before and no series is stopped for its score.

## Elo

`elo.py ORACLE:RUMBLE:d1.json "ORACLE 50 ms:RUMBLE:d2.json" ...` turns finished duels into a table: no bot has a fixed rating, 1000 is their average (`--average A,B`: the average of these). It takes duels of the
real game only, refuses an unfinished one or bots no duel links together, and gives a 95 % interval. Checks: `python3 tools/duel/elo_test.py`.
The table is in [docs/elo.md](../../docs/elo.md). The Elo is that of these duels (two bots, one round at a time), not of a match against people.

## Style

`style.py DUEL.json RECORDS [DUEL.json RECORDS]...` tells what each bot did in a duel played with `--record RECORDS --out DUEL.json`: time near the middle, chests opened,
arrows picked up, distance from the other. Checks: `python3 tools/duel/style_test.py`.
