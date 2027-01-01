# ADR 0017: modules with a real boundary, proved by end-to-end tests

01/01/2027. Accepted (user, 1/1: "the code must be tested end to end, without tests coupled to the code, modular code, perfect architecture"). Not done yet: see "Order".

## Where we are

- `tests/e2e` plays the real game: 29 scenarios. They still read the mods' log lines word for word, and player 1 knows four of their classes by name: a renamed class or a reworded line breaks a scenario while the player sees the same (critique, 1/1).
- `BotCore.Tests` and `BotAhead.Tests` compile hand-picked source files of `mod/Core`, internals included, and `mutate.py` edits that source. `TfBot.Tests`, `BotLeague.Tests`, `Server.Tests` and `TfBotWasm.Tests` also compile files of the mods. Renaming a method breaks them while the game plays the same.
- `mod/Core` is one block of 27,000 lines: the search, the networks, three ported bots, the seat and the menus. About 10,400 lines already need nothing of the game, but only the file name says so (`X.cs` and `X.Game.cs`, two halves of one class).
- `training` compiles 17 files of `mod/Core` and the XNA stand-in of a test project.

## Decision

Each module is a project. What it offers is public, everything else is `internal`, and the compiler enforces it.

| Module | Role | May use |
|---|---|---|
| `src/TfBot` | the `.tfbot` format: read, check, learn | nothing |
| `src/TfMatch` | the record of a match | `TfBot` |
| `src/TfBotEngine` (new) | a world seen in, frames of inputs out: search, networks, NOVA, ECHO, co-op | `TfBot` |
| `src/TfBotWasm` | runs the code carried by a `.tfbot` v2 | `TfBot` |
| `src/BotRating` (new) | ratings, opponents, progress of a player | nothing |
| `mod` (TF.BotLoader) | the only one that reads the game: world in, inputs to the seat, options, looks | all of `src` except `BotRating` |
| `bot-league` | pages and matches of BOT LEAGUE | `BotRating`, the public API of TF.BotLoader |
| `server`, `training` | receive, train, publish | `src` only, never `mod` |

- No module of `src` names a TowerFall, Monocle or FortRise type. A class is never cut in two between `src` and `mod`: the mod fills a plain world value and passes it.
- JIMMY and KEPLER are ports of someone else's code that reads the game directly. They stay beside the mod, behind the same brain interface.
- The mod still ships as one DLL if FortRise needs it; that is packaging, not architecture.

**Tests**

1. What a player can see or do is proved by a scenario in the real game.
2. What another program relies on is proved from outside, by its public contract only: a `.tfbot` file accepted or refused, the server over HTTP, the WebAssembly interface, a match record.
3. No test compiles a source file of a module, reads an internal member, or edits the source.

## Order

Small steps; the game plays the same after each (same decisions on the same recorded worlds, then the scenarios).

1. Write the scenarios that are missing, so that the next steps are protected.
2. `BotRating`: done (1/1): ratings, choice of the next bot, a player's progress. `bot-league` keeps the pages, the match and the save file.
3. `TfBotEngine`: pure files first, then one `X.Game.cs` at a time. `training` and the duels use it.
   Begun (1/1): the 45 files without the game are in `src/TfBotEngine`, which builds alone. Still cut in two with the mod: `ArrowPath`, `BotBrain`, `BotHazards`, `BotPaths`, `BotPlatform`, `BotSearch`, `BotWorld`.
   Revised (critique, 1/1), before those seven: the public door of the engine, a world as plain values in and frames of buttons out, and worlds recorded from matches played through it. `internal` hides nothing today, since the mod and `training` compile the engine's sources. `training` is the door's first user, by project reference; then `BotWorld`, which the others read, and `BotSearch` and `BotBrain` last.
   The scenarios then read one state line, versioned and written only in tests, instead of the log.
4. Turn the tests of point 2 into contract tests.
5. Remove `BotCore.Tests`, `BotAhead.Tests` and the `mutate.py` of sources, one group at a time, only once a scenario or a contract test covers what the group protected.

## Consequences

- An end-to-end test is slower and says less precisely where the fault is. Accepted: it is what the player gets.
- Rare rules of the engine (an arrow that bounces, a lava that rises) are hard to provoke in a match. They become recorded worlds played through the public door of `TfBotEngine`.
- Public API and existing `.tfbot` files do not change.
