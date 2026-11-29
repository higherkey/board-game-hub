# Branch Notes: fix/clover-minded-core-play

Fixes the four Clover-Minded problems that broke a real game, found in a local playthrough with one Table and four Hands.

## Discoveries & Deviations

- **Scoring on turned cards:** `GetWord` read `words[(edge + rotation) % 4]`, but the card component draws `words[0..3]` top/right/bottom/left and then turns the card clockwise, so the word on edge `e` is `words[(e - rotation) % 4]`. Cards dealt at 90 or 270 degrees asked the clue writer about the wrong words, so the "correct" board looked wrong to guessers. Cards at 0 and 180 degrees were unaffected, which is why it looked intermittent.
- **Clues lost on reload:** submitted clues live in the service's private `_privateClues` map, which `RebindPlayer` did not move to the new connection id. A phone that reloaded after submitting made its own board's clues show as "?".
- **Stuck SUBMITTING:** the Hand's `isSubmitting` flag was only reset during clue writing, so it carried into Resolution and disabled GUESS. The flag now resets whenever the phase, spectator board or attempt changes, and when the server rejects the action (`submitGameAction` instead of the fire-and-forget `sendGameAction`).
- **No clues on phones:** only the Table showed the four clues. The Hand now frames its board with them (Top, Right, Bottom, Left), matching the Table.
- On `dev` the clue button reads "Send my clues"; the deployed build said "I'M DONE".

## Blockers & Risks (4a)

- None for this change. Verified with backend tests, the Clover frontend specs, the full frontend suite (693 passing) and a local four-phone replay with no reloads.

## Quick Wins (4b)

- None taken beyond the four fixes.

## Deferred Items (4c)

Other playtest findings, left for later PRs:
- A player leaving during clue writing freezes the game.
- Round results vanish within about a second; per-player scores stay at 0; the "Rounds" setting is ignored (game ends after one board per player while showing "ROUND 1/5").
- End Game leaves the phase at ClueWriting.
- The full solution is broadcast to every client.
- The single-card rotation rule and locked correct cards are not enforced.
- The decoy card often shares words with real cards.
- Clue rules (one word, not a board word) are not checked.
- Reconnecting during clue writing shows the clue form again.
- Layout: slot boxes are tall and card labels can sit off the card frame.
