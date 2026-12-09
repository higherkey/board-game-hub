# Branch Notes: ccr-0671746b-vyhywi

> **Status:** in-progress · **Next:** run a real room on a physical tablet with phones (portrait and landscape), then decide which games need scores or seats at both ends · **Updated:** 2026-12-09

Scope: tablet table layout for the game room (commits `ff4844d`, `eb22664`, `9089777`). PR targets `dev`; `dev` was merged in first (see Discoveries).

## 1. Discoveries & Deviations
- Tablet mode is a Table layout, not a new role. `TableLayout` is `screen` or `tablet`, stored per device in `bgh_table_layout`. The server still sees `Player.isScreen`, so there is no backend change.
- Tablets now join as Table by default. Before, an iPad at 768px wide or less in portrait counted as mobile and defaulted to Player. This is a behaviour change; the join screen still offers Player.
- Text reads upright only from the bottom end. A tablet Table therefore has a rotated, read-only band at the top end (`app-table-edge`), and the full game bar or room header moves to the bottom end.
- Duplicated information belongs to the room, not to each game (see `docs/platform-glossary.md`). Seats stay at one end. The paused and countdown overlay is split into two halves, one turned to face each end.
- The room chrome publishes scores only to the game menu. A rough grep finds about ten game folders that already draw scores in their own templates.
- Lockfile (resolved in `0cc43d5`): the `miniflare` overrides in `frontend/package.json` pinned `sharp` 0.35.5 and `undici` 7.30.1, but the lock still had 0.35.4 and 7.29.0, so `npm ci` failed. Both deploy and Sonar workflows run `npm ci` in `frontend/`. Regenerated with `--package-lock-only`. No package changed version; 28 platform packages moved under `miniflare/node_modules`. Verified with `npm ci`, the build and the full test suite.
- Caught by `npm run build`, not by Karma: a bare `rotated` attribute on a boolean input fails strict template checks. Fixed with `[rotated]="true"`. Run the build alongside the tests.
- `dev` moved ahead while this branch was open. The merge conflicted in `game-room.component.html` (dev added a connection banner above the header) and in one import in `game-room.component.ts`. Both sides are kept. `package-lock.json` was regenerated against dev's `package.json`, which adds a `postinstall` script and `glob`/`terser` overrides. `npm ci`, the build and the 1072 tests pass.
- CI runs Node 24 (`.nvmrc`) with npm 11. It rejected the merged lock with `Missing: undici@7.30.1 from lock file`, which broke both `build-and-deploy` and `SonarCloud`. The nested `miniflare` entry was missing. Local npm 10 had accepted it. The lock is now regenerated with npm 11, and `npm ci` passes under npm 11.
- Commit trailer: the `Co-Authored-By` line that names the model was left out, because the repo rules say not to put model identifiers in artifacts. The `Claude-Session` trailer is kept.
- `feature-tracking` is not installed in this session. It was read from `higherkey/ai-standards` through a read-only clone outside the repo. This branch has no conventional prefix, so the skill would not require notes here. Created at the user's request.

## 2. Blockers & Risks (4a)
- **Manual step:** not verified in a live room. This container has no backend and no .NET SDK. Run a real room on a physical tablet with phones, in portrait and landscape, before dev test.
- Two ends only. People on the long sides read both bands sideways. Four-sided seating needs a different layout.
- Each game's own table view has not been reviewed at tablet size, so two-end readability is unchecked per game.

## 3. Quick Wins (4b)
- Seat strip scrolls sideways past about five phones. Add an edge fade or let it wrap before the PR.
- Two wordings for joining: the seat strip says "Scan the code to join" and the lobby band says "Join on your phone". Use one.
- The connection banner from `dev` sits above the tablet's top band, so it reads upright from the bottom end only. Check it during the live tablet run.
- `game-room.component.spec.ts`, "tablet Table in play": the first test checks the band-to-bar order a third time. The two checks above it already imply it, so drop it.

## 4. Deferred Items (4c)
- Filed as GitHub issues (estimates are labelled on each issue):
  - #344 Show scores at both ends of a tablet Table for games that need them
  - #345 Mirror the seat rail at both ends for games that need seat information
  - #346 Design a tablet Table layout for players on all four sides
  - #347 Review each game's Table view at tablet sizes for two-end readability
  - #348 Add a live-room smoke test for the tablet Table layout
