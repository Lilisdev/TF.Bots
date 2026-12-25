# Changes

## 0.3.0

- TF.Bots is for local matches only. It no longer looks for any other mod: `optionalDependencies` is gone, so is the reading of recorded matches. A mod that carries the seats itself says so through `BotHost.Configure`, whose signature is unchanged; its `online` argument is no longer read.
- Without such a mod, TF.Bots no longer steps aside by itself when a network mod is installed: leave "Player 2 bot" on OFF there.
- `.tfbot`: the brain kinds are written `tfbots.search`, `tfbots.neural` and `tfbots.echo`. The former names `hyperfold.*` are read for ever, as the same brains. **A TF.Bots before 0.3.0 does not know the new names**: write the former ones in a file meant for both. `TfBotReader.SearchKind` and the other constants hold the new names, and `Brain.Kind` always gives them.
- The ids of the built-in bots in `BotRegistry` do not change.
- Environment variables for tests begin with `TFBOTS_`, log lines with `[TF.Bots]`.
- Options: a bot for each of the seats 2, 3 and 4, their reaction time (each bot's own, 0, 50 or 100 ms), and whether learning bots learn. The former "Player 2 bot" choice is kept.
- Written, waiting for a server to be opened: sending local matches (asked once, no by default) and bot updates (signed, accepted by the player, the former version one option away).
