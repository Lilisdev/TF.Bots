# 0012. A bot's character may come in its `.tfbot`

- Status: Proposed (2026-12-25). The reader is written (`src/TfBot/TfBotCharacter.cs`, 26/12); the mod's side too (`mod/BotLooks.cs`). Seen in the game on 26/12 with ORACLE, one Versus match on a desktop; with a spoilt picture it played as a free archer.
- Date: 2026-12-25

## Context
A bot takes whichever archer is free. It should be possible to give it a look of its own, as an option, in the same file. No picture is in this repository today.

## Decision
- An optional top-level field `character` in `bot.json`, naming PNG entries of the same zip, each listed in `files` with its hash.
- **The format stays `tfbot/1`.** Readers ignore a top-level field they do not know, and take any well-named entry that `files` lists. Checked on 2026-12-25 with today's reader, on a bot with a `character` and a PNG: it is read, and plays as before. Older readers were not tried.
- What is missing or wrong in `character` costs the bot its look, never its seat: it plays with DEFAULT BOT (PEBBLE's look before TF.BotLoader 0.4.29), and the log says why.
- The look is an option of the player's, and changes nothing in how the bot plays: same box, same speed, same decisions.
- Pictures are the author's own. Nothing drawn from TowerFall's files goes in a `.tfbot`, nor in this repository.
- Limits, before a picture is opened: PNG only, its size read from its header first, 1,024 x 1,024 pixels and 1 MiB at most each.

- `character` has a `color` and twelve `pictures`, all needed, each of one size (docs/tfbot.md): fixed on 2026-12-26 from seven characters of our own drawn that way and seen once in the game, by a trial outside this repository. Their frames and animations are the same for every bot, so the file does not carry them. A part not known is ignored, which leaves room for more.

## Open
- Not seen yet: co-op, teams, the same bot twice, a phone, the return to a free archer. An archer is made when the mod loads: a bot added later has not been tried.
- `files` is part of the identity hash: a new look is a new identity, so a learning bot would start again. No bot shipped on 27/12/2026 learns, so dressing them
  loses nothing. Still to be settled before a bot that learns is shipped or given a new look.

## Consequences
- An update can bring a look as well as a brain, checked by the same signature and hashes.
