# Branch Notes for `fix/farkle-room-sync`

## Discoveries & Deviations

Restore the SignalR seat and room snapshot before marking the connection ready. Serialize Farkle actions, reject moves for stale rolls, and move banked dice to their own row on Hand and Table.

## Blockers & Risks (4a)

A two-Hand mobile Chromium match passed die taps, synchronized dice, banking, reload into the same seat, and offline turn skip.

## Quick Wins (4b)

None identified.

## Deferred Items (4c)

None for this branch.
