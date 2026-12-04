# feat/338-one-and-only-draw-clues: branch notes

Issue #338: One & Only clue givers draw their clue by default. Host setting "Draw clues instead of typing" (on by default) switches to one typed word.

## Discoveries & Deviations
- SignalR's default receive limit is 32 KB, and `AddSignalR()` sets no override. Drawings therefore ride in state at 200 px (client shrink, `one-and-only-drawing.ts`) and the server caps them at `MaxDrawingLength` = 30,000 characters.
- Drawings must never reach the duplicate check. `Key("")` is empty, so every drawing would have matched every other one. `CrossOutMatches` skips clues with a drawing.
- The setting is a checkbox in `SettingsMetadataJson`, so host settings render it with no UI code. A hand-written migration (`20261201120000_AddOneAndOnlyDrawClues`) updates the catalogue row and the snapshot, and `npm run catalogue:generate` regenerated `game-catalogue.generated.ts`.
- `dotnet ef` does not start on this machine (missing hostfxr for the installed tool), so the migration was written by hand.
- Test harness `Start(...)` defaults to typed clues, so the existing text-rule tests keep their meaning. Draw-mode tests opt in.
- Observed, not changed: Pictophone's `MaxDrawingLength` is 600,000, but the hub frame limit is 32 KB, so large Pictophone drawings may be dropped by the server. Worth checking in production.

## 4a Blockers & Risks
- Phone check not done: the drawing canvas, the 240 px height and the 48 px tap targets need a look on a real phone before merge.

## 4b Quick Wins
- None open.

## 4c Deferred Items
- Clue drawings are not auto-matched, so two near-identical drawings stay in until a clue giver crosses one out by hand (by design, per the issue).
- Pictophone drawings may exceed the 32 KB SignalR limit: #341.
- Canvas tool buttons are below the 48 px tap target (shared component): #342.
