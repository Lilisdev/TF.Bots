# The `.tfbot` format, version 1

A `.tfbot` is one TowerFall bot, in three parts:

1. **What it declares.** Its name and version, where it plays (Versus, Co-op), and the two things that make a match fair:
   - **its reaction time**, `reaction_ms`: how late it knows what the others do (0, 2, 4 or 6 game frames). **Every bot must declare it.** One file, one reaction time: the same bot at another one is another version;
   - **its CPU**, `rules.nodes_per_second`: how much computing it needs. **Every bot must declare it**, one that does not search too: a small number then. The game's BOT CPU option and BOT LEAGUE only give it less, never more;
   - **its memory**, `rules.memory_mib`: how much memory it needs while it plays, its data included (64 MiB when not given).
2. **Its code**: a brain that reads the game and gives **the inputs of the next game frames**, up to 30 ahead ([commands.md](commands.md)). The game plays one each frame and never waits for the code: a brain still thinking goes on with what it gave. In this version the code is in TF.BotLoader and the file names it (`brain.kind`: a search, a neural network, ECHO, NOVA, JIMMY, KEPLER); the file brings its data (weights, networks). In [version 2](tfbot-v2.md) the file brings its own code (WebAssembly).
   A bot **never goes past** what it declares (user, 1/1). CPU: its nodes are counted, not timed; each frame brings a sixtieth of its rate, a plan is made only with the nodes there, and what a plan spends over is paid back before the next one, so over any stretch it spends at most its rate (BOT CPU, a slow device or BOT LEAGUE give it less). This holds for the search bots; the networks (TRACE, ECHO, PROTEAN) and the ported bots (NOVA, JIMMY, KEPLER) do a fixed work a decision and are not counted yet. Memory: a file whose brain data alone is more than `memory_mib` is refused when it is read.
3. **Its look**, optional: its archer's pictures (`character`). Without one it wears PEBBLE's.

A player adds a bot by dropping its `.tfbot` in the bots folder ("Where the files go"). It is read by TF.BotLoader; the JSON Schema of its manifest is [tfbot.schema.json](tfbot.schema.json). To make one and send it to the league: [bot-developers.md](bot-developers.md).

## Container

A `.tfbot` is a **ZIP archive**, chosen because any language reads it and any tool can open it:
- **Entries:** stored or deflated, without encryption, ZIP64 or directories. The reference reader uses `System.IO.Compression`.
- **Size:** at most 64 MiB in total, at most 32 entries.
- **Entry names:** ASCII `[a-z0-9._-]`, at most 64 characters, no `/`, each name once. The only exceptions are `README.md` and `LICENSE`. A reader refuses anything else, so no path ever leaves the folder.

| Entry | Required | Content |
|---|---|---|
| `bot.json` | yes | The manifest (below), UTF-8 JSON. |
| `*.hfnn` | if the brain uses one | A network in the `HFNN` format (`TF.Bots/src/TfBotEngine/NeuralNet.cs`, `Read`/`Write`; formats 1 to 4, little-endian floats). |
| `learn.json` | no | A learning bot's learner state, written by readers in live copies only (see "Learning the search weights"). Readers that do not learn ignore its content; it is listed in `files` like any other entry. |
| `README.md`, `LICENSE` | no | Free text for people; readers ignore it. |

## Manifest `bot.json`

```json
{
  "format": "tfbot/1",
  "id": "lili.oracle-nnue",
  "name": "ORACLE",
  "version": "t0h256",
  "author": "Lili",
  "license": "MIT",
  "description": "Search bot with a value network.",
  "updateCheckUrl": "https://bots.example/oracle/latest.json",
  "downloadUrl": "https://bots.example/oracle/latest.tfbot",
  "modes": ["versus"],
  "reaction_ms": 67,
  "brain": {
    "kind": "tfbots.search",
    "version": 1,
    "params": { "Kill": 4691.7837, "KeepAway": 0.72277015 },
    "value_net": { "file": "value.hfnn", "weight": 0.5, "scale": 5000, "top_k": 6, "incremental": true },
    "models": { "walls": true, "blasts": true, "specials": ["drill", "bramble", "laser", "bolt", "feather", "prism"] }
  },
  "rules": { "nodes_per_second": 300000, "memory_mib": 64 },
  "files": { "value.hfnn": "sha256:2025b6acd8d5da6c8f245b9bad7d3068d5fe8842b1a0706d4e934e5f93aa56c4" }
}
```

### Top-level fields

The TF.Bots loader requires `format` and `brain`. Without `modes` it assumes Versus only. Missing `id`, `name` and `version` default to `import.<24 hex characters>`, `BOT <6 uppercase hex characters>` and the first six hex characters respectively, from SHA-256 of the raw manifest. Provide a stable id for updates and all four fields for older readers and server compatibility. The browser asks before fetching an author URL. A check endpoint returns JSON `{ "id": "example.bot", "version": "a1", "sha256": "<64 lowercase hex characters of the entire .tfbot>", "downloadUrl": "https://example.org/bot.tfbot" }`; the download URL may instead come from the manifest. Cross-origin hosts must allow credential-free CORS. A direct download URL alone also works, with a manual confirmation and reader validation, but without an external file checksum. The descriptive fields below are optional and never replace the brain settings, networks or their `files` hashes. For example, this is a complete manifest for a bot using the default search weights without a network:

```json
{
  "format": "tfbot/1", "id": "example.scout", "name": "SCOUT", "version": "1",
  "modes": ["versus"], "brain": { "kind": "tfbots.search", "version": 1 },
  "reaction_ms": 67, "rules": { "nodes_per_second": 300000 }
}
```

| Field | Type | Meaning |
|---|---|---|
| `format` | string | Always `"tfbot/1"`. A reader refuses any other value, so a v2 file is never misread. |
| `id` | string | Stable identity, `author.name` in `[a-z0-9.-]` (at least one dot, no empty part), at most 48 characters. The saved seat choice uses it. Two files with the same `id`: the higher `version` wins by ordinal string order; equal versions: the first one found wins, with a warning. Explicit browser updates take priority (see “Where the files go”). |
| `name` | string | Shown in game: upper-case letters, digits and spaces, at most 12 characters. The game writes it as "NAME BOT version". |
| `version` | string | At most 6 printable ASCII characters without spaces (may be empty), shown next to the name. |
| `author`, `license`, `description` | strings | Optional, for people. `description` is at most 200 characters. |
| `updateCheckUrl` | string | Optional HTTPS link the game asks for a new version ("Updates" below). The bot is then shown as `NAME*`. |
| `downloadUrl` | string | Optional HTTPS link to the newest `.tfbot`, used when the answer of `updateCheckUrl` gives no `url`. Alone, it does nothing. |
| `modes` | array | **Required**, non-empty, no duplicates: `["versus"]`, `["coop"]` or `["versus", "coop"]`. It says where the bot can be picked: a Versus seat menu (Versus, Last Man Standing, Headhunters, Team Deathmatch) lists only bots with `"versus"`, a Co-op seat menu (Quest, Dark World) only bots with `"coop"`. A file without it, empty, or with any other value is refused. |
| `reaction_ms` | integer | **Required**, 0 to 500. **Its reaction time**, one: the same bot at another one is another version. BOT LEAGUE refuses a file without it; the game still reads such a file made before (1/1), as if it said 50. It is played in an even number of game frames, the one at or above it: 0 is 0 frames, 17 and 33 are 2, 50 and 67 are 4, 100 is 6. Another player's dash and shots reach the bot that long after they happened; everything else (archers, flying arrows, chests) in half of it. Its own archer is known at once. The bot is told that it sees late, never how late. The game's option, and BOT LEAGUE, may play it at another of 0, 2, 4, 6 frames. Applies to `tfbots.search`, `tfbots.neural` and `tfbots.echo`; the ported bots of other authors read the game as it is (0 frames). |

The two links are independent. Omit an unavailable link rather than writing `null` or an empty string. If present, each must be a well-formed absolute HTTPS URL with a host, at most 2048 UTF-16 code units, without user information, raw whitespace or control characters. An invalid link makes the manifest invalid. Older v1 readers ignore these new fields.

Changing even just a link changes the identity hash, as with any edit to `bot.json`; a live copy retains the links when saved.

### Updates

| Shown as | The bot |
|---|---|
| `NAME*` | keeps itself up to date: its file gives an `updateCheckUrl`, or a mod ships it and brings its new versions |
| `NAME**` | changes by itself from match to match (`learning`). It is not updated: that would lose what it learned. BOT LEAGUE plays it as its file gives it, the one its rating was measured on |
| `NAME 1.2` | never changes |

From TF.BotLoader 0.4.23, unless the option UPDATE BOTS is off, the game asks `updateCheckUrl` once a start (a plain GET, without cookies), in the main menu. The answer, at most 16 KiB:

```json
{ "format": "tfbot-update/1", "id": "example.scout", "release": 7, "version": "1.3",
  "size": 48213, "sha256": "64 lower-case hexadecimal digits", "url": "https://bots.example/scout-1.3.tfbot", "min_mod": "0.4.23" }
```

- `release`: a whole number that only grows. The game never takes one at or below a release it had. `version` is what is shown.
- `size` and `sha256` are those of the whole file, 16 MiB at most. `url` must be HTTPS and may be left out (`downloadUrl`); it may redirect to another HTTPS address. `min_mod` is optional.
- The new file is installed without a question, after these checks: size, fingerprint, a readable `.tfbot`, the same `id`, a brain this game knows. Otherwise nothing changes and the log says why.
- Your file in `Bots/` is never written. The new one is in `Bots/.updates/ID/`, and the options offer FORMER NAME to go back; the release left is not taken again. Putting another file in `Bots/` starts over from it.
- The **mod** uses the network, never the bot: a brain has no way to reach it. A static page is enough to publish updates. In a browser, the address must allow other sites (CORS).

### `character` (optional)

The look the bot brings with it. Without it, or when the reader finds anything wrong in it, the bot wears the look of PEBBLE, white, which TF.Bots brings (a free archer before 0.3.10): it never loses its seat for it.

```json
"character": { "color": "B9A3F0", "pictures": { "body": "body.png", "head": "head.png", "...": "..." } }
```

- `color`: `RRGGBB`, for the bot's arrows, shield, frame and light, and for its texts without the next field.
- `name_colors`, optional: up to three `RRGGBB`, the colour of the bot's name (under its portrait, P2 to P4 above it and beside the scores) with the plain look, then with `_dark`, then with `_light`. TF.Bots before 0.3.2 ignores it.
- `light_color`, optional: `RRGGBB`, the lighter colour that goes with `color`; made from it otherwise. `gender`, optional: `male`, `female` (the default) or `other`, for the game's awards. TF.Bots before 0.3.13 ignores both.
- `head`, optional: `[x, y]`, the middle of the head on `card_free` (60 x 120), `[30, 27]` otherwise. Small pictures of the bot, as in BOT LEAGUE, are centred on it. TF.BotLoader before 0.4.22 ignores it.
- `sheets`, instead of `pictures`: see below. TF.Bots before 0.3.13 does not read it, and the bot wears PEBBLE's look.
- `pictures`: every part below (`corpse` may be left out: the green archer's body then; TF.Bots before 0.3.6 ignores it), and its entry in this file. Another part's name is `[a-z0-9_-]`, 1 to 32 characters. Each entry ends with `.png` and is listed in `files`, as any other entry.
- Other shades, optional: a part's name followed by `_dark` or `_light` (`body_dark`), of the part's own size. The same bot in two or three seats wears the plain look, then the dark one, then the light one; a part without its shade is the plain one. Several parts may name the same entry. TF.Bots before 0.3.2 ignores them: the second seat takes a free archer. From 0.3.2 to 0.3.6 the third shade was called `_grey`: that name is no longer read, and the third seat takes a free archer.
- A picture is a PNG of 8 bits a channel, with opacity, not interlaced, of 1,024 x 1,024 pixels and 1 MiB at most. Its size is read from its header before it is opened.
- Your own pictures only: nothing taken from TowerFall's files.
- It changes nothing in how the bot plays.
- In Versus, unless the option BOTS OWN LOOKS is off, or other seats wear all its shades already. In Quest and Dark World another bot plays, PEBBLE, in its own look. A look added or changed while the game runs is worn from the next start.
- The look is one more archer in the game's list, so a player scrolling through the archers can pick it too, but not its other shades (read in FortRise's code, not tried in the game).
- `tools/character.py` puts pictures in a `.tfbot`. Why it is so: [ADR 0012](adr/0012-character-in-the-file.md). A part or a field a reader does not know is ignored.

| Part | Whole picture | Frames | Origin of a frame |
|---|---|---|---|
| `body` | 80 x 60 | 12 of 20 x 20, 4 a row | 13, 20 |
| `head`, `head_nohat`, `head_crown` | 50 x 10 | 5 of 10 x 10: ahead, up, down, back, ducking | 6, 0 |
| `bow` | 48 x 10 | 4 of 12 x 10: drawn, half drawn, at rest, drawn without an arrow | 2, 5 |
| `hat` | up to 20 x 20 | 1 | |
| `card`, `card_free` | 60 x 120 | 1: the archer chosen, not chosen yet | |
| `win`, `lose` | 50 x 50 | 1 | |
| `gem_menu` | 180 x 20 | 9 of 20 x 20: off, on, then 7 of a gleam | 10, 10 |
| `gem` | 70 x 10 | 7 of 10 x 10 | 5, 5 |
| `corpse`, optional | 72 x 20 | 6 of 12 x 20: on the ground, falling, pinned by an arrow, sitting against a wall, thrown, over a ledge | 6, 20 |

`body`'s frames, facing right: 0 standing, 1 to 3 running, 4 on a ledge, 5 and 6 jumping, 7 and 8 falling, 9 and 10 dodging, 11 ducking. The animations are the same for every bot. A pixel is fully opaque or fully clear. The arrow shown while aiming is drawn by the mod in the bot's `color` and its lighter shade. The statue, the sounds and the victory music stay the game's.

**Drawn large.** `"large": { "card": "large.png", "card_free": "large_free.png" }`, optional: the bot in 100 x 200 pixels, for its page in BOT LEAGUE. `card_free` is shown first, `card` when the player chooses to fight it; alone, `card` is always shown. Without `large`, the 60 x 120 card is enlarged. Read since TF.BotLoader 0.4.26, ignored before. `python3 tools/character.py --large BOT.tfbot OUT.tfbot CARD.png [CARD_FREE.png]` puts them in.

**Whole sheets.** A look made for ArcherLoader goes in as it is, with more of its own: team colours, statue, aimer, flash of the corpse, and rolling with the hat, without it and crowned.

```json
"character": { "color": "AC82FF", "light_color": "C8ADFF", "gender": "male",
  "sheets": [ { "atlas": "atlas.png", "menu": "menuatlas.png" }, { "atlas": "atlas_dark.png", "menu": "menuatlas_dark.png" } ] }
```

- One to three pairs: the plain look, the dark one, the light one. `atlas` is 320 x 248 and `menu` 256 x 162, PNG as above.
- Each picture has a fixed place, `x, y, width x height`:
  - `atlas`: body 0, 0, 144 x 80 (red team 146, 0; blue team 0, 82); head 146, 82, 60 x 40 (red 208, 82; blue 0, 164); head without a hat 62, 164; crowned head 124, 164; bow 186, 164, 24 x 30 (red 212, 164; blue 238, 164); corpse 0, 206, 72 x 20 (red 74, 206; blue 148, 206; flash 222, 206); statue 296, 206, 20 x 20; its glow 0, 228; gem 22, 228, 40 x 20; aimer 64, 228, 30 x 10; hat 96, 228, 8 x 4 (red 106, 228; blue 116, 228).
  - `menu`: card not chosen yet 0, 0, 60 x 120; card chosen 62, 0; victory 124, 0, 50 x 50; defeat 176, 0; gem 0, 122, 160 x 40.
- `body`: frames of 12 x 20, 12 a row, origin 8, 20. 0 standing, 1 and 2 running, 3 on a ledge, 4 to 6 jumping, 7 and 8 falling, 9 dodging, 10 ducking; then a row of 8 for rolling with the hat, one without it, one crowned.
- Heads: frames of 10 x 10, 6 a row, origin 7, 0. The first row ahead, up, down, back, ducking; the second and third falling; the fourth jumping. Bow: frames of 12 x 10, 2 a row, origin 2, 5 (`bow_origin`, 0 to 12, gives another first number, for what is held by its middle; read since TF.BotLoader 0.4.5): drawn, half drawn, at rest, then 4 drawn without an arrow. The gems: 20 x 20 and 10 x 10, in the order of the table above, the menu's with one more of the gleam.
- `python3 tools/character.py --archers BOT.tfbot OUT.tfbot GRAY [DARK [LIGHT]]` puts ArcherLoader folders laid out this way in a `.tfbot`. Only the bow's `OriginX` is read in their `spriteData.xml`: the frames above are the mod's.

- An entry whose hash is wrong, or that `files` does not list, still makes the whole file invalid.

### `brain`

Its code: which brain of TF.BotLoader plays the bot, and with what data. Every brain gives the inputs of the next frames, up to 30 ahead, computed beside the game ([commands.md](commands.md)).

| Field | Meaning |
|---|---|
| `kind` | The brain's name. A reader only plays the kinds it knows; any other kind is listed as "needs a newer TF.Bots" and is never seated. |
| `version` | The brain's version. A reader refuses a version it does not know. |
| `params` | For `tfbots.search`: the search weights, named after the fields of `BotParams` (`TF.Bots/src/TfBotEngine/BotParams.cs`). Any field not given keeps its default, any unknown name is refused, and each value must lie within its `BotParamRange`. The `Strat…` weights choose a goal beyond the search's horizon (a chest, an arrow, the centre, a height, safety, the enemy): `StratPull` is how hard it draws the bot, 0 (the default) turns it off, and the others weigh each goal against the rest. A TF.Bots from before 25/12/2026 refuses a file that names them. `NoShoot`, `NoJump` (never a jump, nor a hyperdash) and `NoPlainDodge` (a dodge only into a hyperdash, or to catch an arrow) at 1 are rules the bot never breaks; the last two need TF.BotLoader 0.4.0. For `tfbots.echo`, optional: habits of the imitated player, as rules above its network (`EchoHabits.cs`), each a number of game frames, 0 or not given: off. `LastDodge` (0 to 20): an arrow that hits within that many frames is dodged, or moved away from while no dodge is ready. `HeadDodge` (0 to 20): the same for an enemy about to land on its head. `TrueAim` (0 to 40): a shot leaves the way that hits within that many frames when the network's does not. An unknown one is refused; a TF.Bots that does not know them plays the network alone. |
| `value_net` | Optional. The leaf network: the zip `file`, its blend `weight` (0 to 1) and `scale`, `top_k` candidates rescored (0 means every candidate, at most 48), and whether the accumulator is updated `incremental`ly; all five fields are required. It must be in layout 1 or 2 (130 or 178 inputs). |
| `policy_net` | For `tfbots.echo` (a bot that imitates a player): the same, 184 inputs and 21 outputs. For `tfbots.neural`: `{ "file": "policy.hfnn" }`, a policy network with 12 button outputs, or 16 with the hold head (4 durations). |
| `models` | What the search predicts: `walls`, bomb `blasts` (booleans), `specials`: any of `laser`, `bramble`, `drill`, `bolt`, `toy`, `feather`, `trigger`, `prism`. Without `models`, the brain's own defaults. |

Kinds known in v1:

The kinds `tfbots.*` were written `hyperfold.*` before TF.Bots 0.3.0. A reader takes both names for ever; TF.Bots before 0.3.0 knows only the former ones.

- **`tfbots.search`, version 1:** Lili's Search, the planner. ORACLE, WARDEN, ZEALOT and the other search bots are Lili's Search with their own weights, some with a value network.
- **`tfbots.neural`, version 1:** the policy network bot.
- **`ebe1kenobi.nova`, `ebe1kenobi.jimmy`, `ebe1kenobi.kepler`, version 1:** NOVA, JIMMY and KEPLER by ebe1kenobi (github.com/ebe1kenobi), ported to TF.BotLoader. No other field: everything they need is in their code. They read the level as it is, whatever reaction time is asked.

### `rules`

| Field | Meaning |
|---|---|
| `nodes_per_second` | **Required**, 1,000 to 100,000,000. **Its CPU**, in search nodes a second, what it needs to play as it was rated. A bot that does not search gives what its decisions cost, in the same unit: about 4,600 nodes are a millisecond of a PC, so 0.1 ms a decision, 60 times a second, is 28,000 (ECHO says 30,000, JIMMY 5,000). BOT LEAGUE refuses a file without it; the game still reads such a file made before (1/1), as if it said 300,000. The game gives it at most this: the option BOT CPU, a slow device or BOT LEAGUE only lower it. A bot that needs more than the option gives is not offered, except on a seat it already holds. |
| `memory_mib` | Optional, 1 to 4,096, default 64. **Its memory**: the MiB it needs while it plays, its networks and tables included. TF.BotLoader 0.4.19 reads it and tells the host (`BotHost`); a device or a page short of memory can leave the bot out rather than run out in a match. Measured for our bots; a bot that needs more than it says may be refused later. |
| `tick_hz`, `decide_hz` | Optional, informative: the rate it was trained at (60, the game's). |
| `tfex` | Historical, read and ignored. |

### `files`

A `sha256:` hash for every network entry. A reader refuses the file if a hash is wrong or an entry is missing. Every entry other than `bot.json`, `README.md` and `LICENSE` must be listed here. The bot's **identity hash** is the SHA-256 of `bot.json`'s bytes followed by the bytes of each file listed in `files`, in ordinal (byte) order of their names; `README.md` and `LICENSE` are not part of it. Its first 6 hex digits identify the bot in logs and match reports.

## Where the files go

- **Local Play:** the mod TF.Bots reads `<TowerFall folder>/Bots/*.tfbot`, the folder the player uses, created by the mod at its first start. It also reads the `bots/*.tfbot` of every mod that depends on TF.Bots, unpacked in `Mods/` (not from a zip). The list is read again when the seat menu opens, so a new file shows up without restarting the game.
- **Browser Local Play:** the mod first reads `/Saves/TF.Bots/Updates/*.tfbot` (explicitly installed copies). For each `id`, the first valid file with a known brain there, in ordinal filename order, takes priority over both normal folders even if its `version` sorts lower. A refused or unsupported update does not hide a playable copy. No player or shipped file is overwritten.

## Bots that improve themselves

Some bots keep learning while they play: their networks or weights change after games. Such a bot exists as **two copies of the same `.tfbot`**:
- **The placed file** is the one the player put in the bots folder. Readers never write to it.
- **The live file** is a working copy that the reader loads, plays, improves and saves again.

### Manifest fields for learning bots

```json
"learning": { "mode": "online", "save_every_games": 1, "keep_every": 50 },
"lineage": { "origin": "sha256:…", "generation": 412, "parent": "sha256:…", "games": 3120, "updated": "2026-12-17T03:10:00Z" }
```

- **`learning`** is optional; without it, the bot is fixed. Fields:
  - `mode`: `"online"` (learns from its own games) or `"none"`;
  - `save_every_games`: how often the live file is written;
  - `keep_every`: every how many generations a snapshot is kept.
- **`lineage`** is written by readers, never by hand. Fields:
  - `origin`: identity hash of the placed file this line started from;
  - `generation`: number of saves since then;
  - `parent`: identity hash of the previous generation;
  - `games`: games played since `origin`;
  - `updated`: time of the last save.
- The `files` hashes and the identity hash change with every generation; `id` stays the same.

### Where the copies live

| Side | Placed file | Live file | Snapshots |
|---|---|---|---|
| Local Play mod | `<TowerFall>/Bots/NAME.tfbot` | `<TowerFall>/Bots/.live/ID/current.tfbot` | `.live/ID/gen-NNNNNN.tfbot` |
| Browser Local Play | as above, or an installed update | `/Saves/TF.Bots/Live/ID/current.tfbot` (only `Saves` is kept by the browser) | `/Saves/TF.Bots/Live/ID/gen-NNNNNN.tfbot` |

### Which copy is loaded

1. Read the placed file and compute its identity hash `H`.
2. If `.live/ID/current.tfbot` exists, is valid, has the same `id`, and its `lineage.origin` equals `H`, load the live file (the improved version).
3. If not, the placed file is new or was replaced:
   - start a new line from it (`origin = H`, `generation = 0`);
   - if a live file of another origin exists, move it to `.live/ID/retired-<old origin, 12 hex>/` first. Training is never thrown away.
   - except a network that mutates whose new file holds the same first network (new drawings, another description): it goes on with what it learned, and the former line is still copied to `retired-…/`.
   - if the live file cannot be read (damaged, or not valid), move it to `.live/ID/unreadable-<its SHA-256, 12 hex>/` instead. Either way the live folder's files (`current.tfbot` and the snapshots) move together, and a folder name already taken gets `-2`, `-3`, … appended.
4. Fixed bots (no `learning`) are always loaded from the placed file, and no live copy is made.

### Writing

- **Atomic save:** write `current.tfbot.tmp`, `fsync` it, then rename it over `current.tfbot`. A crash leaves either the old or the new generation, never half of one.
- **Snapshots:** every `keep_every` generations, copy the new file to `gen-NNNNNN.tfbot`. Snapshots are never deleted automatically.
- **Exporting:** the mod's log shows the generation. A player who wants to share the improved bot copies `current.tfbot`. It is a normal `.tfbot` that another reader treats as a new placed file, starting a new line from it.

### Learning the search weights

A learning `tfbots.search` bot (`learning.mode` `"online"`) tunes the weights its file lists in `brain.params`, each within its range; weights it does not list keep the brain's defaults and are not learned. Switches (`NoShoot`, `NoJump`, `NoPlainDodge`, `Acrobat`, `Skate`, `HyperOnly`, `AdaptiveReplies`), which the brain only compares with 1, keep the file's value. A learning bot that lists no weight plays as a fixed one.

- **Algorithm:** SPSA on match results (`TfBotLearn` in the reference reader). The weights are taken as shares of their ranges (0 = minimum, 1 = maximum). Each step draws a random sign `Δ` (±1) per weight and plays `games_per_side` games at `θ + c_k Δ` and as many at `θ − c_k Δ`, alternating, both points clamped to the ranges. Then each weight moves by `a_k (score+ − score−) / (x+ − x−)`, at most `max_step`, clamped to its range; a game scores 1 for a win, ½ for a draw, 0 for a loss. The gains shrink with the step `k`: `c_k = perturbation / (k + 1)^perturbation_decay`, `a_k = gain × (1 + stability)^gain_decay / (k + 1 + stability)^gain_decay`. Defaults: 4 games a side, perturbation 0.1, gain 0.01, stability 10, decays 0.602 and 0.101, max step 0.05.
- **What a generation holds:** `brain.params` is the current estimate `θ` (not the perturbed point being played), so a shared `current.tfbot` plays the best weights known. `learn.json` holds the rest of the learner's state, so learning resumes where it stopped:

```json
{
  "format": "tfbot-learn/1", "algorithm": "spsa",
  "settings": { "games_per_side": 4, "perturbation": 0.1, "gain": 0.01, "stability": 10, "gain_decay": 0.602, "perturbation_decay": 0.101, "max_step": 0.05 },
  "params": ["KeepAway", "Kill"], "theta": [0.72, 0.93],
  "step": 12, "rng": "6c1f0a9e2b7d4c31", "delta": [1, -1],
  "plus": { "games": 2, "score": 1.5 }, "minus": { "games": 1, "score": 0 }
}
```

  `params` are the learned weights in ordinal order, `theta` their shares of the ranges, `rng` the generator's state (splitmix64, 16 hex digits; a new learner seeds it from the line's `origin`), `delta` the current pair's signs (`null` before its first game), `plus`/`minus` the games played and points scored at each side of the pair.
- **Saving:** every `save_every_games` games the reader saves the next generation (`lineage.games` counts the games), with the new `learn.json` and `brain.params` together. The placed file is never written. A crash leaves the last saved generation and its state.
- **A state that does not fit:** if `learn.json` is missing or unreadable, or `brain.params` differs from its `theta` (the file was edited), the reader keeps the generation and starts a new learner from `brain.params`.
- **Local Play:** the mod plays the next point of a learning bot in Local Play Versus matches and reports each match's result. Co-op matches do not change it.
### Mutating a network

A learning `tfbots.neural` bot (PROTEAN) is the placed file's network plus the mutations it carries (`TfBotMutate` in the reference reader, TF.BotLoader 0.4.24).

- **A mutation** is drawn from one 64-bit number: some neurons moved at random, a whole layer moved a little, a neuron that counts more or less, or a button liked more or less.
- **A try** is the network with one new mutation, and without some of those it carries (each has a 12 % chance of being left out). One try in five brings back a forgotten mutation that had done well. The try and the network as it is play `games_per_side` matches each (3 by default; `learning.games_per_side` in the manifest), in turn. At least as large a share of the points: the try is the network from now on. Else it is as before.
- **Great:** 15 % of the points more, then 8 % more in as many matches again. Such a mutation is never forgotten.
- **What the live file holds:** `policy_net` is the network as it is, not the try; `learn.json` holds the rest (`algorithm` `"mutations"`): every mutation carried, the last 500 forgotten ones with what they brought, the try under way.
- **Which matches:** Local Play Versus played to a winner, whoever the others are. Not BOT LEAGUE (its matches rate the bot), Co-op, online matches, nor a match where the bot played itself. The option BOTS LEARN turns it off: the bot then plays its live file as it is.
- **No progress is promised:** a few matches tell a small gain from luck badly.

`value_net` is never learned while playing.

## Safety

A version 1 file holds data only: numbers, weights, networks, pictures, text. The code that plays it is TF.BotLoader's, named by `brain.kind`: a bad file can make a bot play badly, it cannot run anything. Version 2 brings its own code, run in a sandbox with no file, clock or network ([tfbot-v2.md](tfbot-v2.md)).

## Versioning

- **New optional fields in a v1 manifest:** readers ignore unknown top-level fields, but refuse unknown `params` names.
- **Anything that changes the meaning of existing fields:** the next format, `tfbot/2`.
- **New behaviour inside a brain:** the next `brain.version`.
