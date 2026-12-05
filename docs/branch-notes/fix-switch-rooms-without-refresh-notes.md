# fix/switch-rooms-without-refresh

## Discoveries & Deviations

- Root cause: the browser keeps one SignalR connection while moving between rooms inside the app. Nothing told the server the old room had been left, so `RoomService._connectionRoomMap` still mapped the connection to it. `CreateRoom` then threw `InvalidOperationException("Connection already belongs to a room.")`, and `JoinRoom` returned null, which the client reports as "Room not found". A refresh opens a new connection with an empty mapping, which is why it seemed to fix itself.
- Reproduced in Chrome on a local stack: create a room as Table, move in-app to `/game/CREATE`, create a room as Hand, and the second create fails with "An unexpected error occurred invoking 'CreateRoom' on the server".
- Fix lives in `GameHub`: `CreateRoom`, and `JoinRoom` for a different room, now soft-leave the current room first through the same path `LeaveRoom` uses. The old seat is marked disconnected rather than deleted, so it can still be reclaimed from Active Rooms. Rejoining the same room is unchanged and keeps the seat.
- Added `IRoomService.GetRoomCodeForConnection` so the hub can tell "same room" (keep the seat) from "different room" (leave first).

## Blockers & Risks (4a)

- None known. The `RoomService` guard is kept as a safety net; the hub now just never trips it in normal use.

## Quick Wins (4b)

- None taken.

## Deferred Items (4c)

- Auto-rejoin picks a role from `bgh_preferred_role`, so returning to a room as the other role takes a new seat and leaves the old one disconnected. That is existing behaviour, left untouched here.
