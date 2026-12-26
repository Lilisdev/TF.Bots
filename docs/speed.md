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
| BERSERK | 0.24 ms | 2.2 ms | 19.0 ms |
| SWIRL | 0.26 ms | 3.6 ms | 20.0 ms |
| ORACLE | 0.24 ms | 2.7 ms | 30.0 ms |

- One match each: the worst ones are single events, mostly code compiled on first use, not a ranking of the bots.
- A frame lasts 16.7 ms. Not a phone.
