# Branch Notes: feat/sushi-train

Sushi Train! made playable on Table and Hand devices for 2 to 5 players, and moved to Testing.

## Discoveries & Deviations
- The server already drafted and scored most dishes. Fixed: Table screens were dealt in as players; hands passed in connection-id order, so a reconnect could reshuffle seats (now `PlayerOrder`); the next round was dealt instantly with no recap; new-card highlights never cleared; one dropped phone stalled every turn; Chopsticks could be switched on after a pick or with one card left.
- New: round recap with score lines (`LastRoundLines`), `NEXT_ROUND`, `PICK_FOR_AWAY`, change-your-pick, last card auto-played, winners with the pudding tie-break (`WinnerIds`), `PuddingScore`.
- The old board, player and rules components used Tailwind classes, but Tailwind isn't in the project, so they rendered unstyled. Replaced by one `SushiTrainGameComponent` with its own styles and the rules in the shared game menu via `GameChromeService`, like Nom de Code.
- Catalogue row moves to Testing, 20 minutes, new description (`PromoteSushiTrainToTesting`).

## Blockers & Risks (4a)
- Other game PRs add migrations at the same time; whichever merges second needs its migration timestamp, Designer and catalogue hash regenerated.
- Hands are in `GameData`, so every device receives them; only your own is drawn. Per-connection filtering is #188.
- Karma specs could not run in the cloud workspace (no browser); CI runs them. Backend tests, spec type-check and `ng build` ran locally.

## Quick Wins (4b)
- A pick timer setting for groups with slow pickers.

## Deferred Items (4c)
- The older SignalR helpers `submitSushiTrainSelection` and `toggleSushiTrainChopsticks` (and their hub methods) are unused by the new screen but left in place.
