# Branch Notes: test/95-signalr-hub-calls

> **Status:** in-review · **Next:** CI on the draft PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- 46 public `SignalRService` methods were never named in `signalr.service.spec.ts`. Most are one-line hub wrappers, so a new table-driven spec (`signalr.service.hub-calls.spec.ts`) checks each one's hub method name and arguments, keeping the existing spec untouched.
- Bug found and fixed: `getGameHistory` read `players?.length || h.score ? 1 : 0`, which JavaScript parses as `(length || score) ? 1 : 0`, so the Game History page showed 1 player for every game. It now shows the real count, falling back to 1 or 0 when the session has no player list.

## 2. Blockers & Risks (4a)
- Karma needs Chrome, which isn't available in the cloud workspace, so the spec was type-checked locally and runs in CI.

## 3. Quick Wins (4b)
- The player-count fix above.

## 4. Deferred Items (4c)
- Coverage of the connection lifecycle (reconnect, close, rate-limit toasts) is left for a later pass under #95.
