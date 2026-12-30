# ADR 0015: thirty frames of commands, and the game never waits

30/12/2026. Accepted (user, 30/12: "all bots can prepare multiple commands for max 30 game frames [...] we do not wait for bot computations"). The rule itself: [commands.md](../commands.md). It takes over from [0009](0009-bots-plan-ahead.md), whose way of planning ahead was off by default.

- **Search bots** (ORACLE, WARDEN, ZEALOT, DRIFT, RUMBLE, SWIRL, QUIVER, PEBBLE in Versus): done in TF.BotLoader 0.4.2. The plan is made on another thread between two frames. What is prepared is the running move's buttons; a plan that is not over leaves them going on. No frame is promised (0009's lead 0): with 2 promised ORACLE lost to itself in the game (42.5 %), with 0 no loss showed in the simulator (48.8 % +- 4.9).
- **Networks (TRACE, ECHO)**: done in 0.4.3 (`BotPrepared`). What the level shows is read on the game's thread once its update is over, the network and its guard run on another. Each prepares the frames of one decision (TRACE 4, ECHO 2).
- **The co-op PEBBLE**: done in 0.4.3, the same way as the search bots. Its late frames are in its log line; it has no rating.
- **Other mods' brains** (`IBotBrain.Decide`): still computed when the engine asks, as they read the running level themselves. The frames their computation covered count as late.
- **A device without a second thread**: a plan is made on the game's own thread, so the game waits for it there. Still to do.
- `TFBOTS_PREVIEW=botwait` brings back the waiting, to compare.
- What is played now depends on how fast the device is: a match is played again from its recorded buttons, never by computing them again. Duels run with `botsync`, where every plan is over at once: they do not see late plans.
- `BotHost.LateShare(input)` gives the share for the match; TF.HyperfoldBotLeague 0.1.3 uses it.
