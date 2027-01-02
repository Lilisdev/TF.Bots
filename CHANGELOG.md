# Changes

From 0.3.1 on (made, never delivered), a number is never used again for another content.

## 087: TF.Bots 0.4.45, TF.BotLoader 0.4.29, TF.HyperfoldBots 0.1.21

- The archer shared by the bots is called DEFAULT BOT (user, 2/1). NOVA, KEPLER, JIMMY and PROTEAN have no archer of their own and wear it, as any bot whose file brings none; PEBBLE wears its alt. Their files no longer hold a copy of it. They play as before.

## 086: TF.Bots 0.4.44, TF.HyperfoldBotLeague 0.1.45

- BOT LEAGUE: the device used last is shown by the game's own icon, at its full size (user, 2/1); at half its size in the lines of TOP 100 HUMANS. Before, small drawings of ours.

## 085: TF.Bots 0.4.43, TF.HyperfoldBotLeague 0.1.44

- BOT LEAGUE: the new rating is saved as soon as the match ends. Before, it was only once the end screens were passed: closing the game on them lost the match.

## 084: TF.Bots 0.4.42, TF.BotLoader 0.4.28, TF.HyperfoldBots 0.1.20, TF.HyperfoldBotLeague 0.1.43

- A player cannot take a bot's look in the archer selection (user, 1/1).
- One grey for each bot that has drawings of its own, as it is never twice in a match; PEBBLE keeps three, for Quest and Dark World (user, 2/1). Two bots that look alike (PEBBLE, NOVA, JIMMY, KEPLER, PROTEAN) take different greys.
- Never the same bot twice in a local Versus match (user, 1/1): the options pass over a bot another seat has.
- Options: each seat has its bot, then its version: the reaction time, and with BOT LEAGUE its CPU and its rating (user, 1/1). It replaces `REACTION TIME`, one for all; a saved one is kept until a version is chosen. For other mods: `BotHost.Rated`.
- BOT LEAGUE: the CPU shown is the raw one (user, 1/1: « I want raw CPU measure »): the processor's instructions a bot takes for a second of the game, all its work, counted in matches (`950M/S`, `1.2G/S`; `-`: not measured). `rules.nodes_per_second` stays the limit of a search bot and is no longer shown.
- BOT LEAGUE: the CPU of every version is measured in the real game, and the ratings count twelve more duels of SWIRL, QUIVER and ZEALOT against themselves (480 rounds): nothing shows that a longer reaction makes a bot better.
- BOT LEAGUE: the touch pad has a rating of its own; keyboard and controller share one, with the picture of the device used last (user, 1/1). The rating there was goes to the device of the next match. For other mods: `League.DeviceKind`, `On`, `HumanBoard`, `HumanRankOn`.
- For netplay engines: `BotHost.Sit(bot, seat, inputDelay)` says which player a bot is when `TFGame.PlayerInputs` does not hold it.
- `tools/duel`: `TFBOTS_COUNT=1` counts them.

## 083: TF.Bots 0.4.41, TF.BotLoader 0.4.27, TF.HyperfoldBots 0.1.19, TF.HyperfoldBotLeague 0.1.42

- BOT LEAGUE: no more `BOTS BEATEN 2/11`, nor the crown on the card of a bot beaten (user, 1/1: « useless »). Matches won and lost against a bot stay on its page.
- BOT LEAGUE: the next match says `NEXT: ECHO`, then a line each for the reaction time, the CPU and the rating (user, 1/1); no more `FIRST TO 5`.
- Every `.tfbot` declares its reaction time, `reaction_ms`, one a file (user, 1/1: « reaction time is per version »). An uploaded file without it is refused; an older file still plays, at 4 frames. Our bots play as before.

## 082: TF.Bots 0.4.40, TF.HyperfoldBotLeague 0.1.40

- BOT LEAGUE: a version of a bot has one reaction time, one CPU and one rating, and is one line on the bot's page (user, 1/1: « reaction time is per version »). Up and down choose the version to fight. The table with a column for each reaction time is gone.

## 081: TF.Bots 0.4.39, TF.BotLoader 0.4.26, TF.HyperfoldBots 0.1.18, TF.HyperfoldBotLeague 0.1.39

- ECHO's page in BOT LEAGUE shows the drawings made for it, 100 x 200 (user, 1/1): one when the page opens, the other a moment before the match.
- A `.tfbot` may bring such drawings, `character.large` (docs/tfbot.md); `BotLooks.Large` gives them to another mod; `tools/character.py --large` puts them in a file.

## 080: TF.Bots 0.4.38, TF.HyperfoldBotLeague 0.1.38

- A bot's sheet shows its ratings alone, no more `MARGIN` line (user, 1/1).

## 079: TF.Bots 0.4.37, TF.BotLoader 0.4.25, TF.HyperfoldBots 0.1.17, TF.HyperfoldBotLeague 0.1.37

- Every `.tfbot` declares its CPU, `rules.nodes_per_second` (user, 1/1: « CPU is something a tfbot MUST declare »), and BOT LEAGUE shows it: no more `NO SEARCH`. A bot that does not search gives a small number. An uploaded file without it is refused; an older file still plays, as 300,000. The option BOT CPU goes for every bot. Our bots play as before.
- BOT LEAGUE: the sheet of a bot lets the player choose its reaction time (LEFT/RIGHT), with its rating there: the best bots can be met at their best.
- TOP 100 HUMANS: a name cut in its column is said whole under the page.

## 078: TF.Bots 0.4.36, TF.HyperfoldBotLeague 0.1.36

- BOT LEAGUE: the crown of a bot beaten is under the number of versions, not behind it.
- End-to-end test `learns-in-teams`.

## 077: TF.Bots 0.4.35, TF.BotLoader 0.4.24, TF.HyperfoldBots 0.1.16, TF.HyperfoldBotLeague 0.1.35

- ECHO's face is the one its artist drew again (user, 1/1: « Echo face changed too much »): 076's is gone, only a thin mouth is added on the two cards.
- BOT LEAGUE: TOP 100 BOTS and TOP 100 HUMANS, not 10 (user, 1/1). Ten rows are seen at once, the D-pad goes down the list; the people's list can be entered too. `League.HumanTop` may give up to a hundred.
- BOT LEAGUE shows the CPU each bot asks, on its sheet and for the next match (user, 1/1): `CPU 300K/S`, search nodes a second; `CPU: NO SEARCH` for a network or a ported bot. `BotHost.List`: one more value, the nodes a second (0: no search).
- PROTEAN** really changes by itself (user, 1/1: « it updates by itself (directly in the .tfbot file) »): after each Local Play Versus match its network tries a mutation, keeps it or not, remembers it, in its live `.tfbot` (docs/tfbot.md, "Mutating a network"). Before, it had the two stars and a live copy that nothing changed. `BotHost.SetLearns`: BOT LEAGUE matches teach it nothing. End-to-end test `bot-learns`.
- The sheet of a bot says how sure its ratings are: MARGIN, under those of the installed version. Two ratings that differ by less may be the same (user, 1/1). `ranks.json`: `margin`, optional.
- BOT LEAGUE: leaving a match after its first round is a defeat; the pause menu says so. The next bot is named, with its rating, at the end of a match, and drawn among those of the player's level, not always the closest.
- BOT LEAGUE page: bots beaten (a crown on their card), best rating, what the placement matches are for, `7 VERSIONS` (user, 1/1) instead of `7 RATED`, FIRST TO 5. A win against a bot 3 points weaker, chosen on its sheet, does not lengthen the streak.
- PROTEAN** in BOT LEAGUE is the bot of its file, the one that was rated, not the mutation it was trying. In teams its mate's points are its own. A result that cannot be saved loses that match only. A new file of the same network keeps what it learned; a bot that learns is never updated. (critique 1/1)
- An author's server that stops in the middle of a file is left after five minutes.
- Options: BOT CPU says that a bot that asks for more is not listed.

## 076: TF.Bots 0.4.34, TF.BotLoader 0.4.23, TF.HyperfoldBots 0.1.15, TF.HyperfoldBotLeague 0.1.34

- A `.tfbot` may keep itself up to date (user, 1/1): when its file gives an `updateCheckUrl`, the game asks that address once a start and installs the newer version by itself, after checking it. Shown `NAME*`; `NAME**` changes by itself while it plays; no star, it never changes. The option UPDATE BOTS turns it off, FORMER NAME goes back. The mod uses the network, never the bot (docs/tfbot.md, "Updates").
- End-to-end test `bot-updates`.
- ECHO's face drawn again on its two cards: an eye, a nose and a mouth that can be read, a clean line between the man and the machine (user, 1/1).
- The icon of BOT LEAGUE: two plain eyes that no longer seem to run, dithered shadows (user, 1/1).

## 075: TF.Bots 0.4.33, TF.BotLoader 0.4.22, TF.HyperfoldBots 0.1.14, TF.HyperfoldBotLeague 0.1.33

- Every bot wears a crown on its picture of victory, as the game's own archers do (user, 1/1). Drawn for us.
- A picture of defeat shows one reaction: a drop of sweat (ECHO, QUIVER, SWIRL), a sigh (DRIFT, ORACLE, RUMBLE, TRACE, WARDEN, ZEALOT), or stars around the head (PEBBLE, NOVA, JIMMY, KEPLER, PROTEAN) (user, 1/1).
- BOT LEAGUE: the small pictures are centred on the head of every bot; ZEALOT's was out of sight (user, 1/1). Where the head is comes from the file, `character.head`, instead of being guessed from the pixels.

## 074: TF.Bots 0.4.32, TF.BotLoader 0.4.21, TF.HyperfoldBots 0.1.13, TF.HyperfoldBotLeague 0.1.32

- Every bot's gem in the archer select is a solid cut gem in its colour, shaded as the game's own archers' gems (user, 1/1: « bot gem in champ select are too low res »). New versions of all fourteen bots, same play.
- NOVA, JIMMY, KEPLER and PROTEAN, bots without an archer of their own, wear a simple PEBBLE (user, 1/1): the same standing picture on both cards, eyes closed before the seat is chosen, open once it is; the same head for a win and a loss, only the eyes change (^ ^ and x x). PEBBLE keeps its lively portraits. PROTEAN had no look: it has this one.
- QUIVER 7ff7a5: its aiming crossbow is a bit smaller (user, 1/1): one pixel shorter at the front and at each end of its arms, in its three shades. Same play.
- BOT LEAGUE: a match is best of nine, to the first to five rounds on one random tower (user, 1/1: « the bot league is best of 9 »; it was best of five). The page says « NEXT MATCH: BO9 ».
- BOT LEAGUE roster: a card counts each version at each reaction time, « 7 RATED » (user, 1/1: « reaction IS a version »).
- PROTEAN p33 is a learning file (`learning`, docs/tfbot.md): the game lists it as PROTEAN** (user, 1/1: « protean should have two ** it updates by itself (directly in the .tfbot file) »). Same network as p32. What changes its network is still its own evolution, off the game (ADR 0016), shipped as new versions; the game keeps its live copy, it does not train a network.
- The search bots' planner is called Lili's Search in the texts (user, 1/1).
- tfbot/2: the kit to write a bot in Rust (`rust/tfbot`), NOVA in Rust deciding as NOVA in C; the host's check times NOVA in C# beside them.

## TF.Bots 0.4.31, TF.BotLoader 0.4.20 (1/1/2027)

- JIMMY no longer stalls the game: his path search kept its open list sorted again at each step (up to 241 ms for one decision, some 15 frames, on a PC); with a priority queue it finds the same path, and his worst decision in a match fell to 4 ms (one of 92 ms, his very first search). Measured in the game against PEBBLE: 4 rounds won of 4, as before.
- The log says the worst decision and the late frames of a brain computed on the game's thread (NOVA, JIMMY, KEPLER).

## TF.Bots 0.4.30, TF.BotLoader 0.4.19, TF.HyperfoldBots 0.1.12, TF.HyperfoldBotLeague 0.1.31 (1/1/2027)

- BotHost.List gives where each bot comes from, last field: "mod:NAME" (a mod brings it), "player", "update" (a browser update), "" for TF.Bots' own; a host page can show the loaded bots and which mod to untick.
- PROTEAN p32, the network that mutates itself, shipped as a .tfbot (its best version so far).
- JIMMY, by ebe1kenobi (github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy), ported to TF.BotLoader as a .tfbot (kind `ebe1kenobi.jimmy`) and shipped in TF.HyperfoldBots: a set of rules, moves measured by hand and chained by a path search. Unlike the original, it never stops its archer dead by writing its speed in the game: it plays by its buttons only.
- KEPLER, by ebe1kenobi (github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler), ported to TF.BotLoader as a .tfbot (kind `ebe1kenobi.kepler`) and shipped in TF.HyperfoldBots: it simulates its own jumps and dashes, and crosses each level by a map of moves made in the background when the round begins.
- JIMMY and KEPLER are credited in THIRD-PARTY.md (with NOVA), in the README and in the packages; JIMMY's sheet says he always shoots straight ahead; his shot delay is seeded by his seat and a new round starts clean.
- The .tfbot declares its reaction time, its CPU and now its memory (`rules.memory_mib`, 64 MiB when not given): a file whose data alone is more than it declares is refused. docs/tfbot.md starts from that: what the bot declares, then the code that gives the inputs of the next frames.
- NOVA, ECHO, TRACE, JIMMY, KEPLER and the co-op bot decide 60 times a second on any screen (75, 100, 144 Hz screens made them decide less often).
- Options: a seated bot stays in its list when BOT CPU is lowered; its seat no longer says OFF while it plays. NOVA is timed on the device as the others.
- BOT LEAGUE: a person has a rating and a human rank, no bot rank. « RATING 10.1 » on the next match, « 4 VER. » on the cards, an arrow under the roster when it has more bots. A bot rated at 0 frames only says « 0 FRAMES ONLY: PLAY IT IN VERSUS ». A match that fails to start gives the seat back.
- Other authors' bots (NOVA, JIMMY, KEPLER) wear PEBBLE's look, with a plain head and two dots for eyes.
- BOT LEAGUE: no bot colours in TOP 10 BOTS nor on the next match, only in the roster.
- DRIFT 1.1.4 keeps its two small pistols (the bow of 1.1.2 is taken back); RUMBLE 3.1.2 holds no weapon at all, as it never shoots.
- New win portraits for DRIFT, ECHO, QUIVER and TRACE (DRIFT 1.1.3, ECHO dc153d, QUIVER 7ff7a4, TRACE 43e022), in their three shades.

## TF.Bots 0.4.29, TF.BotLoader 0.4.18, TF.HyperfoldBots 0.1.11, TF.HyperfoldBotLeague 0.1.30

(TF.Bots 0.4.28, TF.BotLoader 0.4.17, TF.HyperfoldBots 0.1.10, TF.HyperfoldBotLeague 0.1.29: made, never delivered.)

- DRIFT 1.1.2 holds a bow, not the twin pistols its delivered sheets had; RUMBLE 3.1.1 gets the clearer, curved bow. Their play is unchanged.
- NOVA, by ebe1kenobi (github.com/ebe1kenobi/tf-mod-fortrise-ai-nova), ported to TF.BotLoader as a .tfbot (kind `ebe1kenobi.nova`) and shipped in TF.HyperfoldBots, credited on its sheet.

- ECHO dc153c (BOT LEAGUE 5.9 at 4 frames, the previous one 1.5): on top of its network, three habits of the player it imitates, all measured in human-against-human matches only: a dodge at the last moment when an arrow is about to hit, getting out from under an enemy about to land, and a shot corrected when it would miss (`brain.params`: `LastDodge`, `HeadDodge`, `TrueAim`; off when absent). Judged before it was kept: 73.9 % (69.3 to 78.0) of 200 pairs against ECHO a9c3f9, and as close to the player's way of moving.
- BOT LEAGUE: its menu icon drawn again 60 pixels high, as large as VERSUS's arrows, pixels the same size as theirs.
- BOT LEAGUE: each bot once in the roster (a bot brought by a file hides TF.Bots' own bot of the same name, as in the game's lists); a bot's card says how many of its versions the league rates ("4V"); reaction times are a number of frames before a small stopwatch.

## TF.Bots 0.4.26, TF.HyperfoldBotLeague 0.1.27

- BOT LEAGUE rates older versions of the bots too, measured under today's rules (4 frames, 20 rounds against each of five bots, in the real game): DRIFT 1.0.8, ORACLE 2025b8, RUMBLE 2025b6, SWIRL 2025b6, 3.0 and 3.1.9, WARDEN 2025b8, ZEALOT 2025b6 and 3.0.6. They show on each bot's sheet, under its versions.

## TF.Bots 0.4.25, TF.BotLoader 0.4.15, TF.HyperfoldBotLeague 0.1.26, TF.HyperfoldBots 0.1.8

- (TF.Bots 0.4.24 and TF.HyperfoldBotLeague 0.1.25 made, never delivered: the small pictures showed only the hair.)

- A bot's sheet shows its whole card in its 100x200 place, not half of it twice as large.
- QUIVER (7ff7a3) and WARDEN (e61906): their descriptions say "With Lili's static analysis and strategy simulations"; the bots play as before.

- BOT CPU is now an amount of computing a second, not of time: 300K, 150K, 75K or 30K search nodes a second given to a bot, counted, so the same on every device. The bot spends it as it plans; nothing else of its rhythm is imposed. 300K is what our bots spend at most: none of them is limited by default. A bot's file may say the computing it was made with (`rules.nodes_per_second`); it never gets more.
- The bot declares the computing it needs (its file's `rules.nodes_per_second`, else 300K); BOT CPU, and BOT LEAGUE at 300K, are only the upper limit. A variant of a bot may ask other computing, as it may another reaction time: `BotHost.SetNodes(input, nodesPerSecond)` for a mod, and in BOT LEAGUE's `ranks.json` an entry's optional `nodesPerSecond`, a foe and a row of its own on the bot's sheet ("1.0 75K").
- Each device is tried in advance: while the menu is shown, every bot that searches makes a few plans aside, which gives the search nodes a second this device holds for it. A bot that asks more than that, or more than BOT CPU, is not offered (a seat that still has it keeps it). Before, BOT CPU came from the device's own speed, and only for bots the game waited for.
- BOT LEAGUE never puts the same bot twice in a row when another is installed: under the weakest bot, a player met it alone.
- A bot's sheet shows its ratings at the four reaction times, 0 to 6 frames (the 6 frames one was cut off), under RATING BY REACTION; the next match and the fight button say 4F REACTION, not 4 FRAMES alone.
- The bots' small pictures are centred on their heads, found in each picture.
- League uploads: a file the game cannot read is refused for that reason, and the upload check refuses what the game's reader refuses (a tick rate out of 1 to 10000, a special arrow twice, a URL with user info). A duel stopped by our machine before any round, or the game dying for want of memory, no longer counts against a bot. An `id` belongs to the account that first sent it, once the site says which account sent a file (`owner`).
- Documents: a late bot counts for 600 points less per share of late frames on the league's scale (300 was written).

## TF.Bots 0.4.23, TF.BotLoader 0.4.14, TF.HyperfoldBotLeague 0.1.24

- BOT LEAGUE's ratings measured again under today's rules (reaction in an even number of frames, another player's dash and shots seen that late, the rest half as late): the ten bots at 0, 2, 4 and 6 frames, 20 rounds against each of five fixed bots, in the real game. 1000 is the average of the ten at 4 frames; the scale is twice as wide as Elo's. The former ratings (drawn reaction times) are gone.

## TF.Bots 0.4.22, TF.BotLoader 0.4.14, TF.HyperfoldBotLeague 0.1.23

- BOT LEAGUE opens a page of panels: the player (rating, ranks, win streak) and its next match, the ten best bots, the ten best people, and the roster of every bot of this device. The D-pad goes from one to the other, CONFIRM on the next match plays it.
- CONFIRM on a bot opens its sheet: its picture, who made it, what it is, the player's record against it, and every version known with its ratings by reaction time, the installed one marked. CONFIRM there fights it, at the reaction time whose rating is the closest to the player's; that match counts as any other.
- The rank of the player in the league counts each bot once, at its best rating (it counted each reaction time apart).
- `ranks.json`: an entry may say its `version`; without one it is of the installed version, as before. No rating of an older version is there yet.
- For other mods: `League.HumanTop` gives the best people; without it the page says the online ranks are not connected.
- (TF.Bots 0.4.20 and TF.HyperfoldBotLeague 0.1.21 made, never delivered: this content, before BOT CPU.)

## TF.Bots 0.4.21, TF.BotLoader 0.4.14, TF.HyperfoldBotLeague 0.1.22

- BOT CPU in the options: FULL (no limit, as before), HIGH, MEDIUM, LOW: 12, 6 or 2 milliseconds of search a frame on average; a slower bot plans less often, the game never waits for it. `BotHost.SetCpu(input, ms)` for a mod that seats bots. BOT LEAGUE plays without a limit, as its ratings were measured. (0.1.21 and 0.4.20 are kept for the new BOT LEAGUE page.)

## TF.Bots 0.4.19, TF.BotLoader 0.4.13, TF.HyperfoldBotLeague 0.1.20

- A new BOT LEAGUE icon: a robot archer drawing its bow.

## TF.Bots 0.4.18, TF.BotLoader 0.4.13, TF.HyperfoldBotLeague 0.1.19

- Reaction times are always an even number of frames, so that their half is whole: 0, 2, 4, 6 frames are offered, 4 (67 ms) by default. Any time in milliseconds is played as the even number of frames at or above it (50 ms: 4 frames, everything else 2).
- (TF.Bots 0.4.17 and TF.HyperfoldBotLeague 0.1.18 made, never delivered.)

## TF.Bots 0.4.17 (not delivered), TF.BotLoader 0.4.12, TF.HyperfoldBotLeague 0.1.18

- The page before a BOT LEAGUE match is a whole page, no longer a window over the menu; our bots are "BY LILI".

## TF.Bots 0.4.16, TF.BotLoader 0.4.12, TF.HyperfoldBotLeague 0.1.17

(TF.Bots 0.4.8 to 0.4.12, TF.BotLoader 0.4.8 and 0.4.9, TF.HyperfoldBotLeague 0.1.9 to 0.1.13 were made, never delivered; TF.Bots 0.4.13, TF.BotLoader 0.4.10, TF.HyperfoldBotLeague 0.1.14 were given to the alpha; TF.Bots 0.4.14, TF.BotLoader 0.4.11, TF.HyperfoldBotLeague 0.1.15 made, never delivered; so were TF.Bots 0.4.15 and TF.HyperfoldBotLeague 0.1.16.)

- Reaction times go from 0 to 100 ms by steps of 10, and are drawn within 5 ms (it was 0 to 200 by 25, within 25). 0 stays 0. A frame is 16.7 ms: 50 is always 3 frames, 10 is 0 or 1. Another time saved in the options becomes 50.
- BOT LEAGUE: a match is one random tower, to the first to three rounds (it was two towers of five).
- BOT LEAGUE opens a page before the match: the bot to challenge (its name, rating, reaction time, what its file says of it), the player's rating, rank in the league, rank among people when another mod knows it, win streak and best one, matches won, and against this bot. CONFIRM fights, BACK comes back. The win streak is also under the button and at the match's end.
- The first ten matches of a player are placement matches: the button, the page and the end of the match say PLACEMENT N/10, the rating and the rank are shown after them. Their bots are picked from the middle of the league, then where the results lead; the rating itself still starts at 0.
- A bot's name, author or description with a letter the game's font lacks (QUIVER's description has "·") stopped the page, so BOT LEAGUE did not open (TF.HyperfoldBotLeague 0.1.14 on the alpha). Such letters are now taken off; and without its page the match starts all the same.
- LEFT and RIGHT turn to the page of every other bot of the league: who made it, what it is, its ratings at each reaction time, the player's record against it. CONFIRM still fights the bot of the first page.
- For other mods: `TF.HyperfoldBotLeague.League.Play(MainMenu)` opens that page from another screen; `League.HumanRank` gives the rank among people; `League.Streak`.
- TF.BotLoader: `BotHost.List()` gives an 8th field, what the bot's file says of it, and a 9th, who made it.
- Reaction time in game frames (user, 31/12): the options offer 0 to 6 frames (16.7 ms each), 3 to start with; nothing is drawn any more. A time saved in milliseconds becomes its frames (10 ms: 1 frame). Files and other mods still say milliseconds (17 ms is 1 frame).
- Reaction time: the whole of it only for another player's dash and shots; everything else (where the archers are and go, arrows already flying, chests, items) is seen in half of it. The league's ratings were measured before this.
- Ratings twice as far apart around 1000 (bots, players, the late malus): 800 points make ten wins to one. A rating saved before goes twice as far from 1000, never below 0.
- No bot has a fixed rating any more: 1000 is the average of our ten bots at 50 ms. It was NOVA. The rating of who has already finished a match is moved once, by as much as the bots' (3.2 lower).
- BOT LEAGUE: the ratings of the ten bots at 0, 50 and 100 ms, all measured in the real game, with delays still drawn within 25 ms (100 rounds each, 1,160 for ORACLE, RUMBLE, TRACE and ECHO at 50 ms).

## TF.Bots 0.4.7, TF.BotLoader 0.4.7, TF.HyperfoldBotLeague 0.1.8

- A reaction time is now an average: how late a bot sees is drawn again four times a second, within 25 ms of it (50 ms: 25 to 75). 0 stays 0.
- A bot is told that it sees late, never how late. Until now what it saw was carried forward by the exact delay. Now it anticipates by its own guess: `Anticipate`, 0 to 12 frames, 3 by default, a weight of the search bots; 3 for the networks. What it changes to their strength is not measured. For other mods: `BotView.SeesLate`; in `.tfbot` v2, a flag of the view.
- BOT LEAGUE: a person starts at 0.0. Who has already finished a match keeps their rating.
- BOT LEAGUE: a person never meets a bot faster than 50 ms. Bots at 0 ms may have a rating.

## TF.Bots 0.4.6, TF.BotLoader 0.4.6, TF.HyperfoldBotLeague 0.1.7

- Bots react in 50 ms by default. The options go from 0 to 200 ms by steps of 25; "its own" is gone. A file that gives no `reaction_ms` means 50.
- In the options a bot that is updated is written with a star, one that changes by itself with two, a fixed version with its number. For other mods: `BotKind.Label`, and a 7th column in `BotHost.List()`.
- BOT LEAGUE: every bot has a rating, so DRIFT, ECHO and PEBBLE are met too, all at 50 ms. The ratings come from the real game, NOVA being 1000. Those of DRIFT, ECHO and PEBBLE were measured at 0 ms, and several are of an earlier version of the bot or rest on few matches: provisional.
- BOT LEAGUE slides in and out and flashes when chosen as VERSUS and CO-OP do, and its picture is as fine as theirs.

## TF.Bots 0.4.5, TF.HyperfoldBotLeague 0.1.6

- BOT LEAGUE is between VERSUS and CO-OP in the main menu; CO-OP is at the right.

## TF.Bots 0.4.4, TF.BotLoader 0.4.5, TF.HyperfoldBots 0.1.7

- New drawings of DRIFT (1.1.1: it rolls on a wheel, new cards), QUIVER (7ff7a2) and ZEALOT (3.1.6: another weapon). They play as before.
- `character.bow_origin`: where the bow is held in its frame, for what is held by its middle, as ZEALOT's weapon. An older TF.BotLoader draws it 4 pixels off.

## TF.Bots 0.4.3, TF.BotLoader 0.4.4, TF.HyperfoldBotLeague 0.1.5

- Each bot has a core of its own, and one is left for the game: a device with 3 cores seats 2 bots, no more. One bot always sits, even with a single core. The options say so when it matters.
- For other mods: `BotHost.MostBots()`, how many bots this device can compute.

## TF.Bots 0.4.2, TF.BotLoader 0.4.3, TF.HyperfoldBotLeague 0.1.4

- TRACE, ECHO and the co-op PEBBLE think on another thread too: the game no longer waits for them. A late decision leaves the last one going on 6 frames, then no button. Other mods' brains and a device without a second thread are still waited for ([ADR 0015](docs/adr/0015-thirty-frames-of-commands.md)).

## TF.Bots 0.4.1, TF.BotLoader 0.4.2, TF.HyperfoldBotLeague 0.1.3

- New protocol, [commands.md](docs/commands.md): a bot prepares at most 30 frames, the engine plays the next one and shifts, and never waits.
- The game no longer waits for the plans of the bots that search: a plan that is late leaves the running move going on. Networks, the co-op bot and a device without a second thread are not there yet ([ADR 0015](docs/adr/0015-thirty-frames-of-commands.md)).
- BOT LEAGUE: the player's rating is a Glicko-2 one, as Quick Play's, 10.0 to start. It was a plain Elo. A rating already there is kept.
- BOT LEAGUE: a bot that struggled to compute counts for less in the player's rating, in proportion. `BotHost.LateShare` tells how much.

## TF.BotLoader 0.4.1, TF.HyperfoldBotLeague 0.1.2

- SEND MY MATCHES is on by default. The first start says so and what is sent, and turns it off at once if asked. Who had said no keeps no. There is still no server address: nothing is sent yet.
- BOT LEAGUE says RATING where it said LEVEL. The number is the same one.
- A match of BOT LEAGUE goes to the first to two towers, each to the first to five rounds. The rating changes once, at its end; a match left before does not count.

## TF.Bots 0.4.0, TF.BotLoader 0.4.0, TF.HyperfoldBots 0.1.6, TF.HyperfoldBotLeague 0.1.0

- TF.Bots is a package now: no code, the other mods about bots as dependencies, the formats, a JSON Schema and an SDK. Its code is the mod TF.BotLoader. The player's options are kept.
- DRIFT 1.1.0 never jumps: no hyperdash either, it slides along the floor and goes up by dodges. SWIRL 3.2.0 dodges only into a hyperdash, or to catch an arrow. Two new weights, `NoJump` and `NoPlainDodge`. Their strength is not measured again.
- For other mods: the assembly is `TF.BotLoader`, the types keep their names (`TF.Bots.BotHost`). A mod that brings bots depends on TF.BotLoader.
- New, TF.HyperfoldBotLeague: BOT LEAGUE in the main menu, beside CO-OP, which is smaller. One press starts a local match against a rated bot of the player's level: Last Man Standing, tournament rules, a random tower. The level starts at 10.0, changes with each match and is kept. DRIFT, ECHO and PEBBLE have no rating yet and are not met there.

## 0.3.13 and TF.HyperfoldBots 0.1.5

- The ten bots have new drawings, in three greys each: cards, victory and defeat, body, heads, bow, corpse, gems.
- New in a look: team colours, a statue, an aimer, the corpse's flash, and rolling with the hat, without it and crowned are the bot's own.
- A `.tfbot` may bring its look as whole sheets laid out as an ArcherLoader archer's (`sheets`, docs/tfbot.md). The former `pictures` are still read.

## 0.3.12

- A bot in its own look aims with an arrow in its own colours. All of them showed the game's green one.
- A bot removed: its seat takes one of the game's archers that no other seat shows. It could take the one player 1 was still choosing.

## 0.3.11 and TF.HyperfoldBots 0.1.4

- The bots' portraits are framed as the game's: the pictures had the right size (60 x 120, 50 x 50), but the bot was drawn smaller in them, with black around it. It is now 1.35 times as large on the selection cards and 1.25 times on the victory and defeat portraits. The bodies, the gems and the play do not change.

## TF.HyperfoldBots 0.1.3

- PEBBLE can be picked in Versus (`lili.pebble`): Lili's Search with ORACLE's weights and no neural network, its moves judged by the written rules alone. In Quest and Dark World PEBBLE stays the bot that plays there, another brain. Against ORACLE, 100 pairs of rounds in the game: 52.8 % (46.8 to 58.6), not proven stronger or weaker. TF.Bots stays 0.3.10.

## 0.3.10 and TF.HyperfoldBots 0.1.2

- New names, same ids and same play: VANGUARD is DRIFT, SLEDGE is RUMBLE, SHIVER is QUIVER, and DOPPLE, the bot of Quest and Dark World, is PEBBLE. Install both mods: the names of TF.Bots' built-in styles go with those of the files.
- Colours: ORACLE violet, ZEALOT orange, QUIVER pink, RUMBLE red, PEBBLE white. The others keep theirs: DRIFT yellow, WARDEN green, SWIRL blue, ECHO cyan, TRACE lime. The greys do not change, except PEBBLE's: DOPPLE's were neutral, PEBBLE has those of WARDEN's drawing.
- A bot without a look of its own wears PEBBLE's, no longer a free archer of the game. For other mods: `BotLooks.FreeArcherOf` gives it.

## TF.HyperfoldBots 0.1.1

- SYNAPSE is renamed TRACE and SHIMMER is renamed SHIVER: same ids, same play, same looks. A seat that had one keeps it. TF.Bots stays 0.3.9.

## 0.3.9

- In the archer selection of Quest and Dark World a bot's card says DOPPLE, not BOT; `BotRegistry.For(Coop)` lists DOPPLE alone. TF.HyperfoldBots 0.1.0 does not change.
- For other mods: a bot registered with the mode Coop is no longer in `BotRegistry.For(Coop)`. It never played there: DOPPLE does, whatever the seat was given. `BotHost.List()` still gives every bot.

## 0.3.8

- TF.Bots no longer brings bots to pick. Ours are in a mod of their own, TF.HyperfoldBots 0.1.0, the same files byte for byte: install both. Settings, updates and what a bot learnt stay.
- Any mod can bring bots: it depends on TF.Bots and has a `bots/` folder. TF.Bots' server updates, and a match sent to it names, those of TF.HyperfoldBots only.
- The options list only bots from files; a built-in one stays listed where a seat already plays it.
- DOPPLE, the bot of Quest and Dark World, stays in TF.Bots: its brain is TF.Bots' own code.

## 0.3.7

- A bot wears the middle grey; the same bot in a second seat the dark one, in a third seat the light one. Before: light, dark, middle.
- `.tfbot`: the third shade of a look is called `_light` instead of `_grey` ([docs/tfbot.md](docs/tfbot.md)).

## 0.3.6

- The bot of Quest and Dark World is called DOPPLE and has its own look, all grey, in the three shades (its drawing is WARDEN's without its colour until it has one of its own).
- A bot's body stays its own once dead, in its own shade. Before, it was the green archer's. A `.tfbot` may bring it (`corpse`, docs/tfbot.md).

## 0.3.5

- ZEALOT attacks much more (version 3.1.0). In the real game against ORACLE, 40 pairs of rounds on the same draws as the former one: while it holds an arrow it closes in at 19 px a second instead of 6, and a round lasts 12 s instead of 27. It scores 35.6 % there, the former one 41.9 %: a change of style, not of strength. On average it is not nearer its enemy. Its speed on a slow device was not measured.

## 0.3.4

- The log says that NOVA was taken out, instead of asking for a newer TF.Bots, when one of its files is found.
- How a bot is replaced by its new version has a new rule, played by `tools/duel/replace.py`: 100 whole matches as Quick Play's against each shipped bot and its own former version, and better than that former version against every one of them. `training/improve.py` publishes by it.

## 0.3.3

- In the archer selection a bot locks its archer at once, instead of a third of a second later.

## 0.3.2

- NOVA is taken out: its file, its code and its brain kind (`ebe1kenobi.nova`). A seat set to it is empty (OFF) until another bot is chosen. A `.tfbot` of that kind is listed as not known, never seated.
- The portraits of these bots have a black background, like the game's archers have a full one: before, the bot's colour showed through.
- ORACLE, WARDEN, ZEALOT, VANGUARD, SLEDGE, SWIRL, SYNAPSE, SHIMMER and ECHO have new drawings, each in three shades of grey: a bot wears the light one, the same bot in a second seat the dark one, in a third seat the middle one. Before, the second one took a free archer. They play the same, under a new version.
- The name of these bots is written in the grey of the shade they wear. Their arrows, shield and frame keep each bot's colour.
- `.tfbot`: `name_colors`, the colour of the bot's name for each shade.
- `.tfbot`: a look may bring other shades of its pictures, `_dark` and `_grey` ([docs/tfbot.md](docs/tfbot.md)). An older TF.Bots reads the file and shows the plain look.
- `tools/package.py` makes the mod's package, `TF.Bots-0.3.2.zip`, with its SHA-256, and refuses a version already used for another content.
- For a host mod: `BotLooks.FreeArcherOf(id, taken)` gives a shade nobody wears. `BotLooks.ArcherOf` is unchanged.

## 0.3.0

- Against 0.2.0 in the real game (27/12/2026): ORACLE of each version against the same NOVA, 100 pairs of rounds each, 96.0 % and 93.2 % (2.8 points more, 95 % interval -1.9 to 7.3). Not weaker, by the limit of 10 points written before; not proven stronger.
- Tried on a desktop only. A start in a browser was broken for a while during this version; its known cause is gone, but no start there has been checked since. Not measured on a phone.
- TF.Bots is for local matches only. It no longer looks for any other mod: `optionalDependencies` is gone, so is the reading of recorded matches. A mod that carries the seats itself says so through `BotHost.Configure`, whose signature is unchanged; its `online` argument is no longer read.
- Without such a mod, TF.Bots no longer steps aside by itself when a network mod is installed: leave "Player 2 bot" on OFF there.
- `.tfbot`: the brain kinds are written `tfbots.search`, `tfbots.neural` and `tfbots.echo`. The former names `hyperfold.*` are read for ever, as the same brains. **A TF.Bots before 0.3.0 does not know the new names**: write the former ones in a file meant for both. `TfBotReader.SearchKind` and the other constants hold the new names, and `Brain.Kind` always gives them.
- The ids of the built-in bots in `BotRegistry` do not change.
- `BotAnalysis.Danger` looks at every enemy, not only the nearest, and follows the moving blocks; `ArcherDanger.CrushIn` is new, nothing else in it changes. `Chances` weighs every enemy too, all together. `Routes` and `Chances` no longer announce a way through a shut block. Not tried in the game yet.
- Environment variables for tests begin with `TFBOTS_`, log lines with `[TF.Bots]`.
- Options: a bot for each of the seats 2, 3 and 4, their reaction time (each bot's own, 0, 50 or 100 ms), and whether learning bots learn. The former "Player 2 bot" choice is kept.
- The bots that search (ORACLE, WARDEN, ZEALOT, SLEDGE, SWIRL, SHIMMER) foresee the level's dangers, every moving block and the floors: [docs/decor.md](docs/decor.md).
- Match variants: every versus bot keeps clear of bodies about to blow up and of dead archers' ghosts, and flies its own ghost at the enemies instead of leaving it still. The searching bots plan by the variants that change how archers move and arrows fly (no dodging, super dodging, slippery floors, encumbrance, double jumping, super seeking arrows, endless lasers and drills...), and no bot makes a dodge or a shot that a curse would punish: [docs/decor.md](docs/decor.md). In the game, ORACLE against itself, 100 rounds each way: killed by the body of the one it had just killed 0 times foreseen, 14 not; by its ghost 12 times, 33 not. With each of 12 other variants on, ORACLE played 10 rounds against itself without a failure or a death by a curse; what it gains by knowing them was not measured.
- SWIRL 3.1, against ORACLE in the real game: 47.2 % of 100 pairs of rounds, 34.5 % for SWIRL 3.0 on the same levels (12.8 points more, 95 % interval 4.2 to 20.8). Against WARDEN, measured the same way on 27/12/2026, on a later version: 50.5 % against 33.8 % (16.8 points more, 8.6 to 24.2). Against the other bots: not compared.
- SYNAPSE no longer makes a move that surely ends on one of the level's dangers, when another one lives. In the game, in a level full of them: 5.1 deaths a minute instead of 14.4 (41 rounds each). It still dies in most of those rounds. Its check now knows walls and looks further for the same work: 3.8 deaths a minute instead of 5.2 in the same kind of level (88 rounds each, 3.75 % chance).
- The co-op bot thinks on another core and gets ready while the archers cannot move; it makes the same plans. Whether the game's longest updates are shorter is not settled: 6 to 13 ms instead of 58 to 122 in five short matches each on a desktop, but 68 and 85 ms in two longer ones ([docs/speed.md](docs/speed.md)). Not measured on a phone.
- Bots place a bomb arrow's blast as the game does past the top or left edge of the screen (they were a pixel off).
- Options: the title SERVER can be read (the game's font has no small letters).
- Options: MAY BE SLOW ON THIS DEVICE, in orange, beside a bot that thinks too long for the device, timed there ([docs/speed.md](docs/speed.md)). It can still be chosen.
- Every bot sets off its own trigger arrows when an enemy is in the blast and neither it nor a teammate is. In the game, ORACLE against itself, 20 rounds: 25 set off, 16 archers killed, one of them the shooter.
- The co-op bot keeps clear of blasts to come (monsters, lit arrows, missiles, bosses that die), knows the bosses' shields and beams, shoots at Dreadwood's open eyes and Cataclysm's heart, and out of lives in Quest takes one of the other archer's, never the last. In the game, in one Quest tower with bomb bats, two bots, 12 matches of 110 s each way: 6 deaths by a blast with this, 37 without; all deaths 16 and 48. Out of lives, it took one of the other archer's 3 times out of 3 (two matches, one tower). Against three Dark World bosses it lands more hits (58 in 6.7 minutes, 12 in 5.4 without this) but is not proven to die less: 20 deaths, 12 without. It keeps clear of Dreadwood's tentacles from their warning: 10 deaths by them in 8.1 minutes, 23 in 6.8 without; all deaths (17 and 24) not proven fewer, and it hits the boss half as often. Against dying bosses nothing is proven: see [docs/decor.md](docs/decor.md).
- Written, waiting for a server to be opened: sending local matches (asked once, no by default) and bot updates (signed, accepted by the player, the former version one option away).
- Arrows, chests and items: what each bot sees of them is written down in [docs/things.md](docs/things.md). The searching bots now know that a prism arrow kills (they thought it harmless), that every arrow homes a little, how speed boots and wings move an archer. Bots no longer wait on an item the game will not give them, and see the bomb that comes out of a chest.
- The searching bots and the co-op bot know that a jump-through platform stops an arrow coming down on it (they thought it went through, their own shots too), and that a laser goes up to the wall before it bounces. Not tried in the game yet.
- The searching bots' map of moves is made on the bot's thread, not the game's. In the game, SHIMMER against itself on a desktop .NET: an update takes 0.62 times as long on average (0.41 to 0.93; 5 rounds). Not measured on a phone ([docs/speed.md](docs/speed.md)).
- A `.tfbot` can bring the bot's own look: twelve pictures and a colour, all optional together ([docs/tfbot.md](docs/tfbot.md)). Worn in Versus; the option BOTS OWN LOOKS turns it off. A wrong picture costs the look, never the seat.
- ORACLE, WARDEN, ZEALOT, SLEDGE, SWIRL, SYNAPSE and SHIMMER wear their own look. Except ORACLE and WARDEN (next lines), they play the same, under a new version (ZEALOT 3.0.3, SLEDGE 3.0.2, SWIRL 3.1.2, SYNAPSE 43e019, SHIMMER 7ff798). Bodies, heads and bows are drawn pixel by pixel at the game's size, portraits have 24 colours a bot. NOVA still takes a free archer.
- ORACLE has a new network, trained on 1,214 matches between bots (version edca5a). In the real game, against the former one: 52.6 % of 860 pairs of rounds (95 % interval 50.5 to 54.6), proven better by a little ([docs/training.md](docs/training.md)). Played on `ea4eb63`; not compared against the other bots or people. ZEALOT, SLEDGE and SWIRL keep the former network.
- WARDEN has a new network too (version e618fe), trained only on 727 matches that the game had sent to a TF.Bots server, played by bots. In the real game, against the former one: 53.4 % of 860 pairs of rounds (95 % interval 51.5 to 55.2), proven better by a little. Not compared against the other bots or people.
- BERSERK is now called ZEALOT (`zealot.tfbot`, version 3.0.3). Its id, `lili.berserker`, its play and its look are the same: a seat already set to it keeps it.
- VANGUARD is a new bot (`vanguard.tfbot`, id `lili.vanguard`), for Versus only: ORACLE that goes fast and round the level, always the same way, by two moves of its own, a dodge into a wall kicked off it and a slide along the floor cut short to keep its speed. Where the level has no way round, it only goes fast. In the real game against ORACLE, 40 pairs of rounds: 154 px a second against 101 (53.6 more, 97.5 % interval from 48.4), 2.5 turns round the middle a minute against 0.9 (1.6 more, from 0.7); score 52.5 % (95 % interval 42.2 to 62.5), so neither stronger nor weaker is proven.
- `.tfbot`: two new weights for `tfbots.search`, `StratTour` and `Skate`, 0 when not given. A TF.Bots without them refuses a file that names them.
- ECHO is another new bot: a network that imitates a strong human player, learned from recorded matches, Versus only, with its own look. In the game it plays closer to that player than an earlier network did (100 pairs of rounds), but still far from the player's own matches. Its strength against the other bots is not measured.
- `BotLooks.ArcherOf` tells a host mod which archer is a bot's own look.
- The searching bots think at any screen rate. At 75, 90, 100, 144 or 165 Hz they played by an older, simpler steering. Tried in the game with ORACLE at 144 Hz only (9 rounds).
- A round hardly ever lasts for ever any more when two searching bots both live through the miasma: once it is gone they come closer and shoot more. In the game, ORACLE against itself, 30 rounds played with and without it: 4 still going after two minutes instead of 16.
