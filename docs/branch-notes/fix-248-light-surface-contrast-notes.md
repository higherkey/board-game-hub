# Branch Notes: fix/248-light-surface-contrast

> **Status:** in-review · **Next:** visual check on the PR preview · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- The News heading part of #248 was already fixed on dev by PR #276 (News now uses shared theme tokens).
- Contrast measured from the OKLCH tokens (WCAG 2 ratio / APCA Lc):
  - Placeholder `#adb5bd` on `--bg-surface-2`: 1.74:1 / Lc 29 → `--text-secondary`: 6.49:1 / Lc 75.
  - Focus ring `--accent` on white: 2.62:1 / Lc 51 → new `--focus-ring` (oklch 58% 0.13 190): 3.85:1 on white, 3.53:1 on parchment, 3.23:1 on tan inputs (Lc 53 to 65).
  - The footer keeps `--accent` for its focus ring (5.50:1 on navy) instead of the new ring (3.74:1).

## 2. Blockers & Risks (4a)
- Karma and Playwright could not run in the authoring workspace (no Chromium). `ng build --configuration=azure_dev` passes.

## 3. Quick Wins (4b)
- None.

## 4. Deferred Items (4c)
- Other components with their own `::placeholder` colors (room entry, game combobox, game room, Babble hand, home page) were not measured here.
