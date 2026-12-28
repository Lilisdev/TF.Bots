# TF.Bots

TowerFall bots as files, for local matches.

- **The `.tfbot` format** ([docs/tfbot.md](docs/tfbot.md)): one file per bot: its name, version, brain, data (weights, networks) and where it can be picked (**Versus**, **Co-op**, or both). It holds only data, never code.
- **TF.Bots, the FortRise mod:** it loads every `.tfbot` from `<TowerFall folder>/Bots/`, and from the `bots/` folder of every mod that depends on it. It brings no bot to pick itself, and needs FortRise and nothing else.
- **TF.HyperfoldBots:** our bots and their looks, a mod made only of files. Any mod can bring bots the same way ([ADR 0013](docs/adr/0013-bots-in-their-own-mod.md)).
- **Bots that improve themselves** keep the placed file untouched and play from a live copy saved after each game. Every snapshot is kept.
- **The TF.Bots server** (`server/`, not open to anyone yet): a separate program that receives the local matches players agree to send. Bots are trained on them (`training/`), and one that wins its duel against the published one is offered as an update. What is sent, and what never is: [ADR 0011](docs/adr/0011-tfbots-server.md).

Playing online is out of scope.

## In this repository

| Path | What |
|---|---|
| `docs/tfbot.md` | The format, v1. `docs/tfbot-v2.md`: the draft of v2, with code in the file. |
| `docs/architecture.md`, `docs/adr/` | How the parts fit, and the decisions behind them. |
| `docs/server.md`, `docs/training.md`, `docs/tfmatch.md` | Running the server, how bots are trained, what a match file holds. |
| `docs/analyses.md`, `docs/decor.md` | What a bot can ask about an archer; what a level does to an archer and what each bot sees of it. |
| `src/TfBot/` | The reference reader (.NET base library only): limits, validation, identity hash, live copies, learning, writer. |
| `mod/` | The FortRise mod (`Mods/Lili.TF.Bots/`). Build: `dotnet build mod -c Release -p:TowerFallRefs=DIR`; the references come from your own game install, none is in this repository. |
| `hyperfold-bots/` | The mod TF.HyperfoldBots (`Mods/Lili.TF.HyperfoldBots/`), nothing to build. **NNPlanner** (search, its moves judged with a neural network): ORACLE, WARDEN (careful), ZEALOT (attacks), DRIFT (never stops: goes fast, round the level), RUMBLE (never shoots, jumps on heads), SWIRL (long hyperdashes, shoots arrows down). **NNUE** (the same search, a small network updated move by move): QUIVER. **DNN** (a network that plays by itself, trained by reward): TRACE. **NN** (a network that imitates a strong human player): ECHO. **Planner** (search and written rules, no network): PEBBLE. |
| `tests/` | `TfBot.Tests` (format, learning), `BotCore.Tests` (the search's world), `BotAhead.Tests` (plans in advance): `dotnet run --project tests/NAME`. `tests/e2e`: the real game. |

## For other mods

`BotRegistry` (add a kind of bot), `BotHost` (the controller of a seat) and the `.tfbot` format are the public surface. What changes in it is in [CHANGELOG.md](CHANGELOG.md). How strong each shipped bot is: [docs/elo.md](docs/elo.md).

Licence: MIT ([LICENSE](LICENSE)). No TowerFall code or asset is in this repository.
