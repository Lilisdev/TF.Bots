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
