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

- The level's first two updates still take 28 to 75 ms, bots or not made ready: nobody can move yet.
- Both changes are compared together, on .NET for desktop. An interpreter compiles nothing: a phone's gain may differ, and is not measured.
