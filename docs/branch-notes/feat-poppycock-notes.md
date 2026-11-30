# Branch Notes: feat/poppycock

> **Status:** in-review · **Next:** CI on the PR · **Updated:** 2026-11-30

## 1. Discoveries & Deviations
- The old Poppycock counted the TV screen as a writer and could make it the Dasher, so any room with a Table never left the writing phase. Only Hands (`!IsScreen`) now play, and the Dasher rotates through them.
- SignalR sends enums as strings, so the old frontend's `phase === 0` checks never matched. The new screens compare against the string names.
- The board and the phones shuffled the options separately. The server now builds and shuffles `Options` once when voting opens, and every screen reads that list.
- Exact-match "spot on" was nearly impossible. Fakes are now compared on letters and digits only, and the Dasher (or host) can mark a fake spot on by hand.
- Scoring follows Balderdash: 2 for picking the truth, 1 per voter fooled, 3 for spot on, 3 to the Dasher when nobody finds the truth. Twin fakes share the credit. No prompt repeats within a game.
- The deck moved to `PoppycockPrompts.cs` with about 64 checkable, family-friendly cards across five kinds.
- Poppycock moves to Testing via `20261130201528_PromotePoppycockToTesting`, regenerated after merging dev; the catalogue is regenerated too.

## 2. Blockers & Risks (4a)
- Karma could not run in the authoring workspace (no Chrome binary). `ng build` and `tsc -p tsconfig.spec.json` pass; the specs run in CI.
- The real answer and authors sit in shared room state, because the platform has no per-player view. A curious player could read them from devtools.
- Another game's migration landing first will conflict with this one; regenerate it after merging dev if so.

## 3. Quick Wins (4b)
- None.

## 4. Deferred Items (4c)
- Per-player state views, so the real answer is only sent to the Dasher.
