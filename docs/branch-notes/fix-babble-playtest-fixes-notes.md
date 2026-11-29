# Branch Notes: fix/babble-playtest-fixes

## 1. Discoveries & Deviations
- A host playing on a phone never scored: `CalculateScores` skipped `IsHost` instead of the Table (`IsScreen`). It now skips only the Table, and SUBMIT_ANSWERS refuses the Table.
- With the host away, a Babble round stuck at 00:00 and kept taking words, because only the host's client ended it. A seated player's client now ends a timed-out round after a 5 second grace, and `EndRound` lets any seated player end a round whose time is up. The server still guards the scoring with the state lock, so a double end is harmless.
- Words sent after the buzzer were accepted. SUBMIT_ANSWERS now takes words only while playing, not paused, and up to 2 seconds past `RoundEndTime` for network lag.
- Tapping letters on the Hand built any string. Taps now trace touching tiles (diagonals count, each tile once, tap the last tile to undo), with the path highlighted. A typed word is matched to a path on the board the same way the server checks it (Qu included). Short, repeated and off-board words get a message instead of a silent drop.
- The 6x6 board always used the same 11 extra dice; it now picks them at random.
- The Table's Unknown/Invalid badges used Bootstrap `bg-*` utilities whose `!important` background put pink text on red. They now use the design-system tag classes.
- The lobby ready toast told a phone host to "Force Room Ready", which only the Table has. It now names the button that device shows.

## 2. Blockers & Risks (4a)
- Karma specs could not run in the session that made this branch (no browser available). They type-check with `tsc -p tsconfig.spec.json --noEmit`, and the board helpers were checked in Node. CI is the first real run.
- Not checked in a browser: the path highlight, the feedback line and the badge colours.

## 3. Quick Wins (4b)
- None beyond the above.

## 4. Deferred Items (4c)
- The undo-vote setting still shows for Babble, which has no undo. Needs a per-game support flag.
- The game shelf's play time doesn't match 5 rounds of 180 seconds. Changing it is a seed and migration plus a design call.
- Scoring uses the same table on every board size.
- Results on the TV clipped at 1440 wide on main; not re-checked on dev.
- A room with nobody connected is destroyed after 60 seconds, which can end a game during a short drop.
- New rooms are public by default.
