# ADR 0014: TF.Bots is a package, TF.BotLoader is the code

30/12/2026. Accepted (user, 30/12: "TF.Bots est en fait un mod sans logique qui package tous les autres mods concernant les Bots [...] le seul truc qu'il embarque sont les protocols, schema, et potentiellement sdk").

- TF.BotLoader 0.4.0 is the former TF.Bots, whole: loading, brains, options, server, public methods for other mods (`BotHost`, `BotRegistry`, `BotLooks`, still in the namespace `TF.Bots`). Its assembly is `TF.BotLoader`.
- TF.Bots 0.4.0 has no DLL. It depends on TF.BotLoader and TF.HyperfoldBots, and names TF.HyperfoldBotLeague and TF.NetBots as optional: the second one needs an online mod not everyone has. It holds `protocols/`, `schema/` and `sdk/`, copied from `docs/` and `src/` when it is packed.
- A mod that brings bots depends on TF.BotLoader. One that still names TF.Bots is read too.
- The player's options are copied from `Saves/TF.Bots` once. `Bots/` and the browser's `Saves/TF.Bots/Updates` and `Live` do not move.
- 0.4 and not 0.3.14: FortRise then refuses, by name, a mod that needs the TF.Bots with code in it, instead of loading it to fail later.
