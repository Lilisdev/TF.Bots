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

Foreseeing better is not playing better: only the duel decides.

Checks: `dotnet run --project tests/Training.Tests`, `python3 tests/Training.Tests/improve_test.py`.
