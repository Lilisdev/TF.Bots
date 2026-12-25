# TF.Bots end-to-end tests

These tests run the real game with FortRise and TF.Bots, and nothing else. They see TF.Bots only
from the outside:

- **Inputs**: files a player would place (`Bots/*.tfbot`), the mod's settings file
  (`Saves/TF.Bots/TF.Bots.settings.json`, written by FortRise from Options), and the game's own
  controller input for player 1.
- **Outputs**: what anyone can observe: the game's log (FortRise mod lines, TF.Bots' public log
  lines), the scoreboard read from the running game, and files TF.Bots writes for the player
  (`Bots/.live/…` for learning bots).

They never reference TF.Bots' assemblies, types or internals, and never call into it.
ORACLE is the bot under test: it ships with TF.Bots, so the test needs no extra file.

## What is checked

| Scenario | Given | Then |
|---|---|---|
| `standalone-load` | FortRise + TF.Bots, no other mod | the mod loads, every shipped bot is listed, no error |
| `oracle-plays` | Options: "Player 2 bot" = ORACLE; scripted player 1 | a Local Play Versus match is played to a winner; player 2 moves, shoots and scores |
| `player-file` | a copy of ORACLE in `Bots/` under the same id | the player's copy wins over the shipped one |
| `refused-file` | a corrupted `.tfbot` in `Bots/` | refused with a reason, the game goes on, the other bots load |
| `removed-file` | the player's file removed between two starts | the bot falls back to the shipped copy at the next start |

## Requirements

A licensed TowerFall installation patched with FortRise 5.5.0-beta.4, outside this repository.
Never copy game files, saves or logs into the repository. The harness refuses a game folder inside it.

The scripted player-1 controller is a small test-only FortRise mod in `tests/e2e/Player1/`. It only
presses buttons (as a pad would) and reports the score through the log. It does not reference TF.Bots.

## A level full of dangers

`decor.py` plays ORACLE alone in a level made by the script (crushers after the 16th block, a sensor block, spikeballs, exploding
orbs, icicles, coals, a jump pad), player 1 shut in a cell, with two builds of TF.Bots: deaths by cause, before and after. With
`HYPERFOLD_BOT_CHECK=1` the mod also says how far from the truth its predictions were (`bot check: decor ...`). Build
`tests/e2e/Decor` as `Player1`. Not run yet (25/12).

## Mutation check

`mutate.py` rebuilds TF.Bots with one injected fault at a time, in a scratch copy, and requires the
target scenario to **fail** (an error or a crash never counts as a detection). Last run (21/12): 5 of 6
detected — ORACLE not registered, the selected bot never seated, the bot never joining, the player's
copy losing to the shipped one, a refused file not reported.

**Known gap:** removing a file *while the game runs* (the bot must leave the list at the next listing)
is not covered: `removed-file` restarts the game, which rebuilds the list anyway, so the fault survives.
Covering it needs player 1 to open a bot list after the file is removed.

## Running

```sh
dotnet build mod -c Release -p:TowerFallRefs=DIR
dotnet build tests/e2e/Player1 -c Release -p:TowerFallRefs=DIR
python3 tests/e2e/run.py --game GAME --launcher LAUNCHER.dll --dotnet DOTNET_DIR --xvfb XVFB_DIR
python3 tests/e2e/mutate.py --dotnet DOTNET_DIR --refs DIR --game GAME --launcher LAUNCHER.dll --xvfb XVFB_DIR
```

Run inside a network namespace without a route out (`unshare -rn`) and with a private X socket
directory: the game then reaches nothing outside the machine.

## Plans asked for in advance

`ahead.py` plays two matches on a device made slow on purpose (`HYPERFOLD_PREVIEW=botslow`: one plan in ten takes 60 ms more),
without and with `botahead`, records them with TF.Replay and plays them again. It checks that the updates no longer last as long as
the slow plans, and that the bot's archer uses in the replay the buttons it used in the match. Build `tests/e2e/Ahead` first;
`--replay-mods` is a folder holding TF.State and TF.Replay.
