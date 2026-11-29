# Branch Notes: fix/272-server-clock-offset

> **Status:** in-review · **Next:** CI on the PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- Besides `roundClock` and `secondsUntilPlay`, six game components compared server times with `Date.now()`: Scatterbrain (table and hand), Pictophone (table and hand), Universal Translator and the Four in a Row claim-win wait. All now use `serverNow()`.
- The offset is measured with a new `GameHub.GetServerTime` call (three round trips on connect and on reconnect, shortest trip wins) rather than a timestamp on each state patch, so the patch format stays the same.
- `serverNow()` is still `Date.now()` plus an offset, so specs that fake `Date.now()` keep working.

## 2. Blockers & Risks (4a)
- Karma could not run in the authoring workspace (no Chromium). `ng build --configuration=azure_dev` and `tsc -p tsconfig.spec.json` pass; the specs run in CI. Backend tests pass locally.
- If the frontend deploys before the backend, the `GetServerTime` call fails and the offset stays 0, which is today's behavior.

## 3. Quick Wins (4b)
- None.

## 4. Deferred Items (4c)
- The offset is not re-measured during a long session; a device whose clock is changed mid-game corrects on the next reconnect.
