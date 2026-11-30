# feat/one-and-only notes

## Discoveries & Deviations
- One & Only had a stub service and four components with drawn clues, no duplicate check and no end of game. Rebuilt the service and the Table and Hand screens; kept the component class names because other specs import them.
- Clues are typed, one word each. The server removes matching clues (same word, accents and simple plurals ignored) and refuses the mystery word or pieces of it; the Hand shows the same check as you type.
- Added a hand check step: clue givers can cross out clues that are too alike before the guesser sees them.
- A wrong guess also burns the next card; a pass loses only the current one. The team score is cards guessed out of the stack.
- The whole game is one platform round (self-managed), and the host's Rounds setting is the number of cards.
- If the guesser drops out, clue givers can skip the word; if the last writer drops out, the Table (or the first Hand) nudges the server with SYNC.

## Blockers & Risks (4a)
- Karma specs could not run in the cloud workspace (no browser); CI runs them. The specs type-check and the app builds.
- Other new-game PRs add migrations and regenerate the catalogue at the same time; whichever merges second regenerates the snapshot and catalogue.
- The whole state, word included, goes to every device, as for other games. The Hand hides it from the guesser.

## Quick Wins (4b)
- None.

## Deferred Items (4c)
- Per-player state projection so the guesser's device never receives the word (platform-wide).
- A bigger or themed word list.
