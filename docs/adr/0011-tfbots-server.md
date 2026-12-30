# 0011. The TF.Bots server: local matches in, better bots out

- Status: Proposed defaults, applied until the user says otherwise (2026-12-25). Written before the code: each part says so when it exists.
- Date: 2026-12-25

## Context
Bots should improve from the local matches people play. The server is a program of its own (`server/`, .NET, sharing the reader `src/TfBot` and the match format `src/TfMatch`). It never plays with anyone. It listens on the machine itself until the user decides to open it.

## What the client sends
**On by default, and said before anything is sent** (user, 30/12: "by default make clients send their data"; until then nothing was sent before a yes). At the first start the mod says what is sent, with a button that turns it off; nothing leaves before that window was closed. Who had said no keeps no. The setting stays visible in the options and can be turned off at any time; what was waiting is then deleted. Without a server address nothing is sent either.

One file per finished local match with at least one bot, `tfmatch/1`:

| Part | Content |
|---|---|
| Header | format, a random id of this match only, TF.Bots version, mode, rate, number of seats |
| Seats | a human ("human", nothing else) or a bot (`id`, version, identity hash, reaction time), team |
| Rounds | the level's tiles (what is solid), then one record every 4 frames (15 a second): each archer's position, speed, state, arrows; flying arrows; and the buttons of every frame |
| Result | the winner of each round and of the match |

Never: a name, an account, a machine id, a path, a time more precise than the day, a level's title, a file of the game. The server does not write addresses down; it counts them in memory for its limits only.

**Size:** gzip; at most 2 MiB sent, 24 MiB once opened, 200 rounds, 4 seats. A longer match is not sent.
**When:** after the match, on another thread, never during play. One try each time the game starts or a match ends; at most 20 matches wait on the disk, the oldest are dropped.

## What the server does with it
1. **Reception** (`POST /v1/matches`): the size is limited before reading, then opening is limited too. Everything is checked (ranges, counts, finite numbers, a result that agrees with its rounds); anything else is refused and not kept. The SHA-256 of the opened content and the match id refuse duplicates. Limits by address and for the whole server; a full disk quota refuses new files.
2. **Keeping:** 180 days, then deleted. Only totals are kept after that.
3. **Training:** a candidate starts from the published bot. Matches are split by match, not by moment: one part trains, another only judges. A match cannot be proved honest, so data never publishes a bot by itself.
4. **Duel:** the candidate plays whole matches in the real game against the published bot and every shipped one, sides exchanged, on levels and draws fixed beforehand. It is published only if it beats the published bot and does better than it against each of the others (since 28/12/2026; before, a single duel whose whole 95 % interval had to be above 50 %). The number of games is fixed before the duel: no stopping when it looks good.
5. **Publication:** a new `.tfbot` with the same `id`, and a line in the index. Former versions are kept.

## Updates
`GET /v1/bots` gives the index: for each bot `id`, a number that only grows (`release`), `version`, `size`, `sha256`, the smallest TF.Bots version that plays it. It is signed (ECDSA P-256); the public key is in the mod, the private one never on the public side of the server.

The client checks, in this order: the signature; that `release` is greater than the installed one (an old index replayed offers nothing); the size, then the SHA-256 of the file; the file with the ordinary reader; that its `id` is the one asked for and its brain known. The player is told and accepts; nothing is installed otherwise. The file goes to `Bots/.updates/ID/`, written atomically. The previous one stays, and an option goes back to it. The player's own files in `Bots/` are never touched and win over an update.

HTTPS is required, except to the machine itself (tests).

## Versions
`tfmatch/1`, `/v1/`, and the index's `format` are separate. A server refuses a format it does not know with a clear answer, and the client then stops sending until it is updated.

## Consequences
- A `.tfbot` is still only data: an update cannot run anything.
- The duel needs the real game on the training machine, not on the machine that receives files. The two can be separate.
- Opening the server on the Internet, its address and its public notice are the user's decision.
