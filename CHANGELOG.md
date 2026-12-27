# Changes

## 0.3.0

- Against 0.2.0 in the real game (27/12/2026): ORACLE of each version against the same NOVA, 100 pairs of rounds each, 96.0 % and 93.2 % (2.8 points more, 95 % interval -1.9 to 7.3). Not weaker, by the limit of 10 points written before; not proven stronger.
- Tried on a desktop only. A start in a browser was broken for a while during this version; its known cause is gone, but no start there has been checked since. Not measured on a phone.
- TF.Bots is for local matches only. It no longer looks for any other mod: `optionalDependencies` is gone, so is the reading of recorded matches. A mod that carries the seats itself says so through `BotHost.Configure`, whose signature is unchanged; its `online` argument is no longer read.
- Without such a mod, TF.Bots no longer steps aside by itself when a network mod is installed: leave "Player 2 bot" on OFF there.
- `.tfbot`: the brain kinds are written `tfbots.search`, `tfbots.neural` and `tfbots.echo`. The former names `hyperfold.*` are read for ever, as the same brains. **A TF.Bots before 0.3.0 does not know the new names**: write the former ones in a file meant for both. `TfBotReader.SearchKind` and the other constants hold the new names, and `Brain.Kind` always gives them.
- The ids of the built-in bots in `BotRegistry` do not change.
- `BotAnalysis.Danger` looks at every enemy, not only the nearest, and follows the moving blocks; `ArcherDanger.CrushIn` is new, nothing else in it changes. `Chances` weighs every enemy too, all together. `Routes` and `Chances` no longer announce a way through a shut block. Not tried in the game yet.
- Environment variables for tests begin with `TFBOTS_`, log lines with `[TF.Bots]`.
- Options: a bot for each of the seats 2, 3 and 4, their reaction time (each bot's own, 0, 50 or 100 ms), and whether learning bots learn. The former "Player 2 bot" choice is kept.
- The bots that search (ORACLE, WARDEN, BERSERK, SLEDGE, SWIRL, SHIMMER) foresee the level's dangers, every moving block and the floors: [docs/decor.md](docs/decor.md).
- SWIRL 3.1, against ORACLE in the real game: 47.2 % of 100 pairs of rounds, 34.5 % for SWIRL 3.0 on the same levels (12.8 points more, 95 % interval 4.2 to 20.8). Against WARDEN, measured the same way on 27/12/2026, on a later version: 50.5 % against 33.8 % (16.8 points more, 8.6 to 24.2). Against the other bots: not compared.
- SYNAPSE no longer makes a move that surely ends on one of the level's dangers, when another one lives. In the game, in a level full of them: 5.1 deaths a minute instead of 14.4 (41 rounds each). It still dies in most of those rounds.
- The co-op bot thinks on another core and gets ready while the archers cannot move; it makes the same plans. Whether the game's longest updates are shorter is not settled: 6 to 13 ms instead of 58 to 122 in five short matches each on a desktop, but 68 and 85 ms in two longer ones ([docs/speed.md](docs/speed.md)). Not measured on a phone.
- Bots place a bomb arrow's blast as the game does past the top or left edge of the screen (they were a pixel off).
- Options: the title SERVER can be read (the game's font has no small letters).
- Options: MAY BE SLOW ON THIS DEVICE, in orange, beside a bot that thinks too long for the device, timed there ([docs/speed.md](docs/speed.md)). It can still be chosen.
- Every bot sets off its own trigger arrows when an enemy is in the blast and neither it nor a teammate is. In the game, ORACLE against itself, 20 rounds: 25 set off, 16 archers killed, one of them the shooter.
- The co-op bot keeps clear of blasts to come (monsters, lit arrows, missiles, bosses that die), knows the bosses' shields and beams, shoots at Dreadwood's open eyes and Cataclysm's heart, and out of lives in Quest takes one of the other archer's, never the last. In the game, in one Quest tower with bomb bats, two bots, 12 matches of 110 s each way: 6 deaths by a blast with this, 37 without; all deaths 16 and 48. Bosses and lives were not tried in the game yet.
- Written, waiting for a server to be opened: sending local matches (asked once, no by default) and bot updates (signed, accepted by the player, the former version one option away).
- Arrows, chests and items: what each bot sees of them is written down in [docs/things.md](docs/things.md). The searching bots now know that a prism arrow kills (they thought it harmless), that every arrow homes a little, how speed boots and wings move an archer. Bots no longer wait on an item the game will not give them, and see the bomb that comes out of a chest.
- The searching bots and the co-op bot know that a jump-through platform stops an arrow coming down on it (they thought it went through, their own shots too), and that a laser goes up to the wall before it bounces. Not tried in the game yet.
- The searching bots' map of moves is made on the bot's thread, not the game's. In the game, SHIMMER against itself on a desktop .NET: an update takes 0.62 times as long on average (0.41 to 0.93; 5 rounds). Not measured on a phone ([docs/speed.md](docs/speed.md)).
- A `.tfbot` can bring the bot's own look: twelve pictures and a colour, all optional together ([docs/tfbot.md](docs/tfbot.md)). Worn in Versus; the option BOTS OWN LOOKS turns it off. A wrong picture costs the look, never the seat. No shipped bot has one yet.
- ORACLE, WARDEN, BERSERK, SLEDGE, SWIRL, SYNAPSE and SHIMMER wear their own look. They play the same, under a new version (ORACLE and WARDEN 2025b8, BERSERK and SLEDGE 3.0.2, SWIRL 3.1.2, SYNAPSE 43e019, SHIMMER 7ff798). Bodies, heads and bows are drawn pixel by pixel at the game's size, portraits have 24 colours a bot. NOVA still takes a free archer.
- `BotLooks.ArcherOf` tells a host mod which archer is a bot's own look.
- The searching bots think at any screen rate. At 75, 90, 100, 144 or 165 Hz they played by an older, simpler steering. Tried in the game with ORACLE at 144 Hz only (9 rounds).
- A round hardly ever lasts for ever any more when two searching bots both live through the miasma: once it is gone they come closer and shoot more. In the game, ORACLE against itself, 30 rounds played with and without it: 4 still going after two minutes instead of 16.
