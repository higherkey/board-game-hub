# feat/pictophone-playable

Makes Pictophone playable end to end and moves it to Testing. Most screens and a basic server game already existed; this fills the gaps.

## Discoveries & Deviations
- Books were passed in connection-id order, which changes when someone reconnects. The table order is now fixed at the start (`SeatOrder`) and rebound on reconnect.
- A Table screen got a book of its own and the game waited forever for it. Only Hands are seated now.
- Drafts (whole drawings, one per stroke) were broadcast to every device and pushed an undo snapshot per stroke. They are now server-only (`[JsonIgnore]`), and `SUBMIT_DRAFT` and `TICK` skip undo snapshots.
- Rule choice: with an even number of players each owner draws their own prompt first, so every book ends on a guess (the classic rule). Odd tables pass straight away.
- Rule choice: drawing gets the room timer (60s default), writing and guessing get half of it, at least 30s.
- Rule choice: stars toggle, you can't star your own page, and each star is a point for the page's author. Most stars wins.
- The host's End round hands in what everyone has and jumps to the books; during the books it ends the game.
- MinPlayers drops from 4 to 3, since the even-table rule keeps three-player books balanced.

## Blockers & Risks (4a)
- The platform has no server-side timers. Phones auto-submit at 0, and every client sends `TICK` after a 3.5s grace so the server fills in a dropped phone's page.
- Every game branch adds a migration off the same snapshot, so expect a snapshot conflict at merge: regenerate the migration on top of dev.

## Quick Wins (4b)
- Room chrome (status, progress, rules drawer, scores) now comes from the game, matching Picture Bingo.

## Deferred Items (4c)
- Book contents still travel to every device in the room state, so a curious player could peek in dev tools.
- Mid-game joiners watch; they get a seat next game.
