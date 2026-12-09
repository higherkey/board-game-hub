# Board Game Hub — platform glossary

These terms apply **across games** in this codebase. Game-specific rules live under each game’s feature folder (for example `frontend/src/app/features/games/<game>/README.md`).

## Mission & Vision

Board Game Hub exists to **connect people and make them feel as close as possible no matter where they are in the world**. By separating shared public interactions ("Table") from private individual actions ("Hand"), the platform recreates the organic feel of sitting around the same living room game table.

## Roles and devices

| Term | Meaning |
|------|---------|
| **Table** | The **shared display** role: a client joined with `Player.isScreen === true`. Optimized for a TV or projector: large typography, read-only or “stage” controls, and anything everyone should see at once. |
| **Hand** | A **personal device** role: `Player.isScreen === false`. Phones or tablets used for private input, individual actions, or secondary UI. |
| **Tablet table** | A **Table** laid out for a tablet lying in the middle of the table, with each player's phone as a **Hand** around it. The room shows the room code and one seat per phone along the bottom, and the play surface fills the screen. It is a Table layout choice (`TableLayout` `tablet`), not a separate role: the server still sees `Player.isScreen === true`. A TV or laptop Table is `TableLayout` `screen`. |
| **Host** | The player (or Table) with room management privileges (`Player.isHost`, `Room.hostPlayerId`, etc.). Host is orthogonal to Table/Hand: a host can join as Table or Hand. |
| **Spectator** (game-specific) | Some games assign a **Spectator** for a round (for example Clover-Minded). That is **not** the same as “spectating the room”; it is a **rule role** defined in that game’s state machine. |

## Wire model

- **Table / Hand** are represented on the server as **`Player.isScreen`** (see `backend/BoardGameHub.Api/Models/Player.cs`).
- The SignalR hub exposes **`ChangeRole(isScreen)`** so a user can switch between Table and Hand without rejoining.

## UI shell selection

- Games may register a **Table shell** and a **Hand shell** in `frontend/src/app/features/games/game.registry.ts` (`tableComponent` = Table, `handComponent` = Hand when both are set).
- `GameRoomComponent` chooses the shell from **`isScreen`**, not from host vs non-host. See `docs/platform-table-hand-plan.md`.
- A **tablet Table** (`TableLayout` `tablet`, stored per device) starts with the players panel shut, because the seat rail already lists the phones. Open the panel from the game menu.
- **Duplicated information** belongs to the room, not to each game. On a tablet Table the top end gets a read-only band, rotated to read from there (`app-table-edge`): the room code in the lobby, or the game's status, progress and clock in play. The room header or game bar with its controls sits at the bottom end. The paused and countdown overlay is split so each end reads its own copy. Seats stay at one end unless a game critically needs them at both; if one does, the room duplicates the seat rail, not the game. Private information is never duplicated.

## Related files

- TypeScript: `frontend/src/app/core/platform/table-hand.types.ts`
- Room / player model: `backend/BoardGameHub.Api/Models/Room.cs`, `Player.cs`
- Spatial hierarchy & game archetypes: `docs/game-archetypes-and-spatial-hierarchy.md`
- Tabletop spatial ergonomics theory: `docs/zones-of-play-design-system.md`
