# feat/animal-sounds

Adds Animal Sounds, an original family party game for 2 to 12 players. Each turn one noisemaker sees a secret animal on their phone and makes its noise out loud; everyone else taps the matching picture. Built with the three additions Isaac picked on Nov 29, 2026: silly twists, a picture grid sized to each player, and a shared barn meter.

## Discoveries & Deviations
- Self-managed game (like Farkle and Four in a Row): the server ignores Rounds, so the Rounds field is hidden. Tables of 5 or fewer go round twice; bigger tables go round once.
- No server timer. The round reveals itself once everyone dealt in has tapped; the noisemaker, the host or the Table can reveal early and move to the next animal.
- Sizes: each phone picks Little (4 big, easy pictures, no words, never a look-alike of the answer) or Big (9 labelled pictures with every look-alike of the answer). A Little noisemaker only gets animals little kids know.
- Twists: about one turn in three, never on the first turn or twice running. A twist doubles the noisemaker's points.
- Barn: every right tap adds one animal. The goal is 60% of every possible right tap; filling it is a shared win shown on every device.
- The noisemaker may swap an animal they don't know once per turn, before anyone taps.
- GameType value 21 was agreed with the Hot Potato (19), Picture Bingo (20) and co-op control panel (22) branches being built at the same time.
- The home shelf e2e test hard-coded five games; Animal Sounds makes six, so it now counts playable games from the bundled catalogue (capped at six, like the home page).
- Pictures are emoji; nothing is drawn or copied from another game.
- The migration, designer and snapshot were written by hand and the catalogue regenerated with a script that reproduces CatalogueExport's hash (no .NET SDK in the build environment). CI builds and tests them.

## Blockers & Risks (4a)
- Backend tests and Karma specs could not run in the build environment; CI runs them.
- The secret animal is in the shared game state, like other games' secret words, so a curious player with dev tools could see it.
- Sibling game branches touch the same seed list, migration snapshot, catalogue, enum and registry. Whichever merges second needs to regenerate its migration and catalogue on top of dev.

## Quick Wins (4b)
- None outstanding.

## Deferred Items (4c)
- Play Again resets each player's Little or Big choice.
- A Kids tag or section is being built on its own branch.
- Real animal sound clips for the reveal.
