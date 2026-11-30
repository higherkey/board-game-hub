# Branch Notes for `feat/scatterbrain`

## Discoveries & Deviations

Built on top of the answer sheet from `fix/scatterbrain-round-submit` (#311): drafts, the five-second grace and the
final sheet are unchanged. This branch adds live marks and points while checking, challenge votes that count the
challenger and only connected players, a host close for a stuck vote, no repeated letters or lists in a game, and
new checking and results screens on Hand and Table. Scatterbrain moves to Testing.

The room bar no longer ends Scatterbrain rounds on its own (`autoEndRound: false`); the game closes writing itself.

## Blockers & Risks (4a)

Frontend specs were not run locally (no Chrome in the build container); CI runs them. The production build passes.

## Quick Wins (4b)

None identified.

## Deferred Items (4c)

None for this branch.
