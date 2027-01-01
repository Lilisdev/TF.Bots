# TF.Bots

TowerFall bots as files, for local matches.

- **The `.tfbot` format** ([docs/tfbot.md](docs/tfbot.md)): one file per bot: its name, version, brain, data (weights, networks) and where it can be picked (**Versus**, **Co-op**, or both). It holds only data, never code. To make one: [docs/bot-developers.md](docs/bot-developers.md).
- **TF.Bots, the FortRise mod:** no code. It asks for the other mods about bots, and holds the formats, their schema and an SDK ([ADR 0014](docs/adr/0014-tf-bots-is-a-package.md)).
- **TF.BotLoader:** it loads and plays every `.tfbot` from `<TowerFall folder>/Bots/`, and from the `bots/` folder of every mod that depends on it. It brings no bot to pick itself, and needs FortRise and nothing else.
- **TF.HyperfoldBotLeague:** BOT LEAGUE in the main menu, between VERSUS and CO-OP: your rating, the best bots, a sheet for every bot, and local matches against a bot of your rating.
- **TF.HyperfoldBots:** our bots and their looks, a mod made only of files. Any mod can bring bots the same way ([ADR 0013](docs/adr/0013-bots-in-their-own-mod.md)).
- **Bots that improve themselves** keep the placed file untouched and play from a live copy saved after each game. Every snapshot is kept.
- **The TF.Bots server** (`server/`, not open to anyone yet): a separate program that receives the local matches players agree to send. Bots are trained on them (`training/`), and one that wins its duel against the published one is offered as an update. What is sent, and what never is: [ADR 0011](docs/adr/0011-tfbots-server.md).

Playing online is out of scope.

## In this repository

| Path | What |
|---|---|
| `docs/bot-developers.md` | Make your own bot, try it, send it to the league. |
| `docs/tfbot.md` | The format, v1. `docs/tfbot-v2.md`: the draft of v2, with code in the file. |
| `docs/architecture.md`, `docs/adr/` | How the parts fit, and the decisions behind them. |
| `docs/server.md`, `docs/training.md`, `docs/tfmatch.md` | Running the server, how bots are trained, what a match file holds. |
| `docs/analyses.md`, `docs/decor.md` | What a bot can ask about an archer; what a level does to an archer and what each bot sees of it. |
| `src/TfBot/` | The reference reader (.NET base library only): limits, validation, identity hash, live copies, learning, writer. |
| `tf-bots/` | The mod TF.Bots (`Mods/Lili.TF.Bots/`), nothing to build. |
| `bot-league/` | The mod TF.HyperfoldBotLeague. Build: `dotnet build bot-league -c Release -p:TowerFallRefs=DIR`. |
| `mod/` | The mod TF.BotLoader (`Mods/Lili.TF.BotLoader/`). Build: `dotnet build mod -c Release -p:TowerFallRefs=DIR`; the references come from your own game install, none is in this repository. |
| `hyperfold-bots/` | The mod TF.HyperfoldBots (`Mods/Lili.TF.HyperfoldBots/`), nothing to build. Each bot as a chain, in the order it works; what it sees comes before, the buttons after. `Sim`: a simulation of the next half second; `alg`: written rules; `NN`: a neural network, all of ours are small (two hidden layers); `dNN`: a deep one (none today); `NNue`: a small network updated move by move; `mNN`: a mutable one, that evolves by mutations (PROTEAN, `training/protean.py`; not shipped yet). **Sim>alg>NN**: ORACLE, WARDEN (careful), ZEALOT (attacks), DRIFT (never stops: goes fast, round the level, and never jumps), RUMBLE (never shoots, jumps on heads), SWIRL (long hyperdashes, shoots arrows down; dodges only for a hyperdash or to catch an arrow): every move is simulated, the rules score them all, the network scores the best six again, for half of the score. **Sim>alg>NNue**: QUIVER. **Sim>NN**: TRACE (trained by reward; the simulation only tells it which simple moves kill or die). **NN**: ECHO (imitates a strong human player). **Sim>alg**: PEBBLE. TRACE and ECHO end with `Sim>alg` where the level has dangers: a move that surely dies there is replaced. |
| `tools/league/` | The bots people send: `intake.py` checks a file, `queue.py` plays its rating duels and rates it. Checks: `python3 -I tests/League.Tests/intake_test.py`, `queue_test.py`. |
| `tests/` | `TfBot.Tests` (format, learning), `BotCore.Tests` (the search's world), `BotAhead.Tests` (plans in advance): `dotnet run --project tests/NAME`. `tests/e2e`: the real game. |

## For other mods

`BotRegistry` (add a kind of bot), `BotHost` (the controller of a seat) and the `.tfbot` format are the public surface. What changes in it is in [CHANGELOG.md](CHANGELOG.md). How strong each shipped bot is: [docs/elo.md](docs/elo.md).

Licence: MIT ([LICENSE](LICENSE)), except the bots of other authors listed in [THIRD-PARTY.md](THIRD-PARTY.md) (NOVA, JIMMY and KEPLER, by ebe1kenobi). No TowerFall code or asset is in this repository.
