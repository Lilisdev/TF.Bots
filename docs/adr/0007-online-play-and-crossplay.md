# 0007. Online play: the site's own netcode, full crossplay

- Status: Accepted (user, 2026-12-16 to 2026-12-18)
- Date: 2026-12-18

## Context
Players come from TF.EX on PC (240 updates/s, GGRS rollback, checksums compared) and from the Hyperfold sites in a browser (60 updates/s lockstep, no state comparison).

## Decision
- The bot plays each site's own netcode: `--site tfex` (240/s, rollback, MatchEnded with the state checksum) and `--site hyperfold` (60/s lockstep, input delay as the page computes it).
- Crossplay is total: a bot plays against a TF.EX PC client, a Hyperfold browser or another bot, in TF.EX lobbies ("… Bot" lobbies) and in Hyperfold Quick Play (Y). Each case is proven before going public.
- No bots in TF.EX Quick Match (user, 2026-12-16). Bot-vs-bot ranking games stay paused until the user restarts them.
- Connectivity uses our own TURN server and the page's `/turn-credentials`; no public STUN or third party.

## Consequences
- In lockstep nobody compares states, so the bot must compute exactly the page's game: a browser test is required before release (the first one, 2026-12-18, showed a divergence being diagnosed).
