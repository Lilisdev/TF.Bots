# Shared analyses

`TF.Bots.BotAnalysis` tells any bot about any archer, itself or an enemy. It proposes nothing and chooses nothing.
Call it from `IBotBrain.Decide`. No shipped bot uses it yet.

| Call | Answer |
|---|---|
| `Danger(level, archer, maxAge)` | `Risk`, the chance of dying within 60 frames, and the frames before an arrow, a possible shot, a stomp or the miasma |
| `Routes(level, archer, out age)` | the fastest way found to each closed chest and arrow on the ground, with the buttons that start it |
| `Shots(level, shooter, target)` | the eight shots: does each hit, and how many of nine reactions it kills |
| `Facts(archer)` | height, distance from the centre, arrows, next arrow, dodge ready, on the ground, aiming |

## How accurate

Measured on recorded human 1v1 matches, never on a bot's wins.

- **Danger**: AUC 0.780 on 59 held-out matches (distance to the enemy alone: 0.707 on all the matches). When it says 2 / 8 / 35 / 71 %, archers die 2 / 11 / 33 / 71 % of the time. The model was designed while looking at all the matches; only its weights were fitted without the held-out ones.
- **Routes**: 1.4 % of the chests and 1.9 % of the arrows humans took were called out of reach; 18.8 % and 15.7 % were announced slower than the human did it.
- **Shots**: 12,010 human shots. The target dies 11 % of the time when the shot kills none of the nine reactions, 38 % when it kills all nine. Over distance and angle alone the gain is small and not proven (AUC +0.009, 95 % interval -0.003 to +0.020).
- **Facts**: no score is given. All together they named who dies first 54.3 % of the time, a gain that is not proven.

## Limits

- Fitted and checked with two archers only. With more, `Danger` looks at the nearest enemy.
- Moving blocks are not seen.
- `Routes` is worked out over several frames. On a level not seen before, the full tables take 596 slices of work on the median level, one slice per game frame (about 10 s at 60 frames a second), and 1,943 on the slowest; this is counted outside the game, not timed again in the browser since the right half is read from the left one. Until then only ways of about a second are found, and a third of the items humans took are called out of reach.
- Mean cost in the browser on our server (busy, one match), per archer and call: `Danger` 0.7 ms, `Routes` 0.9 ms, `Shots` 0.7 ms, `Facts` 0.04 ms. The slowest single calls took 15, 21, 4 and 0.4 ms. No phone was measured.
- `Danger` can return an earlier answer (`maxAge`), but it ages fast: 10 frames old, its AUC falls from 0.779 to 0.717. Shorter ages were not measured. The default is a fresh answer.
- Tables of known levels are kept, so two devices may get `Routes` at different frames: run the bot on one device.
