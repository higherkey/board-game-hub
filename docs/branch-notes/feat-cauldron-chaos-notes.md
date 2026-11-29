# feat/cauldron-chaos

Adds Cauldron Chaos, an original co-op shouting game for 2 to 12 phones. Each phone shows its own panel of controls and an order for a control on someone else's panel, and players call orders out loud before the timer runs out. Each player picks "I read" or "Pictures", so readers and pre-readers play in the same game.

## Discoveries & Deviations
- Mixed ages is the default. The host or Table can pick the presets "Everyone reads" (named buttons, switches and dials, faster timers, the cauldron can boil over) or "Everyone pictures" (picture tiles only, slow timers, can't be lost).
- Routing: a picture player only gets picture orders, and an order involving a picture player is always a picture order with the longer timer. In mixed games every reader's panel carries one picture tile so picture players' orders can land on readers' panels.
- Mixed and picture games can't be lost (stability stops at 1) and end with a celebration after 3 levels. Readers games keep going until the cauldron boils over.
- The preset and each player's choice live in the game's own Setup phase rather than in GameSettings, to avoid touching the host-settings screen that other branches are changing. Play again keeps both.
- Timers: a per-room background ticker (Farkle's Task.Run + scope pattern), a sweep on every action, and a TICK nudge from the phone whose order ran out. Any one of these keeps the game moving, so a ticker lost to a restart doesn't stall play.
- Phones count down from the order's length, measured from when they first see it, so a phone with a wrong clock still shows the right seconds.
- Undo snapshots are skipped for this game in RoomService.SubmitAction, like SUBMIT_STROKE, since a snapshot per control press is noise.
- GameType 22, as agreed between the new-game branches (19 Hot Potato, 20 Picture Bingo, 21 Animal Sounds). Seed, migration snapshot and catalogue edits will still conflict as text with other new-game branches.

## Blockers & Risks (4a)
- Nothing was compiled or run locally (no .NET SDK or node_modules in this environment); CI is the first build and test run.
- Whichever new-game branch merges second must rebase and regenerate its migration, snapshot and catalogue hash (`npm run catalogue:check`).

## Quick Wins (4b)
- A game-box cover; the tangram fallback is used for now.

## Deferred Items (4c)
- Sound effects and a spoken order for picture players.
- Bonus events between levels (shake the phone, everyone tap together).
- A kids tag or section in the hub is being built on another branch.
