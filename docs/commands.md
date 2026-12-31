# How a bot gives its commands

The rule for every bot, whatever its brain (user, 30/12/2026).

1. **A bot prepares its commands ahead: 30 game frames at most.** Slot 1 is the next game frame, slot 30 the last one it may prepare. A game frame is a sixtieth of a second of the game's own time.
2. **Every game frame, the engine plays slot 1 and shifts the others**: slot 2 becomes slot 1, slot 30 is empty.
3. **A bot may change what it prepared at any time**, all of it or a part. What is already played is not taken back.
4. **The game never waits for a bot's computation.** It plays what is in slot 1, new or old.
5. **A bot that sometimes computes too long may always write from slot 2 on**: it leaves the next frame as it was, and has one more frame to think.

| Case | What the engine does |
|---|---|
| Commands computed for a frame already played | The prepared ones went on meanwhile. A move that starts late is played from its first button: a dodge or a shot is one press |
| Slot 1 is empty | The last buttons are held 6 frames, nothing pressed anew; then no button |
| A new round, or the archer comes back | Every slot is emptied |

## A bot that struggled

A frame is **late** when the bot was still computing as the engine took it. Over a match, `late share` = late frames / frames played.

The bot was then weaker than its rating. To change the rating of the person who played it, the bot counts for less, in proportion:

    rating counted = bot's rating - 600 x late share

A bot of 1600 late in 10 % of its frames counts as 1540; late all the time, as 1000. Beating it brings a little less, losing to it costs a little more. The bot's own rating does not change.

600 is 300 on the league's scale, twice as spread as Elo since 31/12/2026. 300 comes from a simulator (26/12/2026, 200 pairs): a bot late on every plan scored 18.5 % +- 3.9 against itself on time, about 260 Elo less, 310 at the most of that interval. It was not measured in the game.

What of this TF.BotLoader does today: [ADR 0015](adr/0015-thirty-frames-of-commands.md).
