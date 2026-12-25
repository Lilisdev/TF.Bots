# Duels in the real game

`duel.py` makes two `.tfbot` files play rounds of Last Man Standing in the real game: its own rules, levels and chests, one update per 60 Hz
frame, nothing drawn. About 7 s a round on our small server (25/12/2026), one process.

- A **pair** is one level and one draw, played twice with the seats exchanged. The levels are drawn among all the Versus ones.
- The number of pairs is fixed before. A is called stronger only if the whole 95 % interval of its score is above 50 %.
- `--params-a Name=value` changes weights, `--reaction-a 50` the reaction time, `--preview chestrace` a trial of both.
- Plans are made on the game's own thread (`botsync`): the result does not depend on how fast the machine is.
- A round longer than three minutes is a draw; one that does not start stops the duel with an error.

Not the same as a match at home: no human, one round at a time (the first round's chests), two players, no variant.
