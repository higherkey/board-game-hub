# Branch Notes: fix/238-history-once-per-game

> **Status:** in-review · **Next:** CI on the PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- Ported by hand from `fix/238-history-per-game` (never opened as a PR). That branch was built on the Nov 12 base and conflicts with the PR 256 lifecycle refactor in `RoomService`.
- On dev, `Finished` also covers between-round results, so "game ended" now means `Finished` with `ResultPhase.GameOver`, checked after `RoomLifecyclePolicy.Normalize`.
- History is recorded from a copy of the room taken under the lock, after the update is queued, so the scores are the final ones and a slow database never delays the finishing move.
- Farkle can end a game from its delayed auto-advance, outside `RoomService`, so that path now normalizes and records too. `IRoomService` gains `RecordGameHistoryAsync`.
- Rebased onto dev after Cauldron Chaos (#283) landed. Its ticker also ends games outside `RoomService` (boil-over or last level), so it records history the same way. Real-time games still skip the undo snapshot.

## 2. Blockers & Risks (4a)
- None. The full backend suite passes locally (738 tests, .NET 10.0.115).

## 3. Quick Wins (4b)
- `GameHub.EndRound` no longer writes a history row every round.

## 4. Deferred Items (4c)
- An undo out of game over followed by finishing again records a second session. Undoing a finished game is rare, and dropping the first row would need a session id on the room.
