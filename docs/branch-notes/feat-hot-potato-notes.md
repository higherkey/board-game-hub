# Branch Notes: feat/hot-potato

Hot Potato, an original Table + Hand party game for big mixed-age groups (8+ players, little kids and pre-readers included).

## Discoveries & Deviations
- The platform has no server-side timers, so the fuse is driven by `TICK` nudges. The Table, the host and the holder tick every second; everyone else ticks every 4th second as a backup. The server alone decides when the potato pops.
- The fuse length (8 to 20 s, random) is `[JsonIgnore]`, so no client can read it. A room restored from storage lights a fresh fuse.
- Pausing records `PausedAt` on the first paused tick, and resuming shifts every clock by the pause.
- The game sets `room.State = Finished` and `ResultPhase = GameOver` itself on the last potato, so `RoomLifecyclePolicy` needed no change.
- The host's existing "Rounds" setting is reused as the number of potatoes (clamped 1 to 20). No new settings UI.
- Sounds are made with Web Audio oscillators, so the game ships no audio files. Mute is remembered per device.

## Blockers & Risks (4a)
- Merged after Animal Sounds (#281): kept `GameType.HotPotato = 19` beside `AnimalSounds = 21`, renamed the migration to `20261129220500_AddHotPotato` so it sorts after `AddAnimalSounds`, rebuilt its Designer from the merged snapshot and recomputed the catalogue hash.
- Not built or run locally; CI is the build and test check.

## Quick Wins (4b)
- A game-box cover; the tangram fallback is used for now.

## Deferred Items (4c)
- The kids tag or section for the hub is its own task and is not on this branch.
- Teams mode, or a "keep it away from me" power-up, if the family wants more after playtesting.
