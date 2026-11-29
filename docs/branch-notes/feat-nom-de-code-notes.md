# Branch Notes: feat/nom-de-code

Nom de Code made playable (#17): an original team word-clue game for 4 to 12 players on Table and Hand devices.

## Discoveries & Deviations
- The repo only had stubs: a fake grid of "Word0".."Word24" and placeholder board, player and rules components. They are replaced by one `NomDeCodeGameComponent` for both devices, with the rules in the shared game menu via `GameChromeService`.
- The platform has no lobby teams, so the game opens on its own team screen (`Setup` phase): players are dealt onto Red and Blue with a spymaster each, can switch or take the key, and the host shuffles or starts.
- `NomDeCodePhase` gained `Setup`. Phases are stored as strings, so persisted rooms keep working.
- Agents point before they guess (`POINT`, then `GUESS`), so teammates see suggestions and a stray tap never reveals a card.
- Clues are checked on both sides: one word, 24 characters at most, not a board word or part of one.
- The game finishes itself on the assassin or the last agent, so `RoomLifecyclePolicy` needed no change (NomDeCode was already self-managed).
- The catalogue row moves to Testing, 4-12 players, 20 minutes, no timer, with a new description (`PromoteNomDeCodeToTesting`).
- Our own word list (`NomDeCodeWords`, about 450 everyday words).

## Blockers & Risks (4a)
- Other game PRs add migrations at the same time; whichever merges second needs its migration timestamp, Designer and catalogue hash regenerated.
- The key is in `GameData`, so every device receives it; only spymaster screens draw it. Per-connection filtering is #188.
- Karma specs could not run in the cloud workspace (no browser); CI runs them. Backend tests and `ng build` ran locally.

## Quick Wins (4b)
- A turn timer setting, if groups want pressure on slow spymasters.

## Deferred Items (4c)
- Word packs (kids, movies) as a game setting.
- Game card picture: another thread owns card pictures.
