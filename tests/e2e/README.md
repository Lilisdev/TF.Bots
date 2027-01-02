# TF.Bots end-to-end tests

These tests run the real game with FortRise and TF.Bots, and nothing else. They see TF.Bots only
from the outside:

- **Inputs**: files a player would place (`Bots/*.tfbot`), the mod's settings file
  (`Saves/TF.BotLoader/TF.BotLoader.settings.json`, written by FortRise from Options), and the game's own
  controller input for player 1.
- **Outputs**: what anyone can observe: the game's log (FortRise mod lines, TF.Bots' public log
  lines), the scoreboard read from the running game, and files TF.Bots writes for the player
  (`Bots/.live/…` for learning bots).

They never reference TF.Bots' assemblies, types or internals, and never call into it.
ORACLE is the bot under test: it ships with TF.Bots, so the test needs no extra file.

## What is checked

| Scenario | Given | Then |
|---|---|---|
| `standalone-load` | FortRise + TF.Bots + TF.HyperfoldBots, no other mod | both load, every bot of TF.HyperfoldBots is listed, no error |
| `loader-alone` | TF.Bots without any mod of bots, one file in `Bots/` | the game starts, that bot alone is listed |
| `oracle-plays` | Options: "Player 2 bot" = ORACLE; scripted player 1 | a Local Play Versus match is played to a winner; player 2 moves, shoots and scores |
| `player-file` | a copy of ORACLE in `Bots/` under the same id | the player's copy wins over the shipped one |
| `refused-file` | a corrupted `.tfbot` in `Bots/` | refused with a reason, the game goes on, the other bots load |
| `own-look` | ORACLE's file with twelve pictures drawn by the test | seat 2 wears them and plays to a winner |
| `shipped-looks` | the shipped bots that bring a look, three a match | every one wears its own, and moves about the level; the match is not played to its end |
| `bots-only` | a player who scrolls through the archers | no bot's look is offered |
| `carried-bot` | a netplay engine's own controller on the bot's seat, 4 frames late | the bot is told its seat and plays |
| `alike-bots` | NOVA, JIMMY and KEPLER in one match | they share a drawing: each takes another grey |
| `same-bot` | the same bot saved on three seats | it sits once; the two other seats say TAKEN and stay empty |
| `options-rated` | the options, with BOT LEAGUE | a version says its reaction time, its CPU and its rating |
| `wrong-look` | the same, one picture spoilt | the log says why, the bot wears DEFAULT BOT |
| `look-off` | the same good pictures, the option off | a free archer plays |
| `options` | the page of TF.Bots walked with the pad: another bot, 50 ms, no learning | the page shows and saves the choices, the match obeys them |
| `slow-device` | a device pretended 40 times slower (`TFBOTS_PREVIEW=slowdevice`): ORACLE chosen, then TRACE (timed only when it plays) | the orange warning for ORACLE alone, TRACE plays |
| `server-yes` | the real server on this machine, a newer ORACLE published; player 1 says yes | the update is installed, the match played with it is on the server |
| `server-no` | the same; player 1 says no | nothing leaves, nothing waits, nothing is installed |
| `bot-updates` | a file in `Bots/` that gives its `updateCheckUrl`, its author's page on this machine | shown as `NAME*`, the new version installed without a question, a spoilt one refused, nothing asked with the option off |
| `former-bot` | a bot its author updated, then the button FORMER NAME | the version before plays at once; the next start does not install the one left again |
| `bot-learns` | PROTEAN in seat 2, two matches with a restart between them, then the option BOTS LEARN off | its live `.tfbot` tries a mutation in the first, judges it after the second and remembers it; its placed file never changes; off, nothing changes and it loses its stars |
| `league-touch` | BOT LEAGUE on the touch pad, by somebody placed on the keyboard | the touch pad starts its own placements; the match changes that rating alone |
| `league-closed` | a match of BOT LEAGUE, the game closed on the first screen of its end | the match counts, the new rating is saved |
| `league-comes-back` | the save of a player who has 12 matches of BOT LEAGUE | its page shows its rating, streaks and matches, and a bot of its level |
| `trained-bot` | only with `--trained DIR --trained-key FILE` (and `--trained-bot ID` for another bot than ORACLE): what `training/improve.py` published after a duel won | that bot is offered, installed and played; the training reads the match |
| `quest-look` | ORACLE chosen for seat 2, the archer selection of Quest | seat 2 is PEBBLE, in the alt of DEFAULT BOT, from the seats to the level; it moves and shoots there |
| `removed-file` | the player's file removed between two starts | the bot falls back to the shipped copy at the next start |

## Requirements

A licensed TowerFall installation patched with FortRise 5.5.0-beta.4 or 5.5.0, outside this repository.
Never copy game files, saves or logs into the repository. The harness refuses a game folder inside it.

`kit.py` makes that folder and the launcher from two things only: a licensed TowerFall for Windows and FortRise's own release for Linux,
checked by its SHA-256. No other mod or project is needed. `Launcher/` calls FortRise's own steps without its windows. The game asks Steam
when it starts: Steam must run, with an account that owns TowerFall. `--steamworks` takes another Steamworks.NET.dll, not provided here.

    python3 tests/e2e/kit.py --towerfall DIR --fortrise FortRise.v5.5.0-beta.4-linux-x64.zip --dotnet DIR --out KIT
    python3 tests/e2e/run.py --game KIT/game --launcher KIT/launcher/TfBotsE2E.Launcher.dll --dotnet DIR --xvfb DIR

Run on 27/12/2026 with that folder and a Steamworks.NET.dll of our own (`--steamworks`): `standalone-load` and `oracle-plays` pass; `coop.py`, `duel.py`, `things.py` and `decor.py` each play a short
trial to see that they run, which says nothing of the bots' strength. The builds, the checks outside the game and those four were run with the folders of our other projects hidden.

With FortRise 5.5.0 (final), the same day: the mod builds, `standalone-load` and `oracle-plays` pass. Nothing else was tried with it.

The scripted player-1 controller is a small test-only FortRise mod in `tests/e2e/Player1/`. It only
presses buttons (as a pad would) and reports the score through the log. It does not reference TF.Bots.

## A level full of dangers

`decor.py` plays ORACLE alone in a level made by the script (crushers after the 16th block, a sensor block, spikeballs, exploding
orbs, icicles, coals, a jump pad), player 1 shut in a cell, with two builds of TF.Bots: deaths by cause, before and after. With
`TFBOTS_BOT_CHECK=1` the mod also says how far from the truth its predictions were (`bot check: decor ...`). Build
`tests/e2e/Decor` as `Player1`. A long trial is split: each run holds the game 10 minutes at most (`--seconds`, per build),
`--out` keeps its counts, `--first` alternates the order, `--sum` adds them up with the probability. Without `--before` only
this build plays, and TRACE's frames before each death are logged (`trace ...`).

## Two co-op bots

`coop.py` plays the first Quest with two bots (`tests/e2e/Coop`, built as `Player1`): each plan is made again on the game's thread and must be
the same; then the time of the game's updates, with the plans on the game's thread and on another core. The times are printed, not judged.
Run on 25/12: 1,080 plans the same. A plan made to depend on its thread fails it.

## Arrows, items, unknown levels

`things.py` gives seats 2 and 3 arrows and worn items, or a level nobody made each round (`tests/e2e/Things`, `docs/things.md`). Every update is one
frame there, as fast as the machine goes: without a graphics card the game steps by uneven parts of a frame.

- `arrows`: each arrow flown beside the real one, each archer's next frame worked out, by the bots' own rules; how many were off is printed.
- `triggers`: detonations, and whom they kill. `duel`: ORACLE against itself without the arrows' new rules.
- `maps`: fails when a match does not end, a bot reports a failure, leaves its seat or stays where it was a whole round.
- `--hz 144`: another screen.

Run so far (25/12): `arrows`, 11 rounds, no failure; `triggers`, 13 rounds in two parts; the others not yet.

`--one PREVIEW...` plays matches without that check, in turn over several `TFBOTS_PREVIEW` values, `--mods NAME=DIR` builds and
`--towers`. `E2E_JIT=1` names what .NET compiled during long updates. `E2E_STATS=1` plays one tower (`E2E_TOWER=quest:N` or `dark:N`)
with the game's own lives and says waves, deaths by cause and monsters killed; not run in the game yet.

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
dotnet build server -c Release
dotnet build tests/e2e/Player1 -c Release -p:TowerFallRefs=DIR
python3 tests/e2e/run.py --game GAME --launcher LAUNCHER.dll --dotnet DOTNET_DIR --xvfb XVFB_DIR
python3 tests/e2e/mutate.py --dotnet DOTNET_DIR --refs DIR --game GAME --launcher LAUNCHER.dll --xvfb XVFB_DIR
```

Run inside a network namespace without a route out (`unshare -rn`) and with a private X socket
directory: the game then reaches nothing outside the machine.
