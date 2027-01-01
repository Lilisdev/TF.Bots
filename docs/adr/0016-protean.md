# ADR 0016: PROTEAN, a network that evolves

30/12/2026. Accepted (user, 30/12: "a neural network highly mutable it mutates, remember its mutations. and randomly discard some except the ones who made great increase in winrate. It plays only versus bots (not only the best ones, or the last versions and with different reaction time"; "Protean create its own random intermediary loss and reward function. But there is always Death, kill function to optimise"; "Protean versions can ofc play against each other").

`training/protean.py`. PROTEAN is a policy network (what TRACE was: 343 inputs, two hidden layers of 128, the buttons). It starts from TRACE's former network and is, at any time, that network plus the mutations it carries.

**A mutation** is one of these, drawn at random:

- Noise on some neurons, on a whole layer, a neuron that counts more or less, a button liked more or less.
- A **lesson**: it draws its own rewards on the way (1 to 5 terms made of what the network sees: distance, height, speed, arrows, danger, chances to kill...), how far ahead they count, and its own loss (three kinds). It plays 40 rounds trying things out and learns from them. **The kill and the death are in every lesson**, at the end of the round, each worth 1 to 3; all its own terms of a round together weigh 0.5 at most.

**A generation**

1. It forgets each mutation it carries with a chance of 12 %, except the **great** ones.
2. It tries 3 mutations, each alone on top of the rest. One in five is a forgotten one that had done well.
3. The three and the parent play the same 40 starts. The best is kept if it does at least as well as the parent.
4. **Great**: +8 points of win rate, seen again on 80 other starts with less than 5 % of luck. The best of three is lucky by nature: the first +8 is no proof.
5. Every tenth generation, 200 new starts against the best version so far. Better, with less than 5 % of luck: it is the new best version, **the one QUIVER ships** (user, 30/12: "the best protean version is Quiver, Trace is now the NNUE"). The first one takes QUIVER's place, and QUIVER's NNUE goes to TRACE, whatever their strength: that is a choice of who is who. The later ones follow the usual rule for replacing a bot.

A lesson's own rewards never decide anything: only the win rate does.

**Against whom**: bots only, never people. Each start draws a tower, a seat, an opponent and its reaction time (0, 0, 50, 100, 150 or 200 ms): today's bots, older versions, weak ones too, and in 15 % of the rounds two of PROTEAN's own past versions, good or not. Networks as opponents (TRACE's former one, NOVA, PROTEAN) play at 0 ms.

**What it remembers**: every mutation ever tried, with its gain, forgotten or not; what each version carried; each best version. Any past version can be made again.

**Where**: a simulator of the game (not in this repository), much faster than the game but not always the same as it. So a best version there is only a candidate for the game.

Limits known from the start: 40 rounds tell a small gain from chance badly, so much of what it carries does nothing or a little harm; the forgetting is there for that. No progress is promised.

Checks: `python3 tests/Training.Tests/protean_test.py`.

## Its file learns (1/1/2027)

User, 1/1: « protean should have two ** it updates by itself (directly in the .tfbot file) ». From p33 its `.tfbot` has `learning` (`mode` `online`): it is listed as PROTEAN** in the game and on the site, as a bot whose file changes by itself. The mod keeps its live copy (docs/tfbot.md, "Learning bots").

Until TF.BotLoader 0.4.24 nothing changed in that copy on a player's device: the mod learned only search weights. Since then the network mutates from the matches played there (docs/tfbot.md, "Mutating a network"): the same idea as above, without the lessons, judged on a few matches. What a device learns stays on it. The evolution above still makes the versions we ship; a new one starts a new line, the former is kept beside it.
