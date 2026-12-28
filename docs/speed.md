# What a plan costs

`tests/BotCore.Tests` without the game: `bench SCENE PLANS ROUNDS [NETWORK.hfnn]`, the best of the last 3 rounds of 4, 2,000 drawn plans, ORACLE's network,
one enemy, one arrow. 25/12/2026, compiled .NET on a shared server (load about 3). The sum covers every score of every plan: the same sum, the same plans.

| Core | Tiles only | sum | 12 blocks | sum |
|---|---|---|---|---|
| before the lighter search (9dfcf54) | 0.386 ms | 61f8f4a7 | 0.557 ms | 3fc0af84 |
| lighter search (1a5af28) | 0.233 ms | 61f8f4a7 | 0.293 ms | 3fc0af84 |
| with the scenery's dangers (07315aa and after) | 0.248 ms | 61f8f4a7 | 0.392 ms | 0d469339 |

- The lighter search gives the same plans, bit for bit, on these draws.
- With the dangers, the plans are the same on tiles alone. They differ with blocks, as meant: shots now stop on them.
- Not a measure of a phone, nor of the game: there the rest of the game and an interpreter count too.

## Arrows that home, and what pays for them

Every arrow homes a little: an arrow in flight is flown again at each place the archer may be. `bench` counts the processor's instructions
(`Counter.cs`), which hardly change with what else the server does. 26/12/2026, compiled .NET, ORACLE's network, tiles alone, 12 blocks, more blocks
with coals and ice, or a bolt shot by the enemy, each with 0, 4 and 12 arrows; 300 plans, beside the version before the arrows homed.

| Core | mean of the 12 | worst |
|---|---|---|
| arrows flown once for all runs, steps kept | 1.036 | 1.14 |
| and the network's scores kept | 0.916 | 1.03 |

- The arrows still cost more than before. What pays for them: 47 to 62 % of the network's scores in a plan were asked twice with the very same inputs.
- Same plans with and without the kept scores: 9,000 drawn ones, bit for bit.
- Instructions are not a time. Not a phone, nor the game.

Timed (`versus`: both builds in one process, asked for the same drawn plan one just after the other; a plan's time is the best of 8 passes; 300 plans
a scene, 10 runs with other plans each, 26/12/2026, loaded server), beside the version before the arrows homed:

| | mean of the 12 scenes (98.75 % interval) | worst scene (median of the runs) |
|---|---|---|
| that version against a copy of itself | 0.999 (0.991 to 1.006) | 1.01 |
| arrows that home, with the network's scores kept | 0.926 (0.919 to 0.933) | 1.05 (a bolt shot by the enemy, 12 arrows) |

- Less time on average, not everywhere: 0.79 to 0.81 with no arrow in flight, 0.98 to 1.05 with 12.
- The fourth timed trial. Two lighter versions before this one failed the same limits. This one failed them too with the former way of timing,
  too noisy to tell (0.990, 0.869 to 1.128); the rule of this trial was written before it was run.
- Desktop .NET without the game. Not a phone.

## The warning

MAY BE SLOW ON THIS DEVICE, in orange, on the line of a seat's bot in TF.Bots' options. It never forbids anything.

- A bot that searches is tried while its line is shown: plans on made-up moments, beside the menu. Slow: the median of its last 20 plans is above 3 ms,
  after 60 plans and 3 s at least (.NET's code is slow until compiled for good). Fast enough is said as soon as 20 plans show it.
- SYNAPSE, ECHO and other mods' bots are timed when they play: the warning shows from the next visit on. Nothing is kept between two starts.
- NOVA never has it: 59 pictures a second on the phone where ORACLE fell to 11 at times (25/12/2026).
- 3 ms lies between a PC (0.3 to 0.6 ms) and that phone (4 to 13 ms, measured before plans went to another core). The trial's own plans, on our
  loaded server (26/12/2026, three runs in turn, medians once warm): 0.4 to 0.9 ms in compiled .NET, 4.8 to 13.5 ms in the interpreted WebAssembly
  engine .NET has for browsers. The shipped search bots are on one side of 3 ms or the other, none between. The warning was not tried on a phone.
- The co-op bot of Quest and Dark World is not chosen anywhere, so it has no warning, though two of them are slow on that phone (11 to 18).

## Two co-op bots in the real game

`tests/e2e/coop.py`: the first Quest played by two bots, 3,600 updates of the game a run, desktop .NET on a shared server (load 4 to 5), 25/12/2026.

| Plans | mean of an update | 99 % | worst |
|---|---|---|---|
| on the game's thread | 0.48, 0.45 ms | 2.88, 2.69 ms | 76, 63 ms |
| on another core | 0.43, 0.46 ms | 2.60, 3.06 ms | 109, 79 ms |

- Made twice, once on each thread: 1,080 plans, the same each time.
- No gain can be read here: a plan takes about 1 ms on this machine. It took 10 to 20 ms on a phone, where this has not been measured.
- The worst updates were not the plans but the first reading of the level, mostly .NET compiling code on its first use.

That first reading is now made in nine parts while the archers cannot move yet, the first plan too. Worst update once the bots move, 5 matches
of 20 s each, in turn, load 3 to 8:

| | worst update once the bots move |
|---|---|
| on the game's thread, nothing made ready | 58, 60, 61.5, 62, 122 ms |
| on another core, made ready | 5.8, 6.2, 10.1, 11.0, 12.5 ms |

- **Not reproduced in longer matches** (40 s, one each, load 4 to 8, the same evening): worst update once the bots move 68 ms on another core and made
  ready, 85 ms in the run that makes every plan twice, 78 ms on the game's thread with nothing made ready.
  - The 68 ms one: 48 ms of .NET compiling code on its first use, later in the match than the first plan.
  - The 85 ms one: no compiling and no collection; its cause is not known (the machine was shared).
  - The bot's own share did shrink there: worst reading 15 ms instead of 51, worst plan 10 ms instead of 35. One match each: not a proof.
- The level's first two updates still take 28 to 142 ms, bots or not made ready: nobody can move yet.
- Both changes are compared together, on .NET for desktop. An interpreter compiles nothing: a phone's gain may differ, and is not measured.

## Two of the same bot in Versus, in the real game

`tests/e2e/versus_time.py`: 1,800 updates once the bots move, one match a bot, desktop .NET on a shared server (load 4 to 6), 25/12/2026.

| Bot | median of all updates | 99 % | worst once the bots move |
|---|---|---|---|
| NOVA | 0.17 ms | 2.1 ms | 5.2 ms |
| WARDEN | 0.25 ms | 3.0 ms | 14.0 ms |
| SLEDGE | 0.22 ms | 3.2 ms | 14.7 ms |
| SYNAPSE | 0.20 ms | 3.1 ms | 15.3 ms |
| SHIMMER | 0.26 ms | 2.6 ms | 17.7 ms |
| ZEALOT (then BERSERK) | 0.24 ms | 2.2 ms | 19.0 ms |
| SWIRL | 0.26 ms | 3.6 ms | 20.0 ms |
| ORACLE | 0.24 ms | 2.7 ms | 30.0 ms |

- One match each: the worst ones are single events, mostly code compiled on first use, not a ranking of the bots.
- A frame lasts 16.7 ms. Not a phone.

## Plans every 2 or 4 frames (trial, off)

`TFBOTS_PREVIEW=replan2` or `replan4` (every search bot), `replan4:ID` (that kind alone). A plan is still made at once when a flying arrow
appears or goes, or the running move ends. It changes what the bot does. A bot's strategy counts plans, not frames: with `StratPull` above 0
it also thinks less often.

`tests/e2e/versus_time.py`, ORACLE against ORACLE, 40 s of play a match, plans on the game's own thread (`botsync`), in turn, desktop .NET on a
shared server, 25/12/2026. **Not proven**: 3 or 4 matches a setting, fewer than the 5 asked for (played again below).

| A plan every | matches | median of an update | 99 % | mean | updates over 16.7 ms |
|---|---|---|---|---|---|
| frame | 4 | 0.26 ms | 2.83 ms | 0.60 ms | 2 of 9,600 |
| 2 frames | 3 | 0.24 ms | 2.58 ms | 0.54 ms | 0 of 7,200 |
| 4 frames | 3 | 0.24 ms | 2.57 ms | 0.51 ms | 0 of 7,200 |

- Median and 99 %: the median of the matches' own. The whole update of the game, two bots.
- The two slow updates hold no .NET compiling.
- Per second of play (60 means): 36, 32 and 31 ms.
- Not a phone: nothing here says the game holds 55 images a second on one.

**Played again on 27 and 28/12/2026**, on `6ce7ff8` (ORACLE's former network on both sides), with the rules fixed before: 5 matches a setting in turn for the time, 240
pairs of rounds a setting for the strength, against ORACLE planning at every frame.

| A plan every | mean time of an update, against every frame (97.5 % interval) | score in duels (95 % interval) |
|---|---|---|
| 2 frames | x 0.68 (0.54 to 0.86) | 52.1 % (48.2 to 56.0) |
| 4 frames | x 0.57 (0.39 to 0.83) | 50.9 % (47.2 to 54.7) |

- Both are proven faster on average on this computer, and both pass the rule for strength: the whole interval above 45 %. Neither is proven stronger, nor exactly as strong.
- The slowest updates did not visibly change: the 99 % (1.7 to 2.8 ms against 1.9 to 2.1) and the updates over 16.7 ms (0 or 1 a match) were not judged, too few matches.
- By the rule, `replan2` is the one to propose for slow devices. **It stays off**: the gain on a phone is not measured, and only ORACLE was tried.

## Warm-up of the search bots

While the archers are frozen at a round's start, a search bot reads the level and makes up to 3 plans on its thread, thrown away. Since 25/12 it
keeps nothing of them: a second search makes them, the level is read without recording the blocks' positions or the miasma's start, the maps
read then are dropped, and the platform planner tried is a throwaway one. Before, the plans after it could differ from those without it.
`botcold` turns it off. That the decisions are now the same, and what it gains, is **not yet tried in the game**.

## The map of moves, made on the bot's thread

A search bot's map of moves is made a share at each plan, over about 2,200 plans on a new level. That share was made on the game's thread; it is
now made on the bot's. `tests/e2e/versus_time.py`, SHIMMER against itself in the real game, 40 s a match, 5 rounds of the two versions in turn, the
rule fixed beforehand (faster if the 95 % interval of the ratio of the mean update, round by round, is under 1). 27/12/2026, desktop .NET on a busy
shared server.

| Round | mean before | mean after | updates over 16.7 ms, before | after |
|---|---|---|---|---|
| 1 | 1.39 ms | 0.79 ms | 38 | 11 |
| 2 | 1.26 ms | 0.78 ms | 13 | 9 |
| 3 | 1.28 ms | 1.13 ms | 20 | 10 |
| 4 | 2.06 ms | 0.77 ms | 52 | 9 |
| 5 | 2.21 ms | 1.69 ms | 27 | 29 |

- Mean update: x 0.616 (0.410 to 0.927). **Faster, proven.** The slow updates are shown, not judged.
- A first round, cut by its time limit, was thrown away before the five; it is not counted.
- Not a phone. That this was what slowed the start of a match on one is not proven.
