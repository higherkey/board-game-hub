# Branch Notes: fix/end-round-error

## 1. Discoveries & Deviations
- The reconnect fix planned for this work (creator and role switch rejoin after a drop) already landed on dev in #337, so this branch carries only the End round error message.

## 2. Blockers & Risks (4a)
- None.

## 3. Quick Wins (4b)
- End round from the menu shows an error toast when the call fails, instead of failing silently.

## 4. Deferred Items (4c)
- A tab still in one room can't create another room ("Failed to create room").
