# Branch Notes: chore/290-291-dependency-alerts

## Discoveries & Deviations
- Terser 5.51.2 is pinned by the current Angular build package; override to patched 5.51.3.
- Karma 6 and rimraf 3 declare glob 7 ranges; override to patched glob 14.0.6 to resolve Dependabot #291. CI must verify this cross-major override.

## Blockers & Risks (4a)
- Local Angular build/test startup did not complete reliably in the scratch workspace; rely on PR CI for compatibility evidence.

## Quick Wins (4b)
- Add npm overrides and update the lockfile for Dependabot #290 (terser) and #291 (glob).

## Deferred Items (4c)
- If Karma compatibility fails, migrate the test runner or its glob 7 dependents before applying a compatible glob update.