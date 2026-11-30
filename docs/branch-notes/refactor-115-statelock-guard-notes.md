# Branch Notes: refactor/115-statelock-guard

> **Status:** in-review · **Next:** CI and Isaac's call on the approach · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- Of the three approaches in #115, a decorator that *takes* the lock would split RoomService's critical sections: undo snapshots, `RoomLifecyclePolicy.Normalize`, history snapshots and dirty tracking all run under the same lock as the game call. `SemaphoreSlim` isn't re-entrant either, so the lock couldn't be taken twice.
- So this branch adds a guard decorator (`LockGuardedGameService`) that checks the lock is held on `StartRound`, `CalculateScores`, `EndRound` and `HandleAction`. RoomService routes its three state-changing call sites through it.
- `RebindPlayer` isn't guarded. RoomService also rebinds detached undo snapshots, which have their own unshared lock.
- `SemaphoreSlim` has no owner, so the check proves the lock is held by someone, not by the caller. That still catches the bug class in #83 and #84, where a call ran with no lock at all.
- Strict mode (throw) is on in the test project, through an AppContext switch, and when `ASPNETCORE_ENVIRONMENT=Development`. Elsewhere a violation logs an error and the call carries on, so production can't be broken by a path the tests miss.

## 2. Blockers & Risks (4a)
- None. 796 backend tests pass in Debug and Release with strict mode on, so every tested RoomService path already holds the lock.

## 3. Quick Wins (4b)
- A probe test pins down that RoomService holds the lock for StartRound, HandleAction and EndRound.

## 4. Deferred Items (4c)
- Background tickers (Farkle auto-advance, Cauldron Chaos) take the lock themselves and call their own private methods, so the guard doesn't cover them.
