# Branch Notes: chore/290-291-dependency-alerts

## Discoveries & Deviations
- Terser 5.51.2 is pinned by the current Angular build package; override to patched 5.51.3.
- The patched glob 14.0.6 API is incompatible with Karma 6.4's legacy `Glob.found`, `glob.sync`, and callback APIs. Add an install-time compatibility patch for Karma's file list, init validation, and completion paths.

## Blockers & Risks (4a)
- Initial CI exposed the Karma/glob incompatibility as `Cannot read properties of undefined (reading 'filter')`; a compatibility patch is now pushed and must pass the rerun.
- Local frontend tests still exit with Node EPIPE in this scratch environment; the earlier build/deploy check passed.

## Quick Wins (4b)
- Override `terser` to 5.51.3 and `glob` to 14.0.6; refresh the npm lockfile and adapt Karma to the patched glob API.

## Deferred Items (4c)
- Remove the compatibility patch when Karma supports the current glob API or after migrating the test runner.