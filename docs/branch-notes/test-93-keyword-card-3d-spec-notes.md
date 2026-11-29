# Branch Notes: test/93-keyword-card-3d-spec

> **Status:** in-review · **Next:** CI on the PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- The Clover-Minded Hand and Table specs already exist on dev and cover clue checks, clue submission and card selection. `KeywordCard3dComponent` was the one file in #93 with no spec.

## 2. Blockers & Risks (4a)
- Karma could not run in the authoring workspace (no Chromium). `tsc -p tsconfig.spec.json` passes; the spec runs in CI.

## 3. Quick Wins (4b)
- None.

## 4. Deferred Items (4c)
- An end-to-end Clover-Minded loop (join, keyword assignment, clue submission across devices) would be a Playwright flow, not a unit spec.
