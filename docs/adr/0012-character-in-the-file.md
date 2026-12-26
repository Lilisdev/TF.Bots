# 0012. A bot's character may come in its `.tfbot`

- Status: Proposed (2026-12-25). The reader is written (`src/TfBot/TfBotCharacter.cs`, 26/12); the mod draws nothing yet.
- Date: 2026-12-25

## Context
A bot takes whichever archer is free. It should be possible to give it a look of its own, as an option, in the same file. No picture is in this repository today.

## Decision
- An optional top-level field `character` in `bot.json`, naming PNG entries of the same zip, each listed in `files` with its hash.
- **The format stays `tfbot/1`.** Readers ignore a top-level field they do not know, and take any well-named entry that `files` lists. Checked on 2026-12-25 with today's reader, on a bot with a `character` and a PNG: it is read, and plays as before. Older readers were not tried.
- What is missing or wrong in `character` costs the bot its look, never its seat: it plays with a free archer, and the log says why.
- The look is an option of the player's, and changes nothing in how the bot plays: same box, same speed, same decisions.
- Pictures are the author's own. Nothing drawn from TowerFall's files goes in a `.tfbot`, nor in this repository.
- Limits, before a picture is opened: PNG only, its size read from its header first, 1,024 x 1,024 pixels and 1 MiB at most each.

- `pictures` in `character` gives each part a PNG entry. The reader takes any part's name: which ones are drawn is the mod's to say.

## Open
- The list of pictures (body, heads, bow, portraits, corpse) and their frames: to be fixed with a first character seen in the game, not before.
- `files` is part of the identity hash: a new look is a new identity, so a learning bot would start again. To be settled before the first file is published.

## Consequences
- An update can bring a look as well as a brain, checked by the same signature and hashes.
