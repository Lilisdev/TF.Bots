# TF.Bots

No code runs from here. This mod asks FortRise for the mods about bots, and holds what they share:

- `protocols/tfbot.md`: a bot in a file. `protocols/tfmatch.md`: a match sent to the bots' server.
- `protocols/commands.md`: how a bot gives its commands: 30 frames at most prepared, the game never waits.
- `schema/tfbot.schema.json`: the JSON Schema of a bot's `bot.json`.
- `sdk/`: the reader and writer of both formats (C#, .NET's own library only) and `character.py`, which puts a look in a bot.

| Mod | What |
|---|---|
| TF.BotLoader | loads and plays bots (needed) |
| TF.HyperfoldBots | our ten bots (needed) |
| TF.HyperfoldBotLeague | BOT LEAGUE in the main menu (if it is there) |
| TF.NetBots | bots in online lobbies (if it is there) |
