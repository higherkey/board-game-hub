# Branch Notes: feat/376-phone-only-mode

## 1. Discoveries & Deviations
- Starting a game never required a Table; 19 of 22 games already played with phones only. The mode is a phone-ready list plus a lobby gate, not a new room setting.
- The list lives in `shared/phone-ready.ts`, not `GAME_REGISTRY`, so pages outside the room do not pull in every game component, and no catalogue/DB migration is needed.
- Universal Translator was stuck on every device: the template waited for a `Night` phase the server never sends (`Setup`).
- Symbology wrong guesses were logged but never broadcast: `SubmitGuess` returned false, so `RoomService` skipped `MarkDirty`.
- The room header already shows NEXT ROUND on a phone host, so the Wisecrack phone result view only lists standings.
- New e2e `e2e/games/wisecrack-phone-only.spec.ts` plays a full round and starts round 2 on three phones with no Table (needs the local API and dev server).

## 2. Blockers & Risks (4a)
- Resolved (environment only): local `dotnet-ef` cannot run (apphost cannot find hostfxr), so migrations were not re-applied; the existing DB volume worked. No schema change on this branch.
- Resolved (environment only): default `node` on PATH is v20; Angular needs v22+. Tests ran with the v24 install.

## 3. Quick Wins (4b)
- Picture Bingo hand copy no longer points at the TV when there is none.
- Wisecrack: a non-host Table now shows the board, and only the host sees the board's Next Battle button (the hub rejects others).
- Universal Translator and Symbology no longer give the Table a role or the clue-giver seat.
- Symbology rejects blank guesses, caps guesses at 60 characters, keeps the last 20 in the log, ignores guesses from the Table, and leaves guesses out of undo history.
- Peer review fixes: a late Universal Translator timeout can no longer overwrite a guessed word (server only moves Day to VotingForJ); the Day timer is cleared on destroy; the Table and the Main Computer cannot vote for the J; only the J can guess the Empath.

## 4. Deferred Items (4c)
- Warships is a stub on every device; it stays marked as needing a Table.
- The Universal Translator Day clock is kept by the host's device; a server-side round timer would be sturdier.
- Symbology still needs the host to end the round from the room menu after a correct guess (same as with a Table).
