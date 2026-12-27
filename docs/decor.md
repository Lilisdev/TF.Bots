# What a level does to an archer, and what each bot sees of it

Nothing here goes by the tower's name: what is in the level is read, on any map, the editor's and mods' included. Rules read in the
game's code (decompiled, the constants of Spikeball, Icicle, Orb, Lava and Player's jumps checked again in the game's IL).
Counts: the 192 Versus levels of the game (Dark World included), things / levels that have some.

"Search": ORACLE, its styles and every `tfbots.search` file. NOVA: ebe1kenobi's brain. SYNAPSE (a policy network) and ECHO look through
inputs fixed when they were trained: they have no input for a danger, only the blocks below. Both are stopped short of one
(`NeuralGuard`, below).

| In the level | Count | What it does | Search before | Search now | NOVA now |
|---|---|---|---|---|---|
| Tiles | all | wall | yes | yes | yes |
| Blocks: moving platform 5/5, crusher (ShiftBlock) 18/10, sensor 12/10, cracked platform 44/15, cracked wall 156/31, crumble 150/12, switch 52, moonglass 33/13, proximity 25/11; editor or mods only: granite, crumble wall, chalice pad, prism block | | wall; crushes, carries | the first 16; not across a border; a constant speed; the shots it simulated went through them | all; across borders; crushers and sensor blocks by their own motion; they stop its shots, blasts and lines of fire | yes, where they are (as before) |
| Jump pad | 88/42 | a jump at 4.3 instead of 3.2 | a plain block | yes | a block |
| Spikeball | 3/3 | kills; throws a dodging archer | no | yes, its circle | yes (16 frames ahead) |
| Exploding spikeball | (one of the 3) | kills a dodging archer too | no | yes; not the blast on others | yes |
| Orb 29/10, exploding orb 17/6 | | hanging: bounces who touches it, then falls and kills under it; the exploding one blasts | no | yes: bounce, fall, blast | falling: yes, and its blast; hanging: no |
| Icicle | 32/12 | touched, falls 15 frames later and kills under it | no | yes once touched; not that touching it drops it on others | yes |
| Lava (orb, variant) | | kills at the borders (15 px); throws a dodging archer | no | yes | yes |
| Hot coals | 16/10 | throw up at 2.24 (2.88 with JUMP) | no | yes | no |
| Ice 36/13, mud 18/11 | | slides; slows | no | yes (approximate: whole tiles) | no |
| Moving jump-through (loop platform 37/8, wheel 2/2) | | carries | where they were at the start | yes; not that they sink under a weight | no |
| Ghost platform | 8/3 | a jump-through that sinks 2 px | where it is | the same | no |
| Brambles, miasma | | kill | yes | the same | miasma |
| A body covered in brambles | | kills | no | yes | yes |
| A body that blows up (Exploding Corpses, Trigger Corpses) | slides and falls; a second after the death, or 40 frames of a button held by the dead archer | its blast kills, a dodge or not | no | yes, proven in the game (below) | yes, as a lit bomb there; not run in the game |
| Chalice's ghost (editor) | | follows an archer and kills | no | yes, turning after the run's archer | where it is |
| A dead archer's ghost (Return As Ghosts) | | flies where its player wants, kills who touches it, dies under who lands on it | no | yes, going on straight; proven in the game (below) | where it will be going on straight; not run in the game |
| Tornado (Dark World's Birdman; mods) | | kills | no | yes, at the speed it was seen to have | yes |
| Snow, big mushroom, bones, lantern, chain, water drop, cobweb, fake wall, banner | | nothing (a lantern falls; it hurts nobody) | - | - | - |

Not seen by anyone, still: who sets off a sensor block (an archer or an arrow moving under it), a cracked platform's fall once stood
on (80 frames), a switch block's next change, a proximity block opening, moonglass going off under a blast, a shock circle. The
`BotAnalysis` answers and the paths (`BotPaths`) do not know the dangers, and a goal may lie behind one: the search keeps the
archer out of it but does not look for another way. More than 3 enemies are not searched.

Reaction time: blocks and dangers are read as they are now, as blocks always were; only what players do is seen late.

## How

- `BotBoxes`: boxes over the horizon, with copies across the borders and a grid of the tiles they ever touch (most questions end there).
- `BotMotion`: each thing's motion. `BotHazards`: what touching it does. `BotWorld`: blocks, moving platforms, floors.
- `BotSearch.Hazards`: met by every run, the enemy's too (it may be driven into one).

- `NeuralGuard`: a policy network's buttons are tried in the model against the dangers and moving blocks' motion. When nothing it could do
  next saves the archer, the choice it likes best among those that live is played instead. SHOOT is never touched; without a danger
  coming, the buttons are the network's. At most about 4,000 simulated frames a decision, one decision every 4 frames.
  In the model only, 300 drawn rooms of 10 s with three balls (`dotnet run --project tests/BotCore.Tests -- guard 300 500000`):
  21 deaths instead of 221; with buttons 6 frames late, 42 instead of 226. In 1,000 other rooms (seed 1): 75 for 740, 131 for 708. Enemy arrows are not in that test. Those numbers are SYNAPSE's: for ECHO only its
  aim, its held dodge and that it answers on any drawn level are checked. In the real game, SYNAPSE over 41 rounds with the guard and 41 without: 5.1 deaths a minute by the level instead of 14.4
  (chance under 0.001). It still dies in almost every round, mostly on spike balls. ECHO's guard has not been measured in the game.
- Much of what still dies in the model is the cap on simulated frames (300 rooms, before the change below): 50 deaths with a cap of 2,000, 31 with
  4,000, 23 with 8,000; buttons 6 frames late, 61, 33, 22, and 15 without a cap. The guard now simulates once the frames its tries share, and skips
  buttons that leave the archer where others already did, so the same cap reaches further: with today's model and the cap of 4,000, 8 deaths in those 300 rooms instead of 220, and 15 instead of 216
  with buttons 6 frames late, decision counts equal to the former guard's without a cap (2,864 frames at most instead of 30,479). In the game it now also knows walls (slide, wall jump,
  ledge): it foresaw a plain fall there. `TFBOTS_PREVIEW=guardflat`: without them. Both changes together, in the real game in the dangers' room, 88 rounds
  each in 8 series (rule fixed before: all series added up, chance under 5 %, one-sided): 69 deaths by the level in 1,079 s alive instead of 75 in 860 s, 3.8 a minute instead of
  5.2, chance 3.75 %. The proof is thin: no series shows it alone, and two of the eight went the other way. It says nothing about which of the two changes helps, nor about matches won.

- The co-op brain (Quest, Dark World) plays its moves against the same dangers and moving blocks as the search. Built only: it reads the
  game itself, so nothing but the real game can check it.
- It also foresees blasts (`BotFuses`): an exploder armed or killed (30 frames), a bomb bat (10) or a techno mage (60) killed, lit arrows, the bomb
  out of a chest, a falling exploding orb. The missiles of techno mages and of
  Cataclysm and the King Reaper's bombs are followed too: touched, they blow up, and that kills a dodging archer. Of the bosses it also knows the Amaranth's shield,
  the beams, the King Reaper's crystals, that a shut boss kills whoever jumps on it, and it shoots
  at Dreadwood's open eyes and Cataclysm's heart, which the game counts as dead. Darkfang, Cataclysm, the King Reaper
  and Dreadwood's eyes blow up as they die, some here and there: the bot keeps away from them for 12 seconds at most. Not foreseen: a corpse's blast (a variant). `TFBOTS_PREVIEW=blastblind` turns it off, to compare.
  In the game (Quest tower 2, two bots, 12 matches of 110 s each way, rule set before): 0.27 deaths a minute by a blast with it, 1.68 without; all deaths 0.73 and 2.18. One of the four series showed no gap in all deaths. Other towers: not measured.
  Bosses (27/12/2026, 8 matches each way, boss killed on purpose at 25 s): **no verdict**. In two matches, one each way, both archers were dead before that. What was seen does not speak for the
  foresight: 2 deaths by the dying boss's blasts with it (both by the King Reaper's, in one match), none without; blasts before the boss's death killed 2 with it, 1 without. Too few to conclude either way.
  Fighting bosses (27/12/2026, two bots, at most 120 s, 2 matches each way against each of the Amaranth, Cataclysm and Dreadwood, rule set before), with what is known of shields, beams, crystals and
  weak spots, and without (`bossblind`): the boss is hit 8.7 times a minute instead of 2.2 (58 and 12 hits, more in both matches than in either of the others for each boss), **deaths not proven
  fewer**: 3.0 a minute instead of 2.2 (20 and 12). One boss was beaten with it (the Amaranth, once), none without. Cataclysm: both matches lasted the 120 s, both were lost within 23 s without.
  Dreadwood went the other way: 8 deaths and both matches lost with it, 2 deaths and both matches still going at 120 s without. All 8 were by its tentacles; why it was worse is not known.
  Dreadwood's tentacles (27/12/2026, two bots, at most 120 s, 6 matches each way): a tentacle flashes for more than a second where it will come out, and the bot only saw it once out. Foreseen from
  the warning, and without (`rootblind`): **deaths by a tentacle 1.2 a minute instead of 3.4** (10 and 23; chance 0.005). They are told by what stood closest; counting every blow that may be a tentacle's,
  14 and 24 (chance 0.023): this stricter count was added after the first 4 matches, before reading the other 8. The chance takes deaths as independent, which those of one match are not. All deaths:
  17 and 24, **not proven fewer** (0.067). The price: the boss is hit 0.6 times a minute instead of 1.3 (5 and 9 hits). No match was won either way; 3 of 6 lasted the 120 s, 1 of 6 without.
- `BotTriggers`: no brain has an output for the button that sets off trigger arrows, so the mod presses it for every bot: when an enemy is in
  a blast now and a frame later, and neither the bot nor a teammate it can hurt is even pushed. In a dodge SHOOT sets them off too: held
  back when the bot stands beside one. Not with a host's match or a button delay. In the game (25/12, ORACLE against itself, 13 rounds with
  trigger arrows): 19 detonations, 11 enemies killed by them, no shooter by its own.

- An enemy's trigger arrows are not avoided: two ways of foreseeing them were tried in the model (`dotnet run --project tests/BotCore.Tests --
  triggers 500 100000`), ORACLE against itself, 1,000 rounds each: 51.8 % +- 4.7, then 49.2 % +- 5.4 of the decided ones. Neither is on.

## Checks

- Without the game: `dotnet run --project tests/BotCore.Tests`; `mutate.py` beside it breaks the core one line at a time.
- Drawn levels nobody made (empty, full, no floor, crowds): every shipped bot but the co-op one must answer, and ECHO past its
  reading of the game, on a network with drawn weights (`AnyMap.cs`,
  in the same checks; `dotnet run --project tests/BotCore.Tests -- anymap 2000 [ECHO.hfnn]` for more draws, and ECHO's own network).
- In the game: `TFBOTS_BOT_CHECK=1` compares each prediction with the truth 20 frames later (`bot check: decor ...`);
  `tests/e2e/decor.py` counts the deaths in a level full of dangers, before and after.

## Match variants

What the versus bots know of the variants that change the rules. Written from the game's code; what was tried in the game is said below. The co-op bot reads its
archer the same way: Dark World's variants (super dodging, double jumping, slippery floors, encumbrance, curses) reach it too.

Tried on 27/12/2026, ORACLE against itself, 4 matches of 25 rounds each way, rule set before (`things.py bodies`, `ghosts`). Rounds whose winner is killed by its victim: by the body that
blows up, **0 of 100 foreseen, 14 of 100 not** (chance under 0.0001); by the ghost, **12 of 100 foreseen, 33 of 100 not** (chance 0.0003). It says nothing of the other bots, nor of matches won.

Tried the same day (`things.py variants`), ORACLE against itself, 10 rounds with each on: No Dodging, Cursed Dodges, Cursed Bows, Super Dodging, Slippery Floors, No Slipping, Encumbrance, Double Jumping,
Super Seeking Arrows, Clumsy Archers, Infinite Lasers, Infinite Drills. All 120 rounds were played, no bot failed, none died of a curse. It shows that it plays with them, not that it plays better by knowing them.

| Variant | Bots |
|---|---|
| No Dodging | plan without a dodge, for them and their enemies |
| Cursed Dodges | never dodge (a dodge that catches nothing kills); expect their enemies to |
| Super Dodging, Encumbrance, Slippery Floors, No Slipping | move by them |
| Cursed Bows | do not draw an empty bow |
| Exploding Corpses, Trigger Corpses, Return As Ghosts | the table above; a dead bot flies its own ghost |
| Anti-Gravity Arrows, No Seeking Arrows | known (docs/things.md) |
| Wings, boots, shields, quivers, starting arrows | read from the archer |
| Double Jumping, Super Seeking Arrows | move and foresee arrows by them; the searching bots jump again in the air when it is their best move |
| Infinite Lasers, Infinite Drills, Clumsy Archers | known |
| Infinite Brambles | nothing to know: brambles are read from the level |
| Start Invisible, Stealth Archers, Always Dark | they see everything all the same |
