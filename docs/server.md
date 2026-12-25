# Running the TF.Bots server

Nobody runs it for others yet: the mod has no server address, so it sends nothing. This is what opening it would take. Why it is built so: [ADR 0011](adr/0011-tfbots-server.md).

## Two places

| Where | What | Holds the private key |
|---|---|---|
| The server | `TfBots.Server serve`: receives matches, gives the index and the bots | no |
| The training machine | `training/improve.py`: learns, plays the duel in the real game, publishes | yes |

`improve.py --data DIR` reads `DIR/matches` and writes `DIR/bots`. On two machines, copy `matches` one way and `bots` the other, `index.json` last.

## Opening it

1. `TfBots.Server key --out private.pem` on the training machine. It prints the public key. The private file never leaves that machine; without it no update can be signed, so keep a copy offline.
2. `TfBots.Server serve --data DIR --port 8790 --behind-proxy`, under an account of its own that can write in `DIR` only. It listens on this machine only, always.
3. In front of it, a proxy that speaks HTTPS and **adds the sender's address to `X-Forwarded-For`, last**. The hourly limits count on it. Without `--behind-proxy` all players would share one player's limit; with it and no proxy, anybody could make up an address.
4. The proxy keeps no log of addresses: ADR 0011 says none is written down. Most write one by default.
5. The address and the public key go in `mod/Net/ServerAddress.cs`, then a new version of the mod. The player is still asked first.

To close it: stop the proxy. The mod keeps at most 20 matches waiting, and playing never depends on the server.

## Limits

60 matches an hour for an address (an IPv6 /64 is one), 3,000 for everyone, 5 GiB on the disk, 180 days. Past them the mod is told to try later.

Not measured: many players at once, and an attack larger than these limits.
