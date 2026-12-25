# TF.Bots

TowerFall bots as files.

- **The `.tfbot` format** ([docs/tfbot.md](docs/tfbot.md)): one file per bot. It holds the bot's name, version, optional description and author, its brain and its data (weights, networks), and whether the bot can be picked in **Versus**, in **Co-op**, or both. It holds only data, never code.
- **TF.Bots, the FortRise mod for Local Play:** it loads every `.tfbot` from `<TowerFall folder>/Bots/` and from its own `bots/` folder, and offers each bot for a seat in the modes the file allows. To add a bot, drop its `.tfbot` into `Bots/`. The seat menu lists it the next time it opens.
- **Bots that improve themselves** keep the placed file untouched and play from a live copy that is saved after each game. Every snapshot is kept. See [docs/tfbot.md](docs/tfbot.md), "Bots that improve themselves".
- **Network bots:** the bots that join netplay games run on a dedicated server as Rust programs and read the same `.tfbot` files.

## In this repository

| Path | What |
|---|---|
| `docs/tfbot.md` | The format, v1. |
| `src/TfBot/` | The reference reader (C#, .NET base library only): zip limits, manifest validation, known brains, weights and their ranges, sha256 of the networks, identity hash; `TfBotLive` for live copies (load rule, retired lines, atomic save, snapshots); `TfBotLearn` (SPSA over the search weights); `TfBotWriter`. |
| `tests/TfBot.Tests/` | Its checks: `dotnet run --project tests/TfBot.Tests` (exit code 0 when all pass). |
| `mod/` | The FortRise mod TF.Bots (`lili.tf.bots`, installed as `Mods/Lili.TF.Bots/`). It is independent: its controllers, registry and engines are in `mod/Core/`; Hyperfold.Inner is an optional host, not a dependency. Build: `dotnet build mod -c Release -p:TowerFallRefs=DIR`; the references come from your own game install, none is in this repository. |
| `docs/analyses.md` | What any bot can ask about any archer (danger, routes, shots, facts), with measured accuracy and limits. |
| `docs/` | The `.tfbot` format (`docs/tfbot.md`), the v2 draft with code in the file (`docs/tfbot-v2.md`), the architecture with diagrams (`docs/architecture.md`) and the decision records (`docs/adr/`). |
| `mod/bots/` | One bot per algorithm and play style. SYNAPSE: a direct policy network (Shaper run 6). SHIMMER: search with an incremental NNUE evaluation (Prophet). Planners using the Corbeau network: ORACLE, WARDEN (defensive), BERSERK (offensive), SLEDGE (only jumps on heads) and SWIRL (long hyperdashes, shoots across them, shoots down the arrows that come); SLEDGE never shoots. Our own weights and networks. NOVA is the exception: by ebe1kenobi, see Credits. The former embedded policy remains available to legacy seats only. |

## Status

Format v1 and its reader are tested. The safe default is offline: omit `updateCheckUrl` and `downloadUrl` unless supplied by the author. Both are optional HTTPS metadata, never fetched by the reader or mod. Browser updates are separate, explicitly installed copies; [the selection rules](docs/tfbot.md#where-the-files-go) are tested without game dependencies. The mod builds against the game's references and has not been run in the game yet.

Learning bots: `hyperfold.search` bots learn their listed weights by SPSA
on match results in Local Play Versus (`TfBotLearn`, state in the live copy's `learn.json`); the networks are not
trained yet. The brains move to a Rust library later, behind the same registry.

## Credits

NOVA is the work of **ebe1kenobi**: [tf-mod-fortrise-ai-nova](https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova), ported from commit `03a3847`. It was published without a licence, so the MIT licence below does not cover it: `mod/Core/Nova.cs`, `mod/Core/NovaBot.Game.cs` and `mod/bots/nova.tfbot`.

Licence: MIT ([LICENSE](LICENSE)), except NOVA (see Credits). No TowerFall code or asset is in this repository.
