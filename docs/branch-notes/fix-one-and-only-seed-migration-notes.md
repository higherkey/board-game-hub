# Branch Notes: fix/one-and-only-seed-migration

## 1. Discoveries & Deviations
- The dev deployment failed while generating SQL for `20261201120000_AddOneAndOnlyDrawClues`; it did not reach SQL execution.
- This hand-authored data-only migration has no target-model designer. EF needs explicit store types for its `UpdateData` operations.
- The repair supplies the existing `text` store types and leaves the schema and row values unchanged.
- Backend solution build passed; migration scripts generated for both `Up` and `Down`.

## 2. Blockers & Risks (4a)
- Local backend testhost timed out after 90 seconds. GitHub CI must pass before merge; confirm the dev migration/deployment run succeeds after merge.

## 3. Quick Wins (4b)
- Specified key and value column types in a shared catalogue update used by both `Up` and `Down`.
- Updated the description and settings metadata together to avoid repeating the migration operation.

## 4. Deferred Items (4c)
- None.
