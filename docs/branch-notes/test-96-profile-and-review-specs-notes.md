# Branch Notes: test/96-profile-and-review-specs

> **Status:** in-review · **Next:** CI on the draft PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- Undo Toast (8 tests) and Admin Dashboard (6 tests) already have behavioural specs on dev, so this branch covers the two that were still create-only: Profile Page and Game Review.
- The profile page already lets members tweak their random avatar (head, face, clothing, skin tone, background), which is what #62 asks for, and the page is linked, which covers #64.

## 2. Blockers & Risks (4a)
- Karma needs Chrome, which isn't available in the cloud workspace, so these specs were type-checked locally (`tsc -p tsconfig.spec.json`) and run in CI.

## 3. Quick Wins (4b)
- Game Review spec now uses `setInput`, so `ngOnChanges` runs the way it does in the room.

## 4. Deferred Items (4c)
- None.
