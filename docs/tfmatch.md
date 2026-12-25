# The match format `tfmatch/1`

A finished local match with at least one bot, as the mod sends it to the TF.Bots server when the player agreed
([ADR 0011](adr/0011-tfbots-server.md)). Written and read by `src/TfMatch`; both sides apply the same rules, so the mod never sends what the
server would refuse. gzip around little-endian bytes; texts are a length byte then ASCII without spaces.

| Part | Bytes |
|---|---|
| Magic | `TFMATCH1` |
| Match | random id (16), day (days since 0001-01-01, 4), TF.Bots version (text, 16 at most), mode (0 last man standing, 1 headhunters, 2 team deathmatch), whether some variant was on (0 or 1), number of seats (2 to 4) |
| Each seat | index 0 to 3 in order; team (0 or 1, 255 without teams); kind: 0 a person, 1 a published bot, 2 another bot. A published bot adds its id, version and identity hash (32). Any bot adds its reaction time in ms (2) |
| Number of rounds | 2 bytes, 1 to 200 |
| Each round | solid tiles 32 x 24, a bit each, row by row (96); the same for jump-throughs (96); the score index that won, or -1; number of updates (2); buttons; snapshots |
| Buttons | per update and seat: MoveX + 1 (2 bits), MoveY + 1 (2 bits), JUMP, SHOOT, DODGE, aiming; then the aim in 256ths of a turn (0 when not aiming) |
| Snapshots | at updates 0, 4, 8...: per seat: alive, faces right, shield, on the ground, dodge resting; x, y in 8ths of a pixel; speed in 256ths of a pixel an update; state; arrows held; the next one's type; updates before the next dodge. Then the flying arrows (64 at most): type, owner's seat or 255, position, speed, updates before it blasts (255: never). Then the items (64 at most): a closed chest (1) or an arrow to pick up (0), position. Then the miasma: whether it kills, its width from the left and from the right in pixels |
| Result | the score index that won the match (a seat, or a team), then four scores (2 each) |

There is no field for a name, an account, a machine, an address or an hour. A bot TF.Bots does not publish is only "another bot".

Limits: 2 MiB sent, 24 MiB opened, 36,000 updates a round, 360,000 a match.

## The server's answers (`POST /v1/matches`)

| Status | `result` | What the client does |
|---|---|---|
| 201, 200 | `kept`, `duplicate` | forgets the match |
| 400, 413 | `refused` | forgets the match: it would be refused again |
| 415 | `unknownformat` | sends nothing more until TF.Bots is updated |
| 429, 507, any other | `toomany`, `full` | tries another time |

Checks: `dotnet run --project tests/Server.Tests`; `mutate.py` beside it breaks the format and the server one line at a time.
