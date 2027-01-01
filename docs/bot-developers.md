# Make a bot for the league

You make a `.tfbot` file, try it at home, then send it on the Hyperfold website. It is checked, plays rating duels in the real game, and gets a rating.

A `.tfbot` is a ZIP with a `bot.json` (who the bot is, which brain plays it, how it is tuned) and, if the brain needs one, a neural network. For the league it holds data, never code (bots with code of their own: "Your own code" below). This page is the way through; the exact format is in [tfbot.md](tfbot.md).

## Two kinds of bots

| `brain.kind` | What it is | What you make |
|---|---|---|
| `tfbots.search` | Tries many moves ahead in a simulation, scores them, plays the best | Its weights (`params`), and a value network if you like |
| `tfbots.neural` | A network looks at the game and presses the buttons | The network (`policy_net`) |

The league refuses every other kind, and any code. The brains themselves are in TF.BotLoader.

## Your own code: C# or Rust, your choice

A bot with code of its own is written in the language you prefer (user, 1/1: « il faut juste laisser la possibilité de C# ou Rust au développeur de bot »). Both play in local Versus and Co-op; neither is sent to the league yet.

| | C# | Rust (or any language that compiles to WebAssembly) |
|---|---|---|
| What you ship | A FortRise mod beside TF.BotLoader | A `.tfbot` version 2 holding `brain.wasm` |
| How it plays | It implements `TF.Bots.IBotBrain` and registers with `BotRegistry.Register` ([BotApi.cs](../mod/Core/BotApi.cs)); JIMMY and KEPLER are bots of another author made so | TF.BotLoader runs the module in a sandbox and plays the inputs it plans: [tfbot-v2.md](tfbot-v2.md), the kit and an example in [rust/](../rust/README.md) |
| What it sees | The whole game, as the mod does | The view of [tfbot-v2.md](tfbot-v2.md), late by its reaction time |
| Its limits | Those of a mod: it runs with the game's rights | Its declared CPU (its time) and memory; it cannot read a file, the network or the clock |
| Where it plays | Wherever the mod loads | On PC for now; the browser and phones are not done |

State on 1/1/2027: the C# way works today. The WebAssembly host is written and checked beside the mod (NOVA in Rust decides as NOVA in C# and is 1.26 times as fast), not in TF.BotLoader yet.

**Reaction time and CPU.** Every `bot.json` declares both: `"reaction_ms": 67` (4 frames) and `"rules": { "nodes_per_second": 300000 }`. BOT LEAGUE shows them and refuses a file without them. A bot that does not search gives a small number ([how to count it](tfbot.md)).

**Search.** Start with no weight at all: it already plays. Then change a few. Their names, meanings and ranges are in [BotParams.cs](../src/TfBotEngine/BotParams.cs): `Kill` is what a kill is worth, `KeepAway` how much it stays away from an armed enemy while it has no arrow. `NoShoot`, `NoJump` and `NoPlainDodge` at 1 are rules the bot never breaks. They are never learned: a bot that trains at home keeps them as your file says.

**Neural.** An `HFNN` file, written as [NeuralNet.cs](../src/TfBotEngine/NeuralNet.cs) does. What the network is shown, number by number, is `NeuralObservation` in [NeuralBrain.cs](../src/TfBotEngine/NeuralBrain.cs): 334 inputs, or more with its optional blocks. It has 12 outputs, or 16 with the hold head. How ours are trained: [training.md](training.md).

## Make the file

This Python program makes a complete search bot, `scout.tfbot`:

```python
import hashlib, json, zipfile

networks = {}   # {"policy.hfnn": open("policy.hfnn", "rb").read()} for a bot with a network
bot = {
    "format": "tfbot/1", "id": "yourname.scout", "name": "SCOUT", "version": "1.0",
    "author": "Your name", "description": "Keeps its distance.", "modes": ["versus"],
    "brain": {"kind": "tfbots.search", "version": 1, "params": {"Kill": 3000, "KeepAway": 0.9}},
    "files": {n: "sha256:" + hashlib.sha256(d).hexdigest() for n, d in networks.items()},
}
with zipfile.ZipFile("scout.tfbot", "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("bot.json", json.dumps(bot, indent=2))
    for name, data in networks.items():
        z.writestr(name, data)
```

For a neural bot the brain is `{"kind": "tfbots.neural", "version": 1, "policy_net": {"file": "policy.hfnn"}}`.

`tools/character.py` gives the bot its own look, from your own drawings only. It changes nothing in how it plays.

**Check it** with the league's own check, from a copy of this repository (Python 3, nothing to install):

    python3 tools/league/intake.py scout.tfbot

It says `ok`, or `refused:` and why. (`tools/package.py`, `tools/check_schema.py` and `tools/check_versions.py` are for this repository's own mods and bots: you do not need them.)

## Try it at home

1. Install FortRise and TF.BotLoader.
2. Put the file in `<TowerFall>/Bots/`. The list is read again each time the seat menu opens.
3. Start a local Versus match and pick your bot for a seat. If it is not there, the game's log says why.

To measure it against another bot, [duel.py](../tools/duel/README.md) plays many rounds in the real game. A few rounds prove very little.

## What a bot sees, and its limits

- **Reaction time.** A bot sees late, by an even number of game frames: 0, 2, 4 or 6 (a frame is 16.7 ms). Another archer's dash and shots reach it after all of that time; everything else (archers, arrows in flight, chests, items) after half of it. Its own archer and shots are known at once. **In the league it is 4 frames (67 ms) for every bot sent**, whatever `reaction_ms` your file has.
- **Guessing ahead.** A bot is told that it sees late, never by how much. A search bot may carry what it sees forward: `Anticipate`, 0 to 12 frames, 3 by default.
- **Thirty frames.** A bot prepares its buttons 30 game frames ahead at most, and may change them until they are played. The game never waits for it: a bot still thinking goes on with what it had prepared.
- **Late frames cost.** In a BOT LEAGUE match at home, a bot late in a share of its frames counts for less: its rating less 600 x that share. Rating duels wait for every plan, so they do not show a slow bot. Try yours in a normal match. More: [commands.md](commands.md).

## The league

**1. Send it** on the Hyperfold website, signed in.

**2. The check.** A file is refused, with the reason, when:
- it is larger than 8 MiB, is not a valid ZIP, or has more than 32 entries;
- an entry's name is not made of `a-z`, `0-9`, `.`, `_`, `-` (`README.md` and `LICENSE` aside), so no folder either;
- once opened, an entry is larger than 8 MiB, `bot.json` larger than 256 KiB, or all of it larger than 16 MiB;
- `bot.json` does not follow [the schema](tfbot.schema.json), or has no `id`, `name` or `version`;
- its kind is not one of the two above, a weight is unknown or out of its range, or `modes` leaves out `versus`;
- a file is missing, not listed in `files`, or has another sha256;
- a network has the wrong shape, more than 2,000,000 parameters, or one that is not a finite number;
- its `id` begins with `lili.` or `hyperfold.`, kept for our own bots;
- its `version` does not come after the ones the league already has for that `id`.

**3. The rating duels**, in the real game: Last Man Standing, one against one, 4 frames of reaction. Your bot meets five bots, the same for everybody: RUMBLE, ORACLE, TRACE and ECHO at 4 frames, and a fifth, not in this repository, at 0. Against each it plays 10 pairs of rounds. A pair is one level played twice, the seats exchanged: 100 rounds in all, on the same levels for every bot. Nothing stops early, whatever the score. A learning bot plays as its file is and learns nothing there.

Two more reasons to be refused come from here: `crashed in game` (the same duel failed three times), and `never acts in game` (it pressed nothing at all).

**4. The rating.** It is shown as **10.0** for the average of our ten bots at 4 frames (the game and the site show the rating divided by 100: 1000 points is 10.0). No bot has a fixed rating. It is worked out from all the league's duels, on the same scale as the players' Glicko ratings: twice as spread as usual, so 8.0 above another bot means about ten wins to one. It goes from 0.0 to 30.0. A hundred rounds leave much to chance: a gap of 1.0 between two bots proves nothing.

**5. A new version.** Keep the `id`, raise the `version`: 6 characters at most, compared one character after the other. `1.9` comes after `1.10`, so prefer `1.09`, `1.10`. A version number is never used twice, even after a crash in the game. A file the game cannot read is refused with that reason; a duel that stops because of our machine never counts against your bot. The new version plays its own duels and gets its own rating. An `id` belongs to the account that first sent it: a file with the same `id` from another account is refused.

## The state of a bot sent

What the website reads, one JSON file for each bot sent:

```json
{"status": "playing", "reason": "", "played": 2, "of": 5, "name": "SCOUT", "version": "1.0", "author": "Your name"}
{"status": "rated", "reason": "", "played": 5, "of": 5, "name": "SCOUT", "version": "1.0", "author": "Your name", "rating": 1042, "ecart": 2}
{"status": "refused", "reason": "not a valid zip", "played": 0, "of": 5, "name": "", "version": "", "author": ""}
```

- `status`: `queued`, `playing`, `rated` or `refused`. `reason` is empty unless refused.
- `played` and `of` count duels, not rounds.
- `rating` is there once rated; `ecart` is how much the scale is spread (2).
- `name`, `version`, `author` and `reason` come from a stranger's file: one short line each, to show as plain text.
