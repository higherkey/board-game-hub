# fix/four-in-a-row-playtest

Fixes the 12 issues from the Four in a Row playtest (Nov 28, 2026), played locally with two phones and a Table as real SignalR connections against the API with an in-memory database.

## Discoveries & Deviations
- Dev already fixed the low-contrast turn hint (#1), the doubled titles (#11) and the hard-coded board colours (part of #9); this branch keeps those and does the rest.
- Dev already shows "Four in a Row needs 2 players" under START GAME in the full lobby (#4). The server now also refuses a bad start with a message instead of a silent no-op, for any other caller.
- Rematches (#2, #3): Play Again keeps the finished match for Four in a Row only, so the game service can see who opened and carry each player's wins (Player.Score). Colours stay with their seats; the opener alternates. A new pairing starts a fresh series. The Rounds field is hidden for this game because the server always plays one match.
- Leaving (#5): players now carry DisconnectedAt (also persisted). After 30 seconds away, the other seated player can claim the win (CLAIM_WIN); a locked phone that comes back sooner keeps its seat.
- Rematch control (#7) and host leaving (#12): CanPlayAgain lets either seated Four in a Row player ask for the rematch, and any connected member once no host is connected. Other host actions are unchanged.
- Win highlight (#8): every line through the winning disc is returned, so a double line lights both.
- Identity (#9): catalogue copy no longer says "checkers", tags are Strategy, Classic, Family (migration UpdateFourInARowCatalogEntry), discs carry no digits, and a dropped disc falls from above the rack to its slot.

## Blockers & Risks (4a)
- Karma specs could not run here (no browser allowed in this environment); specs type-check and the app builds. CI runs them.
- Claim-win timing compares the phone's clock with the server's DisconnectedAt; a wrong phone clock only moves when the button shows, the server enforces the 30 seconds.

## Quick Wins (4b)
- None outstanding.

## Deferred Items (4c)
- No preview of where a disc will land before it drops (a ghost disc on hover/press).
- A general host hand-off when the host leaves, beyond Play Again.

- SonarCloud flagged the clickable board cells (no keyboard equivalent). The tap-a-column shortcut now uses full-height column buttons laid over the rack, hidden from the tab order and screen readers, so the labelled Drop buttons stay the one keyboard path.
