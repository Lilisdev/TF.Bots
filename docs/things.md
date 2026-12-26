# Arrows, chests and what they hold: the game's rule, and what each bot does with it

Read in the game's code (decompiled), then in the mod. Dangers, blocks and floors: [decor.md](decor.md).

**Search**: ORACLE, its styles, SHIMMER, every `tfbots.search` file. **NOVA**: ebe1kenobi's brain, its choices kept as its author wrote them.
**SYNAPSE**, **ECHO**: networks, their inputs fixed when they were trained. **Co-op**: the Quest and Dark World brain.
"Seen": by its rule. "Approx.": seen, not by its rule. "No": ignored. **Bold**: changed on 25/12 (before: in brackets).

## Arrows

Every arrow homes before gravity takes it (25 frames): toward an archer in sight within 70 px and 40 degrees, 2 degrees a frame. A shot
at an enemy within 36 px and 65 degrees of the aim goes straight at it.

| Arrow | The game | Search | NOVA | SYNAPSE | ECHO | Co-op |
|---|---|---|---|---|---|---|
| Any: jump-throughs | stops an arrow that comes down on it, lets it up | seen since 26/12 (all went through); not tried in the game yet | not checked | its inputs (danger grid, chances to kill): through, as when it learnt; its guard: seen | not checked | seen since 26/12 |
| Any: homing, aim lock | above | **seen** for arrows in flight; its own and the enemy's next shots get the aim lock, not the homing (straight) | straight | straight | learnt from matches | straight |
| Normal | 4 px a frame | seen | approx. | seen | seen | seen |
| Bomb, super bomb | goes off 50 frames after the shot, a dodge does not save | seen | approx. | **guarded** (a plain arrow) | seen, **guarded** | a plain arrow |
| Laser | 5 px a frame, 8 bounces, homes by 1 degree | seen | erratic | a plain arrow | kind seen | a plain arrow |
| Bramble | where it sticks, brambles hurt after 28 frames | **seen while they grow** (unseen for 20 frames, then deadly) | approx. | no | seen | a plain arrow |
| Drill | through one wall at 1.2 to 3 px a frame, out at 4 for 15 frames | **seen** (3 px at once) | approx. | not while in a wall | kind seen | a plain arrow |
| Bolt | no gravity, turns at right angles toward who it sees, not in its first 6 frames | **seen** (through walls, at once) | a plain arrow | a plain arrow | kind seen | a plain arrow |
| Feather | 6 px a frame, no gravity, homes by 3 degrees | seen | a plain arrow | a plain arrow | kind seen | a plain arrow |
| Trigger | goes off when its archer presses the detonator | its own set off (`BotTriggers`, all bots in Versus); an enemy's: a plain arrow (decor.md) | the same | the same | the same | a plain arrow |
| Prism | kills; who catches it in a dodge is caged for 2 s | **seen** (thought it harmless, its own too) | erratic | a plain arrow | kind seen | a plain arrow |
| Toy (variant) | hurts nobody | **not feared**; shot like any other | feared | feared | feared | feared |

An arrow to pick up: a lit bomb, a spent bramble arrow and an armed trigger arrow cannot be taken; one in a body can. **Search,
NOVA, SYNAPSE, ECHO and co-op go by that** (they walked to the lit bomb). Bodies: search, NOVA, SYNAPSE, co-op.

## Chests

| Chest | The game | Search | NOVA, SYNAPSE, ECHO | Co-op |
|---|---|---|---|---|
| Normal, special | opened by touch or by an arrow | goes to a closed one, the nearest; an arrow is not thought to open it or to stop there | no | goes |
| Big, bottomless | by touch only; three things, or one after another | the same; what comes out next, once it is out | no | goes |
| Bomb chest (variant) | opens by itself, a bomb in it | **left alone** (went to it) | no | **left alone** |
| Not there yet, appearing (30 frames) | | no | no | no |

What a closed chest holds is not read: a player does not know it either.

## What comes out

| Thing | The game | Search | NOVA, SYNAPSE, ECHO | Co-op |
|---|---|---|---|---|
| Arrows (+2 of a kind) | not taken by a full quiver, except special ones | goes, **unless the game would not give it** (stood on it) | no | goes |
| Shield | one hit; a dodge then catches nothing | goes, **unless it has one** (stood on it). Its own is not counted on; the enemy's is not seen: the shot that breaks it is thought a kill | no | goes, unless it has one |
| Wings | flaps, glides, no wall jump | goes, **unless it has some; seen** in its own moves and the enemy's | **SYNAPSE's guard** | goes, unless it has some |
| Speed boots | runs 1.4 times as fast | goes, **unless it has some; seen** | **SYNAPSE's guard** | goes, unless it has some |
| Mirror | hard to see | goes, **unless it has one**; a bot sees a hidden archer all the same | sees it | goes, unless it has one |
| Dark orb | darkness | goes; sees in the dark | sees in the dark | goes |
| Time orb, chaos orb | half speed for 300 to 360 frames of the game | goes; searches at full and at half speed, **in between too** (simpler rules for a second) | plays | goes |
| Lava orb | lava from the borders | goes; the lava is seen (decor.md) | lava: decor.md | lava seen |
| Space orb | the picture scrolls, nothing else moves | goes | - | goes |
| Bomb | goes off 70 frames after its chest is opened, 35 px around, a dodge does not save | **seen** (no) | **seen**; the networks by the guard (no) | **seen** |
| Gem | Trials only | - | - | - |

## Not done, by what it is likely to cost

1. A shield, on either side. 2. The homing of the shots a search plans. 3. An arrow opens a chest, and stops
there. 4. The networks' inputs: only a new training gives them the kinds of arrows. 5. NOVA goes to no chest: its author's choice.
6. An archer just hit has 3 frames to dodge and catch the arrow. No bot does it on purpose: it would be a perfect reflex, a player's to decide.

## Checks

- Without the game: `tests/BotCore.Tests` (`Things.cs`), and `mutate.py` beside it.
- In the model, ORACLE knowing the arrows' rules against ORACLE as it was: `dotnet run --project tests/BotCore.Tests -- arrows Normal,Prism 200 1`.
  800 rounds a kind, those decided: prism 240 won, 9 lost; no difference shown for normal (31, 26), bolt (105, 102), drill (28, 19) and laser
  (142, 162; p 0.28). The model, not the game.
- In the game: `tests/e2e/things.py`. `TFBOTS_BOT_CHECK=1` flies each arrow beside the real one and works out each archer's next frame.
