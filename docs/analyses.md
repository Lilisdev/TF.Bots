# Shared analyses

`TF.Bots.BotAnalysis` tells any bot about any archer, itself or an enemy. It proposes nothing and chooses nothing.
Call it from `IBotBrain.Decide`. No shipped bot uses it yet.

| Call | Answer |
|---|---|
| `Danger(level, archer, maxAge)` | `Risk`, the chance of dying within 60 frames, and the frames before an arrow, a possible shot, a stomp, the miasma or a moving block that crushes (`CrushIn`) |
| `Routes(level, archer, out age)` | the fastest way found to each closed chest and arrow on the ground, with the buttons that start it |
| `Chances(level, archer, out age)` | for each of those items: the chance that the archer takes it within two seconds, and that it gets it before every enemy |
| `Shots(level, shooter, target)` | the eight shots: does each hit, and how many of nine reactions it kills |
| `Facts(archer)` | height, distance from the centre, arrows, next arrow, dodge ready, on the ground, aiming |

## How accurate

Measured on recorded human 1v1 matches, never on a bot's wins.

- **Danger**: AUC 0.780 on 59 held-out matches (distance to the enemy alone: 0.707 on all the matches). When it says 2 / 8 / 35 / 71 %, archers die 2 / 11 / 33 / 71 % of the time. The model was designed while looking at all the matches; only its weights were fitted without the held-out ones.
- **Routes**: 1.4 % of the chests and 1.9 % of the arrows humans took were called out of reach; 18.8 % and 15.7 % were announced slower than the human did it.
- **Chances**, on held-out matches (56 to 58):
  - who gets an item that one of the two then takes: AUC 0.953 for chests (distance alone 0.919), 0.920 for arrows (0.879);
  - whether an archer takes an item within two seconds: AUC 0.870 for chests (distance alone 0.833), 0.832 for arrows (0.783).
- **Shots**: 12,010 human shots. The target dies 11 % of the time when the shot kills none of the nine reactions, 38 % when it kills all nine. Over distance and angle alone the gain is small and not proven (AUC +0.009, 95 % interval -0.003 to +0.020).
- **Facts**: no score is given. All together they named who dies first 54.3 % of the time, a gain that is not proven.

## Limits

- `Chances` says what humans do from there, wanting the item or not. It is not the success rate of a bot that decides to go.
- `Chances` has not been run in the game yet.
- Fitted and checked with two archers only. With more, `Danger` looks at every enemy and gives the risk of the worst one: how right that is was not measured. `Chances` adds up each enemy's odds against the archer for an item (three equals get a third each) and takes as much off the chance to take it; with one enemy the numbers are the fitted ones. Every enemy's ways are worked out, so its cost grows with their number (not measured).
- In the model only (`measure race 30 1`: every archer runs straight to the item, about 3,900 races a line), the chance of being first was, on average, 0.336 announced for 0.337 with two enemies and 0.253 for 0.253 with three. Looking at the most dangerous enemy only gave 0.366 and 0.294. Race by race it is no sharper: the squared error is the same (0.082 against 0.081, then 0.065 both). Not checked on human matches with more than two archers.
- `Danger` and `Shots` follow the moving blocks (32 frames ahead, then still). `Risk` was fitted without them, so `CrushIn` is given apart and not counted in it. For `Routes` and `Chances`, a block at rest at the end of those 32 frames is shut: no way goes through it (the proximity block apart, which opens by itself). A lift counts while the first script is in the air or on it. Not foreseen: a switch block or a crusher that changes later (the way is announced, or not, as the block is now; the answer is renewed twice a second), a moving platform further on, a block used as a floor after the first script. Only the fastest script of each step of the tables is kept, so a slower one that would pass a block is missed.
- These changes are checked without the game only. On 20,000 drawn moments with one enemy and no moving block, the answers are the same as before.
- `Routes` is worked out over several frames. On a level not seen before, the full tables take 596 slices of work on the median level, one slice per game frame (about 10 s at 60 frames a second), and 1,943 on the slowest; this is counted outside the game, not timed again since the right half is read from the left one. Until then only ways of about a second are found, and a third of the items humans took are called out of reach.
- In the model only (`measure routes 30 1`, 600 pairs for each of seven level shapes): of the ways announced, the model's archer does 88.5 % (corridors) to 99.6 % (jump-throughs). Of those done, 0.4 to 8.7 % take over 25 % and 10 frames longer than announced, but 18.8 % where there are jump-throughs.
- In the model only (`measure doors 30 1`, 3,915 pairs among shut blocks): 92.7 % of the announced ways are done with tables made around the blocks, 86.6 % with tables that ignore them. One item's table then takes 0.145 ms instead of 0.022 (medians, desktop .NET, busy server). Not checked in the game.
- Mean cost in interpreted .NET on a busy server (one match), per archer and call: `Danger` 0.7 ms, `Routes` 0.9 ms, `Shots` 0.7 ms, `Facts` 0.04 ms. The slowest single calls took 15, 21, 4 and 0.4 ms. No phone was measured.
- `Danger` can return an earlier answer (`maxAge`), but it ages fast: 10 frames old, its AUC falls from 0.779 to 0.717. Shorter ages were not measured. The default is a fresh answer.
- Tables of known levels are kept, so `Routes` may be ready at another frame when a match is played again.
