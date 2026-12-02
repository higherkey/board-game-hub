# Branch Notes: ccr-0671746b-vyhywi

> **Status:** in-progress · **Next:** run a real room on a physical tablet with phones (portrait and landscape), then decide which games need scores or seats at both ends · **Updated:** 2026-12-02

Scope: tablet table layout for the game room (commits `ff4844d`, `eb22664`, `9089777`). No PR opened.

## 1. Discoveries & Deviations
- Tablet mode is a Table layout, not a new role. `TableLayout` is `screen` or `tablet`, stored per device in `bgh_table_layout`. The server still sees `Player.isScreen`, so there is no backend change.
- Tablets now join as Table by default. Before, an iPad at 768px wide or less in portrait counted as mobile and defaulted to Player. This is a behaviour change; the join screen still offers Player.
- Text reads upright only from the bottom end. A tablet Table therefore has a rotated, read-only band at the top end (`app-table-edge`), and the full game bar or room header moves to the bottom end.
- Duplicated information belongs to the room, not to each game (see `docs/platform-glossary.md`). Seats stay at one end. The paused and countdown overlay is split into two halves, one turned to face each end.
- The room chrome publishes scores only to the game menu. A rough grep finds about ten game folders that already draw scores in their own templates.
- Caught by `npm run build`, not by Karma: a bare `rotated` attribute on a boolean input fails strict template checks. Fixed with `[rotated]="true"`. Run the build alongside the tests.
- Commit trailer: the `Co-Authored-By` line that names the model was left out, because the repo rules say not to put model identifiers in artifacts. The `Claude-Session` trailer is kept.
- `feature-tracking` is not installed in this session. It was read from `higherkey/ai-standards` through a read-only clone outside the repo. This branch has no conventional prefix, so the skill would not require notes here. Created at the user's request.

## 2. Blockers & Risks (4a)
- **Manual step:** not verified in a live room. This container has no backend and no .NET SDK. Run a real room on a physical tablet with phones, in portrait and landscape, before dev test.
- **Pre-existing, not from this branch:** `frontend/package-lock.json` is out of sync with `frontend/package.json` (for example `sharp` and `undici` are missing from the lock). `npm ci` fails locally with this error. `.github/workflows/deploy-frontend-cloudflare.yml` and `.github/workflows/sonar.yml` run `npm ci`, so those steps probably fail on this base too. I have not seen CI logs. The lockfile is unchanged here; installs used `npm install --no-save`. Needs a lockfile decision.
- Two ends only. People on the long sides read both bands sideways. Four-sided seating needs a different layout.
- Each game's own table view has not been reviewed at tablet size, so two-end readability is unchecked per game.

## 3. Quick Wins (4b)
- Seat strip scrolls sideways past about five phones. Add an edge fade or let it wrap before the PR.
- Two wordings for joining: the seat strip says "Scan the code to join" and the lobby band says "Join on your phone". Use one.
- `game-room.component.spec.ts`, "tablet Table in play": the first test checks the band-to-bar order a third time. The two checks above it already imply it, so drop it.

## 4. Deferred Items (4c)
- Scores at both ends, for any game that critically needs them. Decide which games, then show them on the top band.
- Seat rail at both ends, only if a game critically needs seat information. The room would render a rotated copy.
- Four-sided seating: information arranged around the middle of the table.
- Review each game's table view at 768×1024 and 1024×768 for readability from both ends.
- Live-room smoke test for the tablet layout, using a local backend or mocked SignalR.
- Lockfile fix: regenerate `frontend/package-lock.json`. Promote to 4a if CI is red.
