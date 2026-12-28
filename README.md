# TF.Bots

TowerFall bots as files, for local matches.

- **The `.tfbot` format** ([docs/tfbot.md](docs/tfbot.md)): one file per bot: its name, version, brain, data (weights, networks) and where it can be picked (**Versus**, **Co-op**, or both). It holds only data, never code.
- **TF.Bots, the FortRise mod:** it loads every `.tfbot` from `<TowerFall folder>/Bots/` and from its own `bots/` folder. It needs FortRise and nothing else.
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
| `mod/bots/` | The bots it ships with: ORACLE, WARDEN (careful), ZEALOT (attacks), VANGUARD (never stops: goes fast, round the level), SLEDGE (never shoots, jumps on heads), SWIRL (long hyperdashes, shoots arrows down), SHIMMER (another evaluation network), SYNAPSE (a policy network) and NOVA, by ebe1kenobi (see Credits). |
| `tests/` | `TfBot.Tests` (format, learning), `BotCore.Tests` (the search's world), `BotAhead.Tests` (plans in advance): `dotnet run --project tests/NAME`. `tests/e2e`: the real game. |

## For other mods

`BotRegistry` (add a kind of bot), `BotHost` (the controller of a seat) and the `.tfbot` format are the public surface. What changes in it is in [CHANGELOG.md](CHANGELOG.md). How strong each shipped bot is: [docs/elo.md](docs/elo.md).

## Credits

NOVA is the work of **ebe1kenobi**: [tf-mod-fortrise-ai-nova](https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova), ported from commit `03a3847`. It was published without a licence, so the MIT licence below does not cover it: `mod/Core/Nova.cs`, `mod/Core/NovaBot.Game.cs`, `mod/bots/nova.tfbot` and the test copy `tests/TfBotWasm.Tests/nova/`.

Licence: MIT ([LICENSE](LICENSE)), except NOVA (see Credits). No TowerFall code or asset is in this repository.
