# ADR 0013: the bots are in their own mod

28/12/2026. Accepted (user, 28/12: "un bot loader (TF.Bots) [...] TF.HyperfoldBots qui sont nos bots").

- TF.Bots loads and plays bots, and brings none to pick. TF.HyperfoldBots holds ours: `meta.json` and `bots/*.tfbot`, no code.
- TF.Bots reads the `bots/` folder of each mod that declares it as a dependency, once FortRise has loaded every mod and before the game is initialized: looks can still become archers then.
- Only TF.HyperfoldBots' bots get updates from TF.Bots' server and are named in a match sent to it. Another mod's bot is "another bot", as a player's own file is.
- TF.Bots stays in 0.3.x: FortRise takes a dependency on `0.3.0` as "0.3.0 or later, below 0.4".
- Both mods are in this repository for now, each with its own version and package.

Not done: bots in a mod left zipped (a warning says so); DOPPLE, whose brain is code, stays in TF.Bots.
